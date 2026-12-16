using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.WorkflowPlatform.Entities;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1300 (E2-IC1b of SCRUM-1250), heavy: the cut-over of an EF entity flow on a throwaway SQL Server database (the model table, the old WorkflowPlatform tables, a *StatusHistory table, the
/// admin history, task, candidate and ledger tables). The model table stands in for the adopted dbo table (A7 resolves an adopted model to it through RecordSql). Written now, run with the heavy
/// tier after R17. Synthetic data only.
/// </summary>
public sealed class EntityFlowCutoverSqlTests
{
    private const string MocModel = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "status", "type": "status", "title": { "fa": "وضعیت", "en": "Status" } } ] }
        """;

    private const string MocFlow = """
        { "slug": "moc", "model": "moc",
          "statuses": [ { "slug": "pending-risk-assessment", "initial": true }, { "slug": "pending-approval" }, { "slug": "pending-senior-approval" }, { "slug": "approved" },
                        { "slug": "implementing" }, { "slug": "pending-closure" }, { "slug": "closed", "final": true }, { "slug": "rejected", "final": true } ],
          "transitions": [
            { "slug": "assess", "from": [ "pending-risk-assessment" ], "to": "pending-approval" },
            { "slug": "approve", "from": [ "pending-approval" ], "to": "approved" } ],
          "legacy": { "entity": "DeskMoc", "businessObjectType": "DeskMoc", "workflow": "desk-moc",
            "values": { "PendingRiskAssessment": "pending-risk-assessment", "PendingApproval": "pending-approval", "PendingSeniorApproval": "pending-senior-approval",
                        "Approved": "approved", "Implementing": "implementing", "PendingClosure": "pending-closure", "Closed": "closed", "Rejected": "rejected" },
            "stages": { "RiskAssessment": "pending-risk-assessment", "Approval": "pending-approval" },
            "histories": [] } }
        """;

    private const string IsolationModel = """
        { "fields": [ { "slug": "status", "type": "status", "title": { "fa": "وضعیت", "en": "Status" } } ] }
        """;

    private const string IsolationFlow = """
        { "slug": "isolation-point", "model": "isolation-point",
          "statuses": [ { "slug": "requested", "initial": true }, { "slug": "isolated" }, { "slug": "verified" }, { "slug": "deisolated", "final": true }, { "slug": "cancelled", "final": true } ],
          "transitions": [
            { "slug": "isolate", "from": [ "requested" ], "to": "isolated" },
            { "slug": "verify", "from": [ "isolated" ], "to": "verified" } ],
          "legacy": { "entity": "IsolationPoint",
            "values": { "Requested": "requested", "Isolated": "isolated", "Verified": "verified", "Deisolated": "deisolated", "Cancelled": "cancelled" },
            "histories": [ { "table": "IsolationStatusHistories", "key": "IsolationPointId", "from": "FromStatus", "to": "ToStatus", "by": "ChangedById", "at": "ChangedDate", "comment": "Reason" } ] } }
        """;

    private sealed record People(int Requester, int Manager, int Deputy);

    private static async Task<People> SeedAsync(DisposableSqlDatabase sql, PEMSDbContext db, params (string Slug, string Payload)[] models)
    {
        var dept = new Department { Code = "CUT", Name = "Cut-over test" };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        var requester = new Employee { FirstName = "Rana", LastName = "Requester", DepartmentId = dept.DepartmentId, DisciplineId = 1 };
        var manager = new Employee { FirstName = "Mina", LastName = "Manager", DepartmentId = dept.DepartmentId, DisciplineId = 1 };
        var deputy = new Employee { FirstName = "Dara", LastName = "Deputy", DepartmentId = dept.DepartmentId, DisciplineId = 1 };
        db.Employees.AddRange(requester, manager, deputy);
        await db.SaveChangesAsync();
        db.Users.AddRange(
            new ApplicationUser { UserName = "cut.requester", NormalizedUserName = "CUT.REQUESTER", EmployeeId = requester.EmployeeId, FullName = "Rana Requester" },
            new ApplicationUser { UserName = "cut.manager", NormalizedUserName = "CUT.MANAGER", EmployeeId = manager.EmployeeId, FullName = "Mina Manager" });
        await db.SaveChangesAsync();

        foreach (var key in new[] { "admin.workflow-history", "admin.workflow-task", "admin.workflow-candidate", "admin.schema-ledger" })
        {
            var table = ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == key))!;
            if (await sql.ScalarIntAsync("SELECT COUNT(*) FROM sys.tables WHERE [name] = @n AND SCHEMA_NAME([schema_id]) = N'admin'", ("@n", key["admin.".Length..])) == 0)
                foreach (var statement in new[] { ModelSql.EnsureSchema("admin"), ModelSql.CreateTable(table) }) await db.Database.ExecuteSqlRawAsync(statement);
        }
        foreach (var (slug, payload) in models)
            foreach (var statement in new[] { ModelSql.EnsureSchema("desk"), ModelSql.CreateTable(ModelTable.Parse("desk", slug, JsonNode.Parse(payload)!.AsObject())) })
                await db.Database.ExecuteSqlRawAsync(statement);
        return new People(requester.EmployeeId, manager.EmployeeId, deputy.EmployeeId);
    }

    private static IServiceProvider Services(PEMSDbContext db, params PublishedDefinition[] definitions)
        => new ServiceCollection().AddSingleton(db).AddSingleton<IDefinitionStore>(new StubDefinitionStore(definitions)).BuildServiceProvider();

    private static async Task<int> InsertAsync(DisposableSqlDatabase sql, PEMSDbContext db, string table, string status)
    {
        await db.Database.ExecuteSqlRawAsync($"INSERT INTO [desk].[{table}] ([status]) VALUES ({{0}});", status);
        return await sql.ScalarIntAsync($"SELECT MAX([id]) FROM [desk].[{table}]");
    }

    private static Task<int> CountAsync(DisposableSqlDatabase sql, string where, params (string Name, object Value)[] parameters)
        => sql.ScalarIntAsync("SELECT COUNT(*) FROM " + where, parameters);

    [Fact]
    public async Task A_moc_like_fixture_keeps_its_status_history_and_open_approval_after_cut_over()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        var p = await SeedAsync(sql, db, ("moc", MocModel));
        var agreeing = await InsertAsync(sql, db, "moc", "PendingApproval");
        var disagreeing = await InsertAsync(sql, db, "moc", "PendingClosure");   // set by the service with no runtime move (MOCService.cs:150-156)
        var unknown = await InsertAsync(sql, db, "moc", "OnHold");

        var definition = new WorkflowDefinition { Name = "Desk MOC", Category = "DeskMoc", Module = "Desk" };
        var version = new WorkflowVersion { Definition = definition, VersionNumber = 1, Status = "Published" };
        var assess = new WorkflowStage { Version = version, Name = "RiskAssessment", StageOrder = 1 };
        var approval = new WorkflowStage { Version = version, Name = "Approval", StageOrder = 2 };
        db.AddRange(definition, version, assess, approval);
        await db.SaveChangesAsync();

        var assigned = new DateTime(2026, 2, 1, 9, 0, 0);
        WorkflowInstance Running(int record, string type = "DeskMoc") => new()
        {
            WorkflowVersionId = version.WorkflowVersionId, Module = "Desk", BusinessObjectType = type, BusinessObjectId = record, CurrentStageId = approval.WorkflowStageId, Status = "Running",
            InitiatedById = p.Requester, StartDate = assigned.AddDays(-1),
        };
        var open = Running(agreeing);
        var late = Running(disagreeing);
        var other = Running(agreeing, "TechnicalQuery");
        db.WorkflowInstances.AddRange(open, late, other);
        await db.SaveChangesAsync();
        var pending = new WorkflowInstanceStage { WorkflowInstanceId = open.WorkflowInstanceId, WorkflowStageId = approval.WorkflowStageId, Status = "Pending", AssignedDate = assigned, ResolutionState = "RESOLVED" };
        pending.Candidates.Add(new WorkflowInstanceStageCandidate { EmployeeId = p.Manager, IsSelected = true, Reason = "line manager" });
        pending.Candidates.Add(new WorkflowInstanceStageCandidate { EmployeeId = p.Deputy, IsSelected = false, Reason = "deputy" });
        db.WorkflowInstanceStages.AddRange(pending, new WorkflowInstanceStage { WorkflowInstanceId = late.WorkflowInstanceId, WorkflowStageId = approval.WorkflowStageId, Status = "Pending", AssignedDate = assigned });
        db.WorkflowHistories.AddRange(
            new WorkflowHistory { WorkflowInstanceId = open.WorkflowInstanceId, ToStageId = assess.WorkflowStageId, ActionType = "Start", UserId = p.Requester, ActionDate = assigned.AddDays(-1) },
            new WorkflowHistory { WorkflowInstanceId = open.WorkflowInstanceId, FromStageId = assess.WorkflowStageId, ToStageId = approval.WorkflowStageId, ActionType = "Approve", UserId = p.Manager, ActionDate = assigned });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var services = Services(db, new PublishedDefinition("workflow", "desk.moc", "core", 1, MocFlow, "w1"), new PublishedDefinition("model", "desk.moc", "core", 1, MocModel, "m1"));
        var problems = await EntityFlowCutoverRun.ApplyAsync(services, default);

        // the column decides: mapped, kept with a report, or reported and left unchanged
        Assert.Equal(1, await CountAsync(sql, "[desk].[moc] WHERE [id] = @id AND [status] = N'pending-approval'", ("@id", agreeing)));
        Assert.Equal(1, await CountAsync(sql, "[desk].[moc] WHERE [id] = @id AND [status] = N'pending-closure'", ("@id", disagreeing)));
        Assert.Equal(1, await CountAsync(sql, "[desk].[moc] WHERE [id] = @id AND [status] = N'OnHold'", ("@id", unknown)));
        Assert.Contains(problems, x => x.Contains("disagrees", StringComparison.Ordinal));
        Assert.Contains(problems, x => x.Contains("OnHold", StringComparison.Ordinal));

        // the open approval keeps its candidates, unchanged (test 11); a disagreeing instance carries none
        Assert.Equal(1, await CountAsync(sql, "[admin].[workflow-task] WHERE [record] = @id AND [status] = N'pending-approval' AND [closed-at] IS NULL", ("@id", agreeing)));
        Assert.Equal(1, await CountAsync(sql, "[admin].[workflow-candidate] c JOIN [admin].[workflow-task] t ON t.[id] = c.[task] WHERE t.[record] = @id AND c.[employee] = @e AND c.[selected] = 1",
            ("@id", agreeing), ("@e", p.Manager)));
        Assert.Equal(1, await CountAsync(sql, "[admin].[workflow-candidate] c JOIN [admin].[workflow-task] t ON t.[id] = c.[task] WHERE t.[record] = @id AND c.[employee] = @e AND c.[selected] = 0",
            ("@id", agreeing), ("@e", p.Deputy)));
        Assert.Equal(0, await CountAsync(sql, "[admin].[workflow-task] WHERE [module] = N'desk' AND [model] = N'moc' AND [record] = @id", ("@id", disagreeing)));

        // the history: the start row keeps the initiator, the approval is carried over on its transition
        Assert.Equal(1, await CountAsync(sql, "[admin].[workflow-history] WHERE [record] = @id AND [transition] IS NULL AND ISNULL([legacy], 0) = 0 AND [employee] = @e AND [to-status] = N'pending-risk-assessment'",
            ("@id", agreeing), ("@e", p.Requester)));
        Assert.Equal(1, await CountAsync(sql, "[admin].[workflow-history] WHERE [record] = @id AND [transition] = N'assess' AND [legacy] = 1 AND [created-by] = N'cut.manager'", ("@id", agreeing)));

        // the old instances of this type are closed; another type's is left alone
        Assert.Equal(2, await CountAsync(sql, "[dbo].[WorkflowInstances] WHERE [BusinessObjectType] = N'DeskMoc' AND [Status] = N'Migrated'"));
        Assert.Equal(0, await CountAsync(sql, "[dbo].[WorkflowInstanceStages] WHERE [Status] = N'Pending' AND [WorkflowInstanceId] IN (@a, @b)", ("@a", open.WorkflowInstanceId), ("@b", late.WorkflowInstanceId)));
        Assert.Equal(1, await CountAsync(sql, "[dbo].[WorkflowInstances] WHERE [WorkflowInstanceId] = @id AND [Status] = N'Running'", ("@id", other.WorkflowInstanceId)));
        Assert.Equal(2, await CountAsync(sql, "[dbo].[WorkflowHistories] WHERE [ActionType] = N'Migrate'"));
        // run once, marked incomplete (failed) because two rows were reported, as C2 marks its cut-over
        Assert.Equal(1, await CountAsync(sql, "[admin].[schema-ledger] WHERE [module] = N'desk' AND [model] = N'moc' AND [change] = N'entity-cutover' AND [result] = N'failed'"));
    }

    [Fact]
    public async Task An_isolation_point_like_fixture_keeps_its_status_history_with_no_instance()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        var p = await SeedAsync(sql, db, ("isolation-point", IsolationModel));
        var point = await InsertAsync(sql, db, "isolation-point", "Verified");
        // the history rows point at the model row's id; the fixture has no IsolationPoint entity row
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE [dbo].[IsolationStatusHistories] NOCHECK CONSTRAINT ALL;");
        var t0 = new DateTime(2026, 3, 1, 8, 0, 0);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO [dbo].[IsolationStatusHistories] ([IsolationPointId], [FromStatus], [ToStatus], [ChangedById], [ChangedDate], [Reason]) VALUES ({0}, N'Requested', N'Isolated', {1}, {2}, N'locked'), ({0}, N'Isolated', N'Verified', {3}, {4}, NULL);",
            point, p.Manager, t0, p.Deputy, t0.AddHours(1));

        var services = Services(db, new PublishedDefinition("workflow", "desk.isolation-point", "core", 1, IsolationFlow, "w1"),
            new PublishedDefinition("model", "desk.isolation-point", "core", 1, IsolationModel, "m1"));
        var problems = await EntityFlowCutoverRun.ApplyAsync(services, default);

        Assert.Equal(1, await CountAsync(sql, "[desk].[isolation-point] WHERE [id] = @id AND [status] = N'verified'", ("@id", point)));
        Assert.Equal(1, await CountAsync(sql, "[admin].[workflow-history] WHERE [record] = @id AND [transition] = N'isolate' AND [legacy] = 1 AND [created-by] = N'cut.manager' AND [employee] = @e AND [comment] = N'locked'",
            ("@id", point), ("@e", p.Manager)));
        Assert.Equal(1, await CountAsync(sql, "[admin].[workflow-history] WHERE [record] = @id AND [transition] = N'verify' AND [legacy] = 1 AND [created-by] IS NULL AND [employee] = @e", ("@id", point), ("@e", p.Deputy)));
        Assert.Contains(problems, x => x.Contains("no user", StringComparison.Ordinal));   // the deputy has no user: counted
        Assert.Equal(0, await CountAsync(sql, "[admin].[workflow-task] WHERE [model] = N'isolation-point'"));
    }

    [Fact]
    public async Task A_second_run_changes_nothing()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        var p = await SeedAsync(sql, db, ("isolation-point", IsolationModel));
        var point = await InsertAsync(sql, db, "isolation-point", "Isolated");
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE [dbo].[IsolationStatusHistories] NOCHECK CONSTRAINT ALL;");
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO [dbo].[IsolationStatusHistories] ([IsolationPointId], [FromStatus], [ToStatus], [ChangedById], [ChangedDate], [Reason]) VALUES ({0}, N'Requested', N'Isolated', {1}, {2}, NULL);",
            point, p.Manager, new DateTime(2026, 3, 1, 8, 0, 0));
        var services = Services(db, new PublishedDefinition("workflow", "desk.isolation-point", "core", 1, IsolationFlow, "w1"),
            new PublishedDefinition("model", "desk.isolation-point", "core", 1, IsolationModel, "m1"));

        await EntityFlowCutoverRun.ApplyAsync(services, default);
        var history = await CountAsync(sql, "[admin].[workflow-history]");
        await db.Database.ExecuteSqlRawAsync("UPDATE [desk].[isolation-point] SET [status] = N'Isolated' WHERE [id] = {0};", point);   // a stored value the first run would map

        Assert.Empty(await EntityFlowCutoverRun.ApplyAsync(services, default));
        Assert.Equal(history, await CountAsync(sql, "[admin].[workflow-history]"));
        Assert.Equal(1, await CountAsync(sql, "[desk].[isolation-point] WHERE [id] = @id AND [status] = N'Isolated'", ("@id", point)));   // not run again: the ledger says it ran
        Assert.Equal(1, await CountAsync(sql, "[admin].[schema-ledger] WHERE [change] = N'entity-cutover' AND [result] = N'applied'"));
    }
}
