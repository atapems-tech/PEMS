using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 3): every create and update stamps its actor. A write that names no user (a job, an import, a flow effect, a system action) is stamped by the system actor, not by NULL: the
/// EF stamping (CreatedBy, ModifiedBy, the audit row) here, the record engine (RecordWrites, RecordAudit and the stamps of the other record writes) by the same <see cref="ActorName"/>, and
/// ModelAdoptionSqlTests.A_write_without_a_user_is_stamped_by_the_system_actor on a real database.
/// </summary>
public sealed class ActorStampingTests
{
    [Theory]
    [InlineData(null, "system")]
    [InlineData("", "system")]
    [InlineData("   ", "system")]
    [InlineData("alice", "alice")]
    public void The_actor_is_the_user_or_the_system(string? userName, string expected) => Assert.Equal(expected, ActorName.Resolve(userName));

    private static WorkRequest Row() => new() { RequestNumber = "WR-S-1", Title = "stamp", RequestedById = 1, Status = "Draft", IsActive = true };

    [Fact]
    public async Task A_save_with_no_current_user_stamps_the_system_actor_and_a_save_with_a_user_stamps_the_user()
    {
        await using var ctx = PemsDbContextFactory.CreateInMemory("actor-" + Guid.NewGuid());
        ctx.CurrentUserName = null;
        var row = Row();
        ctx.Set<WorkRequest>().Add(row);
        await ctx.SaveChangesAsync();
        Assert.Equal((ActorName.System, ActorName.System), (row.CreatedBy, row.ModifiedBy));
        Assert.Contains(await ctx.AuditLogs.ToListAsync(), a => a.EntityName == nameof(WorkRequest) && a.Action == "Insert" && a.UserName == ActorName.System);

        ctx.CurrentUserName = "alice";
        row.Title = "changed";
        await ctx.SaveChangesAsync();
        Assert.Equal((ActorName.System, "alice"), (row.CreatedBy, row.ModifiedBy));   // the creator stays; the changer is the user
        Assert.Contains(await ctx.AuditLogs.ToListAsync(), a => a.EntityName == nameof(WorkRequest) && a.Action == "Update" && a.UserName == "alice");

        ctx.CurrentUserName = "bob";
        var other = Row();
        other.RequestNumber = "WR-S-2";
        ctx.Set<WorkRequest>().Add(other);
        await ctx.SaveChangesAsync();
        Assert.Equal(("bob", "bob"), (other.CreatedBy, other.ModifiedBy));
    }
}
