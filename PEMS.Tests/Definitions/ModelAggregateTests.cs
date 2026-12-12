using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1285 (E1-C3, slice C4 of SCRUM-1250): the aggregate data source serves the redesign as built. <c>record-aggregate</c> groups and counts the rows of a model (key <c>m.x</c>, slug fields)
/// and labels a choice group with its choice titles and a status group with the titles of the model's flow statuses, in the reader's language; <c>entity-aggregate</c> groups and counts the rows of
/// a registered entity. Each step the provider takes after the SQL read is pure and run here in its order (check, group, label, shape); the SQL read is the heavy line. An unknown name is refused at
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

    private static RecordType Ticket() => ModelRecords.Parse("desk", "ticket", ModelPayload);

    private static IReadOnlyList<DefinitionFieldError> Check(string parameters) => new RecordAggregateProvider(null!).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!);

    private static IReadOnlyList<string> Usage(string parameters)
        => RecordSchemaApplier.Usage("data-source desk.ticket-summary", (JsonObject)JsonNode.Parse(parameters)!, new Dictionary<string, RecordType> { ["desk.ticket"] = Ticket() }).ToList();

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
        var (items, total) = EntityAggregateProvider.Shape(grouped, new GridRequest(1, 50, [new GridSort("tickets", true)], [], null));
        Assert.Equal(grouped.Count, total);
        return items.Cast<Dictionary<string, object?>>().ToList();
    }

    [Fact]
    public async Task A_model_aggregate_groups_by_a_choice_with_its_titles()
    {
        const string parameters = """
            { "recordType": "desk.ticket", "groupBy": "priority",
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
            { "recordType": "desk.ticket", "groupBy": "stage", "measures": [ { "name": "tickets", "fn": "count" } ], "lookups": [ { "name": "stageTitle", "field": "stage" } ] }
            """;
        Assert.Empty(Check(parameters));
        Assert.Empty(Usage(parameters));
        // the titles come from the model's own flow, the workflow definition keyed by the model (m.x)
        var flow = new PublishedDefinition("workflow", "desk.ticket", "core", 1, FlowPayload, "h");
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

    [Fact]
    public void An_unknown_slug_in_groupBy_is_refused()
    {
        // the definition check refuses what is no name or slug at all, too many groups, the same group twice, and a lookup of a field that is not grouped
        Assert.Contains(Check("""{ "recordType": "desk.ticket", "groupBy": "due date", "measures": [ { "name": "n", "fn": "count" } ] }"""), e => e.Pointer == "/groupBy");
        Assert.Contains(Check("""{ "recordType": "desk.ticket", "groupBy": ["priority", "stage", "hours"], "measures": [ { "name": "n", "fn": "count" } ] }"""), e => e.Pointer == "/groupBy");
        Assert.Contains(Check("""{ "recordType": "desk.ticket", "groupBy": ["priority", "priority"], "measures": [ { "name": "n", "fn": "count" } ] }"""), e => e.Pointer == "/groupBy");
        Assert.Contains(Check("""{ "recordType": "desk.ticket", "groupBy": "priority", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "t", "field": "stage" } ] }"""), e => e.Pointer == "/lookups/0");
        Assert.Contains(Check("""{ "recordType": "desk.ticket", "groupBy": "priority", "measures": [ { "name": "priority", "fn": "count" } ] }"""), e => e.Pointer == "/measures/0/name");   // a measure may not hide the group
        Assert.Contains(Check("""{ "recordType": "desk.ticket", "groupBy": "priority", "measures": [] }"""), e => e.Pointer == "/measures");

        // a well-formed slug that desk.ticket does not have is refused at start-up, by the usage check against the model
        Assert.Equal(["data-source desk.ticket-summary: 'urgency' is not a field of the record type desk.ticket."],
            Usage("""{ "recordType": "desk.ticket", "groupBy": "urgency", "measures": [ { "name": "n", "fn": "count" } ] }"""));
        Assert.Equal(["data-source desk.ticket-summary: 'urgency' is not a field of the record type desk.ticket."],
            Usage("""{ "recordType": "desk.ticket", "groupBy": ["priority", "urgency"], "measures": [ { "name": "n", "fn": "count" } ] }"""));
        Assert.Single(Usage("""{ "recordType": "desk.ticket", "groupBy": "old-note", "measures": [ { "name": "n", "fn": "count" } ] }"""));   // a retired field groups nothing
        Assert.Single(Usage("""{ "recordType": "desk.ticket", "groupBy": "isActive", "measures": [ { "name": "n", "fn": "count" } ] }"""));   // a model speaks slugs only
        Assert.Empty(Usage("""{ "recordType": "desk.ticket", "groupBy": "is-active", "measures": [ { "name": "n", "fn": "count" } ] }"""));  // its system slugs group
        Assert.Single(Usage("""{ "recordType": "desk.order", "groupBy": "priority", "measures": [ { "name": "n", "fn": "count" } ] }"""));  // a model that does not exist

        // the query refuses the same names before any SQL is built: the model has no such field
        Assert.Null(Ticket().Field("urgency"));
        Assert.Null(Ticket().Field("old-note"));
    }

    // entity-aggregate: the rows of a registered entity, grouped by a readable property and counted

    private static EntityCatalog Catalog() => new EntityCatalog().Add<PEMS.Domain.Entities.Project>("ProjectId", e => e.Readable("ProjectName", "Status", "IsActive", "StartDate"));

    private static string[] EntityCheck(string json)
        => new EntityAggregateProvider(null!, Catalog()).ValidateParameters((JsonObject)JsonNode.Parse(json)!).Select(e => e.Pointer + " " + e.Code).ToArray();

    [Fact]
    public void An_entity_aggregate_groups_by_a_property_and_counts_its_rows()
    {
        Assert.Empty(EntityCheck("""{ "entity": "Project", "groupBy": "Status", "measures": [ { "name": "projects", "fn": "count" } ] }"""));
        Assert.Empty(EntityCheck("""{ "entity": "Project", "measures": [ { "name": "projects", "fn": "count" } ] }"""));   // no groupBy: one row of totals

        // rows as the provider reads them: the group property first; a count reads no value column
        object?[][] rows = [["Open"], ["Closed"], ["Open"], [null], ["Open"]];
        var count = new[] { new AggregateMeasure("projects", "count", null) };
        var grouped = EntityAggregateProvider.Aggregate(rows, "status", count);   // the group column is the camel name of the property
        var (items, total) = EntityAggregateProvider.Shape(grouped, new GridRequest(1, 50, [new GridSort("projects", true)], [], null));
        Assert.Equal(3, total);
        Assert.Equal([("Open", 3), ("Closed", 1), ("", 1)], items.Cast<Dictionary<string, object?>>().Select(r => ((string)r["status"]!, (int)r["projects"]!)));   // no value is one group with an empty key
        Assert.Equal(5, EntityAggregateProvider.Totals(rows, count)["projects"]);
        Assert.Equal(0, EntityAggregateProvider.Totals([], count)["projects"]);   // nothing matches: a count of 0, not an empty answer
    }

    [Fact]
    public void An_entity_aggregate_refuses_an_unknown_entity_group_or_measure()
    {
        Assert.Equal(["/entity unknown-entity"], EntityCheck("""{ "entity": "Spaceship", "groupBy": "Status", "measures": [ { "name": "n", "fn": "count" } ] }"""));
        Assert.Equal(["/groupBy not-readable"], EntityCheck("""{ "entity": "Project", "groupBy": "ClientName", "measures": [ { "name": "n", "fn": "count" } ] }"""));   // a property that is not readable
        Assert.Equal(["/groupBy not-readable"], EntityCheck("""{ "entity": "Project", "groupBy": "Colour", "measures": [ { "name": "n", "fn": "count" } ] }"""));       // no such property
        Assert.Equal(["/measures required"], EntityCheck("""{ "entity": "Project", "groupBy": "Status", "measures": [] }"""));
        Assert.Equal(["/measures/0/fn unknown-function"], EntityCheck("""{ "entity": "Project", "groupBy": "Status", "measures": [ { "name": "n", "fn": "median" } ] }"""));
        Assert.Equal(["/measures/0/name duplicate"], EntityCheck("""{ "entity": "Project", "groupBy": "Status", "measures": [ { "name": "status", "fn": "count" } ] }"""));   // would hide the group column
        Assert.Equal(["/measures/1/name duplicate"], EntityCheck("""{ "entity": "Project", "groupBy": "Status", "measures": [ { "name": "n", "fn": "count" }, { "name": "n", "fn": "count" } ] }"""));
        Assert.Equal(["/measures/0/property not-numeric"], EntityCheck("""{ "entity": "Project", "groupBy": "Status", "measures": [ { "name": "n", "fn": "sum", "property": "ProjectName" } ] }"""));
    }
}
