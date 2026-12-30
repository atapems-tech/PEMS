using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Numbering;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: a new work request: the location and risk rules, the derived priority with its reason, the dates of the service level, the number,
/// and who may make one.
/// </summary>
public sealed class WorkRequestModelShippedTests
{
    private static readonly DateTime Now = new(2026, 1, 1, 8, 0, 0);

    private static JsonObject Flat() => ShippedDefinitions.Payload("model", "work.work-request");

    private static RecordModel Type() => ModelRecords.Parse("work", "work-request", Flat());

    private static Dictionary<string, object?> Worked(int? likelihood, int? severity, bool hse, bool emergency, string? requested)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["requested-priority"] = requested, ["is-hse-related"] = hse, ["is-emergency"] = emergency, ["risk-likelihood"] = likelihood, ["risk-severity"] = severity,
        };
        Assert.Null(RecordComputed.Apply(Type(), row, "u", Now, ShippedSettings.Of("work.settings")));
        return row;
    }

    /// <summary>The matrix, HSE at least High, emergency Critical, never below the requested one; an unknown requested priority is Medium.</summary>
    [Theory]
    [InlineData(1, 1, false, false, "Low", "Low")]
    [InlineData(2, 3, false, false, "Low", "Medium")]
    [InlineData(2, 5, false, false, "Low", "High")]
    [InlineData(4, 4, false, false, "Medium", "Critical")]
    [InlineData(1, 1, true, false, "Low", "High")]
    [InlineData(1, 1, false, true, "Low", "Critical")]
    [InlineData(1, 1, false, false, "Critical", "Critical")]
    [InlineData(null, null, false, false, "Urgent", "Critical")]   // the highest word of the form
    [InlineData(null, null, false, false, "Soon", "Medium")]
    [InlineData(null, null, false, false, null, "Medium")]
    [InlineData(null, null, false, false, " high ", "High")]
    public void The_priority_is_derived_from_the_risk_matrix_hse_and_emergency_and_never_lowered(int? l, int? s, bool hse, bool emergency, string? requested, string expected)
        => Assert.Equal(expected, Worked(l, s, hse, emergency, requested)["priority"]);

    [Theory]
    [InlineData(1, 1, 1, "Low")]
    [InlineData(2, 3, 6, "Medium")]
    [InlineData(2, 5, 10, "High")]
    [InlineData(3, 5, 15, "Critical")]
    [InlineData(null, null, null, null)]
    public void The_risk_score_and_level_are_the_product_and_its_band(int? l, int? s, int? score, string? level)
    {
        var row = Worked(l, s, false, false, "Low");
        Assert.Equal(score, row["risk-score"] is null ? null : Convert.ToInt32(row["risk-score"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(level, row["risk-level"]);
    }

    /// <summary>Hours to respond and to resolve: Critical 1/8, High 4/24, Medium 24/120, Low 72/336, from the time of the request.</summary>
    [Theory]
    [InlineData("Critical", 1, 8)]
    [InlineData("High", 4, 24)]
    [InlineData("Medium", 24, 120)]
    [InlineData("Low", 72, 336)]
    public void The_sla_dates_follow_the_final_priority_from_the_requested_time(string requested, int response, int resolution)
    {
        var row = Worked(null, null, false, false, requested);
        Assert.Equal(Now, row["requested-date"]);   // a request with no date is made now
        Assert.Equal(Now.AddHours(response), row["response-due-date"]);
        Assert.Equal(Now.AddHours(resolution), row["resolution-due-date"]);
    }

    [Fact]
    public void The_rationale_tells_how_the_priority_was_derived()
    {
        Assert.Equal("requested=Low; risk 4x5=20 \u2192 Critical; HSE \u2192 min High; Emergency \u2192 Critical; final=Critical", Worked(4, 5, true, true, "Low")["priority-rationale"]);
        Assert.Equal("requested=Urgent; final=Critical", Worked(null, null, false, false, "Urgent")["priority-rationale"]);
    }

    [Fact]
    public void The_rationale_is_written_in_the_language_of_the_user()
    {
        var before = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("fa-IR");
            Assert.Equal("درخواستی=کم؛ ریسک 4x5=20 \u2190 بحرانی؛ مرتبط با HSE \u2190 دست‌کم زیاد؛ نهایی=بحرانی", Worked(4, 5, true, false, "Low")["priority-rationale"]);
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = before; }
    }

    /// <summary>SCRUM-1350: a step of the flow works the formulas out again; what the request was given when it was made stays, also on a row of before this model.</summary>
    [Fact]
    public void The_priority_and_the_dates_of_a_made_request_never_change()
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = 5, ["priority"] = "High", ["requested-priority"] = null, ["priority-rationale"] = null, ["requested-date"] = Now.AddDays(-9), ["response-due-date"] = null,
            ["resolution-due-date"] = Now, ["risk-score"] = null, ["risk-level"] = null, ["is-emergency"] = true, ["is-hse-related"] = true, ["risk-likelihood"] = null, ["risk-severity"] = null,
        };
        Assert.Null(RecordComputed.Apply(Type(), row, "u", Now, ShippedSettings.Of("work.settings")));
        Assert.Equal(("High", null, null, Now), (row["priority"], row["priority-rationale"], row["response-due-date"], row["resolution-due-date"]));
        Assert.Null(Broken(new() { ["id"] = 5 }));   // the rules of a new request do not stop a step on an old row
    }

    private static string? Broken(Dictionary<string, object?> row)
        => RecordRules.Broken(Type().Rules!, RecordRules.Shown(row), new Dictionary<string, IReadOnlyDictionary<string, object?>>(), new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>(), Now)?.Field;

    [Fact]
    public void A_request_needs_a_location_and_both_risk_ratings_or_none()
    {
        Assert.Equal("equipment", Broken(new() { ["title"] = "x" }));
        Assert.Null(Broken(new() { ["equipment"] = 1 }));
        Assert.Null(Broken(new() { ["asset"] = 3 }));
        Assert.Null(Broken(new() { ["functional-location"] = 7 }));
        Assert.Equal("risk-likelihood", Broken(new() { ["equipment"] = 1, ["risk-likelihood"] = 3 }));
        Assert.Equal("risk-likelihood", Broken(new() { ["equipment"] = 1, ["risk-severity"] = 3 }));
        Assert.Null(Broken(new() { ["equipment"] = 1, ["risk-likelihood"] = 3, ["risk-severity"] = 2 }));
    }

    [Fact]
    public void The_ratings_the_downtime_and_the_failure_mode_are_checked_by_the_fields()
    {
        var type = Type();
        Assert.Equal((1m, 5m), (type.Field("risk-likelihood")!.Min, type.Field("risk-likelihood")!.Max));
        Assert.Equal((1m, 5m), (type.Field("risk-severity")!.Min, type.Field("risk-severity")!.Max));
        Assert.Equal(0m, type.Field("reported-downtime-hours")!.Min);
        Assert.NotNull(type.Field("failure-mode")!.MustExist);
        Assert.NotNull(type.Field("requested-by")!.MustExist);
        Assert.Equal("status", type.Field("status")!.Type);   // SCRUM-1350: a request starts in the initial status of its flow
    }

    [Fact]
    public void The_number_goes_on_from_the_stored_counter_and_is_unique()
    {
        var pattern = Type().Field("request-number")!.Numbering!;
        var parts = NumberTokens.Parse(pattern, out var error)!;
        Assert.Null(error);
        Assert.True(RecordNumbers.IsComposed(pattern));
        var counter = parts.Single(p => p.Kind == "counter");
        Assert.Equal("WorkRequest", counter.Text);   // the counter an installation already has (NumberingSequences, scope year): the sequence goes on
        Assert.Contains(Type().UniqueRules!, r => r["fields"]!.AsArray().Single()!.GetValue<string>() == "request-number");
    }

    /// <summary>SCRUM-1350: the actions ask WorkRequest.Create themselves; without "create" here the engine also asks m.work.work-request.create, which no role holds, so only an administrator could make a request.</summary>
    [Fact]
    public void A_user_with_the_create_permission_of_the_action_may_create()
    {
        var everyone = ((JsonArray)ShippedDefinitions.Payload("model", "work.work-request")["everyone"]!).Select(v => (string?)v).ToList();
        Assert.Contains("create", everyone);
        Assert.DoesNotContain("edit", everyone);
        foreach (var key in new[] { "work-request-create", "inspection-raise-work-request", "finding-raise-work-request" })
            Assert.Equal("WorkRequest.Create", (string?)ShippedDefinitions.Payload("action", key)["permission"]);
    }

    private sealed class ModelStore(PublishedDefinition model) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default) => Task.FromResult(kind == model.Kind && key == model.Key ? model : null);
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PublishedDefinition>>(kind == model.Kind ? [model] : []);
    }

    /// <summary>A user who is no administrator and holds exactly one permission; what names no permission is open.</summary>
    private sealed class Holds(string held) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(permission is null || permission == held);
    }

    /// <summary>The right is WorkRequest.Create, for any role. The permission of the action and the gate of its create step, asked as the engine asks them.</summary>
    [Theory]
    [InlineData("work-request-create", "WorkRequest.Create", true)]
    [InlineData("inspection-raise-work-request", "WorkRequest.Create", true)]
    [InlineData("finding-raise-work-request", "WorkRequest.Create", true)]
    [InlineData("work-request-create", "WorkRequest.View", false)]
    [InlineData("inspection-raise-work-request", "WorkRequest.View", false)]
    [InlineData("finding-raise-work-request", "WorkRequest.View", false)]
    public async Task Who_holds_the_create_permission_makes_a_request_and_nobody_else(string action, string held, bool may)
    {
        var access = new Holds(held);
        await using var services = new ServiceCollection().AddSingleton<IDefinitionAccess>(access).AddSingleton(new RecordModelRegistry(new ModelStore(
            new PublishedDefinition("model", "work.work-request", "core", 1, ShippedDefinitions.Payload("model", "work.work-request").ToJsonString(), "h")))).BuildServiceProvider();
        var payload = ShippedDefinitions.Payload("action", action);
        var create = payload["parameters"]!["steps"] is JsonArray steps ? (JsonObject)steps.Single(x => (string?)x!["handler"] == "record.create")!["parameters"]! : (JsonObject)payload["parameters"]!;
        Assert.Equal("work.work-request", (string?)create["model"]);

        var step = await new RecordCreateAction(services.GetRequiredService<IServiceScopeFactory>()).MayAsync(new ActionInvocation(new Dictionary<string, string?>(), "en", ["Requester"], "ali", create, null, null), default);
        Assert.True(step);   // the model asks no right of its own: the action's permission decides
        Assert.Equal(may, await access.CanOpenAsync((string?)payload["permission"], ["Requester"]));
    }

    [Fact]
    public void A_notify_target_may_be_a_department_or_a_discipline_and_nothing_else_of_that_shape()
    {
        var errors = new List<DefinitionFieldError>();
        RecordNotify.Check((JsonObject)JsonNode.Parse("""{ "kind": "notify", "to": [ { "department": "HSE" }, { "discipline": "HSE" } ] }""")!, "/e", errors);
        Assert.Empty(errors);
        foreach (var bad in new[] { """{ "kind": "notify", "to": [ { "department": "" } ] }""", """{ "kind": "notify", "to": [ { "department": 3 } ] }""", """{ "kind": "notify", "to": [ { "department": "A", "discipline": "B" } ] }""" })
        {
            errors.Clear();
            RecordNotify.Check((JsonObject)JsonNode.Parse(bad)!, "/e", errors);
            Assert.NotEmpty(errors);
        }
    }
}
