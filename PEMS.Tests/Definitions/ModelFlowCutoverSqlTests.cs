using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Workflow;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.WorkflowPlatform.Entities;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1303 (redesign C2), heavy: the cut-over through <see cref="SqlCutoverTarget"/> on a throwaway SQL Server database (the WorkflowPlatform tables of the migrations, the model table, the
/// [admin] history, task, candidate and ledger tables). A maturity-like record workflow with one completed and one never-started record. Written now, run with the heavy tier after R17.
/// Synthetic slugs only.
/// </summary>
public sealed class ModelFlowCutoverSqlTests
{
    private const string OldJson = """
        { "module": "Desk", "context": "Assessment", "name": "Desk assessment approval",
          "stages": [ { "key": "owner-approval", "name": "Process owner approval", "order": 1, "responsibleRole": "Desk.Owner" } ],
          "transitions": [ { "to": "owner-approval", "action": "Start" }, { "from": "owner-approval", "action": "Approve" }, { "from": "owner-approval", "action": "Reject" } ] }
        """;

    private const string FlowJson = """
        { "slug": "assessment", "model": "assessment",
          "legacy": { "workflow": "desk-assessment-approval", "recordType": "desk-assessment", "stages": { "owner-approval": "owner-approval" },
                      "completed": "approved", "rejected": "rejected", "returned": "draft", "cancelled": "draft" },
          "statuses": [
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true },
            { "slug": "owner-approval", "title": { "en": "Process owner approval", "fa": "تأیید مالک فرایند" } },
            { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" }, "final": true },
            { "slug": "rejected", "title": { "en": "Rejected", "fa": "ردشده" }, "final": true } ],
          "transitions": [
            { "slug": "submit", "title": { "en": "Submit", "fa": "ارسال" }, "from": [ "draft" ], "to": "owner-approval", "start": true },
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "owner-approval" ], "to": "approved", "roles": [ "Desk.Owner" ] },
            { "slug": "reject", "title": { "en": "Reject", "fa": "رد" }, "from": [ "owner-approval" ], "to": "rejected", "roles": [ "Desk.Owner" ] } ] }
        """;

    private const string ModelPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private static readonly RecordType Type = ModelRecords.Parse("desk", "assessment", ModelPayload);
    private static readonly ModelFlow Flow = ModelFlow.Parse("desk.assessment", FlowJson)!;
    private static readonly CutoverLegacy Legacy = CutoverLegacy.Of(JsonNode.Parse(FlowJson))!;
    private static readonly ShippedWorkflow Old = ShippedWorkflow.Parse(OldJson).Workflow!;

    private sealed record World(IServiceProvider Services, int Completed, int NeverStarted, int Owner);

    private static async Task<World> SeedAsync(DisposableSqlDatabase sql, PEMSDbContext db)
    {
        var dept = new Department { Code = "CUT", Name = "Cut-over test" };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        var owner = new Employee { FirstName = "Omid", LastName = "Owner", DepartmentId = dept.DepartmentId, DisciplineId = 1 };
        db.Employees.Add(owner);
        await db.SaveChangesAsync();
        db.Users.Add(new ApplicationUser { UserName = "cut.owner", NormalizedUserName = "CUT.OWNER", EmployeeId = owner.EmployeeId, FullName = "Omid Owner" });

        foreach (var key in new[] { "admin.workflow-history", "admin.workflow-task", "admin.workflow-candidate", "admin.schema-ledger" })
        {
            var table = ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == key))!;
            if (await sql.ScalarIntAsync("SELECT COUNT(*) FROM sys.tables WHERE [name] = @n AND SCHEMA_NAME([schema_id]) = N'admin'", ("@n", key["admin.".Length..])) == 0)
                foreach (var statement in new[] { ModelSql.EnsureSchema("admin"), ModelSql.CreateTable(table) }) await db.Database.ExecuteSqlRawAsync(statement);
        }
        foreach (var statement in new[] { ModelSql.EnsureSchema("desk"), ModelSql.CreateTable(ModelTable.Parse("desk", "assessment", JsonNode.Parse(ModelPayload)!.AsObject())) })
            await db.Database.ExecuteSqlRawAsync(statement);
        async Task<int> RowAsync(string title, string? stored)
            => (await db.Database.SqlQueryRaw<int>("INSERT INTO [desk].[assessment] ([title], [stage], [created-by]) OUTPUT INSERTED.[id] AS [Value] VALUES ({0}, {1}, N'cut.owner');",
                title, (object?)stored ?? DBNull.Value).ToListAsync()).Single();
        var completed = await RowAsync("Assessed", "completed");
        var neverStarted = await RowAsync("Not started", null);

        // the old workflow: a seeder-made stage (no business status), one completed instance with its history
        var def = new WorkflowDefinition { Name = "Desk assessment approval", Category = "Assessment", Module = "Desk" };
        db.WorkflowDefinitions.Add(def);
        await db.SaveChangesAsync();
        var version = new WorkflowVersion { WorkflowDefinitionId = def.WorkflowDefinitionId, VersionNumber = 1, Status = "Published" };
        db.WorkflowVersions.Add(version);
        await db.SaveChangesAsync();
        var stage = new WorkflowStage { WorkflowVersionId = version.WorkflowVersionId, Name = "Process owner approval", StageOrder = 1, ResponsibleRole = "Desk.Owner" };
        db.WorkflowStages.Add(stage);
        await db.SaveChangesAsync();
        var instance = new WorkflowInstance
        {
            WorkflowVersionId = version.WorkflowVersionId, Module = "Desk", BusinessObjectType = "desk-assessment", BusinessObjectId = completed, Status = "Completed",
            InitiatedById = owner.EmployeeId, StartDate = new DateTime(2026, 5, 1, 9, 0, 0),
        };
        db.WorkflowInstances.Add(instance);
        await db.SaveChangesAsync();
        db.WorkflowHistories.AddRange(
            new WorkflowHistory { WorkflowInstanceId = instance.WorkflowInstanceId, ToStageId = stage.WorkflowStageId, ActionType = "Start", UserId = owner.EmployeeId, ActionDate = new DateTime(2026, 5, 1, 9, 0, 0) },
            new WorkflowHistory { WorkflowInstanceId = instance.WorkflowInstanceId, FromStageId = stage.WorkflowStageId, ActionType = "Approve", UserId = owner.EmployeeId, Role = "Desk.Owner", Comment = "fine",
                ActionDate = new DateTime(2026, 5, 2, 9, 0, 0) });
        await db.SaveChangesAsync();

        var services = new ServiceCollection().AddSingleton(db).AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess()).BuildServiceProvider();
        return new World(services, completed, neverStarted, owner.EmployeeId);
    }

    private static async Task<CutoverReport> CutOverAsync(PEMSDbContext db, World w)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var report = await ModelFlowCutover.RunAsync(db, Type, Flow, Legacy, Old, new SqlCutoverTarget(w.Services, db, Type, Flow, Legacy), default);
        await tx.CommitAsync();
        return report;
    }

    [Fact]
    public async Task Maturity_like_fixture_history_shows_in_the_model_detail_after_cut_over()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        var w = await SeedAsync(sql, db);

        var report = await CutOverAsync(db, w);

        Assert.True(report.Complete);
        var history = await ModelFlows.HistoryAsync(db, Type, w.Completed, default);   // newest first
        Assert.Equal(2, history.Count);
        Assert.Equal("approve|owner-approval|approved|fine|cut.owner", string.Join("|", new[] { "transition", "from-status", "to-status", "comment", "created-by" }.Select(k => history[0][k])));
        Assert.Null(history[1]["transition"]);   // the start row, which keeps the initiator
        Assert.Equal("owner-approval", history[1]["to-status"]);
        Assert.Equal(w.Owner, Convert.ToInt32(history[1]["employee"], CultureInfo.InvariantCulture));
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[schema-ledger] WHERE [module] = N'desk' AND [model] = N'assessment' AND [change] = N'flow-cut-over' AND [result] = N'applied'"));

        Assert.True((await CutOverAsync(db, w)).AlreadyDone);   // the ledger row: a second start changes nothing
        Assert.Equal(2, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[workflow-history] WHERE [module] = N'desk' AND [model] = N'assessment'"));

        // SCRUM-1384: a long history is read to its start, so the stages a record went through first stay done
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO [admin].[workflow-history] ([module], [model], [record], [transition], [to-status])
            SELECT TOP (150) N'desk', N'assessment', {0}, N'note', N'approved' FROM sys.all_objects;
            """, w.Completed);
        Assert.Equal(152, (await ModelFlows.HistoryAsync(db, Type, w.Completed, default)).Count);
    }

    [Fact]
    public async Task No_row_is_left_in_a_value_the_flow_does_not_know()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        var w = await SeedAsync(sql, db);

        await CutOverAsync(db, w);

        var values = await sql.QueryAsync("SELECT [stage] FROM [desk].[assessment] ORDER BY [id]", r => r.IsDBNull(0) ? null : r.GetString(0));
        Assert.Equal(new[] { "approved", "draft" }, values);   // completed by its instance; never started: the initial status, written
        Assert.All(values, v => Assert.NotNull(Flow.Status(v)));
    }
}
