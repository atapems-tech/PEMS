using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// The default access rows of the permission sets, for modules whose rights are the module matrix (RolePermissions) or named actions (RoleModuleActions). Every rule only adds:
/// <list type="bullet">
/// <item><c>matrix</c> (SCRUM-1250): what a role may do in a module, where the role has no row of that module; <c>only</c> (SCRUM-1348) narrows it: <c>new-module</c> (no role had a row of the module
/// before this install) or <c>new-role</c> (the role did not exist before this install).</item>
/// <item><c>actions</c> (SCRUM-1348): the named actions of a module, while it has none: for the named <c>roles</c>, or for every role whose matrix row of the module has <c>flag</c>.</item>
/// <item><c>viewWithAny</c> (SCRUM-1348): modules where a role that may do anything may also view.</item>
/// </list>
/// </summary>
public static class PermissionDefaults
{
    private const string NewModule = "new-module", NewRole = "new-role";

    /// <summary>The flags of a matrix row by the word the definition uses: <c>view</c> is <c>CanView</c>.</summary>
    public static readonly IReadOnlyDictionary<string, PropertyInfo> Flags = typeof(RolePermission).GetProperties().Where(p => p.PropertyType == typeof(bool) && p.Name.StartsWith("Can", StringComparison.Ordinal))
        .ToDictionary(p => char.ToLowerInvariant(p.Name[3]) + p.Name[4..], StringComparer.Ordinal);

    public static void Check(JsonObject root, List<DefinitionFieldError> errors)
    {
        void Type(string at, string message) => errors.Add(new(at, "wrong-type", "Def_Err_Type", message));
        void Required(string at, string message) => errors.Add(new(at, "required", "Def_Err_Required", message));
        void Unknown(string at, string name) => errors.Add(new($"{at}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a property of a default access row."));

        foreach (var (row, at) in Rows(root, "matrix", errors))
        {
            foreach (var name in CatalogInputs.Of("permission-set.matrix").Unknown(row).Where(n => !Flags.ContainsKey(n))) Unknown(at, name);
            foreach (var (name, value) in row.Where(p => Flags.ContainsKey(p.Key))) if (!(value is JsonValue v && v.TryGetValue<bool>(out _))) Type($"{at}/{name}", $"{name} is true or false.");
            if (EntityJson.Str(row["role"]) is not { } role || !PermissionSetKind.RoleName.IsMatch(role)) Required($"{at}/role", "A matrix row names its role.");
            if (row["only"] is { } only && EntityJson.Str(only) is not (NewModule or NewRole)) Type($"{at}/only", $"only is {NewModule} or {NewRole}.");
        }
        foreach (var (row, at) in Rows(root, "actions", errors))
        {
            foreach (var name in CatalogInputs.Of("permission-set.action").Unknown(row)) Unknown(at, name);
            if (EntityJson.Names(row["actions"]).Count == 0) Required($"{at}/actions", "An actions row lists its actions.");
            var byRoles = EntityJson.Names(row["roles"]).Count > 0;
            var byFlag = Flags.ContainsKey(EntityJson.Str(row["flag"]) ?? "");
            if (byRoles == byFlag) Required($"{at}/roles", "An actions row names its roles or a flag of the matrix, not both.");
        }
        // SCRUM-1417: a default row is the whole word on its flags, so a grant of a flag its row leaves out would be switched off at the next start
        for (var i = 0; i < ((root["grants"] as JsonArray)?.Count ?? 0); i++)
            if (root["grants"]![i] is JsonObject grant && EntityJson.Str(grant["permission"])?.Split('.') is [var module, { Length: > 1 } action] && char.ToLowerInvariant(action[0]) + action[1..] is var flag && flag != "view" && Flags.ContainsKey(flag))
                foreach (var row in Section([root], "matrix").Where(r => EntityJson.Str(r["module"]) == module && EntityJson.Names(grant["roles"]).Contains(EntityJson.Str(r["role"]) ?? "") && !IsOn(r[flag])))
                    errors.Add(new($"/grants/{i}/roles", "not-in-row", "Def_Err_Required", $"The default row of {EntityJson.Str(row["role"])} in {module} needs {flag}: true, else the grant is switched off."));
        if (root["viewWithAny"] is { } view && (EntityJson.Names(view) is not { Count: > 0 } modules || !modules.All(PermissionSetKind.ModuleName.IsMatch))) Type("/viewWithAny", "viewWithAny lists modules in PascalCase.");
    }

    private static IEnumerable<(JsonObject Row, string At)> Rows(JsonObject root, string section, List<DefinitionFieldError> errors)
    {
        if (root[section] is not { } node) yield break;
        if (node is not JsonArray rows) { errors.Add(new("/" + section, "wrong-type", "Def_Err_Type", section + " is a list.")); yield break; }
        for (var i = 0; i < rows.Count; i++)
        {
            var at = $"/{section}/{i}";
            if (rows[i] is not JsonObject row) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A row is an object.")); continue; }
            if (EntityJson.Str(row["module"]) is not { } module || !PermissionSetKind.ModuleName.IsMatch(module)) errors.Add(new($"{at}/module", "required", "Def_Err_Required", "A row names its module in PascalCase."));
            yield return (row, at);
        }
    }

    /// <summary>Adds the default rows of <paramref name="sets"/>. Called before the roles of the sets are made, so a role that is stored is an old one (<c>new-role</c>). Returns the number of rows added or given view.</summary>
    public static async Task<int> ApplyAsync(PEMSDbContext db, IReadOnlyList<JsonObject> sets, CancellationToken ct = default)
    {
        var oldRoles = (await db.Roles.AsNoTracking().Where(r => r.Name != null).Select(r => r.Name!).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var matrix = await db.RolePermissions.ToListAsync(ct);
        var actions = await db.RoleModuleActions.ToListAsync(ct);
        var changed = AddMatrix(db, sets, matrix, oldRoles) + AddActions(db, sets, matrix, actions) + AddView(db, sets, matrix, actions);
        await db.SaveChangesAsync(ct);
        return changed;
    }

    private static int AddMatrix(PEMSDbContext db, IReadOnlyList<JsonObject> sets, List<RolePermission> matrix, IReadOnlySet<string> oldRoles)
    {
        var before = matrix.Count;
        var oldModules = matrix.Select(r => r.ModuleName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var known = matrix.Select(r => Key(r.RoleName, r.ModuleName)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Section(sets, "matrix"))
        {
            if (EntityJson.Str(row["role"]) is not { } role || EntityJson.Str(row["module"]) is not { } module) continue;
            var late = EntityJson.Str(row["only"]) switch { NewModule => oldModules.Contains(module), NewRole => oldRoles.Contains(role), _ => false };
            if (late || !known.Add(Key(role, module))) continue;
            var added = new RolePermission { RoleName = role, ModuleName = module, CanView = true, CreatedDate = DateTime.Now };
            foreach (var (word, flag) in Flags) if (row[word] is not null) flag.SetValue(added, IsOn(row[word]));
            db.RolePermissions.Add(added);
            matrix.Add(added);
        }
        return matrix.Count - before;
    }

    private static int AddActions(PEMSDbContext db, IReadOnlyList<JsonObject> sets, List<RolePermission> matrix, List<RoleModuleAction> actions)
    {
        var before = actions.Count;
        var oldModules = actions.Select(a => a.Module).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Section(sets, "actions"))
        {
            if (EntityJson.Str(row["module"]) is not { } module || oldModules.Contains(module)) continue;
            var roles = EntityJson.Str(row["flag"]) is { } flag ? matrix.Where(r => Same(r.ModuleName, module) && Flags[flag].GetValue(r) is true).Select(r => r.RoleName) : EntityJson.Names(row["roles"]);
            foreach (var role in roles.ToList())
                foreach (var action in EntityJson.Names(row["actions"]))
                    if (known.Add(Key(role, module, action))) Add(db, actions, role, module, action);
        }
        return actions.Count - before;
    }

    private static int AddView(PEMSDbContext db, IReadOnlyList<JsonObject> sets, List<RolePermission> matrix, List<RoleModuleAction> actions)
    {
        var modules = sets.SelectMany(s => EntityJson.Names(s["viewWithAny"])).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var blind = matrix.Where(r => modules.Contains(r.ModuleName) && !r.CanView && (r.CanCreate || r.CanEdit || r.CanApprove || r.CanDelete)).ToList();
        foreach (var row in blind) row.CanView = true;
        var viewers = matrix.Where(r => r.CanView).Select(r => Key(r.RoleName, r.ModuleName)).Concat(actions.Where(a => a.Action == "View").Select(a => Key(a.RoleName, a.Module))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = actions.Where(a => modules.Contains(a.Module) && viewers.Add(Key(a.RoleName, a.Module))).ToList();
        foreach (var a in added) Add(db, actions, a.RoleName, a.Module, "View");
        return blind.Count + added.Count;
    }

    private static void Add(PEMSDbContext db, List<RoleModuleAction> actions, string role, string module, string action)
    {
        var added = new RoleModuleAction { RoleName = role, Module = module, Action = action, CreatedDate = DateTime.Now };
        db.RoleModuleActions.Add(added);
        actions.Add(added);
    }

    private static IEnumerable<JsonObject> Section(IReadOnlyList<JsonObject> sets, string name) => sets.SelectMany(s => (s[name] as JsonArray ?? []).OfType<JsonObject>());
    private static string Key(params string[] parts) => string.Join('\u001f', parts);
    private static bool IsOn(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var on) && on;
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
