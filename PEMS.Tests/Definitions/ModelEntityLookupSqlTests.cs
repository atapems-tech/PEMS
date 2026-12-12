using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A9 part a of SCRUM-1250), heavy: the label of a model lookup to a platform entity is read from the dbo table through the catalog (RecordEntityLookups.LabelsAsync, as a record
/// type's). A synthetic meeting is written and removed. Run after R17 (the runner leaves SQL classes out of the light tiers).
/// </summary>
public sealed class ModelEntityLookupSqlTests
{
    private sealed class AllowAll : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    [Fact]
    public async Task The_options_and_labels_come_from_the_dbo_table()
    {
        await using var services = new ServiceCollection()
            .AddScoped(_ => PemsDbContextFactory.CreateSqlServerOrThrow())
            .AddSingleton(new EntityCatalog().Add<Meeting>("MeetingId", b => b.Read("Desk.Meeting.Read").Readable("Title", "IsActive")))
            .AddSingleton<IDefinitionAccess>(new AllowAll())
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var meeting = new Meeting { Title = "QA meeting " + Guid.NewGuid().ToString("N")[..8] };
        db.Meetings.Add(meeting);
        await db.SaveChangesAsync();
        try
        {
            var labels = await RecordEntityLookups.LabelsAsync(scope.ServiceProvider, "Meeting", "Title", [meeting.MeetingId], ["Desk.Reader"], CancellationToken.None);
            Assert.Equal(meeting.Title, labels![meeting.MeetingId]);
        }
        finally
        {
            db.Meetings.Remove(meeting);
            await db.SaveChangesAsync();
        }
    }
}
