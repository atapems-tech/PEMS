using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350 (ERP round 1, e08): a record grid sorts and filters by a lookup column whose label is a template ("{FirstName} {LastName}"), by the text the column shows; a label the reader may not see
/// is refused as before. The work order lists and the work request list sort by employee and requester again.
/// </summary>
public sealed class RecordLabelTemplatesTests
{
    private const string Person = """
        { "fields": [
            { "slug": "first", "type": "text", "title": { "fa": "نام", "en": "First" } },
            { "slug": "last", "type": "text", "title": { "fa": "نام خانوادگی", "en": "Last" } },
            { "slug": "age", "type": "number", "title": { "fa": "سن", "en": "Age" } },
            { "slug": "secret", "type": "text", "read": ["Boss"], "title": { "fa": "محرمانه", "en": "Secret" } } ] }
        """;

    private const string Job = """
        { "fields": [
            { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "worker", "type": "lookup", "target": "wq.person", "title": { "fa": "انجام‌دهنده", "en": "Worker" } } ] }
        """;

    private sealed class Store : IDefinitionStore
    {
        private static readonly PublishedDefinition Target = new("model", "wq.person", "core", 1, Person, "h");
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default) => Task.FromResult(kind == "model" && key == Target.Key ? Target : null);
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PublishedDefinition>>(kind == "model" ? [Target] : []);
    }

    private sealed class Everyone : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    private static Task<string?> SqlAsync(string label, params string[] roles)
    {
        var services = new ServiceCollection().AddSingleton<IDefinitionAccess, Everyone>().AddSingleton<IDefinitionStore, Store>().AddSingleton<RecordModelRegistry>().BuildServiceProvider();
        var lookups = new JsonArray(new JsonObject { ["name"] = "workerName", ["field"] = "worker", ["label"] = label });
        return RecordLabelTemplates.SqlAsync(services, ModelRecords.Parse("wq", "job", Job), lookups, "workerName", ["title", "worker"], roles, "en", default);
    }

    [Fact]
    public void The_text_drops_a_blank_part_with_the_text_that_joins_it()
    {
        Assert.Equal(
            "NULLIF(CONCAT(CASE WHEN LTRIM(RTRIM(a)) <> N'' THEN a ELSE N'' END, CASE WHEN LTRIM(RTRIM(b)) <> N'' THEN CONCAT(CASE WHEN LTRIM(RTRIM(a)) <> N'' THEN N' ' ELSE N'' END, b) ELSE N'' END), N'')",
            RecordLabelTemplates.Text("{a} {b}", n => n));
        // the text around the only part stays with it, and a quote of the text is doubled
        Assert.Equal("NULLIF(CASE WHEN LTRIM(RTRIM(a)) <> N'' THEN CONCAT(N'it''s (', a, N')') ELSE N'' END, N'')", RecordLabelTemplates.Text("it's ({a})", n => n));
    }

    [Fact]
    public void Only_a_template_of_the_looked_up_rows_own_values_is_named()
    {
        var lookups = JsonNode.Parse("""
            [ { "name": "employee", "field": "worker", "label": "{FirstName} {LastName}" }, { "name": "team", "field": "team", "label": "Name" },
              { "name": "position", "field": "worker", "label": "{employee-id.job-title} {name}" }, { "name": "chained", "from": "employee", "target": "organization.team", "label": "{name} {code}" } ]
            """)!.AsArray();
        Assert.Equal(("worker", "{FirstName} {LastName}"), RecordLabelTemplates.Of(lookups, "Employee", "en") is { } found ? (found.Field, found.Label) : default);
        Assert.Null(RecordLabelTemplates.Of(lookups, "team", "en"));   // one plain label: RecordLabelColumns
        Assert.Equal(("team", "Name"), RecordLabelColumns.Of(lookups, "team", "en"));
        Assert.Null(RecordLabelTemplates.Of(lookups, "position", "en"));   // a value two steps away
        Assert.Null(RecordLabelTemplates.Of(lookups, "chained", "en"));
        Assert.Null(RecordLabelTemplates.Of(lookups, "other", "en"));
    }

    [Fact]
    public async Task The_label_of_a_model_is_compared_only_when_the_reader_may_see_all_of_it()
    {
        var sql = await SqlAsync("{first} {last}");
        Assert.Contains("[first] AS [v0], [last] AS [v1]", sql, StringComparison.Ordinal);
        Assert.EndsWith("t WHERE t.[k] = [worker])", sql, StringComparison.Ordinal);

        Assert.Null(await SqlAsync("{first} {secret}", "Requester"));
        Assert.NotNull(await SqlAsync("{first} {secret}", "Boss"));
        Assert.Null(await SqlAsync("{first} {age}"));   // a number is written by the reader's format, so its text is not compared
    }

    [Theory]
    [InlineData("work-orders", "list", "employee", "work-order-list", "work.work-order")]
    [InlineData("work-orders-mine", "list", "employee", "work-order-mine", "work.work-order")]
    [InlineData("work-requests", "requests", "requestedBy", "work-request-list", "work.work-request")]
    public void The_shipped_lists_sort_and_filter_by_the_name_of_the_employee(string page, string grid, string column, string source, string model)
    {
        var shown = Objects(ShippedDefinitions.Payload("page", page)).Single(o => (string?)o["id"] == grid && o["inputs"]?["columns"] is JsonArray)["inputs"]!["columns"]!.AsArray().Single(c => (string?)c!["key"] == column)!;
        Assert.Null(shown["sortable"]);
        Assert.Null(shown["filterable"]);

        var lookups = ShippedDefinitions.Payload("data-source", source)["parameters"]!["lookups"]!.AsArray();
        var found = RecordLabelTemplates.Of(lookups, column, "fa");
        Assert.NotNull(found);
        var type = ModelRecords.Parse("work", model["work.".Length..], ShippedDefinitions.Payload("model", model).ToJsonString());
        Assert.Equal(("lookup", "organization.employee"), (type.Field(found!.Value.Field)!.Type, type.Field(found.Value.Field)!.Target));
        Assert.True(RecordLookups.UnderGrid(found.Value.Lookup));   // the column shows the name to every reader of the list, so its order tells nothing new
    }

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Objects(p.Value)).Prepend(o),
        JsonArray a => a.SelectMany(Objects),
        _ => [],
    };
}
