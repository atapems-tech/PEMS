using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.ActorResolution;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Workflow;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B10 of SCRUM-1250): approver chains. A status's <c>responsible</c> may be a list whose first entry with a holding <c>when</c> owns it; <c>kind: responsibility</c> names a
/// WorkflowActorResponsibility row (an admin changes the routing without a release), <c>kind: function</c> a named function that returns the candidates. No match skips the status, as a false
/// EntryCondition did. B2's semantics stay: candidates only, the snapshot at entry, Skipped and Failed. Fakes; synthetic slugs only.
/// </summary>
public sealed class ModelFlowActorChainTests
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
                               { "when": "record.amount > 0", "kind": "responsibility", "key": "po-manager", "skip": "approve" } ] },
            { "slug": "routing", "title": { "en": "Routing", "fa": "مسیریابی" }, "responsible": { "kind": "function", "function": "buy.route-order", "skip": "route" } },
            { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" }, "final": true } ],
          "transitions": [
            { "slug": "submit", "title": { "en": "Submit", "fa": "ارسال" }, "from": [ "draft" ], "to": "approval" },
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "approval" ], "to": "routing" },
            { "slug": "route", "title": { "en": "Route", "fa": "ارجاع" }, "from": [ "routing" ], "to": "approved" } ] }
        """;

    private static RecordType Type() => ModelRecords.Parse("buy", "order", ModelPayload);
    private static ModelFlow Flow() => ModelFlow.Parse("buy.order", Workflow)!;

    private sealed class FakeResolver : IEnterpriseActorResolver
    {
        public List<string> Keys { get; } = [];
        public Task<ActorResolutionResult> ResolveAsync(ActorResolutionRequest request, CancellationToken ct = default)
        {
            Keys.Add(request.ResponsibilityKey);
            return System.Threading.Tasks.Task.FromResult(new ActorResolutionResult { ResponsibilityKey = request.ResponsibilityKey, State = ActorResolutionStates.NoEligibleActor });
        }
        public Task<IReadOnlyList<ActorDataQualityFinding>> GetDataQualityAsync(CancellationToken ct = default) => System.Threading.Tasks.Task.FromResult<IReadOnlyList<ActorDataQualityFinding>>([]);
    }

    private sealed class Route(Func<NamedFunctionCall, NamedFunctionResult> answer) : INamedFunction
    {
        public string Name => "buy.route-order";
        public Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct) => System.Threading.Tasks.Task.FromResult(answer(call));
    }

    private static async Task<(FlowResolution Resolution, FakeResolver Resolver)> ResolveAsync(string status, decimal amount, INamedFunction? function = null)
    {
        var resolver = new FakeResolver();
        var collection = new ServiceCollection().AddSingleton<IWorkflowActorResolutionHook>(new ActorResolutionWorkflowHook(resolver));
        if (function is not null) collection.AddSingleton(function);
        var services = collection.BuildServiceProvider();
        await using var db = PemsDbContextFactory.CreateInMemory("flow-chain-" + Guid.NewGuid().ToString("N"));
        var row = new Dictionary<string, object?> { ["id"] = 8, ["title"] = "Pumps", ["amount"] = amount, ["stage"] = status };
        var entry = new ModelFlows.FlowEntry(services, db, Type(), row, ModelFlow.StatusField(Type())!, 5,
            new ActionInvocation(new Dictionary<string, string?>(), "en", ["Buy.Clerk"], "buy.clerk"));
        return (await entry.ResolveAsync(Flow().Status(status)!, default), resolver);
    }

    [Fact]
    public async Task The_first_matching_actor_entry_wins()
    {
        Assert.Equal(new[] { "po-board" }, (await ResolveAsync("approval", 2_000_000_000m)).Resolver.Keys);
        Assert.Equal(new[] { "po-manager" }, (await ResolveAsync("approval", 5_000m)).Resolver.Keys);
    }

    [Fact]
    public async Task No_match_skips_the_status_as_a_false_entryCondition_did()
    {
        var (resolution, resolver) = await ResolveAsync("approval", 0m);
        Assert.Empty(resolver.Keys);
        Assert.Equal((FlowResolutionKind.Skipped, "EntryCondition", "approve"), (resolution.Kind, resolution.SkipReason, resolution.Skip));
    }

    [Fact]
    public void An_unknown_responsibility_key_is_a_start_problem()
    {
        var root = JsonNode.Parse(Workflow)!.AsObject();
        Assert.Empty(SlugWorkflowShape.Validate(root));
        Assert.Empty(SlugWorkflowShape.UnknownResponsibilities(root, new HashSet<string> { "po-board", "po-manager" }));
        Assert.Equal("/statuses/1/responsible/0/key", Assert.Single(SlugWorkflowShape.UnknownResponsibilities(root, new HashSet<string> { "po-manager" })).Pointer);
        var keyless = Workflow.Replace("\"key\": \"po-board\", ", "", StringComparison.Ordinal);
        Assert.Equal("/statuses/1/responsible/0/key", Assert.Single(SlugWorkflowShape.Validate(JsonNode.Parse(keyless)!.AsObject())).Pointer);
    }

    [Fact]
    public async Task A_function_responsible_returns_its_candidates()
    {
        var (resolution, resolver) = await ResolveAsync("routing", 10m, new Route(_ => NamedFunctionResult.Candidates([21, 22, 21])));
        Assert.Empty(resolver.Keys);
        Assert.Equal(FlowResolutionKind.Resolved, resolution.Kind);
        Assert.Equal(new[] { (21, true), (22, true) }, resolution.Candidates.Select(c => (c.Employee, c.Selected)));

        var none = (await ResolveAsync("routing", 10m, new Route(_ => NamedFunctionResult.Candidates([])))).Resolution;
        Assert.Equal((FlowResolutionKind.Skipped, "route"), (none.Kind, none.Skip));
        Assert.Equal(FlowResolutionKind.Failed, (await ResolveAsync("routing", 10m, new Route(_ => NamedFunctionResult.Refused("No buyer.", "خریداری نیست.")))).Resolution.Kind);
        Assert.Equal(FlowResolutionKind.Failed, (await ResolveAsync("routing", 10m)).Resolution.Kind);   // not registered: fail closed
    }
}
