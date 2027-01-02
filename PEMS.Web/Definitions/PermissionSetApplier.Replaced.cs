using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;

namespace PEMS.Web.Definitions;

public static partial class PermissionSetApplier
{
    /// <summary>A permission a converted module replaced goes into the archive with its grants, when every role that had it has a grant of each one in its place
    /// and nothing names it any more: no permission set gives it, no separation of duties, no step of a workflow and no published definition uses it.</summary>
    private static async Task ArchiveReplacedAsync(PEMSDbContext db, IReadOnlyList<PermissionSet> sets, IReadOnlyDictionary<string, int> ids, ILogger? log,
        CancellationToken ct)
    {
        var replaced = sets.SelectMany(s => s.Of("replaces")).Select(r => (Old: Str(r["permission"]) ?? "", By: EntityJson.Names(r["by"]).ToList()))
            .Where(r => r.By.Count > 0 && ids.ContainsKey(r.Old) && r.By.All(ids.ContainsKey) && !sets.Any(s => s.Gives(r.Old))).ToList();
        if (replaced.Count == 0 || !await Archive.IsOpenAsync(db, ct)) return;
        var published = await db.Definitions.AsNoTracking().Where(d => d.PublishedVersionId != null).Select(d => d.PublishedVersion!.PayloadJson).ToListAsync(ct);
        var inDuties = (await db.SoDPolicies.Select(p => new { p.PermissionAId, p.PermissionBId }).ToListAsync(ct))
            .SelectMany(p => new[] { p.PermissionAId, p.PermissionBId }).ToHashSet();
        var inSteps = (await db.WorkflowTransitions.Where(t => t.RequiredPermission != null).Select(t => t.RequiredPermission!).Distinct().ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var asked = replaced.SelectMany(r => r.By.Append(r.Old)).Select(n => ids[n]).ToHashSet();
        var roles = (await db.RolePermissionGrants.Where(g => asked.Contains(g.PermissionId)).Select(g => new { g.PermissionId, g.RoleId }).ToListAsync(ct))
            .ToLookup(g => g.PermissionId, g => g.RoleId);
        var free = replaced.GroupBy(r => r.Old, StringComparer.OrdinalIgnoreCase).Where(r => !inDuties.Contains(ids[r.Key]) && !inSteps.Contains(r.Key)
                && published.Sum(p => Times(p, $"\"{r.Key}\"")) <= r.Count()   // only the lines that say what replaces it
                && r.SelectMany(one => one.By).All(by => !roles[ids[r.Key]].Except(roles[ids[by]]).Any()))
            .Select(r => ids[r.Key]).ToList();
        if (free.Count == 0) return;
        var where = $"[PermissionId] IN ({string.Join(',', free)})";
        await AdminDb.TogetherAsync(db, async () =>
        {
            await Archive.RowsAsync<RolePermissionGrant>(db, "leftovers-rights", where, ct);
            return await Archive.RowsAsync<Permission>(db, "leftovers-rights", where, ct);
        }, ct);
        log?.LogInformation("{Count} replaced permission(s) archived.", free.Count);
    }

    private static int Times(string text, string word) => text.Split(word).Length - 1;
}
