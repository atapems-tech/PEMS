using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.ActorResolution;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Workflow;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B2 of SCRUM-1250), heavy: responsible statuses through the SQL path of a model flow (the record table, the history, the task and candidate tables, the move in one transaction)
/// on a throwaway SQL Server database. The resolver is a fake behind the old hook (ActorResolutionWorkflowHook), so the hook's own mapping runs. Written now, run with the heavy tier after R17.
/// Synthetic slugs only.
/// </summary>
public sealed class ModelFlowActorsSqlTests
{
    // a taxi-like request: only its requester sees it by row access (ruling 3: the line manager is no Desk.Requester and still acts as the selected candidate)
    private const string ModelPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ],
          "rowAccess": [ { "roles": [ "Desk.Requester" ], "where": { "created-by": "$user" } } ] }
        """;

    private const string Workflow = """
        { "slug": "request", "model": "request",
          "statuses": [
            { "slug": "manager-approval", "title": { "en": "Manager approval", "fa": "تأیید مدیر" }, "initial": true, "responsible": { "kind": "requester-manager", "level": 1, "skip": "approve" } },
            { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" }, "final": true } ],
          "transitions": [
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "manager-approval" ], "to": "approved" } ] }
        """;

    private sealed class FakeResolver(Func<ActorResolutionRequest, ActorResolutionResult> answer) : IEnterpriseActorResolver
    {
        public Func<ActorResolutionRequest, ActorResolutionResult> Answer { get; set; } = answer;
        public Task<ActorResolutionResult> ResolveAsync(ActorResolutionRequest request, CancellationToken ct = default) => Task.FromResult(Answer(request));
        public Task<IReadOnlyList<ActorDataQualityFinding>> GetDataQualityAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ActorDataQualityFinding>>([]);
    }

    private static ActorResolutionResult ManagerIs(int employee)
    {
        var r = new ActorResolutionResult { ResponsibilityKey = "requester-manager-1", State = ActorResolutionStates.Resolved };
        r.Candidates.Add(new ActorCandidate(employee, "Manager", "RequesterManager"));
        r.SelectedEmployeeIds.Add(employee);
        return r;
    }

    private sealed record World(RecordType Type, ModelFlow Flow, int Requester, int Manager, int OtherManager, FakeResolver Resolver, IServiceProvider Services);

    private static async Task<World> SeedAsync(DisposableSqlDatabase sql, PEMSDbContext db)
    {
        var dept = new Department { Code = "RSP", Name = "Responsible test" };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        var requester = new Employee { FirstName = "Rana", LastName = "Requester", DepartmentId = dept.DepartmentId, DisciplineId = 1 };
        var manager = new Employee { FirstName = "Mina", LastName = "Manager", DepartmentId = dept.DepartmentId, DisciplineId = 1 };
        var other = new Employee { FirstName = "Omid", LastName = "Other", DepartmentId = dept.DepartmentId, DisciplineId = 1 };
        db.Employees.AddRange(requester, manager, other);
        await db.SaveChangesAsync();
        db.Users.AddRange(
            new ApplicationUser { UserName = "rsp.requester", NormalizedUserName = "RSP.REQUESTER", EmployeeId = requester.EmployeeId, FullName = "Rana Requester" },
            new ApplicationUser { UserName = "rsp.manager", NormalizedUserName = "RSP.MANAGER", EmployeeId = manager.EmployeeId, FullName = "Mina Manager" },
            new ApplicationUser { UserName = "rsp.other", NormalizedUserName = "RSP.OTHER", EmployeeId = other.EmployeeId, FullName = "Omid Other" });
        await db.SaveChangesAsync();

        foreach (var key in new[] { "admin.workflow-history", "admin.workflow-task", "admin.workflow-candidate" })
        {
            var table = ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == key))!;
            if (await sql.ScalarIntAsync("SELECT COUNT(*) FROM sys.tables WHERE [name] = @n AND SCHEMA_NAME([schema_id]) = N'admin'", ("@n", key["admin.".Length..])) == 0)
                foreach (var statement in new[] { ModelSql.EnsureSchema("admin"), ModelSql.CreateTable(table) }) await db.Database.ExecuteSqlRawAsync(statement);
        }
        var request = ModelTable.Parse("desk", "request", JsonNode.Parse(ModelPayload)!.AsObject());
        foreach (var statement in new[] { ModelSql.EnsureSchema("desk"), ModelSql.CreateTable(request) }) await db.Database.ExecuteSqlRawAsync(statement);

        var resolver = new FakeResolver(_ => ManagerIs(manager.EmployeeId));
        var services = new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("workflow", "desk.request", "core", 1, Workflow, "w1")))
            .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
            .AddSingleton<IWorkflowActorResolutionHook>(new ActorResolutionWorkflowHook(resolver))
            .BuildServiceProvider();
        return new World(ModelRecords.Parse("desk", "request", ModelPayload), ModelFlow.Parse("desk.request", Workflow)!, requester.EmployeeId, manager.EmployeeId, other.EmployeeId, resolver, services);
    }

    private static ActionInvocation As(string userName, params string[] roles) => new(new Dictionary<string, string?>(), "en", roles, userName);

    /// <summary>A record created as the requester: the row, then its start (as record.create does, in one transaction).</summary>
    private static async Task<(int? Id, ActionOutcome? Refused)> CreateAsync(DisposableSqlDatabase sql, PEMSDbContext db, World w)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["title"] = "Taxi to site" };
        ModelFlows.SetInitial(w.Flow, w.Type, row);
        await RecordCreateAction.InsertAsync(db, w.Type, row, "rsp.requester", default);
        if (await ModelFlows.StartedAsync(w.Services, db, w.Flow, w.Type, row, As("rsp.requester", "Desk.Requester"), default) is { } refused) return (null, refused);   // disposed uncommitted: undone
        await tx.CommitAsync();
        return (Convert.ToInt32(row["id"], CultureInfo.InvariantCulture), null);
    }

    [Fact]
    public async Task The_requesters_line_manager_approves_and_another_manager_is_refused()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        var w = await SeedAsync(sql, db);
        var (id, _) = await CreateAsync(sql, db, w);
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[workflow-task] WHERE [record] = @id AND [status] = N'manager-approval' AND [closed-at] IS NULL", ("@id", id!.Value)));

        var other = await ModelFlows.MoveAsync(w.Services, w.Type, id.Value, "approve", null, As("rsp.other", "SystemAdmin", "Desk.Requester"), default);
        Assert.False(other.Ok);   // no role and no admin bypass
        var requester = await ModelFlows.MoveAsync(w.Services, w.Type, id.Value, "approve", null, As("rsp.requester", "Desk.Requester"), default);
        Assert.Equal("Separation of duties: the workflow initiator cannot act on its approval stages.", requester.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));

        // ruling 3: the manager has no role that row access lets see the request, and still sees it and acts as the selected candidate
        Assert.True((await ModelFlows.MoveAsync(w.Services, w.Type, id.Value, "approve", "ok", As("rsp.manager"), default)).Ok);
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [desk].[request] WHERE [id] = @id AND [stage] = N'approved'", ("@id", id.Value)));
        Assert.Equal(0, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[workflow-task] WHERE [record] = @id AND [status] = N'manager-approval' AND [closed-at] IS NULL", ("@id", id.Value)));
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[workflow-task] WHERE [record] = @id AND [status] = N'approved' AND [closed-at] IS NULL", ("@id", id.Value)));
    }

    [Fact]
    public async Task A_failed_resolution_at_create_leaves_no_row()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        var w = await SeedAsync(sql, db);
        w.Resolver.Answer = _ => new ActorResolutionResult { ResponsibilityKey = "requester-manager-1", State = ActorResolutionStates.OrganizationResolutionRequired };
        var (id, refused) = await CreateAsync(sql, db, w);
        Assert.Null(id);
        Assert.Equal("No one can take this step: ORGANIZATION_RESOLUTION_REQUIRED.", refused!.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.Equal(0, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [desk].[request]"));
        Assert.Equal(0, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[workflow-history] WHERE [module] = N'desk' AND [model] = N'request'"));
        Assert.Equal(0, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[workflow-task] WHERE [module] = N'desk' AND [model] = N'request'"));
    }

    [Fact]
    public async Task The_snapshot_rows_survive_an_org_change()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        var w = await SeedAsync(sql, db);
        var (id, _) = await CreateAsync(sql, db, w);
        w.Resolver.Answer = _ => ManagerIs(w.OtherManager);   // the requester moves to another manager after the request entered the status

        Assert.False((await ModelFlows.MoveAsync(w.Services, w.Type, id!.Value, "approve", null, As("rsp.other"), default)).Ok);
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[workflow-candidate] c JOIN [admin].[workflow-task] t ON t.[id] = c.[task] WHERE t.[record] = @id AND c.[employee] = @e AND c.[selected] = 1",
            ("@id", id.Value), ("@e", w.Manager)));
        Assert.True((await ModelFlows.MoveAsync(w.Services, w.Type, id.Value, "approve", null, As("rsp.manager"), default)).Ok);
    }
}
