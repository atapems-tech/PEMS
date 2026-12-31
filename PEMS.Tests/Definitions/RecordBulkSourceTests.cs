using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1350: the source shape of <c>record.bulk</c>: one action for each row of a grid data source, each row on its own.</summary>
public sealed class RecordBulkSourceTests
{
    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;

    private const string Bulk = """
        { "source": "late-orders", "args": { "before": "param:before" }, "maxRows": 5000, "action": "order-remind", "pass": { "note": "text" }, "label": { "column": "title" },
          "result": { "fa": "انجام شد", "en": "All reminded" }, "partial": { "fa": "{done} انجام شد، {failed} نشد: {failedLabels}", "en": "{done} reminded, {failed} not: {failedLabels}" } }
        """;

    private static Dictionary<string, object?> Row(object? id, string? title) => new() { ["id"] = id, ["title"] = title };

    private static ActionInvocation Post(string json = Bulk) => new(new Dictionary<string, string?> { ["before"] = "2026-12-01", ["text"] = "soon" }, "en", ["Planner"], "sara", Obj(json));

    private static RecordBulkAction Action(List<string> calls, params Dictionary<string, object?>[] rows)
        => new(null!, (key, inner, _) => { calls.Add($"{key}:{inner.Values["id"]}:{inner.Values.GetValueOrDefault("note")}:{inner.UserName}"); return Task.FromResult(inner.Values["id"] != "7"); },
            (_, _) => Task.FromResult<(IReadOnlyList<Dictionary<string, object?>> Rows, ActionOutcome? Refused)>((rows, null)));

    [Fact]
    public async Task Each_row_of_the_source_runs_the_action_once_and_a_failing_row_is_named()
    {
        var calls = new List<string>();
        var outcome = await Action(calls, Row(3, "Pump"), Row(7, "Valve"), Row(3, "Pump"), Row(null, "None"), Row(9, null)).ExecuteAsync(Post(), default);

        Assert.True(outcome.Ok);
        Assert.Equal(["order-remind:3:soon:sara", "order-remind:7:soon:sara", "order-remind:9:soon:sara"], calls);
        Assert.Equal(("2", "1", "Valve"), (outcome.Returned!["done"], outcome.Returned["failed"], outcome.Returned["failedLabels"]));
        Assert.Equal("2 reminded, 1 not: Valve", outcome.Message!.Texts["en"]);
    }

    [Fact]
    public async Task Without_a_failing_row_the_answer_is_the_result_also_when_there_is_no_row()
    {
        var calls = new List<string>();
        Assert.Equal("All reminded", (await Action(calls, Row(3, "Pump")).ExecuteAsync(Post(), default)).Message!.Texts["en"]);
        var none = await Action(calls).ExecuteAsync(Post(), default);
        Assert.True(none.Ok);
        Assert.Equal("0", none.Returned!["done"]);
        Assert.Single(calls);
    }

    private sealed class Journal : ILoggerFactory, ILogger
    {
        public List<string> Lines { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public void AddProvider(ILoggerProvider provider) { }
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add($"{logLevel} {formatter(state, exception)} {exception?.GetType().Name}");
    }

    [Fact]
    public async Task A_row_whose_action_crashes_is_logged_and_told_in_a_plain_sentence()
    {
        var log = new Journal();   // no action executor in the services: the run of each row throws
        var scopes = new ServiceCollection().AddSingleton<ILoggerFactory>(log).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var bulk = new RecordBulkAction(scopes, null, (_, _) => Task.FromResult<(IReadOnlyList<Dictionary<string, object?>> Rows, ActionOutcome? Refused)>(([Row(12, "Pump")], null)));

        var told = (await bulk.ExecuteAsync(Post("""{ "source": "late-orders", "action": "order-remind", "label": { "column": "title" } }"""), default)).Message!.Texts;

        Assert.Equal("0 done, 1 failed: Pump: Something went wrong. Try again.", told["en"]);
        Assert.Contains("مشکلی پیش آمد", told["fa"]);
        var line = Assert.Single(log.Lines);
        Assert.StartsWith("Error The action 'order-remind' for the row '12' failed", line);
        Assert.EndsWith(nameof(InvalidOperationException), line);
    }

    [Fact]
    public async Task A_refused_read_runs_nothing()
    {
        var calls = new List<string>();
        var refused = ActionOutcome.Refused(TranslatableText.Of(("en", "Too many rows."), ("fa", "ردیف‌ها بیش از حد است.")));
        var bulk = new RecordBulkAction(null!, (key, _, _) => { calls.Add(key); return Task.FromResult(true); },
            (_, _) => Task.FromResult<(IReadOnlyList<Dictionary<string, object?>> Rows, ActionOutcome? Refused)>(([], refused)));
        Assert.Same(refused, await bulk.ExecuteAsync(Post(), default));
        Assert.Empty(calls);
    }

    [Fact]
    public void The_two_shapes_do_not_mix()
    {
        IEnumerable<string> Pointers(string json) => new RecordBulkAction(null!).ValidateParameters(Obj(json)).Select(e => e.Pointer);
        Assert.Empty(Pointers(Bulk));
        Assert.Contains("/ids", Pointers("""{ "source": "late-orders", "action": "order-remind", "ids": "ids" }"""));
        Assert.Contains("/action", Pointers("""{ "source": "late-orders" }"""));
        Assert.Contains("/maxRows", Pointers("""{ "source": "late-orders", "action": "order-remind", "maxRows": 20001 }"""));
        Assert.Contains("/label", Pointers("""{ "source": "late-orders", "action": "order-remind", "label": { "model": "shop.order", "field": "title" } }"""));
        Assert.Contains("/partial", Pointers("""{ "ids": "ids", "choose": "action", "actions": { "a": "k" }, "partial": { "fa": "ا", "en": "A" } }"""));
    }
}
