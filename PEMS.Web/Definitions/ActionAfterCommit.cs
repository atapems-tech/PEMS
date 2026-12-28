using Microsoft.EntityFrameworkCore.Infrastructure;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// Work of a write that must wait for the commit of its transaction: a background job that reads the written rows, a message to another process. Without a
// transaction it runs at once; inside one (an action.steps, a record transaction) it is held on the context and run after the commit, in the order it was
// given, and dropped on a rollback, so a rolled-back action never leaves a job behind and a job never starts before its rows can be read.
public static class ActionAfterCommit
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PEMSDbContext, List<Action>> Held = new();

    /// <summary>Runs <paramref name="work"/> now when the context has no open transaction, else after its commit (see the head of the file).</summary>
    public static void Run(PEMSDbContext db, Action work)
    {
        if (db.Database.CurrentTransaction is null) { work(); return; }
        Hold(db, work);
    }

    public static void Hold(PEMSDbContext db, Action work)
    {
        var list = Held.GetOrCreateValue(db);
        lock (list) list.Add(work);
    }

    /// <summary>The transaction of <paramref name="db"/> was committed: the held work runs, each piece on its own (a failing one is logged; its row keeps the
    /// state that shows the work was not done).</summary>
    public static void Release(PEMSDbContext db)
    {
        if (!Held.TryGetValue(db, out var list)) return;
        Action[] work;
        lock (list) { work = [.. list]; list.Clear(); }
        foreach (var piece in work)
        {
            try { piece(); }
            catch (Exception fault) { SideWork.Failed(db.GetService<ILoggerFactory>(), fault, "The work after a commit"); }
        }
    }

    /// <summary>The transaction of <paramref name="db"/> was rolled back: the held work is dropped.</summary>
    public static void Discard(PEMSDbContext db)
    {
        if (!Held.TryGetValue(db, out var list)) return;
        lock (list) list.Clear();
    }
}
