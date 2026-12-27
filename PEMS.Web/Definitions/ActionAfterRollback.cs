using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1350 (ERP round 1): work of a refused action that must outlive its rollback: the log row that says who was refused. Inside a transaction the row would be undone with everything else, so it
// is held on the context and written after the rollback, in a scope of its own; it is dropped when the action is committed or throws.
//   ActionAfterRollback.Hold(db, async () => { ... });
// A piece of work that throws never changes the answer of the action.
public static class ActionAfterRollback
{
    private static readonly ConditionalWeakTable<PEMSDbContext, List<Func<Task>>> Held = new();

    /// <summary>Keeps <paramref name="work"/> for the rollback of the transaction of <paramref name="db"/>.</summary>
    public static void Hold(PEMSDbContext db, Func<Task> work)
    {
        var list = Held.GetOrCreateValue(db);
        lock (list) list.Add(work);
    }

    /// <summary>The transaction of <paramref name="db"/> was rolled back by a refusal: the held work runs, each piece on its own.</summary>
    public static async Task ReleaseAsync(PEMSDbContext db)
    {
        foreach (var piece in Take(db))
            await SideWork.TryAsync(db.GetService<ILoggerFactory>(), "The log of a refused action", piece);
    }

    /// <summary>The transaction of <paramref name="db"/> was committed, or the action threw: the held work is dropped.</summary>
    public static void Discard(PEMSDbContext db) => Take(db);

    private static Func<Task>[] Take(PEMSDbContext db)
    {
        if (!Held.TryGetValue(db, out var list)) return [];
        lock (list) { Func<Task>[] work = [.. list]; list.Clear(); return work; }
    }
}
