using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.ActorResolution;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Workflow;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.MyWork;

/// <summary>
/// SCRUM-1303 (redesign C3), heavy: the model inbox (<see cref="ModelInboxSource"/>) over a throwaway SQL Server database with the record tables and B2's task tables. A taxi-like request
/// (a responsible status, row access for its requester only) and a note (a role status). Ruling 3: the line manager sees the request though row access would hide it; ruling 4: a record with no
/// open task is no row; the number of queries does not grow with the rows. Written now, run with the heavy tier after R17. Synthetic slugs only.
/// </summary>
public sealed class ModelInboxSqlTests
{
    private const string RequestPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ],
          "rowAccess": [ { "roles": [ "Desk.Requester" ], "where": { "created-by": "$user" } } ] }
        """;

    private const string RequestFlow = """
        { "slug": "request", "model": "request",
          "statuses": [
            { "slug": "manager-approval", "title": { "en": "Manager approval", "fa": "تأیید مدیر" }, "initial": true, "responsible": { "kind": "requester-manager", "level": 1, "skip": "approve" } },
            { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" }, "final": true } ],
          "transitions": [
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "manager-approval" ], "to": "approved" } ] }
        """;

    private const string NotePayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const string NoteFlow = """
        { "slug": "note", "model": "note",
          "statuses": [
            { "slug": "open", "title": { "en": "Open", "fa": "باز" }, "initial": true },
            { "slug": "closed", "title": { "en": "Closed", "fa": "بسته" }, "final": true } ],
          "transitions": [
            { "slug": "close", "title": { "en": "Close", "fa": "بستن" }, "from": [ "open" ], "to": "closed", "roles": [ "Desk.Clerk" ] } ] }
        """;

    private sealed class FakeResolver(int manager) : IEnterpriseActorResolver
    {
        public Task<ActorResolutionResult> ResolveAsync(ActorResolutionRequest request, CancellationToken ct = default)
        {
            var r = new ActorResolutionResult { ResponsibilityKey = "requester-manager-1", State = ActorResolutionStates.Resolved };
            r.Candidates.Add(new ActorCandidate(manager, "Manager", "RequesterManager"));
            r.SelectedEmployeeIds.Add(manager);
            return Task.FromResult(r);
        }

        public Task<IReadOnlyList<ActorDataQualityFinding>> GetDataQualityAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ActorDataQualityFinding>>([]);
    }

    private sealed record Person(int Employee, int User, string Name);

    private sealed record World(IServiceProvider Services, Person Requester, Person Manager, Person Clerk);

    private static readonly RecordModel Request = ModelRecords.Parse("desk", "request", RequestPayload);
    private static readonly RecordModel Note = ModelRecords.Parse("desk", "note", NotePayload);

    private static async Task<World> SeedAsync(DisposableSqlDatabase sql, PEMSDbContext db)
    {
        var dept = new Department { Code = "INB", Name = "Inbox test" };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        var people = new List<Person>();
        foreach (var (first, name) in new[] { ("Rana", "inb.requester"), ("Mina", "inb.manager"), ("Kian", "inb.clerk") })
        {
            var employee = new Employee { FirstName = first, LastName = "Inbox", DepartmentId = dept.DepartmentId, DisciplineId = 1 };
            db.Employees.Add(employee);
            await db.SaveChangesAsync();
            var user = new ApplicationUser { UserName = name, NormalizedUserName = name.ToUpperInvariant(), EmployeeId = employee.EmployeeId, FullName = first + " Inbox", IsActive = true };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            people.Add(new Person(employee.EmployeeId, user.Id, name));
        }

        foreach (var key in new[] { "admin.workflow-history", "admin.workflow-task", "admin.workflow-candidate" })
        {
            var table = ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == key))!;
            if (await sql.ScalarIntAsync("SELECT COUNT(*) FROM sys.tables WHERE [name] = @n AND SCHEMA_NAME([schema_id]) = N'admin'", ("@n", key["admin.".Length..])) == 0)
                foreach (var statement in new[] { ModelSql.EnsureSchema("admin"), ModelSql.CreateTable(table) }) await db.Database.ExecuteSqlRawAsync(statement);
        }
        foreach (var (slug, payload) in new[] { ("request", RequestPayload), ("note", NotePayload) })
            foreach (var statement in new[] { ModelSql.EnsureSchema("desk"), ModelSql.CreateTable(ModelTable.Parse("desk", slug, JsonNode.Parse(payload)!.AsObject())) })
                await db.Database.ExecuteSqlRawAsync(statement);

        var services = new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(
                new PublishedDefinition("module", "desk", "core", 1, "{}", "d1", """{ "en": "Help desk", "fa": "میز خدمت" }"""),
                new PublishedDefinition("model", "desk.request", "core", 1, RequestPayload, "m1"),
                new PublishedDefinition("model", "desk.note", "core", 1, NotePayload, "m2"),
                new PublishedDefinition("workflow", "desk.request", "core", 1, RequestFlow, "w1"),
                new PublishedDefinition("workflow", "desk.note", "core", 1, NoteFlow, "w2")))
            .AddSingleton<RecordModelRegistry>()
            .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
            .AddSingleton<IEnterpriseActorResolver>(new FakeResolver(people[1].Employee))
            .BuildServiceProvider();
        return new World(services, people[0], people[1], people[2]);
    }

    /// <summary>A record as record.create makes it (the row, then its start, in one transaction); <paramref name="start"/> false leaves it with no task, as a record from before the flow.</summary>
    private static async Task<int> CreateAsync(PEMSDbContext db, World w, RecordModel type, string title, Person by, bool start = true)
    {
        var flow = (await ModelFlows.ForAsync(w.Services, type, default))!;
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["title"] = title };
        ModelFlows.SetInitial(flow, type, row);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            row["id"] = (await db.Database.SqlQueryRaw<int>("INSERT INTO " + RecordSql.Quoted(type.Key) + " ([title], [stage], [created-by]) OUTPUT INSERTED.[id] AS [Value] VALUES ({0}, {1}, {2});",
                title, row["stage"]!, by.Name).ToListAsync()).Single();
            if (start) Assert.Null(await ModelFlows.StartedAsync(w.Services, db, flow, type, row, new ActionInvocation(new Dictionary<string, string?>(), "en", ["Desk.Requester"], by.Name), default));
            await tx.CommitAsync();
        });
        return (int)row["id"]!;
    }

    private static Task<IReadOnlyList<PEMS.Application.DTOs.MyApprovalItemDto>> InboxAsync(World w, Person who, params string[] roles)
        => new ModelInboxSource(w.Services, new FakeCurrentUserService { UserId = who.User, EmployeeId = who.Employee, Roles = roles }).PendingAsync(who.Employee, roles, default);

    [Fact]
    public async Task The_line_manager_sees_the_taxi_request_and_the_requester_does_not()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        var w = await SeedAsync(sql, db);
        var id = await CreateAsync(db, w, Request, "Taxi to site", w.Requester);

        var item = Assert.Single(await InboxAsync(w, w.Manager));   // no Desk.Requester role: row access alone would hide the request (ruling 3)
        Assert.Equal(("desk.request", id, true), (item.BusinessObjectType, item.BusinessObjectId, item.IsPersonal));
        Assert.Equal(("Help desk", "میز خدمت", "Manager approval", "تأیید مدیر"), (item.ModuleTitle, item.ModuleTitleFa, item.StageName, item.StageNameFa));
        Assert.Equal(-await sql.ScalarIntAsync("SELECT [id] FROM [admin].[workflow-task] WHERE [record] = @id AND [model] = N'request' AND [closed-at] IS NULL", ("@id", id)), item.WorkflowInstanceStageId);

        Assert.Empty(await InboxAsync(w, w.Requester, "Desk.Requester"));   // the initiator, and no candidate
        Assert.Empty(await InboxAsync(w, w.Clerk, "Desk.Requester", "SystemAdmin"));   // not a candidate: neither a role nor an admin passes
    }

    [Fact]
    public async Task A_record_with_no_open_task_is_not_listed()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        var w = await SeedAsync(sql, db);
        await CreateAsync(db, w, Note, "Before the flow", w.Requester, start: false);

        Assert.Empty(await InboxAsync(w, w.Clerk, "Desk.Clerk"));   // ruling 4: the old inbox lists pending stages only

        var started = await CreateAsync(db, w, Note, "Started", w.Requester);
        var item = Assert.Single(await InboxAsync(w, w.Clerk, "Desk.Clerk"));
        Assert.Equal((started, false), (item.BusinessObjectId, item.IsPersonal));
        Assert.Empty(await InboxAsync(w, w.Manager));   // no Desk.Clerk role
    }

    [Fact]
    public async Task The_inbox_runs_one_query_per_model_and_one_for_tasks()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        var w = await SeedAsync(sql, db);
        var connection = (SqlConnection)db.Database.GetDbConnection();
        async Task<(int Items, long Roundtrips)> MeasureAsync()
        {
            connection.StatisticsEnabled = true;
            connection.ResetStatistics();
            var items = await InboxAsync(w, w.Clerk, "Desk.Clerk");
            var roundtrips = (long)connection.RetrieveStatistics()["ServerRoundtrips"]!;
            connection.StatisticsEnabled = false;
            return (items.Count, roundtrips);
        }

        for (var i = 0; i < 2; i++) await CreateAsync(db, w, Note, "Note " + i, w.Requester);
        var few = await MeasureAsync();
        for (var i = 2; i < 40; i++) await CreateAsync(db, w, Note, "Note " + i, w.Requester);
        var many = await MeasureAsync();

        Assert.Equal((2, 40), (few.Items, many.Items));
        Assert.Equal(few.Roundtrips, many.Roundtrips);   // the user, the tasks, one per model: never per row
    }
}
