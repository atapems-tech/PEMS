using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>Writes the permission sets into the permission, role and grant tables. A right the product gave a role goes when the product takes it back; one an
/// administrator gave or took back, and a separation of duties they switched off, stays.</summary>
public static partial class PermissionSetApplier
{
    private sealed record PermissionSet(string Key, JsonObject Root)
    {
        public string? Module { get; } = Str(Root["module"]);
        private HashSet<string> Resources { get; } = EntityJson.Names(Root["resources"]).ToHashSet(StringComparer.Ordinal);
        public HashSet<string> Declared { get; } = Rows(Root, "permissions").Select(p => Str(p["name"])).OfType<string>()
            .Where(n => PermissionSetPart.Name.IsMatch(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        /// <summary>The rights of the resources of the set that it grants; they need no line of their own.</summary>
        public IEnumerable<string> OfResources => Of("grants").Select(g => Str(g["permission"])).OfType<string>()
            .Where(n => PermissionSetPart.IsOfResource(Resources, n));
        // or a model of the module derives it
        public bool Gives(string? permission) => permission is not null
            && (Declared.Contains(permission) || PermissionSetPart.IsDerived(Module, permission) || PermissionSetPart.IsOfResource(Resources, permission));
        public IEnumerable<JsonObject> Of(string section) => Rows(Root, section);
    }

    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("PermissionSetApplier");
        var db = services.GetRequiredService<PEMSDbContext>();
        var store = services.GetRequiredService<IDefinitionStore>();
        // who feeds and imports may let write which table: kept by the program, the rest below by the database
        var problems = services.GetService<EntityCatalog>() is { } entities ? new List<string>(await entities.ReadAsync(store, ct)) : [];
        var sets = (await store.ListPublishedAsync("permission-set", "core", ct))
            .Select(d => (d.Key, Root: JsonNode.Parse(d.PayloadJson) as JsonObject)).Where(d => d.Root is not null)
                .Select(d => new PermissionSet(d.Key, d.Root!)).ToList();
        var roles = await PermissionSetRoles.ApplyAsync(db, sets.SelectMany(s => s.Of("roles")).ToList(), problems, ct);
        var permissions = await AddPermissionsAsync(db, sets, ct);
        // The grants of the old permissions a converted module replaces go to their replacements first, so the default grants below do not switch on what an
        // administrator switched off, and a custom role keeps its access
        var ids = await IdsAsync(db.Permissions.Select(p => new KeyValuePair<string, int>(p.Name, p.PermissionId)), ct);
        var carried = 0;
        foreach (var set in sets) carried += await CarryAsync(db, set, ids, problems, ct);
        await ArchiveReplacedAsync(db, sets, ids, log, ct);
        var (added, reactivated, ended) = await GrantAsync(db, sets, ids, problems, ct);
        var policies = await SeparateAsync(db, sets, ids, problems, ct);
        log?.LogInformation("Permission sets: {Permissions} permissions, {Roles} roles and {Grants} grants added, {Reactivated} grants switched on again, "
            + "{Ended} taken back and {Policies} separation-of-duties policies added.", permissions, roles, carried + added, reactivated, ended, policies);
        foreach (var p in problems) log?.LogWarning("Permission set problem: {Problem}", p);
        return problems;
    }

    private static async Task<int> AddPermissionsAsync(PEMSDbContext db, IReadOnlyList<PermissionSet> sets, CancellationToken ct)
    {
        var known = (await db.Permissions.AsNoTracking().Select(p => p.Name).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var before = known.Count;
        foreach (var p in sets.SelectMany(s => s.Of("permissions")))
        {
            if (Str(p["name"]) is not { } name || !PermissionSetPart.Name.IsMatch(name) || !known.Add(name)) continue;
            var dot = name.IndexOf('.');
            db.Permissions.Add(new Permission
            {
                Name = name, ResourceName = name[..dot], ActionName = name[(dot + 1)..], IsActive = true, CreatedDate = Clock.Now,
                IsDestructive = On(p["destructive"]), Description = Text(p["description"] ?? p["title"], "en"),
            });
        }
        db.Permissions.AddRange(sets.SelectMany(s => s.OfResources).Where(known.Add).Select(Permission.Of));
        await db.SaveChangesAsync(ct);
        return known.Count - before;
    }

    private static async Task<(int Added, int Reactivated, int Ended)> GrantAsync(PEMSDbContext db, IReadOnlyList<PermissionSet> sets,
        IReadOnlyDictionary<string, int> permissions, List<string> problems, CancellationToken ct)
    {
        var roles = await IdsAsync(db.Roles.Where(r => r.Name != null).Select(r => new KeyValuePair<string, int>(r.Name!, r.Id)), ct);
        var stored = (await db.RolePermissionGrants.ToListAsync(ct)).GroupBy(g => (g.RoleId, g.PermissionId)).ToDictionary(g => g.Key, g => g.First());
        var ours = await ProductGrants.ReadAsync(db, ct);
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
                        ours.Given(role, permission, existing.IsActive);
                        continue;
                    }
                    stored[(role, permission)] = db.RolePermissionGrants.Add(new RolePermissionGrant { RoleId = role, PermissionId = permission,
                        IsActive = true, CreatedDate = Clock.Now }).Entity;
                    ours.Given(role, permission, true);
                    added++;
                }
            }
        // only among the rights a published set still speaks for: a module that is switched off takes nothing back
        var spoken = permissions.Where(p => sets.Any(s => s.Gives(p.Key))).Select(p => p.Value).ToHashSet();
        var ended = ours.TakeBack(stored, spoken);
        await db.SaveChangesAsync(ct);
        return (added, reactivated, ended);
    }

    private static async Task<int> SeparateAsync(PEMSDbContext db, IReadOnlyList<PermissionSet> sets, IReadOnlyDictionary<string, int> permissions,
        List<string> problems, CancellationToken ct)
    {
        static (int, int) Pair(int a, int b) => a < b ? (a, b) : (b, a);
        var ended = sets.SelectMany(s => s.Of("separationOfDuties")).Where(p => Str(p["insteadOf"]) is not null)
            .Select(p => permissions.TryGetValue(Str(p["first"]) ?? "", out var a) && permissions.TryGetValue(Str(p["insteadOf"])!, out var b) ? Pair(a, b) : default)
            .ToHashSet();
        var stored = await db.SoDPolicies.ToListAsync(ct);
        foreach (var policy in stored.Where(p => ended.Contains(Pair(p.PermissionAId, p.PermissionBId)))) policy.IsActive = false;
        var known = stored.Select(p => Pair(p.PermissionAId, p.PermissionBId)).ToHashSet();   // one that was switched off stays off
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

    /// <summary>Carries the grants of each replaced permission to the permissions that replace it, for every role that has a grant of it (custom roles and
    /// Admin too). A role with an active grant of one of the old permissions gets the new one switched on; a role whose grants of them are all switched off
    /// gets it switched off, so it stays off (the default grants keep any grant row).</summary>
    private static async Task<int> CarryAsync(PEMSDbContext db, PermissionSet set, IReadOnlyDictionary<string, int> ids, List<string> problems,
        CancellationToken ct)
    {
        var replaces = set.Of("replaces").ToList();
        if (set.Module is not { } module || replaces.Count == 0) return 0;
        var replaced = replaces.Select(r => ids.GetValueOrDefault(Str(r["permission"]) ?? "")).Distinct().ToList();
        var grants = (await db.RolePermissionGrants.Where(g => replaced.Contains(g.PermissionId)).Select(g => new { g.PermissionId, g.RoleId, g.IsActive })
            .ToListAsync(ct)).ToLookup(g => g.PermissionId);
        var wanted = new Dictionary<(int Role, int Permission), bool>();
        foreach (var item in replaces)
        {
            var old = Str(item["permission"]);
            if (old is null || !PermissionSetPart.Name.IsMatch(old) || !old.StartsWith(module + ".", StringComparison.Ordinal)) continue;
            if (!ids.TryGetValue(old, out var oldId) || !grants[oldId].Any()) continue;   // a new install: nothing to carry
            foreach (var name in EntityJson.Names(item["by"]))
            {
                if (!set.Declared.Contains(name) && !PermissionSetPart.IsDerived(module, name))
                    { problems.Add($"permission-set {set.Key}: '{name}' replaces '{old}' but is not declared by the set; not carried."); continue; }
                if (!ids.TryGetValue(name, out var newId))
                    { problems.Add($"permission-set {set.Key}: '{name}' is not a permission yet; the grants of '{old}' are carried to it at the next start.");
                        continue; }
                foreach (var h in grants[oldId])
                    wanted[(h.RoleId, newId)] = wanted.GetValueOrDefault((h.RoleId, newId)) || h.IsActive;
            }
        }
        return await AddMissingAsync(db, wanted, ct);
    }

    /// <summary>Adds the grants that have no row yet, switched on or off as told; a stored row stays as it is. How many were added.</summary>
    internal static async Task<int> AddMissingAsync(PEMSDbContext db, IReadOnlyDictionary<(int Role, int Permission), bool> wanted, CancellationToken ct)
    {
        if (wanted.Count == 0) return 0;
        var permissions = wanted.Keys.Select(k => k.Permission).Distinct().ToList();
        var stored = (await db.RolePermissionGrants.Where(g => permissions.Contains(g.PermissionId)).Select(g => new { g.RoleId, g.PermissionId })
            .ToListAsync(ct)).Select(g => (g.RoleId, g.PermissionId)).ToHashSet();
        var missing = wanted.Where(w => !stored.Contains(w.Key)).Select(w => new RolePermissionGrant { RoleId = w.Key.Role, PermissionId = w.Key.Permission,
            IsActive = w.Value, CreatedDate = Clock.Now }).ToList();
        db.RolePermissionGrants.AddRange(missing);
        if (missing.Count > 0) await db.SaveChangesAsync(ct);
        return missing.Count;
    }

    private static async Task<IReadOnlyDictionary<string, int>> IdsAsync(IQueryable<KeyValuePair<string, int>> rows, CancellationToken ct)
        => (await rows.ToListAsync(ct)).OrderBy(r => r.Value).GroupBy(r => r.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);

    internal static string? Text(JsonNode? text, string language)
        => text is JsonObject o ? Str(o[language]) ?? o.Select(x => Str(x.Value)).FirstOrDefault(x => x is not null) : null;

    private static IEnumerable<JsonObject> Rows(JsonObject root, string section) => Objects(root[section]);
}
