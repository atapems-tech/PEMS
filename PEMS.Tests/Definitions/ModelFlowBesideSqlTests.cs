using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1399: a flow beside a record, on a real SQL Server: of two requests that start it on one record at the same moment only one does (<see cref="FlowPlace.HoldAsync"/>); once it ended it starts again.</summary>
public sealed class ModelFlowBesideSqlTests
{
    private const string ModelPayload = """{ "fields": [ { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } } ] }""";

    private const string Review = """
        { "slug": "order-review", "of": "buy.order",
          "statuses": [
            { "slug": "review", "title": { "en": "Review", "fa": "بررسی" }, "initial": true },
            { "slug": "completed", "title": { "en": "Completed", "fa": "تکمیل‌شده" }, "final": true } ],
          "transitions": [ { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "review" ], "to": "completed", "action": "Approve", "roles": [ "Buy.Clerk" ] } ] }
        """;

    private static readonly ActionInvocation Clerk = new(new Dictionary<string, string?>(), "en", ["Buy.Clerk"], "buy.clerk");
    private static readonly RecordType Order = ModelRecords.Parse("buy", "order", ModelPayload);
    private static readonly RecordType Beside = Order with { Beside = "buy.order-review" };

    private static ServiceProvider Services(PEMSDbContext db) => new ServiceCollection()
        .AddSingleton(db)
        .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("workflow", "buy.order-review", "core", 1, Review, "w1")))
        .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
        .AddSingleton(sp => new RecordTypeRegistry(sp.GetRequiredService<IDefinitionStore>()))
        .BuildServiceProvider();

    private static async Task<ActionOutcome?> StartAsync(DisposableSqlDatabase sql, int id)
    {
        await using var db = sql.NewContext();
        return await ModelFlows.StartBesideAsync(Services(db), Beside, id, Clerk, default);
    }

    private static async Task MakeTablesAsync(PEMSDbContext db, string model, string payload)
    {
        await db.Database.ExecuteSqlRawAsync(ModelSql.EnsureSchema("admin"));
        foreach (var key in new[] { "admin.workflow-history", "admin.workflow-task", "admin.workflow-candidate", "admin.workflow-vote" })
            await db.Database.ExecuteSqlRawAsync(ModelSql.CreateTable(ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == key))!));
        foreach (var statement in new[] { ModelSql.EnsureSchema("buy"), ModelSql.CreateTable(ModelTable.Parse("buy", model, JsonNode.Parse(payload)!.AsObject())) })
            await db.Database.ExecuteSqlRawAsync(statement);
    }

    [Fact]
    public async Task Of_two_starts_at_the_same_moment_one_runs_and_after_its_end_the_flow_starts_again()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        await MakeTablesAsync(db, "order", ModelPayload);
        var services = Services(db);

        for (var i = 1; i <= 10; i++)
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["title"] = "Pumps " + i };
            Assert.Null(await RecordWrites.CreateAsync(services, db, Order, row, "buy.clerk", ["Buy.Clerk"], null, default));
            var id = Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);

            var answers = await Task.WhenAll(Task.Run(() => StartAsync(sql, id)), Task.Run(() => StartAsync(sql, id)));

            Assert.Single(answers, a => a is null);
            Assert.False(Assert.Single(answers, a => a is not null)!.Ok);
            Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[workflow-task] WHERE [record] = @id AND [closed-at] IS NULL;", ("@id", id)));
            Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[workflow-history] WHERE [record] = @id;", ("@id", id)));

            Assert.True((await ModelFlows.MoveAsync(services, Beside, id, "approve", null, Clerk, default)).Ok);
            Assert.Null(await StartAsync(sql, id));
        }
    }

    // ---- a step of the record that belongs to the approval beside it

    private const string BillPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "state", "type": "status", "title": { "fa": "وضعیت", "en": "Status" } } ] }
        """;

    private const string BillFlow = """
        { "slug": "bill", "model": "bill",
          "statuses": [
            { "slug": "checking", "title": { "en": "Checking", "fa": "در بررسی" }, "initial": true },
            { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" } },
            { "slug": "paid", "title": { "en": "Paid", "fa": "پرداخت‌شده" }, "final": true } ],
          "transitions": [
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "checking" ], "to": "approved", "beside": { "flow": "buy.bill-review", "status": [ "completed" ] } },
            { "slug": "pay", "title": { "en": "Pay", "fa": "پرداخت" }, "from": [ "approved" ], "to": "paid" } ] }
        """;

    private static readonly RecordType Bill = ModelRecords.Parse("buy", "bill", BillPayload);
    private static readonly RecordType BillReview = Bill with { Beside = "buy.bill-review" };

    private static ServiceProvider BillServices(PEMSDbContext db) => new ServiceCollection()
        .AddSingleton(db)
        .AddSingleton<IDefinitionStore>(new StubDefinitionStore(
            new PublishedDefinition("model", "buy.bill", "core", 1, BillPayload, "m1"),
            new PublishedDefinition("workflow", "buy.bill", "core", 1, BillFlow, "w1"),
            new PublishedDefinition("workflow", "buy.bill-review", "core", 1, Review.Replace("order-review", "bill-review").Replace("buy.order", "buy.bill"), "w2")))
        .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
        .AddSingleton(sp => new RecordTypeRegistry(sp.GetRequiredService<IDefinitionStore>()))
        .AddSingleton<IActionHandler>(sp => new WorkflowTransitionAction(sp.GetRequiredService<IServiceScopeFactory>()))
        .BuildServiceProvider();

    private static ActionInvocation Call(string parameters, params (string Name, string Value)[] values)
        => Clerk with { Parameters = JsonNode.Parse(parameters)!.AsObject(), Values = values.ToDictionary(v => v.Name, v => (string?)v.Value) };

    /// <summary>SCRUM-1399: while the approval runs, the record's own step is refused by the step of an action, the board, a bulk action, a timer and the engine itself, and the screen says why.</summary>
    [Fact]
    public async Task A_step_that_belongs_to_the_approval_is_refused_on_every_path_and_two_steps_of_an_action_are_one_transaction()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        await MakeTablesAsync(db, "bill", BillPayload);
        var services = BillServices(db);
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["title"] = "Pump" };
        Assert.Null(await RecordWrites.CreateAsync(services, db, Bill, row, "buy.clerk", ["Buy.Clerk"], null, default));
        var id = Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);
        var record = id.ToString(CultureInfo.InvariantCulture);
        Task<int> InStateAsync(string state) => sql.ScalarIntAsync("SELECT COUNT(*) FROM [buy].[bill] WHERE [id] = @id AND [state] = @state;", ("@id", id), ("@state", state));
        Task<int> ReviewAtAsync(string status)
            => sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[workflow-task] WHERE [record] = @id AND [model] = N'bill-review' AND [status] = @status AND [closed-at] IS NULL;", ("@id", id), ("@status", status));

        const string bill = """{ "recordType": "buy.bill" }""";
        var step = new WorkflowTransitionAction(scopes);
        var bulk = new RecordBulkAction(scopes, async (_, call, ct) => (await step.ExecuteAsync(call with { Parameters = JsonNode.Parse(bill)!.AsObject() }, ct)).Ok);
        var paths = new Dictionary<string, Func<Task<bool>>>
        {
            ["the engine"] = async () => (await ModelFlows.MoveAsync(services, Bill, id, "approve", null, Clerk, default)).Ok,
            ["the step of an action"] = async () => (await step.ExecuteAsync(Call(bill, ("id", record), ("transition", "approve")), default)).Ok,
            ["a board"] = async () => (await ModelViews.WorkflowMoveAsync(services, Bill, Call(bill, ("id", record), ("to", "approved")), default)).Ok,
            ["a bulk action"] = async () =>
            {
                await bulk.ExecuteAsync(Call("""{ "ids": "ids", "choose": "do", "actions": { "go": "bill-approve" }, "pass": { "transition": "step" } }""", ("ids", record), ("do", "go"), ("step", "approve")), default);
                return await InStateAsync("approved") > 0;
            },
            ["a timer"] = async () => (await ModelFlows.TakeAsSystemAsync(services, Bill, id, "approve", default)).Ok,
        };
        async Task RefusedOnEveryPathAsync()
        {
            foreach (var (path, take) in paths) Assert.False(await take(), path);
            Assert.Equal(1, await InStateAsync("checking"));
        }

        await RefusedOnEveryPathAsync();   // not started: the approval is missing
        Assert.Null(await ModelFlows.StartBesideAsync(services, BillReview, id, Clerk, default));
        await RefusedOnEveryPathAsync();   // it runs
        var approve = ModelFlow.Parse("buy.bill", BillFlow)!.Transitions.Single(t => t.Slug == "approve");
        var check = await ModelFlows.CheckAsync(services, Bill, approve, (await RecordFields.RowAsync(db, Bill, id, default))!, Clerk.Roles, Clerk.UserName, default);
        Assert.Equal((false, true), (check.Allowed, check.Offered));
        Assert.Contains("Review", check.Reason!.Resolve(CultureInfo.GetCultureInfo("en")));

        // the approval is given in the first step, the second step is refused: nothing of the first is left
        var action = new StepsAction(services, new EfActionTransaction(scopes));
        string Both(string second) => $$"""
            { "steps": [
              { "handler": "workflow.transition", "parameters": { "recordType": "buy.bill", "flow": "buy.bill-review" }, "values": { "id": "field:id", "transition": "literal:approve" } },
              { "handler": "workflow.transition", "parameters": { "recordType": "buy.bill" }, "values": { "id": "field:id", "transition": "literal:{{second}}" } } ] }
            """;
        Assert.False((await action.ExecuteAsync(Call(Both("pay"), ("id", record)), default)).Ok);
        Assert.Equal((1, 0), (await ReviewAtAsync("review"), await ReviewAtAsync("completed")));
        Assert.Equal(1, await InStateAsync("checking"));

        Assert.True((await action.ExecuteAsync(Call(Both("approve"), ("id", record)), default)).Ok);
        Assert.Equal(1, await InStateAsync("approved"));
    }
}
