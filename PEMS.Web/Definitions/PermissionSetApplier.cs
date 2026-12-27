using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// Writes the permission sets into the permission and role tables (after the record schema, before reference data; ADR-0017 point 2). Idempotent and additive
/// only. in one pass over all sets, the default access rows before the roles: a row for a new role asks whether the role was there before, so a run that stops
/// between them loses nothing, and a grant finds every role whichever set declares it.
/// </summary>
public static class PermissionSetApplier
{
    private sealed record PermissionSet(string Key, JsonObject Root)
    {
        public string? Module { get; } = Str(Root["module"]);
        public HashSet<string> Declared { get; } = Rows(Root, "permissions").Select(p => Str(p["name"])).OfType<string>()
            .Where(n => PermissionSetKind.Name.IsMatch(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // or a model of the module derives it
        public bool Gives(string? permission) => permission is not null && (Declared.Contains(permission) || PermissionSetKind.IsDerived(Module, permission));
        public IEnumerable<JsonObject> Of(string section) => Rows(Root, section);
    }

    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("PermissionSetApplier");
        var db = services.GetRequiredService<PEMSDbContext>();
        var problems = new List<string>();
        var sets = (await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync("permission-set", "core", ct))
            .Select(d => (d.Key, Root: JsonNode.Parse(d.PayloadJson) as JsonObject)).Where(d => d.Root is not null)
                .Select(d => new PermissionSet(d.Key, d.Root!)).ToList();
        var matrix = await PermissionDefaults.ApplyAsync(db, sets.Select(s => s.Root).ToList(), ct);
        var roles = await PermissionSetRoles.ApplyAsync(db, sets.SelectMany(s => s.Of("roles")).ToList(), problems, ct);
        var permissions = await AddPermissionsAsync(db, sets, ct);
        // the grants of the old permissions a converted module replaces go to their replacements first, so the default grants below do not switch on what an
        // administrator switched off, and a custom role keeps its access
        var carried = 0;
        foreach (var set in sets) carried += await CarryAsync(db, set.Key, set.Module, set.Declared, set.Root["replaces"] as JsonArray, problems, ct);
        var ids = await IdsAsync(db.Permissions.Select(p => new KeyValuePair<string, int>(p.Name, p.PermissionId)), ct);
        var (added, reactivated) = await GrantAsync(db, sets, ids, problems, ct);
        var policies = await SeparateAsync(db, sets, ids, problems, ct);
        // new default rows are rights at once; no stored grant changes
        if (matrix > 0) await PEMS.Persistence.Seed.AccessControlSeeder.SeedFromLegacyAsync(services, addOnly: true);
        log?.LogInformation("Permission sets: {Permissions} permissions, {Roles} roles and {Grants} grants added, {Reactivated} grants switched on again, "
            + "{Policies} separation-of-duties policies and {Matrix} default access rows added.", permissions, roles, carried + added, reactivated, policies,
            matrix);
        foreach (var p in problems) log?.LogWarning("Permission set problem: {Problem}", p);
        return problems;
    }

    private static async Task<int> AddPermissionsAsync(PEMSDbContext db, IReadOnlyList<PermissionSet> sets, CancellationToken ct)
    {
        var known = (await db.Permissions.AsNoTracking().Select(p => p.Name).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var before = known.Count;
        foreach (var p in sets.SelectMany(s => s.Of("permissions")))
        {
            if (Str(p["name"]) is not { } name || !PermissionSetKind.Name.IsMatch(name) || !known.Add(name)) continue;
            var dot = name.IndexOf('.');
            db.Permissions.Add(new Permission
            {
                Name = name, ResourceName = name[..dot], ActionName = name[(dot + 1)..], IsActive = true, CreatedDate = Clock.Now,
                IsDestructive = On(p["destructive"]), Description = Text(p["description"] ?? p["title"], "en"),
            });
        }
        await db.SaveChangesAsync(ct);
        return known.Count - before;
    }

    /// <summary>The default grants. Any grant row of the role keeps, active or not: a grant an administrator switched off stays off, unless the set says
    /// keepActive .</summary>
    private static async Task<(int Added, int Reactivated)> GrantAsync(PEMSDbContext db, IReadOnlyList<PermissionSet> sets,
        IReadOnlyDictionary<string, int> permissions, List<string> problems, CancellationToken ct)
    {
        var roles = await IdsAsync(db.Roles.Where(r => r.Name != null).Select(r => new KeyValuePair<string, int>(r.Name!, r.Id)), ct);
        var stored = (await db.RolePermissionGrants.ToListAsync(ct)).GroupBy(g => (g.RoleId, g.PermissionId)).ToDictionary(g => g.Key, g => g.First());
        int added = 0, reactivated = 0;
        foreach (var set in sets)
            foreach (var g in set.Of("grants"))
            {
                var name = Str(g["permission"]);
                if (name is null || !set.Gives(name))
                    { problems.Add($"permission-set {set.Key}: '{name}' is not declared by the set; not granted."); continue; }
                if (!permissions.TryGetValue(name, out var permission))
                {
                    if (!set.Declared.Contains(name))
                        problems.Add($"permission-set {set.Key}: '{name}' is not a permission of a published model or module screen yet; not granted.");
                    continue;
                }
                foreach (var roleName in EntityJson.Names(g["roles"]))
                {
                    if (!roles.TryGetValue(roleName, out var role))
                        { problems.Add($"permission-set {set.Key}: the role '{roleName}' does not exist; '{name}' is not granted to it."); continue; }
                    if (stored.TryGetValue((role, permission), out var existing))
                    {
                        if (On(g["keepActive"]) && !existing.IsActive) { existing.IsActive = true; reactivated++; }
                        continue;
                    }
                    stored[(role, permission)] = db.RolePermissionGrants.Add(new RolePermissionGrant { RoleId = role, PermissionId = permission,
                        IsActive = true, CreatedDate = Clock.Now }).Entity;
                    added++;
                }
            }
        await db.SaveChangesAsync(ct);
        return (added, reactivated);
    }

    /// <summary>Separation of duties: an active policy is added when none is active for the pair in either order; none is changed or switched off.</summary>
    private static async Task<int> SeparateAsync(PEMSDbContext db, IReadOnlyList<PermissionSet> sets, IReadOnlyDictionary<string, int> permissions,
        List<string> problems, CancellationToken ct)
    {
        static (int, int) Pair(int a, int b) => a < b ? (a, b) : (b, a);
        var known = (await db.SoDPolicies.AsNoTracking().Where(p => p.IsActive).Select(p => new { p.PermissionAId, p.PermissionBId }).ToListAsync(ct))
            .Select(p => Pair(p.PermissionAId, p.PermissionBId)).ToHashSet();
        var added = 0;
        foreach (var set in sets)
            foreach (var pair in set.Of("separationOfDuties"))
            {
                var first = Str(pair["first"]);
                var second = Str(pair["second"]);
                if (!set.Gives(first) || !set.Gives(second))
                    { problems.Add($"permission-set {set.Key}: the separation of duties '{first}' / '{second}' names a permission the set does not declare; "
                        + "not added."); continue; }
                if (!permissions.TryGetValue(first!, out var a) || !permissions.TryGetValue(second!, out var b) || !known.Add(Pair(a, b))) continue;
                db.SoDPolicies.Add(new SoDPolicy { PermissionAId = a, PermissionBId = b, Description = Text(pair["description"], "fa"), IsActive = true,
                    CreatedDate = Clock.Now });
                added++;
            }
        await db.SaveChangesAsync(ct);
        return added;
    }

    /// <summary>
    /// carries the grants of each replaced permission to the permissions that replace it, for every role that has a grant of it (custom roles and Admin too). A
    /// role with an active grant of one of the old permissions gets the new one switched on; a role whose grants of them are all switched off gets it switched
    /// off, so it stays off (the default grants keep any grant row). Only where the role has no grant row of the new permission yet: a grant an administrator
    /// changed stays as it is. Returns how many grants were added.
    /// </summary>
    public static async Task<int> CarryAsync(PEMSDbContext db, string setKey, string? module, IReadOnlySet<string> declared, JsonArray? replaces,
        List<string> problems, CancellationToken ct)
    {
        if (replaces is null || replaces.Count == 0) return 0;
        var wanted = new Dictionary<(int Role, int Permission), bool>();
        foreach (var item in replaces.OfType<JsonObject>())
        {
            var old = Str(item["permission"]);
            if (old is null || module is null || !PermissionSetKind.Name.IsMatch(old) || !old.StartsWith(module + ".", StringComparison.Ordinal)) continue;
            var oldId = await db.Permissions.Where(x => x.Name == old).Select(x => (int?)x.PermissionId).FirstOrDefaultAsync(ct);
            if (oldId is null) continue;   // a new install: nothing to carry
            var holders = await db.RolePermissionGrants.Where(g => g.PermissionId == oldId).Select(g => new { g.RoleId, g.IsActive }).ToListAsync(ct);
            if (holders.Count == 0) continue;
            foreach (var name in EntityJson.Names(item["by"]))
            {
                if (!declared.Contains(name) && !PermissionSetKind.IsDerived(module, name))
                    { problems.Add($"permission-set {setKey}: '{name}' replaces '{old}' but is not declared by the set; not carried."); continue; }
                var newId = await db.Permissions.Where(x => x.Name == name).Select(x => (int?)x.PermissionId).FirstOrDefaultAsync(ct);
                if (newId is null)
                    { problems.Add($"permission-set {setKey}: '{name}' is not a permission yet; the grants of '{old}' are carried to it at the next start.");
                        continue; }
                foreach (var h in holders)
                    wanted[(h.RoleId, newId.Value)] = (wanted.TryGetValue((h.RoleId, newId.Value), out var on) && on) || h.IsActive;
            }
        }
        var added = 0;
        foreach (var ((roleId, permissionId), active) in wanted)
        {
            if (await db.RolePermissionGrants.AnyAsync(x => x.RoleId == roleId && x.PermissionId == permissionId, ct)) continue;
            db.RolePermissionGrants.Add(new RolePermissionGrant { RoleId = roleId, PermissionId = permissionId, IsActive = active, CreatedDate = Clock.Now });
            added++;
        }
        if (added > 0) await db.SaveChangesAsync(ct);
        return added;
    }

    /// <summary>Names to ids, without case, as the database compares them; the first of a name written twice.</summary>
    private static async Task<IReadOnlyDictionary<string, int>> IdsAsync(IQueryable<KeyValuePair<string, int>> rows, CancellationToken ct)
        => (await rows.ToListAsync(ct)).OrderBy(r => r.Value).GroupBy(r => r.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);

    internal static string? Text(JsonNode? text, string language)
        => text is JsonObject o ? Str(o[language]) ?? o.Select(x => Str(x.Value)).FirstOrDefault(x => x is not null) : null;

    private static IEnumerable<JsonObject> Rows(JsonObject root, string section) => Objects(root[section]);
}
