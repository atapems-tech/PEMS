using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B7 of SCRUM-1250), proof only: a call effect runs on the move's own services, so the PEMSDbContext a named function gets is the move's context and its EF writes join the move's
/// transaction (ModelWorkflowRuntime's MoveAsync, INamedFunction). Synthetic slugs only.
/// </summary>
public sealed class ModelFlowTransactionTests
{
    private const string Workflow = """
        { "slug": "count", "model": "count",
          "statuses": [
            { "slug": "counted", "title": { "en": "Counted", "fa": "شمرده‌شده" }, "initial": true },
            { "slug": "posted", "title": { "en": "Posted", "fa": "ثبت‌شده" }, "final": true } ],
          "transitions": [
            { "slug": "post", "title": { "en": "Post", "fa": "ثبت" }, "from": [ "counted" ], "to": "posted", "effects": [ { "kind": "call", "function": "stock.post-count" } ] } ] }
        """;

    private const string ModelPayload = """
        { "fields": [ { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private sealed class Probe : INamedFunction
    {
        public string Name => "stock.post-count";
        public PEMSDbContext? Seen { get; private set; }

        public Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        {
            Seen = call.Services.GetService<PEMSDbContext>();
            return Task.FromResult(NamedFunctionResult.Done);
        }
    }

    [Fact]
    public async Task A_call_effect_gets_the_transitions_scope()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("flow-tx-" + Guid.NewGuid().ToString("N"));
        var probe = new Probe();
        var services = new ServiceCollection().AddSingleton(db).AddSingleton<INamedFunction>(probe).BuildServiceProvider();
        var type = ModelRecords.Parse("stock", "count", ModelPayload);
        var post = ModelFlow.Parse("stock.count", Workflow)!.Transitions.Single();
        var row = new Dictionary<string, object?> { ["id"] = 3, ["stage"] = "posted" };

        Assert.Null(await ModelFlows.RunEffectAsync(services, db, type, 3, row, ModelFlow.StatusField(type)!, post, "counted", post.Effects.Single(),
            new ActionInvocation(new Dictionary<string, string?>(), "en", ["Stock.Clerk"], "stock.clerk"), default));
        Assert.Same(db, probe.Seen);   // the move's context, so SaveChanges joins its transaction
    }
}
