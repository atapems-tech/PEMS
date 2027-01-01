using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Application.ActorResolution;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1417: a condition that cannot be worked out is never the answer "no": the step is refused with a text, an owner is not passed over, and the log names the place and the record.</summary>
public sealed class BrokenConditionsTests
{
    private const string Broken = "1 / 0 == 1";

    private const string Workflow = """
        { "slug": "request", "model": "request",
          "statuses": [
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true },
            { "slug": "approval", "title": { "en": "Approval", "fa": "تأیید" }, "responsible": [
                { "when": "record.id > 1000", "kind": "responsibility", "key": "board", "skip": "approve" },
                { "when": "1 / 0 == 1", "kind": "responsibility", "key": "manager", "skip": "approve" } ] },
            { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" }, "final": true } ],
          "transitions": [
            { "slug": "submit", "title": { "en": "Submit", "fa": "ارسال" }, "from": [ "draft" ], "to": "approval",
              "effects": [ { "kind": "set-field", "field": "title", "value": "'x'", "when": "1 / 0 == 1" } ] },
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "approval" ], "to": "done" } ] }
        """;

    private static readonly RecordModel Type = ModelRecords.Parse("desk", "request", """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """);

    private sealed class Journal : ILoggerFactory, ILogger
    {
        public List<string> Lines { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public void AddProvider(ILoggerProvider provider) { }
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
    }

    private sealed class Direct : IActionTransaction
    {
        public Task<ActionOutcome> RunAsync(Func<Task<ActionOutcome>> body, CancellationToken ct) => body();
    }

    private sealed class Writes : IActionHandler
    {
        public int Calls;
        public string Key => "make.row";
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct) { Calls++; return Task.FromResult(ActionOutcome.Done()); }
    }

    private static ActionInvocation Invocation(JsonObject? parameters = null)
        => new(new Dictionary<string, string?> { ["id"] = "7" }, "en", ["Admin"], "desk.agent", parameters);

    private static PEMSDbContext Db() => PemsDbContextFactory.CreateInMemory("broken-" + Guid.NewGuid());

    private static void Told(Journal log, params string[] parts) => Assert.All(parts, part => Assert.Contains(part, Assert.Single(log.Lines)));

    [Fact]
    public async Task A_step_of_an_action_refuses_and_the_steps_after_it_do_not_run()
    {
        var (log, writes) = (new Journal(), new Writes());
        var services = new ServiceCollection().AddSingleton<ILoggerFactory>(log).AddSingleton<IActionHandler>(writes).BuildServiceProvider();
        var parameters = (JsonObject)JsonNode.Parse($$"""{ "steps": [ { "as": "second", "when": "{{Broken}}", "handler": "make.row" }, { "as": "third", "handler": "make.row" } ] }""")!;

        var outcome = await new StepsAction(services, new Direct()).ExecuteAsync(Invocation(parameters), default);

        Assert.False(outcome.Ok);
        Assert.Equal(BrokenConditions.Text, outcome.FormError);
        Assert.Equal(0, writes.Calls);
        Told(log, "second", Broken, "7");
    }

    [Fact]
    public async Task An_effect_of_a_flow_refuses_the_move()
    {
        var log = new Journal();
        var flow = ModelFlow.Parse("desk.request", Workflow)!;
        var submit = flow.Transitions.Single(t => t.Slug == "submit");
        await using var db = Db();

        var outcome = await ModelFlows.RunEffectAsync(new ServiceCollection().AddSingleton<ILoggerFactory>(log).BuildServiceProvider(), db, Type, 7, new Dictionary<string, object?> { ["id"] = 7, ["stage"] = "draft" },
            ModelFlow.StatusField(Type)!, submit, "draft", submit.Effects.Single(), Invocation(), default);

        Assert.Equal(BrokenConditions.Text, outcome!.FormError);
        Told(log, "submit", "desk.request", Broken, "7");
    }

    [Fact]
    public async Task An_approval_whose_owner_cannot_be_worked_out_is_not_skipped()
    {
        var log = new Journal();
        var flow = ModelFlow.Parse("desk.request", Workflow)!;
        await using var db = Db();
        var entry = new ModelFlows.FlowEntry(new ServiceCollection().AddSingleton<ILoggerFactory>(log).BuildServiceProvider(), db, Type, new Dictionary<string, object?> { ["id"] = 7, ["stage"] = "draft" },
            ModelFlow.StatusField(Type)!, 1, Invocation());

        var resolution = await entry.ResolveAsync(flow.Statuses.Single(s => s.Slug == "approval"), default);

        Assert.Equal((FlowResolutionKind.Failed, ActorResolutionStates.NoConfiguration), (resolution.Kind, resolution.State));   // Skipped until now: the approval was passed over
        Told(log, "approval", "desk.request", Broken, "7");
    }

    [Fact]
    public async Task A_notification_of_a_write_refuses_it()
    {
        var log = new Journal();
        await using var db = Db();
        var row = new Dictionary<string, object?> { ["id"] = 7, ["title"] = "Pump" };

        var outcome = await RecordNotify.SendAsync(new ServiceCollection().AddSingleton<ILoggerFactory>(log).BuildServiceProvider(), db, Type, 7, null, row,
            (JsonObject)JsonNode.Parse("""{ "kind": "notify", "to": [ { "roles": [ "Admin" ] } ], "when": "values.title > 1" }""")!, _ => "Told", Invocation(), default);

        Assert.Equal(BrokenConditions.Text, outcome!.FormError);
        Told(log, "values.title > 1", "desk.request", "7");
    }

    [Fact]
    public async Task A_posting_refuses_and_does_not_answer_with_the_text_of_another_reason()
    {
        var log = new Journal();
        await using var services = new ServiceCollection().AddSingleton<ILoggerFactory>(log).AddScoped(_ => Db()).AddSingleton(new RecordModelRegistry(new StubDefinitionStore())).BuildServiceProvider();
        var spec = (JsonObject)JsonNode.Parse("""{ "refuse": [ { "when": "1 / 0 == 1", "message": { "fa": "موجودی کافی نیست", "en": "Not enough stock" } } ], "legs": [] }""")!;

        var outcome = await new RecordPostAction(services.GetRequiredService<IServiceScopeFactory>()).ExecuteAsync(Invocation(spec), default);

        Assert.Equal(BrokenConditions.Text, outcome.FormError);
        Told(log, "posting", Broken);
    }

    [Fact]
    public void A_reminder_tells_the_broken_row_and_goes_on_with_the_others()
    {
        var reminder = new RecordReminder("late", "values.amount > 1", ["owner"], BrokenConditions.Text, BrokenConditions.Text, "/x", null);
        var rows = new[] { "text", (object)5 }.Select((amount, i) => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["id"] = i + 1, ["amount"] = amount, ["owner"] = "ali" }).ToList();
        var told = new List<object?>();

        Assert.Equal([(2, "ali")], RecordReminders.Due(reminder, rows, DateTime.Now, (fault, id) => { Assert.Equal("values.amount > 1", fault.Expression); told.Add(id); }));
        Assert.Equal(1, Assert.Single(told));
        Assert.Throws<ExpressionException>(() => RecordReminders.Due(reminder, rows, DateTime.Now));   // nobody listens: never silent
    }

    [Fact]
    public async Task A_personal_rule_is_told_and_the_next_one_runs()
    {
        var log = new Journal();
        await using var db = Db();
        var services = new ServiceCollection().AddSingleton<ILoggerFactory>(log).BuildServiceProvider();
        var none = new Dictionary<string, object?>();
        var ran = 0;
        foreach (var when in new[] { Broken, "1 == 1" })
            await RecordPersonalRules.AloneAsync(services, db, "the rule", 7, () => { if (RecordPersonalRules.Holds(when, none, none, FlowUser.Of("ali", []), none, DateTime.Now)) ran++; return Task.CompletedTask; }, default);

        Assert.Equal(1, ran);
        Told(log, "the rule", Broken, "7");
    }

    /// <summary>SCRUM-1422: an empty value is the answer "no"; a condition that cannot be worked out lets nothing be saved.</summary>
    [Theory]
    [InlineData("""{ "amount": 5 }""", "{ \"when\": \"values.amount > 9\" }", false)]
    [InlineData("{}", "{ \"when\": \"values.amount > 9\" }", false)]
    [InlineData("""{ "amount": "many" }""", "{ \"when\": \"values.amount > 9\" }", true)]
    [InlineData("""{ "amount": 0 }""", "{ \"when\": \"9 / values.amount > 1\" }", true)]
    public void A_save_rule_and_an_import_check_refuse_what_they_cannot_work_out(string values, string rule, bool refused)
    {
        var row = ((JsonObject)JsonNode.Parse(values)!).ToDictionary(v => v.Key, v => v.Value is JsonValue n && n.TryGetValue<double>(out var number) ? (object?)number : (string?)v.Value);
        var broken = RecordRules.Broken(RecordRules.Parse(new JsonArray(JsonNode.Parse(rule)))!, row, new Dictionary<string, IReadOnlyDictionary<string, object?>>(),
            new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>(), DateTime.Now);
        Assert.Equal(refused ? BrokenConditions.Text : null, broken is null ? null : RecordRules.MessageOf(broken));
        Assert.Equal(refused ? BrokenConditions.Text : null, StagedImportRuns.Refused(new JsonObject { ["refuse"] = new JsonArray(JsonNode.Parse(rule)) }, row, row));
    }

    [Fact]
    public void A_line_of_a_save_and_a_filter_of_rows_hand_the_fault_on_and_are_refused_by_their_step()
    {
        var line = new Dictionary<string, object?> { ["quantity"] = "many" };
        Assert.Throws<ExpressionException>(() => RecordLines.Work((JsonObject)JsonNode.Parse("""{ "skip": "line.quantity > 1" }""")!, line, line, DateTime.Now));
        Assert.Throws<ExpressionException>(() => RowsReadStep.Returned((JsonObject)JsonNode.Parse("""{ "counts": { "large": "row.quantity > 1" } }""")!, [line]));
        Assert.Throws<ExpressionException>(() => RecordUpserts.Removes(Invocation((JsonObject)JsonNode.Parse("""{ "remove": "1 / 0 == 1" }""")!)));
    }
}
