using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>A change and its row in the audit log are written together or not at all. The in-memory provider has no transactions, so this runs on SQL Server.</summary>
public sealed class AuditTogetherSqlTests
{
    /// <summary>The caller goes away as soon as the change itself is written.</summary>
    private sealed class CancelAfterFirstSave(CancellationTokenSource caller) : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            caller.Cancel();
            return ValueTask.FromResult(result);
        }
    }

    private static async Task<(int Tags, int Lines)> CountsAsync(DisposableSqlDatabase database, string name)
    {
        await using var db = database.NewContext();
        var ids = (await db.Tags.Where(t => t.Name == name).Select(t => t.TagId).ToListAsync()).Select(id => id.ToString()).ToList();
        return (ids.Count, await db.AuditLogs.CountAsync(a => a.EntityName == nameof(Tag) && a.Action == "Insert" && ids.Contains(a.EntityKeyValue)));
    }

    [Fact]
    public async Task A_change_whose_audit_row_cannot_be_written_is_not_kept_and_a_caller_that_goes_away_takes_no_row_along()
    {
        await using var database = await DisposableSqlDatabase.CreateAsync();

        var fault = new NthSaveFaultInterceptor();
        fault.Arm(failOn: 2);   // 1 = the change, 2 = its audit row
        await using (var db = database.NewContext([fault]))
        {
            db.Tags.Add(new Tag { Name = "T-fault" });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            fault.Disarm();
            Assert.Equal(0, await db.SaveChangesAsync());   // nothing of the failed save is left behind for the next one
        }
        Assert.Equal((0, 0), await CountsAsync(database, "T-fault"));

        using var caller = new CancellationTokenSource();
        await using (var db = database.NewContext([new CancelAfterFirstSave(caller)]))
        {
            db.Tags.Add(new Tag { Name = "T-gone" });
            await db.SaveChangesAsync(caller.Token);
        }
        Assert.Equal((1, 1), await CountsAsync(database, "T-gone"));
    }
}
