using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1028: the lookup labels shared by the record grid and the record aggregate (a group by a lookup field gets the label of the row it points to).</summary>
public sealed class RecordLookupsTests
{
    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    private static IReadOnlyList<DefinitionFieldError> Aggregate(string parameters) => new RecordAggregateProvider(null!).ValidateParameters(Json(parameters));

    [Fact]
    public void An_aggregate_lookup_names_a_group_field()
    {
        Assert.Empty(Aggregate("""{ "recordType": "risk", "groupBy": "categoryId", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "category", "field": "categoryId", "label": "title" } ] }"""));
        Assert.Empty(Aggregate("""{ "recordType": "risk", "groupBy": ["perspectiveId", "level"], "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "perspective", "field": "perspectiveId", "label": "code" } ] }"""));
        Assert.Contains(Aggregate("""{ "recordType": "risk", "groupBy": "level", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "category", "field": "categoryId", "label": "title" } ] }"""), e => e.Pointer == "/lookups/0");
        Assert.Contains(Aggregate("""{ "recordType": "risk", "groupBy": "categoryId", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "category", "field": "categoryId", "label": "the title" } ] }"""), e => e.Pointer == "/lookups/0");
        Assert.Contains(Aggregate("""{ "recordType": "risk", "groupBy": "categoryId", "measures": [ { "name": "n", "fn": "count" } ], "lookups": { "name": "category" } }"""), e => e.Pointer == "/lookups");
    }

    [Fact]
    public void A_grid_lookup_still_names_one_of_its_fields()
    {
        var grid = new RecordGridProvider(null!);
        Assert.Empty(grid.ValidateParameters(Json("""{ "recordType": "loan", "fields": ["code", "categoryId"], "lookups": [ { "name": "categoryName", "field": "categoryId", "label": "title" } ] }""")));
        Assert.Contains(grid.ValidateParameters(Json("""{ "recordType": "loan", "fields": ["code"], "lookups": [ { "name": "categoryName", "field": "categoryId", "label": "title" } ] }""")), e => e.Pointer == "/lookups/0");
    }

    [Theory]
    [InlineData(12, 12)]
    [InlineData(12L, 12)]
    [InlineData("15", 15)]
    [InlineData("", null)]
    [InlineData("high", null)]
    [InlineData("-3", null)]
    [InlineData(null, null)]
    [InlineData(1.5, null)]
    public void A_group_value_is_a_row_id_when_it_is_a_whole_number(object? value, int? id) => Assert.Equal(id, RecordLookups.Id(value));

    [Fact]
    public void A_whole_decimal_is_a_row_id() => Assert.Equal(7, RecordLookups.Id(7m));

    [Fact]
    public async Task No_rows_need_no_labels() => await RecordLookups.ApplyAsync(null!, null!, null!, [], """[ { "name": "x", "field": "y", "label": "z" } ]""", [], null, "en", default);
}
