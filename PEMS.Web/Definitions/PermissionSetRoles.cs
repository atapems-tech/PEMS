using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Initialization;

namespace PEMS.Web.Definitions;

/// <summary>
/// The roles the permission sets declare. Only additive: a missing role is made; a role is never removed, renamed or merged, and nobody is added to one.
/// SCRUM-1151: a role with <c>system</c> is a base role of the platform (before: the C# role catalogue): it is marked as such, and of an existing one only what is empty is filled (title, description,
/// domain, category, sort order), so what an administrator wrote stays. A custom role that looks like a base role is only told. Names are compared without case, as the unique index does.
/// </summary>
public static class PermissionSetRoles
{
    public static async Task<int> ApplyAsync(PEMSDbContext db, IReadOnlyList<JsonObject> declared, List<string> problems, CancellationToken ct = default)
    {
        var stored = await db.Roles.ToListAsync(ct);
        var byName = stored.Where(r => r.Name is not null).GroupBy(r => r.Name!.ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var before = byName.Count;
        foreach (var r in declared)
        {
            if (EntityJson.Str(r["name"]) is not { } name || !PermissionSetKind.RoleName.IsMatch(name)) continue;
            var system = PermissionSetApplier.Is(r["system"]);
            if (byName.TryGetValue(name.ToUpperInvariant(), out var role))
            {
                if (system) Complete(role, r);
                continue;
            }
            role = new ApplicationRole(name) { NormalizedName = name.ToUpperInvariant() };
            if (!system) role.DisplayName = PermissionSetApplier.Text(r["title"], "fa");   // the base roles keep their English name, which the role lists sorted and searched by before
            Complete(role, r);
            db.Roles.Add(role);
            stored.Add(role);
            byName[name.ToUpperInvariant()] = role;
        }
        await db.SaveChangesAsync(ct);
        foreach (var (custom, basic) in LookAlikes(stored, declared.Where(r => PermissionSetApplier.Is(r["system"])).ToList()))
            problems.Add(InstallNote.Kept($"the custom role '{custom}' looks like the base role '{basic}'; they are not merged."));
        return byName.Count - before;
    }

    /// <summary>Fills what is empty of <paramref name="role"/> from its declaration.</summary>
    private static void Complete(ApplicationRole role, JsonObject r)
    {
        static string? Or(string? stored, string? shipped) => string.IsNullOrWhiteSpace(stored) ? shipped : stored;
        var system = PermissionSetApplier.Is(r["system"]);
        role.DisplayName = Or(role.DisplayName, PermissionSetApplier.Text(r["title"], "en"));
        role.Description = Or(role.Description, PermissionSetApplier.Text(r["description"], system ? "en" : "fa"));
        role.Domain = Or(role.Domain, EntityJson.Str(r["domain"]));
        role.Category = Or(role.Category, EntityJson.Str(r["category"]) ?? "Functional");
        if (role.SortOrder == 0 && r["sortOrder"] is JsonValue order && order.TryGetValue<int>(out var sort)) role.SortOrder = sort;
        role.IsSystemRole |= system;
    }

    /// <summary>The roles that are no base role but have the name or title of one, letters and digits only. Pure.</summary>
    public static IReadOnlyList<(string Custom, string Base)> LookAlikes(IEnumerable<ApplicationRole> roles, IReadOnlyList<JsonObject> basic)
    {
        static string Plain(string? text) => new string((text ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        var names = basic.Select(r => EntityJson.Str(r["name"])!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var known = basic.SelectMany(r => new[] { EntityJson.Str(r["name"]), PermissionSetApplier.Text(r["title"], "en") }.Select(text => (Text: Plain(text), Name: EntityJson.Str(r["name"])!)))
            .GroupBy(k => k.Text, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Name, StringComparer.Ordinal);
        return roles.Where(r => r.Name is not null && !names.Contains(r.Name))
            .Select(r => (r.Name!, Base: new[] { Plain(r.Name), Plain(r.DisplayName) }.Where(t => t.Length > 0).Select(t => known.GetValueOrDefault(t)).FirstOrDefault(b => b is not null)))
            .Where(r => r.Base is not null).Select(r => (r.Item1, r.Base!)).ToList();
    }
}
