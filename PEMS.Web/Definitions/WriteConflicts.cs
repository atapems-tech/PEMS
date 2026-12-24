using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1090: the answer of an action whose write lost to a unique index: another request saved the same thing between this one's checks and its write. The unique rules of a model are checked
/// before the write and answer first; only a real race (or an index no rule tells about) comes here. The transaction of the action is rolled back when the exception leaves it, so nothing is kept.
/// </summary>
public static class WriteConflicts
{
    /// <summary>Cannot insert a duplicate key: 2601 a unique index, 2627 a unique or primary key constraint.</summary>
    private static readonly HashSet<int> Duplicate = [2601, 2627];

    public static readonly TranslatableText Lost = TranslatableText.Of(
        ("en", "The same record was saved by someone else at this moment, or it already exists; reload and try again."),
        ("fa", "همین رکورد هم‌زمان توسط کاربر دیگری ثبت شد یا از قبل وجود دارد؛ دوباره بارگذاری کنید و دوباره تلاش کنید."));

    /// <summary>Whether <paramref name="exception"/> is a refused duplicate of a unique index, itself or as the reason of a wrapper (DbUpdateException).</summary>
    public static bool IsDuplicate(Exception? exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
            if (e is SqlException sql && Duplicate.Contains(sql.Number)) return true;
        return false;
    }

    /// <summary>SCRUM-1383: whether the database could not save: its own error, itself or as the reason of a wrapper (DbUpdateException, a retry that gave up).</summary>
    public static bool IsFailedSave(Exception? exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
            if (e is DbException or DbUpdateException) return true;
        return false;
    }

    /// <summary>Runs a write; a lost race is a refusal, every other exception goes on as it is.</summary>
    public static async Task<ActionOutcome> GuardAsync(Func<Task<ActionOutcome>> write)
    {
        try { return await write(); }
        catch (Exception e) when (IsDuplicate(e)) { return ActionOutcome.Refused(Lost); }
    }
}
