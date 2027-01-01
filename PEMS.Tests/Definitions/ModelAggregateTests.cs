using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1285 (E1-C3, slice C4 of SCRUM-1250): the aggregate data source serves the redesign as built. <c>record-aggregate</c> groups and counts the rows of a model (key <c>m.x</c>, slug fields)
/// and labels a choice group with its choice titles and a status group with the titles of the model's flow statuses, in the reader's language.
/// Each step the provider takes after the SQL read is pure and run here in its order (check, group, label, shape); the SQL read is the heavy line. An unknown name is refused at
/// every gate: the definition check, the start-up usage check and the query.
/// </summary>
public sealed class ModelAggregateTests
{
    private const string ModelPayload = """
        { "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "priority", "type": "choice", "title": { "fa": "اولویت", "en": "Priority" },
              "choices": [ { "slug": "low", "title": { "fa": "کم", "en": "Low" } }, { "slug": "high", "title": { "fa": "زیاد", "en": "High" } } ] },
            { "slug": "phase", "choices": [ { "slug": "under-review", "value": "UnderReview", "title": { "fa": "در حال بازبینی", "en": "Under review" } } ] },
            { "slug": "hours", "type": "decimal", "title": { "fa": "ساعت", "en": "Hours" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } },
            { "slug": "old-note", "type": "text", "retired": true, "title": { "fa": "یادداشت", "en": "Note" } } ] }
        """;

    private const string FlowPayload = """
        { "model": "desk.ticket", "slug": "review",
          "statuses": [
            { "slug": "open", "title": { "en": "Open", "fa": "باز" }, "initial": true },
            { "slug": "closed", "title": { "en": "Closed", "fa": "بسته" }, "final": true } ],
          "transitions": [ { "slug": "close", "title": { "en": "Close", "fa": "بستن" }, "from": [ "open" ], "to": "closed" } ] }
        """;

    private static RecordModel Ticket() => ModelRecords.Parse("desk", "ticket", ModelPayload);

    private static IReadOnlyList<DefinitionFieldError> Check(string parameters) => new RecordAggregateProvider(null!).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!);

    private static IReadOnlyList<string> Usage(string parameters)
        => RecordSchemaApplier.Usage("data-source desk.ticket-summary", (JsonObject)JsonNode.Parse(parameters)!, new Dictionary<string, RecordModel> { ["desk.ticket"] = Ticket() }).ToList();

    private sealed class Store(params PublishedDefinition[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(items.FirstOrDefault(d => d.Kind == kind && d.Key == key));
    }

    /// <summary>What <see cref="RecordAggregateProvider.QueryAsync"/> does after its SQL read: group, label the groups (<see cref="RecordLookups.ApplyAsync"/>), shape the page.</summary>
    private static async Task<List<Dictionary<string, object?>>> RunAsync(object?[][] rows, string groupBy, string lookups, string culture, params PublishedDefinition[] published)
    {
        var grouped = RecordAggregateProvider.Compute(rows, [groupBy], [new AggregateMeasure("tickets", "count", null), new AggregateMeasure("hours", "sum", 1)], []);
        using var services = new ServiceCollection().AddSingleton<IDefinitionStore>(new Store(published)).BuildServiceProvider();
        await RecordLookups.ApplyAsync(services, null!, Ticket(), grouped, lookups, [], "agent", culture, CancellationToken.None);   // a choice or status label reads no table
        var (items, total) = AggregateGroups.Shape(grouped, new GridRequest(1, 50, [new GridSort("tickets", true)], [], null));
        Assert.Equal(grouped.Count, total);
        return items.Cast<Dictionary<string, object?>>().ToList();
    }

    [Fact]
    public async Task A_text_that_names_its_choices_is_labelled_like_a_choice()
    {
        var items = await RunAsync([["UnderReview", 2m], ["UnderReview", 1m]], "phase", """[ { "name": "phaseName", "field": "phase" } ]""", "fa");
        Assert.Equal("در حال بازبینی", Assert.Single(items)["phaseName"]);
    }

    [Fact]
    public async Task A_model_aggregate_groups_by_a_choice_with_its_titles()
    {
        const string parameters = """
            { "model": "desk.ticket", "groupBy": "priority",
              "measures": [ { "name": "tickets", "fn": "count" }, { "name": "hours", "fn": "sum", "field": "hours" } ],
              "lookups": [ { "name": "priorityTitle", "field": "priority" } ] }
            """;
        Assert.Empty(Check(parameters));     // the definition check: slug names, a choice lookup needs no label
        Assert.Empty(Usage(parameters));     // the start-up check against the model: every slug is a field of desk.ticket
        Assert.Equal(("choice", "decimal"), (Ticket().Field("priority")!.Type, Ticket().Field("hours")!.Type));   // what the query reads: a choice group and a number measured

        // rows as the SQL read gives them: the group value first, then the measured values; "urgent" is a value no choice has, null a ticket without a priority
        object?[][] rows = [["high", 2m], ["low", 1m], ["high", 3m], ["high", null], ["urgent", 4m], [null, 5m]];
        var en = await RunAsync(rows, "priority", """[ { "name": "priorityTitle", "field": "priority" } ]""", "en-US");
        Assert.Equal(["high", "low", "urgent", ""], en.Select(r => (string?)r["priority"]));   // most tickets first; equal counts keep their order
        Assert.Equal([3, 1, 1, 1], en.Select(r => (int)r["tickets"]!));
        Assert.Equal(5m, en[0]["hours"]);                                                          // a missing value is skipped, not 0
        Assert.Equal(["High", "Low", "urgent", null], en.Select(r => (string?)r["priorityTitle"]));   // an unknown value shows itself, no value no title
        var fa = await RunAsync(rows, "priority", """[ { "name": "priorityTitle", "field": "priority" } ]""", "fa-IR");
        Assert.Equal(["زیاد", "کم", "urgent", null], fa.Select(r => (string?)r["priorityTitle"]));
        Assert.Equal(en.Select(r => r["tickets"]), fa.Select(r => r["tickets"]));                  // the language changes the titles only
    }

    [Fact]
    public async Task Grouping_by_status_shows_the_flow_status_title()
    {
        const string parameters = """
            { "model": "desk.ticket", "groupBy": "stage", "measures": [ { "name": "tickets", "fn": "count" } ], "lookups": [ { "name": "stageTitle", "field": "stage" } ] }
            """;
        Assert.Empty(Check(parameters));
        Assert.Empty(Usage(parameters));
        // the titles come from the model's own flow, the workflow definition keyed by the model (m.x)
        var flow = new PublishedDefinition("flow", "desk.ticket", "core", 1, FlowPayload, "h");
        Assert.Equal("باز", RecordLookups.Labelled("open", RecordLookups.StatusLabels(FlowPayload, "fa")));
        object?[][] rows = [["open", 1m], ["closed", 2m], ["open", 3m], ["gone", 4m]];
        var en = await RunAsync(rows, "stage", """[ { "name": "stageTitle", "field": "stage" } ]""", "en", flow);
        Assert.Equal([("open", "Open", 2), ("closed", "Closed", 1), ("gone", "gone", 1)], en.Select(r => ((string)r["stage"]!, (string?)r["stageTitle"], (int)r["tickets"]!)));
        var fa = await RunAsync(rows, "stage", """[ { "name": "stageTitle", "field": "stage" } ]""", "fa", flow);
        Assert.Equal(["باز", "بسته", "gone"], fa.Select(r => (string?)r["stageTitle"]));
        // no flow published yet: every status shows its slug, no group is lost
        var none = await RunAsync(rows, "stage", """[ { "name": "stageTitle", "field": "stage" } ]""", "en");
        Assert.Equal(["open", "closed", "gone"], none.Select(r => (string?)r["stageTitle"]));
    }

    [Theory]   // SCRUM-1425: an expression reads the settings row of a model as of a model
    [InlineData("desk.limits", true)]
    [InlineData("desk-limits", true)]
    [InlineData("Desk Limits", false)]
    public void An_expression_measure_names_its_settings_model(string settings, bool good)
        => Assert.Equal(good, Check($$$"""{ "model": "desk.ticket", "groupBy": "priority", "measures": [ { "name": "hours", "fn": "sum", "field": "hours" }, { "name": "part", "fn": "expr", "expr": "measures.hours / settings['full-week']", "settings": "{{{settings}}}" } ] }""").Count == 0);

    [Fact]
    public void An_unknown_slug_in_groupBy_is_refused()
    {
        // the definition check refuses what is no name or slug at all, too many groups, the same group twice, and a lookup of a field that is not grouped
        Assert.Contains(Check("""{ "model": "desk.ticket", "groupBy": "due date", "measures": [ { "name": "n", "fn": "count" } ] }"""), e => e.Pointer == "/groupBy");
        Assert.Contains(Check("""{ "model": "desk.ticket", "groupBy": ["priority", "stage", "hours"], "measures": [ { "name": "n", "fn": "count" } ] }"""), e => e.Pointer == "/groupBy");
        Assert.Contains(Check("""{ "model": "desk.ticket", "groupBy": ["priority", "priority"], "measures": [ { "name": "n", "fn": "count" } ] }"""), e => e.Pointer == "/groupBy");
        Assert.Contains(Check("""{ "model": "desk.ticket", "groupBy": "priority", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "t", "field": "stage" } ] }"""), e => e.Pointer == "/lookups/0");
        Assert.Contains(Check("""{ "model": "desk.ticket", "groupBy": "priority", "measures": [ { "name": "priority", "fn": "count" } ] }"""), e => e.Pointer == "/measures/0/name");   // a measure may not hide the group
        Assert.Contains(Check("""{ "model": "desk.ticket", "groupBy": "priority", "measures": [] }"""), e => e.Pointer == "/measures");

        // a well-formed slug that desk.ticket does not have is refused at start-up, by the usage check against the model
        Assert.Equal(["data-source desk.ticket-summary: 'urgency' is not a field of the model desk.ticket."],
            Usage("""{ "model": "desk.ticket", "groupBy": "urgency", "measures": [ { "name": "n", "fn": "count" } ] }"""));
        Assert.Equal(["data-source desk.ticket-summary: 'urgency' is not a field of the model desk.ticket."],
            Usage("""{ "model": "desk.ticket", "groupBy": ["priority", "urgency"], "measures": [ { "name": "n", "fn": "count" } ] }"""));
        Assert.Single(Usage("""{ "model": "desk.ticket", "groupBy": "old-note", "measures": [ { "name": "n", "fn": "count" } ] }"""));   // a retired field groups nothing
        Assert.Single(Usage("""{ "model": "desk.ticket", "groupBy": "isActive", "measures": [ { "name": "n", "fn": "count" } ] }"""));   // a model speaks slugs only
        Assert.Empty(Usage("""{ "model": "desk.ticket", "groupBy": "is-active", "measures": [ { "name": "n", "fn": "count" } ] }"""));  // its system slugs group
        Assert.Single(Usage("""{ "model": "desk.order", "groupBy": "priority", "measures": [ { "name": "n", "fn": "count" } ] }"""));  // a model that does not exist

        // the query refuses the same names before any SQL is built: the model has no such field
        Assert.Null(Ticket().Field("urgency"));
        Assert.Null(Ticket().Field("old-note"));
    }
}
