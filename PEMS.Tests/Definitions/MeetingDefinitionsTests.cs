using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Domain.Entities;
using PEMS.Persistence.Seed;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.Web.Services;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1100 (Robust DEC B1): the meetings run on the generic entity grid and actions over the shipped definitions; the list keeps the paging, the newest-first order and the counts the meeting service computed, and the attendees keep their names.</summary>
public sealed class MeetingDefinitionsTests
{
    private static readonly EntityCatalog Catalog = EntityCatalog.Default();

    private sealed class Access : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    private static (IServiceScopeFactory Scopes, string Db) Setup()
    {
        var db = "meeting-" + Guid.NewGuid();
        var sp = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new Access()).BuildServiceProvider();
        return (sp.GetRequiredService<IServiceScopeFactory>(), db);
    }

    private static JsonObject Shipped(string kind, string key)
        => (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, SystemDefinitionSeeder.FolderName, kind, "core", key + ".json")))!["payload"]!;

    private static GridDataRequest Grid(string dataSource, params (string, string)[] query)
        => new(GridRequest.FromQuery(query.Select(q => new KeyValuePair<string, string?>(q.Item1, q.Item2))), "en", ["Engineer"], "x",
            Shipped("data-source", dataSource)["parameters"]!.AsObject().ToDictionary(x => x.Key, x => (string?)(x.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : x.Value!.ToJsonString())));

    private static ActionInvocation Invoke(string action, params (string, string?)[] values)
        => new(values.ToDictionary(v => v.Item1, v => v.Item2), "en", ["Engineer"], "x", Shipped("action", action)["parameters"]!.AsObject());

    [Fact]
    public async Task The_meeting_list_pages_the_active_meetings_newest_first_with_the_project_and_the_counts()
    {
        var (scopes, name) = Setup();
        using (var ctx = PemsDbContextFactory.CreateInMemory(name))
        {
            ctx.Projects.Add(new Project { ProjectId = 1, ProjectCode = "P-1", ProjectName = "Unit revamp" });
            for (var i = 0; i < 15; i++)
                ctx.Meetings.Add(new Meeting { MeetingId = i + 1, Title = $"Meeting {i}", MeetingDate = DateTime.Today.AddDays(-i), Status = "Scheduled", IsActive = true, ProjectId = i == 0 ? 1 : null });
            ctx.Meetings.Add(new Meeting { MeetingId = 99, Title = "Cancelled", MeetingDate = DateTime.Today.AddDays(1), IsActive = false });
            ctx.MeetingAttendees.AddRange(new MeetingAttendee { MeetingId = 1, ExternalName = "Guest A" }, new MeetingAttendee { MeetingId = 1, ExternalName = "Guest B" });
            // three action items of meeting 1 and one task of another kind with the same related id (not counted)
            ctx.TaskItems.AddRange(new TaskItem { Title = "AI-1", RelatedType = "Meeting", RelatedId = 1 }, new TaskItem { Title = "AI-2", RelatedType = "Meeting", RelatedId = 1 },
                new TaskItem { Title = "AI-3", RelatedType = "Meeting", RelatedId = 1 }, new TaskItem { Title = "Other", RelatedType = "Letter", RelatedId = 1 });
            ctx.SaveChanges();
        }

        var page = await new EntityGridProvider(scopes, Catalog).QueryAsync(Grid("meeting-list", ("pageSize", "10")), CancellationToken.None);
        Assert.Equal(15, page.Total);                                   // the inactive meeting is not listed
        var rows = page.Items.Cast<Dictionary<string, object?>>().ToList();
        Assert.Equal(10, rows.Count);
        Assert.Equal("Meeting 0", rows[0]["title"]);                     // newest first
        Assert.Equal(("Unit revamp", 2, 3), ((string?)rows[0]["projectName"], (int)rows[0]["attendeeCount"]!, (int)rows[0]["actionItemCount"]!));
        Assert.Equal((0, 0), ((int)rows[1]["attendeeCount"]!, (int)rows[1]["actionItemCount"]!));
        Assert.Null(rows[1]["projectName"]);
    }

    [Fact]
    public async Task A_meeting_is_created_its_minutes_updated_and_an_attendee_added_and_marked_by_the_generic_actions()
    {
        var (scopes, name) = Setup();
        var create = new EntityCreateAction(scopes, Catalog);
        Assert.False((await create.ExecuteAsync(Invoke("meeting-create", ("title", ""), ("meetingDate", "2026-12-01T09:00")), CancellationToken.None)).Ok);   // the title is required
        Assert.True((await create.ExecuteAsync(Invoke("meeting-create", ("title", "Kick-off"), ("meetingDate", "2026-12-01T09:00"), ("location", "Room 2")), CancellationToken.None)).Ok);
        int id;
        using (var ctx = PemsDbContextFactory.CreateInMemory(name)) { var m = await ctx.Meetings.SingleAsync(); id = m.MeetingId; Assert.Equal(("Scheduled", true), (m.Status, m.IsActive)); }

        var update = new EntityUpdateAction(scopes, Catalog);
        Assert.True((await update.ExecuteAsync(Invoke("meeting-update-minutes", ("id", id.ToString()), ("meetingId", id.ToString()), ("minutesNotes", "Agreed the scope."), ("status", "Held")), CancellationToken.None)).Ok);
        Assert.True((await create.ExecuteAsync(Invoke("meeting-add-attendee", ("meetingId", id.ToString()), ("externalName", "Guest")), CancellationToken.None)).Ok);
        int attendee;
        using (var ctx = PemsDbContextFactory.CreateInMemory(name))
        {
            var m = await ctx.Meetings.SingleAsync();
            Assert.Equal(("Agreed the scope.", "Held"), (m.MinutesNotes, m.Status));
            var a = await ctx.MeetingAttendees.SingleAsync();
            Assert.Equal((id, "Guest", true, false), (a.MeetingId, a.ExternalName, a.IsRequired, a.Attended));   // required by default, as the service added it
            attendee = a.MeetingAttendeeId;
        }
        Assert.True((await update.ExecuteAsync(Invoke("meeting-mark-attended", ("id", attendee.ToString()), ("meetingId", id.ToString()), ("attended", "true")), CancellationToken.None)).Ok);
        using (var ctx = PemsDbContextFactory.CreateInMemory(name)) Assert.True((await ctx.MeetingAttendees.SingleAsync()).Attended);
    }

    [Fact]
    public async Task The_attendees_are_named_by_the_employee_else_the_external_name_else_a_dash()
    {
        var (_, name) = Setup();
        using var ctx = PemsDbContextFactory.CreateInMemory(name);
        ctx.Meetings.Add(new Meeting { MeetingId = 1, Title = "Review" });
        ctx.Employees.Add(new Employee { EmployeeId = 7, PersonnelCode = "E-7", FirstName = "Sara", LastName = "Karimi" });
        ctx.MeetingAttendees.AddRange(new MeetingAttendee { MeetingAttendeeId = 1, MeetingId = 1, EmployeeId = 7 }, new MeetingAttendee { MeetingAttendeeId = 2, MeetingId = 1, ExternalName = "Guest", IsRequired = false },
            new MeetingAttendee { MeetingAttendeeId = 3, MeetingId = 1, Attended = true });
        ctx.SaveChanges();

        var operations = new MeetingInspectionOperations(null!, null!, null!, ctx, null!);
        var rows = (await operations.MeetingAttendeesAsync(1)).OrderBy(r => r.Id).ToList();
        Assert.Equal(["Sara Karimi", "Guest", "-"], rows.Select(r => r.Name));
        Assert.Equal([true, false, true], rows.Select(r => r.IsRequired));
        Assert.Empty(await operations.MeetingAttendeesAsync(2));   // no such meeting
    }
}
