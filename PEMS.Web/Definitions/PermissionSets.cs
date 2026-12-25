using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1000, ADR-0017: the permissions and roles of a module as a definition, instead of a C# seeder per module. A permission set declares the module's permissions (Module.Action), its roles and the
// default grants; PermissionSetApplier writes them when they are installed or published, additive only: a missing permission or role is created, a missing grant is added; nothing is renamed, deactivated or removed, and a grant an
// administrator switched off stays off. A set may grant only its own permissions (it cannot widen access to anything else), to its own roles or to roles that already exist (Admin, a platform role).

/// <summary>The <c>permission-set</c> definition kind: <c>{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { fa, en }, "destructive": false } ],
/// "roles": [ { "name": "ToolLoans.StoreKeeper", "title": { fa, en }, "description": { fa, en } } ], "grants": [ { "permission": "ToolLoans.View", "roles": ["ToolLoans.StoreKeeper"] } ] }</c>. SCRUM-1150: a grant may say <c>"keepActive": true</c> (switched on again at
/// start when an administrator switched it off), and <c>"separationOfDuties": [ { "first": "ToolLoans.Create", "second": "ToolLoans.Approve", "description": { fa, en } } ]</c> lists pairs of the set's
/// own permissions that one person may not both use on the same record (an active policy is added when none exists for the pair in either order). SCRUM-1270: <c>"replaces": [ { "permission":
/// "Survey.View", "by": ["survey.results.read"] } ]</c> carries the grants of an old permission of the module, of every role (custom roles and Admin too), to the permissions that replace it
/// (<see cref="PermissionSetApplier.CarryAsync"/>).</summary>
public sealed class PermissionSetKind : IDefinitionKind
{
    public static readonly Regex ModuleName = new("^[A-Z][A-Za-z0-9]{1,63}$", RegexOptions.Compiled);
    public static readonly Regex Name = new("^[A-Z][A-Za-z0-9]*\\.[A-Za-z][A-Za-z0-9]{0,63}$", RegexOptions.Compiled);
    public static readonly Regex RoleName = new("^[A-Za-z][A-Za-z0-9]*(\\.[A-Za-z][A-Za-z0-9]*){0,3}$", RegexOptions.Compiled);

    public string Key => "permission-set";

    /// <summary>SCRUM-1270: the slug of a module named in PascalCase (<c>Survey</c> to <c>survey</c>, <c>ToolLoans</c> to <c>tool-loans</c>).</summary>
    public static string ModuleSlug(string module)
    {
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < module.Length; i++)
        {
            if (i > 0 && char.IsUpper(module[i])) sb.Append('-');
            sb.Append(char.ToLowerInvariant(module[i]));
        }
        return sb.ToString();
    }

    /// <summary>
    /// SCRUM-1270 (design §3.4d): a permission the module's models and screens derive, <c>m.x.read</c>, <c>m.x.write</c>, <c>m.x.delete</c>, <c>m.x.{transition}</c> or <c>m.s.read</c>, with
    /// <c>m</c> the module's slug. A set grants it to its roles without declaring it (the model adds the permission, <see cref="ModelPermissions"/>).
    /// </summary>
    public static bool IsDerived(string? module, string? name)
    {
        if (module is null || name is null) return false;
        var parts = name.Split('.');
        return parts.Length == 3 && parts.All(Slug.IsValid) && parts[0] == ModuleSlug(module);
    }

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A permission set is an object.")];
        foreach (var p in root) if (!CatalogInputs.Of("permission-set").Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a permission set."));
        var module = EntityJson.Str(root["module"]);
        if (module is null || !ModuleName.IsMatch(module)) { errors.Add(new("/module", "required", "Def_Err_Required", "module is the module name in PascalCase (the first part of every permission and role name).")); return errors; }

        var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // SCRUM-1270: a set of a module on the four kinds may declare none and grant only the permissions its models derive
        if (root["permissions"] is not JsonArray permissions || permissions.Count == 0)
        {
            if (root["permissions"] is { } notList && notList is not JsonArray) errors.Add(new("/permissions", "wrong-type", "Def_Err_Type", "permissions is a list."));
            else if (!new[] { "grants", "matrix", "actions", "roles" }.Any(s => root[s] is JsonArray { Count: > 0 }) && root["entities"] is not JsonObject { Count: > 0 }) errors.Add(new("/permissions", "required", "Def_Err_Required", "A permission set declares at least one permission, grants the permissions its module's models derive, declares roles, or gives default rows (matrix, actions)."));
        }
        else for (var i = 0; i < permissions.Count; i++)
        {
            var at = $"/permissions/{i}";
            if (permissions[i] is not JsonObject p) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A permission is an object { name, title, destructive }.")); continue; }
            foreach (var x in p) if (!CatalogInputs.Of("permission-set.permission").Contains(x.Key)) errors.Add(new($"{at}/{x.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{x.Key}' is not a property of a permission."));
            var name = EntityJson.Str(p["name"]);
            if (name is null || !Name.IsMatch(name) || !name.StartsWith(module + ".", StringComparison.Ordinal)) errors.Add(new($"{at}/name", "invalid-name", "Def_Err_Key", $"A permission is named {module}.Action."));
            else if (!declared.Add(name)) errors.Add(new($"{at}/name", "duplicate", "Def_Err_Duplicate", $"The permission '{name}' is declared twice."));
            DataSourceDefinitionKind.CheckLabel(p["title"], $"{at}/title", errors);
            if (p["description"] is { } d) DataSourceDefinitionKind.CheckLabel(d, $"{at}/description", errors);
            if (p["destructive"] is { } b && !(b is JsonValue bv && bv.TryGetValue<bool>(out _))) errors.Add(new($"{at}/destructive", "wrong-type", "Def_Err_Type", "destructive is true or false."));
        }

        var roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (root["roles"] is { } r)
        {
            if (r is not JsonArray list) errors.Add(new("/roles", "wrong-type", "Def_Err_Type", "roles is a list."));
            else for (var i = 0; i < list.Count; i++)
            {
                var at = $"/roles/{i}";
                if (list[i] is not JsonObject role) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A role is an object { name, title, description }.")); continue; }
                foreach (var x in role) if (!CatalogInputs.Of("permission-set.role").Contains(x.Key)) errors.Add(new($"{at}/{x.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{x.Key}' is not a property of a role."));
                var name = EntityJson.Str(role["name"]);
                var system = PermissionSetApplier.Is(role["system"]);   // SCRUM-1151: a base role of the platform belongs to no module
                if (name is null || !RoleName.IsMatch(name) || !(system || name.StartsWith(module + ".", StringComparison.Ordinal))) errors.Add(new($"{at}/name", "invalid-name", "Def_Err_Key", $"A role of the module is named {module}.Role."));
                else if (!roles.Add(name)) errors.Add(new($"{at}/name", "duplicate", "Def_Err_Duplicate", $"The role '{name}' is declared twice."));
                DataSourceDefinitionKind.CheckLabel(role["title"], $"{at}/title", errors);
                if (role["description"] is { } d) DataSourceDefinitionKind.CheckLabel(d, $"{at}/description", errors);
                foreach (var word in new[] { "domain", "category" })
                    if (system && EntityJson.Str(role[word]) is null) errors.Add(new($"{at}/{word}", "required", "Def_Err_Required", $"A base role names its {word}."));
                if (role["sortOrder"] is { } order && !(order is JsonValue number && number.TryGetValue<int>(out _))) errors.Add(new($"{at}/sortOrder", "wrong-type", "Def_Err_Type", "sortOrder is a whole number."));
            }
        }

        if (root["grants"] is { } g)
        {
            if (g is not JsonArray grants) errors.Add(new("/grants", "wrong-type", "Def_Err_Type", "grants is a list."));
            else for (var i = 0; i < grants.Count; i++)
            {
                var at = $"/grants/{i}";
                if (grants[i] is not JsonObject grant) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A grant is an object { permission, roles }.")); continue; }
                foreach (var x in grant) if (!CatalogInputs.Of("permission-set.grant").Contains(x.Key)) errors.Add(new($"{at}/{x.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{x.Key}' is not a property of a grant."));
                if (grant["keepActive"] is { } k && !(k is JsonValue kv && kv.TryGetValue<bool>(out _))) errors.Add(new($"{at}/keepActive", "wrong-type", "Def_Err_Type", "keepActive is true or false."));
                if (!declared.Contains(EntityJson.Str(grant["permission"]) ?? "") && !IsDerived(module, EntityJson.Str(grant["permission"])))
                    errors.Add(new($"{at}/permission", "not-declared", "Def_Err_Unknown", $"A set grants only the permissions it declares, or those its module's models derive ({ModuleSlug(module)}.model.action)."));
                var names = EntityJson.Names(grant["roles"]);
                if (names.Count == 0 || names.Any(n => !RoleName.IsMatch(n))) errors.Add(new($"{at}/roles", "required", "Def_Err_Required", "A grant names one or more roles (of this set or existing ones)."));
            }
        }

        PermissionDefaults.Check(root, errors);
        EntityCatalogDefaults.Check(root, errors);

        // SCRUM-1270: the old permissions of the module and the permissions that replace them (declared by the set or derived by its models)
        if (root["replaces"] is { } rp)
        {
            if (rp is not JsonArray list) errors.Add(new("/replaces", "wrong-type", "Def_Err_Type", "replaces is a list."));
            else
            {
                var olds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < list.Count; i++)
                {
                    var at = $"/replaces/{i}";
                    if (list[i] is not JsonObject item) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A replacement is an object { permission, by }.")); continue; }
                    foreach (var x in item) if (!CatalogInputs.Of("permission-set.replacement").Contains(x.Key)) errors.Add(new($"{at}/{x.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{x.Key}' is not a property of a replacement."));
                    var old = EntityJson.Str(item["permission"]);
                    if (old is null || !Name.IsMatch(old) || !old.StartsWith(module + ".", StringComparison.Ordinal)) errors.Add(new($"{at}/permission", "invalid-name", "Def_Err_Key", $"permission is an old permission of the module, named {module}.Action."));
                    else if (declared.Contains(old)) errors.Add(new($"{at}/permission", "invalid-name", "Def_Err_Key", "A permission the set still declares is not replaced."));
                    else if (!olds.Add(old)) errors.Add(new($"{at}/permission", "duplicate", "Def_Err_Duplicate", $"'{old}' is replaced twice."));
                    var by = EntityJson.Names(item["by"]);
                    if (by.Count == 0) errors.Add(new($"{at}/by", "required", "Def_Err_Required", "by names the permissions that replace it."));
                    else if (by.FirstOrDefault(n => !declared.Contains(n) && !IsDerived(module, n)) is { } unknown)
                        errors.Add(new($"{at}/by", "not-declared", "Def_Err_Unknown", $"'{unknown}' is neither declared by the set nor derived by its module's models ({ModuleSlug(module)}.model.action)."));
                }
            }
        }

        // SCRUM-1150: separation of duties over the set's own permissions
        if (root["separationOfDuties"] is { } sd)
        {
            if (sd is not JsonArray pairs) errors.Add(new("/separationOfDuties", "wrong-type", "Def_Err_Type", "separationOfDuties is a list."));
            else for (var i = 0; i < pairs.Count; i++)
            {
                var at = $"/separationOfDuties/{i}";
                if (pairs[i] is not JsonObject pair) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A separation of duties is an object { first, second, description }.")); continue; }
                foreach (var x in pair) if (!CatalogInputs.Of("permission-set.separation").Contains(x.Key)) errors.Add(new($"{at}/{x.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{x.Key}' is not a property of a separation of duties."));
                var first = EntityJson.Str(pair["first"]);
                var second = EntityJson.Str(pair["second"]);
                if (!declared.Contains(first ?? "") && !IsDerived(module, first)) errors.Add(new($"{at}/first", "not-declared", "Def_Err_Unknown", "A separation of duties names permissions the set declares."));
                if (!declared.Contains(second ?? "") && !IsDerived(module, second)) errors.Add(new($"{at}/second", "not-declared", "Def_Err_Unknown", "A separation of duties names permissions the set declares."));
                else if (string.Equals(first, second, StringComparison.OrdinalIgnoreCase)) errors.Add(new($"{at}/second", "duplicate", "Def_Err_Duplicate", "A separation of duties names two different permissions."));
                DataSourceDefinitionKind.CheckLabel(pair["description"], $"{at}/description", errors);
            }
        }
        return errors;
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];
}
