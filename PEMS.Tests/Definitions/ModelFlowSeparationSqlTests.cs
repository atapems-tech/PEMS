using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1287 (E1-B1 of SCRUM-1250), heavy: separation of duties through the SQL path of a model flow (the record table, the history table and the move in one transaction) on a throwaway
/// SQL Server database. Written now, run with the heavy tier after R17. Synthetic slugs only.
/// </summary>
public sealed class ModelFlowSeparationSqlTests
{
    private const string ModelPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const string Workflow = """
        { "slug": "approval", "model": "ticket",
          "statuses": [
            { "slug": "approval", "title": { "en": "Approval", "fa": "تأیید" }, "initial": true },
            { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" }, "final": true } ],
          "transitions": [
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "approval" ], "to": "approved", "roles": [ "Desk.Approver" ], "forbidInitiator": true } ] }
        """;

    private sealed record Seeded(RecordType Type, ModelFlow Flow, int Ticket, int Requester, int Approver, IServiceProvider Services);

    private static async Task<Seeded> SeedAsync(DisposableSqlDatabase sql, PEMSDbContext db)
    {
        var dept = new Department { Code = "SOD", Name = "Separation test" };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        var requester = new Employee { FirstName = "Rana", LastName = "Requester", DepartmentId = dept.DepartmentId, DisciplineId = 1 };
        var approver = new Employee { FirstName = "Arash", LastName = "Approver", DepartmentId = dept.DepartmentId, DisciplineId = 1 };
        db.Employees.AddRange(requester, approver);
        await db.SaveChangesAsync();
        db.Users.AddRange(
            new ApplicationUser { UserName = "sod.requester", NormalizedUserName = "SOD.REQUESTER", EmployeeId = requester.EmployeeId, FullName = "Rana Requester" },
            new ApplicationUser { UserName = "sod.requester2", NormalizedUserName = "SOD.REQUESTER2", EmployeeId = requester.EmployeeId, FullName = "Rana Requester (second login)" },
            new ApplicationUser { UserName = "sod.approver", NormalizedUserName = "SOD.APPROVER", EmployeeId = approver.EmployeeId, FullName = "Arash Approver" });
        await db.SaveChangesAsync();

        var history = ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == "admin.workflow-history"))!;
        var ticket = ModelTable.Parse("desk", "ticket", JsonNode.Parse(ModelPayload)!.AsObject());
        if (await sql.ScalarIntAsync("SELECT COUNT(*) FROM sys.tables WHERE [name] = N'workflow-history' AND SCHEMA_NAME([schema_id]) = N'admin'") == 0)
            foreach (var statement in new[] { ModelSql.EnsureSchema("admin"), ModelSql.CreateTable(history) }) await db.Database.ExecuteSqlRawAsync(statement);
        foreach (var statement in new[] { ModelSql.EnsureSchema("desk"), ModelSql.CreateTable(ticket) }) await db.Database.ExecuteSqlRawAsync(statement);

        var type = ModelRecords.Parse("desk", "ticket", ModelPayload);
        var flow = ModelFlow.Parse("desk.ticket", Workflow)!;
        var id = await sql.ScalarIntAsync("INSERT INTO [desk].[ticket] ([title], [stage], [created-by]) VALUES (N'Printer', N'approval', N'sod.requester'); SELECT CAST(SCOPE_IDENTITY() AS int);");
        await ModelFlows.StartedAsync(db, flow, type, id, "sod.requester", default);

        var services = new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton<IDefinitionStore>(new Store(new PublishedDefinition("workflow", "desk.ticket", "core", 1, Workflow, "w1")))
            .AddSingleton<IDefinitionAccess>(new OpenAccess())
            .BuildServiceProvider();
        return new Seeded(type, flow, id, requester.EmployeeId, approver.EmployeeId, services);
    }

    private static ActionInvocation As(string userName) => new(new Dictionary<string, string?>(), "en", ["Desk.Approver"], userName);

    private static Task<List<(string? Transition, int? Employee, string? By)>> HistoryAsync(DisposableSqlDatabase sql, int id)
        => sql.QueryAsync("SELECT [transition], [employee], [created-by] FROM [admin].[workflow-history] WHERE [module] = N'desk' AND [model] = N'ticket' AND [record] = @id ORDER BY [id];",
            r => (r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? (int?)null : r.GetInt32(1), r.IsDBNull(2) ? null : r.GetString(2)), ("@id", (object)id));

    [Fact]
    public async Task Approving_ones_own_record_is_refused_and_nothing_moves()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        var s = await SeedAsync(sql, db);

        foreach (var login in new[] { "sod.requester", "sod.requester2" })   // the initiator under either of their logins: one employee
        {
            var refused = await ModelFlows.MoveAsync(s.Services, s.Type, s.Ticket, "approve", null, As(login), default);
            Assert.False(refused.Ok);
            Assert.Equal("Separation of duties: the workflow initiator cannot take this action.", refused.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));
        }
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [desk].[ticket] WHERE [id] = @id AND [stage] = N'approval'", ("@id", s.Ticket)));
        Assert.Single(await HistoryAsync(sql, s.Ticket));   // only the start

        var check = await ModelFlows.CheckAsync(s.Services, s.Type, s.Flow.Leaving("approval", "approve")!, new Dictionary<string, object?> { ["id"] = s.Ticket, ["title"] = "Printer", ["stage"] = "approval" }, ["Desk.Approver"], "sod.requester", default);
        Assert.Equal((false, true), (check.Allowed, check.Offered));   // the detail screen offers it disabled

        var done = await ModelFlows.MoveAsync(s.Services, s.Type, s.Ticket, "approve", "ok", As("sod.approver"), default);
        Assert.True(done.Ok);
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [desk].[ticket] WHERE [id] = @id AND [stage] = N'approved'", ("@id", s.Ticket)));
    }

    [Fact]
    public async Task The_history_row_stores_the_actors_employee()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        var s = await SeedAsync(sql, db);
        Assert.True((await ModelFlows.MoveAsync(s.Services, s.Type, s.Ticket, "approve", null, As("sod.approver"), default)).Ok);

        var rows = await HistoryAsync(sql, s.Ticket);
        Assert.Equal(new (string?, int?, string?)[] { (null, s.Requester, "sod.requester"), ("approve", s.Approver, "sod.approver") }, rows);
        Assert.Equal(s.Requester, await ModelFlowActors.InitiatorAsync(db, s.Flow, s.Type, s.Ticket, default));
        // a row already written before the column stays null and gives no initiator
        await db.Database.ExecuteSqlRawAsync("UPDATE [admin].[workflow-history] SET [employee] = NULL WHERE [module] = N'desk' AND [record] = {0} AND [transition] IS NULL;", s.Ticket);
        Assert.Null(await ModelFlowActors.InitiatorAsync(db, s.Flow, s.Type, s.Ticket, default));
    }

    private sealed class Store(params PublishedDefinition[] definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }

    private sealed class OpenAccess : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }
}
