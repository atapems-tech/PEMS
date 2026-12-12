using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.ActorResolution;
using PEMS.Application.Definitions;
using PEMS.Persistence.Workflow;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B10 of SCRUM-1250), heavy: an approver chain through the SQL path: the amount picks the responsibility, whose candidates are the snapshot of the task. The resolver is a fake
/// behind the old hook. Written now, run with the heavy tier after R17. Synthetic slugs only.
/// </summary>
public sealed class ModelFlowActorChainSqlTests
{
    private const string ModelPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "amount", "type": "decimal", "title": { "fa": "مبلغ", "en": "Amount" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const string Workflow = """
        { "slug": "order", "model": "order",
          "statuses": [
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true },
            { "slug": "approval", "title": { "en": "Approval", "fa": "تأیید" },
              "responsible": [ { "when": "record.amount > 1000000000", "kind": "responsibility", "key": "po-board", "skip": "approve" },
                               { "kind": "responsibility", "key": "po-manager", "skip": "approve" } ] },
            { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" }, "final": true } ],
          "transitions": [
            { "slug": "submit", "title": { "en": "Submit", "fa": "ارسال" }, "from": [ "draft" ], "to": "approval" },
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "approval" ], "to": "approved" } ] }
        """;

    private sealed class Resolver : IEnterpriseActorResolver
    {
        public Task<ActorResolutionResult> ResolveAsync(ActorResolutionRequest request, CancellationToken ct = default)
        {
            var employee = request.ResponsibilityKey == "po-board" ? 901 : 902;
            var r = new ActorResolutionResult { ResponsibilityKey = request.ResponsibilityKey, State = ActorResolutionStates.Resolved };
            r.Candidates.Add(new ActorCandidate(employee, "Approver", "Responsibility"));
            r.SelectedEmployeeIds.Add(employee);
            return Task.FromResult(r);
        }
        public Task<IReadOnlyList<ActorDataQualityFinding>> GetDataQualityAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ActorDataQualityFinding>>([]);
    }

    [Fact]
    public async Task Amount_above_threshold_routes_to_the_board()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        foreach (var key in new[] { "admin.workflow-history", "admin.workflow-task", "admin.workflow-candidate" })
        {
            var table = ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == key))!;
            foreach (var statement in new[] { ModelSql.EnsureSchema("admin"), ModelSql.CreateTable(table) }) await db.Database.ExecuteSqlRawAsync(statement);
        }
        foreach (var statement in new[] { ModelSql.EnsureSchema("buy"), ModelSql.CreateTable(ModelTable.Parse("buy", "order", JsonNode.Parse(ModelPayload)!.AsObject())) })
            await db.Database.ExecuteSqlRawAsync(statement);
        var services = new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("workflow", "buy.order", "core", 1, Workflow, "w1")))
            .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
            .AddSingleton<IWorkflowActorResolutionHook>(new ActorResolutionWorkflowHook(new Resolver()))
            .BuildServiceProvider();
        var type = ModelRecords.Parse("buy", "order", ModelPayload);
        var flow = ModelFlow.Parse("buy.order", Workflow)!;
        var invocation = new ActionInvocation(new Dictionary<string, string?>(), "en", ["Buy.Clerk"], "buy.clerk");

        foreach (var (amount, approver) in new[] { (2_000_000_000m, 901), (5_000m, 902) })
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["title"] = "Pumps", ["amount"] = amount };
            ModelFlows.SetInitial(flow, type, row);
            await RecordCreateAction.InsertAsync(db, type, row, "buy.clerk", default);
            Assert.Null(await ModelFlows.StartedAsync(services, db, flow, type, row, invocation, default));
            var id = Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);
            Assert.True((await ModelFlows.MoveAsync(services, type, id, "submit", null, invocation, default)).Ok);
            Assert.Equal(1, await sql.ScalarIntAsync("""
                SELECT COUNT(*) FROM [admin].[workflow-candidate] c JOIN [admin].[workflow-task] t ON t.[id] = c.[task]
                WHERE t.[record] = @id AND t.[status] = N'approval' AND t.[closed-at] IS NULL AND c.[employee] = @e AND c.[selected] = 1
                """, ("@id", id), ("@e", approver)));
        }
    }
}
