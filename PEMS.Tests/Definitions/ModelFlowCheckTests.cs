using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B6 of SCRUM-1250): a transition's <c>check</c> names a named function (INamedFunction) run as a check: it decides whether the step is allowed (disabled with its reason
/// otherwise), is told it is a check, and runs in the step's check, which the move runs too. Fakes in a ServiceCollection; synthetic slugs only.
/// </summary>
public sealed class ModelFlowCheckTests
{
    private const string Workflow = """
        { "slug": "permit", "model": "permit",
          "statuses": [
            { "slug": "requested", "title": { "en": "Requested", "fa": "درخواست‌شده" }, "initial": true },
            { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" }, "final": true } ],
          "transitions": [
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "requested" ], "to": "approved", "roles": [ "Permits.Approver" ],
              "check": "permits.check-approver-authority" } ] }
        """;

    private const string ModelPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private sealed class FakeCheck(Func<NamedFunctionCall, NamedFunctionResult> answer) : INamedFunction
    {
        public string Name => "permits.check-approver-authority";
        public List<NamedFunctionCall> Calls { get; } = [];

        public Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        {
            Calls.Add(call);
            return Task.FromResult(answer(call));
        }
    }

    private static IServiceProvider Services(INamedFunction? function)
    {
        var services = new ServiceCollection().AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess());
        if (function is not null) services.AddSingleton(function);
        return services.BuildServiceProvider();
    }

    private static Task<FlowCheck> CheckAsync(IServiceProvider services)
        => ModelFlows.CheckAsync(services, ModelRecords.Parse("permits", "permit", ModelPayload), ModelFlow.Parse("permits.permit", Workflow)!.Transitions.Single(),
            new Dictionary<string, object?> { ["id"] = 12, ["title"] = "Hot work", ["stage"] = "requested" }, ["Permits.Approver"], "pmt.approver", default);

    private static string? En(FlowCheck check) => check.Reason?.Resolve(CultureInfo.GetCultureInfo("en"));

    [Fact]
    public async Task A_refusing_check_disables_the_step_with_its_reason()
    {
        var check = await CheckAsync(Services(new FakeCheck(_ => NamedFunctionResult.Refused("The approver's authority is too low.", "اختیار تأییدکننده کافی نیست."))));
        Assert.Equal((false, true, "The approver's authority is too low."), (check.Allowed, check.Offered, En(check)));
        Assert.Equal("اختیار تأییدکننده کافی نیست.", check.Reason!.Resolve(CultureInfo.GetCultureInfo("fa")));
    }

    [Fact]
    public async Task A_passing_check_allows_it()
        => Assert.True((await CheckAsync(Services(new FakeCheck(_ => NamedFunctionResult.Done)))).Allowed);

    [Fact]
    public async Task An_unregistered_check_is_not_set_up()
    {
        var check = await CheckAsync(Services(null));
        Assert.Equal((false, "The workflow is not set up."), (check.Allowed, En(check)));
    }

    [Fact]
    public async Task A_check_that_throws_refuses_with_the_generic_reason()
    {
        var check = await CheckAsync(Services(new FakeCheck(_ => throw new InvalidOperationException("boom"))));
        Assert.Equal((false, true, "The step was refused."), (check.Allowed, check.Offered, En(check)));
    }

    [Fact]
    public async Task The_check_is_told_it_is_a_check()
    {
        var function = new FakeCheck(_ => NamedFunctionResult.Done);
        await CheckAsync(Services(function));
        var call = Assert.Single(function.Calls);
        Assert.Equal((true, "permits.permit", 12, "approve", "requested", "approved", "pmt.approver"),
            (call.Check, call.Model, call.RecordId, call.Transition, call.FromStatus, call.ToStatus, call.UserName));
        Assert.False(new NamedFunctionCall("m.x", 1, new Dictionary<string, object?>(), "t", null, "s", null, [], Services(null)).Check);   // a call effect is no check
    }

    [Theory]
    [InlineData("\"Permits.Check\"")]
    [InlineData("\"permits..check\"")]
    [InlineData("7")]
    public void check_name_must_match_the_function_pattern(string value)
    {
        var errors = SlugWorkflowShape.Validate(JsonNode.Parse(Workflow.Replace("\"permits.check-approver-authority\"", value, StringComparison.Ordinal))!.AsObject());
        Assert.Equal("/transitions/0/check", Assert.Single(errors).Pointer);
        Assert.Empty(SlugWorkflowShape.Validate(JsonNode.Parse(Workflow)!.AsObject()));
    }
}
