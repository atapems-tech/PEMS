using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;

namespace PEMS.Web.Definitions;

// SCRUM-1000, ADR-0017: the permissions and roles of a module as a definition, instead of a C# seeder per module. A permission set declares the module's permissions (Module.Action), its roles and the
// default grants; PermissionSetApplier writes them at start, additive only: a missing permission or role is created, a missing grant is added; nothing is renamed, deactivated or removed, and a grant an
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

    /// <summary>SCRUM-1250 (wave 2g): the flags of a matrix row, by the word the definition uses.</summary>
    public static readonly IReadOnlyDictionary<string, Action<RolePermission, bool>> MatrixFlags = new Dictionary<string, Action<RolePermission, bool>>(StringComparer.Ordinal)
    {
        ["view"] = (r, v) => r.CanView = v, ["create"] = (r, v) => r.CanCreate = v, ["edit"] = (r, v) => r.CanEdit = v, ["delete"] = (r, v) => r.CanDelete = v, ["approve"] = (r, v) => r.CanApprove = v,
        ["manualNumber"] = (r, v) => r.CanManualNumber = v, ["freeze"] = (r, v) => r.CanFreeze = v, ["unfreeze"] = (r, v) => r.CanUnfreeze = v, ["hold"] = (r, v) => r.CanHold = v, ["releaseHold"] = (r, v) => r.CanReleaseHold = v,
    };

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
            else if (root["grants"] is not JsonArray { Count: > 0 } && root["matrix"] is not JsonArray { Count: > 0 }) errors.Add(new("/permissions", "required", "Def_Err_Required", "A permission set declares at least one permission, grants the permissions its module's models derive, or seeds a matrix."));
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
                if (name is null || !RoleName.IsMatch(name) || !name.StartsWith(module + ".", StringComparison.Ordinal)) errors.Add(new($"{at}/name", "invalid-name", "Def_Err_Key", $"A role of the module is named {module}.Role."));
                else if (!roles.Add(name)) errors.Add(new($"{at}/name", "duplicate", "Def_Err_Duplicate", $"The role '{name}' is declared twice."));
                DataSourceDefinitionKind.CheckLabel(role["title"], $"{at}/title", errors);
                if (role["description"] is { } d) DataSourceDefinitionKind.CheckLabel(d, $"{at}/description", errors);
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

        // SCRUM-1250 (wave 2g): "matrix": the default rows of the module matrix (the role, the module and what the role may do), added only where the role has no row of that module yet
        if (root["matrix"] is { } mx)
        {
            if (mx is not JsonArray rows) errors.Add(new("/matrix", "wrong-type", "Def_Err_Type", "matrix is a list."));
            else for (var i = 0; i < rows.Count; i++)
            {
                var at = $"/matrix/{i}";
                if (rows[i] is not JsonObject row) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A matrix row is an object { role, module, view, create, edit, delete, approve, manualNumber, freeze, unfreeze, hold, releaseHold }.")); continue; }
                foreach (var x in row)
                {
                    if (!MatrixFlags.ContainsKey(x.Key) && !CatalogInputs.Of("permission-set.matrix").Contains(x.Key)) errors.Add(new($"{at}/{x.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{x.Key}' is not a property of a matrix row."));
                    else if (MatrixFlags.ContainsKey(x.Key) && !(x.Value is JsonValue fv && fv.TryGetValue<bool>(out _))) errors.Add(new($"{at}/{x.Key}", "wrong-type", "Def_Err_Type", $"{x.Key} is true or false."));
                }
                if (EntityJson.Str(row["role"]) is not { } matrixRole || !RoleName.IsMatch(matrixRole)) errors.Add(new($"{at}/role", "required", "Def_Err_Required", "A matrix row names its role."));
                if (EntityJson.Str(row["module"]) is not { } matrixModule || !ModuleName.IsMatch(matrixModule)) errors.Add(new($"{at}/module", "required", "Def_Err_Required", "A matrix row names its module in PascalCase."));
            }
        }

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

/// <summary>Writes the permission sets into the permission and role tables at start (after the record schema, before reference data; ADR-0017 point 2). Idempotent and additive only.</summary>
public static class PermissionSetApplier
{
    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("PermissionSetApplier");
        var store = services.GetRequiredService<IDefinitionStore>();
        var db = services.GetRequiredService<PEMSDbContext>();
        var problems = new List<string>();
        int permissions = 0, roles = 0, grants = 0, reactivated = 0, policies = 0, matrixRows = 0;
        foreach (var set in await store.ListPublishedAsync("permission-set", "core", ct))
        {
            if (JsonNode.Parse(set.PayloadJson) is not JsonObject root) continue;
            var module = EntityJson.Str(root["module"]);
            var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in (root["permissions"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var name = EntityJson.Str(p["name"]);
                if (name is null || !PermissionSetKind.Name.IsMatch(name)) continue;
                declared.Add(name);
                if (await db.Permissions.AnyAsync(x => x.Name == name, ct)) continue;
                var dot = name.IndexOf('.');
                db.Permissions.Add(new Permission
                {
                    Name = name, ResourceName = name[..dot], ActionName = name[(dot + 1)..], IsActive = true, CreatedDate = DateTime.Now,
                    IsDestructive = p["destructive"] is JsonValue d && d.TryGetValue<bool>(out var destructive) && destructive,
                    Description = Text(p["description"] ?? p["title"], "en"),
                });
                permissions++;
            }
            foreach (var r in (root["roles"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var name = EntityJson.Str(r["name"]);
                if (name is null || !PermissionSetKind.RoleName.IsMatch(name) || await db.Roles.AnyAsync(x => x.Name == name, ct)) continue;
                db.Roles.Add(new ApplicationRole(name) { NormalizedName = name.ToUpperInvariant(), DisplayName = Text(r["title"], "fa"), Description = Text(r["description"], "fa"), Category = "Functional" });
                roles++;
            }
            await db.SaveChangesAsync(ct);
            // SCRUM-1270: the grants of the old permissions a converted module replaces go to their replacements first, so the default grants below do not switch on what an administrator
            // switched off, and a custom role keeps its access
            grants += await CarryAsync(db, set.Key, module, declared, root["replaces"] as JsonArray, problems, ct);
            foreach (var g in (root["grants"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var permissionName = EntityJson.Str(g["permission"]);
                var derived = PermissionSetKind.IsDerived(module, permissionName);   // SCRUM-1270: a permission a model of the module derives
                if (permissionName is null || (!declared.Contains(permissionName) && !derived)) { problems.Add($"permission-set {set.Key}: '{permissionName}' is not declared by the set; not granted."); continue; }
                var permissionId = await db.Permissions.Where(x => x.Name == permissionName).Select(x => (int?)x.PermissionId).FirstOrDefaultAsync(ct);
                if (permissionId is null)
                {
                    if (derived) problems.Add($"permission-set {set.Key}: '{permissionName}' is not a permission of a published model or module screen yet; not granted.");
                    continue;
                }
                var keepActive = g["keepActive"] is JsonValue ka && ka.TryGetValue<bool>(out var keep) && keep;
                foreach (var roleName in EntityJson.Names(g["roles"]))
                {
                    var roleId = await db.Roles.Where(x => x.Name == roleName).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct);
                    if (roleId is null) { services.GetService<PermissionSetsWaiting>()?.Add(roleName); problems.Add($"permission-set {set.Key}: the role '{roleName}' does not exist; '{permissionName}' is not granted to it."); continue; }
                    // any grant row, active or not: a grant an administrator switched off stays off, unless the set says keepActive (SCRUM-1150)
                    var existing = await db.RolePermissionGrants.FirstOrDefaultAsync(x => x.RoleId == roleId && x.PermissionId == permissionId, ct);
                    if (existing is not null)
                    {
                        if (keepActive && !existing.IsActive) { existing.IsActive = true; reactivated++; }
                        continue;
                    }
                    db.RolePermissionGrants.Add(new RolePermissionGrant { RoleId = roleId.Value, PermissionId = permissionId.Value, IsActive = true, CreatedDate = DateTime.Now });
                    grants++;
                }
            }
            await db.SaveChangesAsync(ct);

            // SCRUM-1250 (wave 2g): the default rows of the module matrix: a row is added only when the role has none of that module (a row an administrator changed stays as it is)
            foreach (var row in (root["matrix"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var matrixRole = EntityJson.Str(row["role"]);
                var matrixModule = EntityJson.Str(row["module"]);
                if (matrixRole is null || matrixModule is null || await db.RolePermissions.AnyAsync(x => x.RoleName == matrixRole && x.ModuleName == matrixModule, ct)) continue;
                var added = new RolePermission { RoleName = matrixRole, ModuleName = matrixModule, CanView = true, CreatedDate = DateTime.Now };
                foreach (var (word, setFlag) in PermissionSetKind.MatrixFlags) if (row[word] is JsonValue flag && flag.TryGetValue<bool>(out var on)) setFlag(added, on);
                db.RolePermissions.Add(added);
                matrixRows++;
            }
            await db.SaveChangesAsync(ct);

            // SCRUM-1150: separation of duties: an active policy is added when none is active for the pair in either order; none is changed or switched off
            foreach (var pair in (root["separationOfDuties"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var first = EntityJson.Str(pair["first"]);
                var second = EntityJson.Str(pair["second"]);
                if (first is null || second is null || !(declared.Contains(first) || PermissionSetKind.IsDerived(module, first)) || !(declared.Contains(second) || PermissionSetKind.IsDerived(module, second))) { problems.Add($"permission-set {set.Key}: the separation of duties '{first}' / '{second}' names a permission the set does not declare; not added."); continue; }
                var a = await db.Permissions.Where(x => x.Name == first).Select(x => (int?)x.PermissionId).FirstOrDefaultAsync(ct);
                var b = await db.Permissions.Where(x => x.Name == second).Select(x => (int?)x.PermissionId).FirstOrDefaultAsync(ct);
                if (a is null || b is null) continue;
                if (await db.SoDPolicies.AnyAsync(x => x.IsActive && ((x.PermissionAId == a && x.PermissionBId == b) || (x.PermissionAId == b && x.PermissionBId == a)), ct)) continue;
                db.SoDPolicies.Add(new SoDPolicy { PermissionAId = a.Value, PermissionBId = b.Value, Description = Text(pair["description"], "fa"), IsActive = true, CreatedDate = DateTime.Now });
                await db.SaveChangesAsync(ct);   // one at a time, so a pair listed twice is added once
                policies++;
            }
        }
        log?.LogInformation("Permission sets: {Permissions} permissions, {Roles} roles and {Grants} grants added, {Reactivated} grants switched on again, {Policies} separation-of-duties policies and {Matrix} matrix rows added.", permissions, roles, grants, reactivated, policies, matrixRows);
        foreach (var p in problems) log?.LogWarning("Permission set problem: {Problem}", p);
        return problems;
    }

    /// <summary>
    /// SCRUM-1270: carries the grants of each replaced permission to the permissions that replace it, for every role that has a grant of it (custom roles and Admin too). A role with an active grant
    /// of one of the old permissions gets the new one switched on; a role whose grants of them are all switched off gets it switched off, so it stays off (the default grants keep any grant row).
    /// Only where the role has no grant row of the new permission yet: a grant an administrator changed stays as it is. Returns how many grants were added.
    /// </summary>
    public static async Task<int> CarryAsync(PEMSDbContext db, string setKey, string? module, IReadOnlySet<string> declared, JsonArray? replaces, List<string> problems, CancellationToken ct)
    {
        if (replaces is null || replaces.Count == 0) return 0;
        var wanted = new Dictionary<(int Role, int Permission), bool>();
        foreach (var item in replaces.OfType<JsonObject>())
        {
            var old = EntityJson.Str(item["permission"]);
            if (old is null || module is null || !PermissionSetKind.Name.IsMatch(old) || !old.StartsWith(module + ".", StringComparison.Ordinal)) continue;
            var oldId = await db.Permissions.Where(x => x.Name == old).Select(x => (int?)x.PermissionId).FirstOrDefaultAsync(ct);
            if (oldId is null) continue;   // a new install: nothing to carry
            var holders = await db.RolePermissionGrants.Where(g => g.PermissionId == oldId).Select(g => new { g.RoleId, g.IsActive }).ToListAsync(ct);
            if (holders.Count == 0) continue;
            foreach (var name in EntityJson.Names(item["by"]))
            {
                if (!declared.Contains(name) && !PermissionSetKind.IsDerived(module, name)) { problems.Add($"permission-set {setKey}: '{name}' replaces '{old}' but is not declared by the set; not carried."); continue; }
                var newId = await db.Permissions.Where(x => x.Name == name).Select(x => (int?)x.PermissionId).FirstOrDefaultAsync(ct);
                if (newId is null) { problems.Add($"permission-set {setKey}: '{name}' is not a permission yet; the grants of '{old}' are carried to it at the next start."); continue; }
                foreach (var h in holders)
                    wanted[(h.RoleId, newId.Value)] = (wanted.TryGetValue((h.RoleId, newId.Value), out var on) && on) || h.IsActive;
            }
        }
        var added = 0;
        foreach (var ((roleId, permissionId), active) in wanted)
        {
            if (await db.RolePermissionGrants.AnyAsync(x => x.RoleId == roleId && x.PermissionId == permissionId, ct)) continue;
            db.RolePermissionGrants.Add(new RolePermissionGrant { RoleId = roleId, PermissionId = permissionId, IsActive = active, CreatedDate = DateTime.Now });
            added++;
        }
        if (added > 0) await db.SaveChangesAsync(ct);
        return added;
    }

    private static string? Text(JsonNode? text, string language)
        => text is JsonObject o ? EntityJson.Str(o[language]) ?? o.Select(x => EntityJson.Str(x.Value)).FirstOrDefault(x => x is not null) : null;
}
