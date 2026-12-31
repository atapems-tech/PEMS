using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1028, SCRUM-1203, SCRUM-1204: the lookup labels shared by the record grid and the record aggregate (a group by a lookup field gets the label of the row it points to).</summary>
public sealed class RecordLookupsTests
{
    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    private static IReadOnlyList<DefinitionFieldError> Aggregate(string parameters) => new RecordAggregateProvider(null!).ValidateParameters(Json(parameters));

    [Fact]
    public void An_aggregate_lookup_names_a_group_field()
    {
        Assert.Empty(Aggregate("""{ "model": "risk", "groupBy": "categoryId", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "category", "field": "categoryId", "label": "title" } ] }"""));
        Assert.Empty(Aggregate("""{ "model": "risk", "groupBy": ["perspectiveId", "level"], "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "perspective", "field": "perspectiveId", "label": "code" } ] }"""));
        Assert.Contains(Aggregate("""{ "model": "risk", "groupBy": "level", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "category", "field": "categoryId", "label": "title" } ] }"""), e => e.Pointer == "/lookups/0");
        Assert.Contains(Aggregate("""{ "model": "risk", "groupBy": "categoryId", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "category", "field": "categoryId", "label": "the title" } ] }"""), e => e.Pointer == "/lookups/0");
        Assert.Contains(Aggregate("""{ "model": "risk", "groupBy": "categoryId", "measures": [ { "name": "n", "fn": "count" } ], "lookups": { "name": "category" } }"""), e => e.Pointer == "/lookups");
    }

    [Fact]
    public void A_grid_lookup_still_names_one_of_its_fields()
    {
        var grid = new RecordGridProvider(null!);
        Assert.Empty(grid.ValidateParameters(Json("""{ "model": "loan", "fields": ["code", "categoryId"], "lookups": [ { "name": "categoryName", "field": "categoryId", "label": "title" } ] }""")));
        Assert.Contains(grid.ValidateParameters(Json("""{ "model": "loan", "fields": ["code"], "lookups": [ { "name": "categoryName", "field": "categoryId", "label": "title" } ] }""")), e => e.Pointer == "/lookups/0");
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
    public async Task Every_group_gets_its_label_however_many_there_are()   // SCRUM-1469: the ids after the first 500 had none
    {
        var asked = new List<int>();
        var rows = await RecordLookups.InPartsAsync(Enumerable.Range(1, 1201), part =>
        {
            asked.Add(part.Length);
            return Task.FromResult(part.Select(id => new Dictionary<string, object?> { ["id"] = id }).ToList());
        });
        Assert.Equal([500, 500, 201], asked);
        Assert.Equal(Enumerable.Range(1, 1201), rows.Select(r => (int)r["id"]!));
        Assert.Empty(await RecordLookups.InPartsAsync(Array.Empty<int>(), _ => throw new InvalidOperationException("nothing to read")));
    }

    [Fact]
    public void A_link_without_a_readable_name_shows_its_number()
    {
        var rows = new List<Dictionary<string, object?>>
        {
            new() { ["vendor"] = 7, ["vendorName"] = "Pumps" }, new() { ["vendor"] = 8, ["vendorName"] = null }, new() { ["vendor"] = 9L, ["vendorName"] = " " },
            new() { ["vendor"] = null, ["vendorName"] = null },
        };
        RecordLookups.IdWhereEmpty(rows, "vendorName", "vendor");
        Assert.Equal(["Pumps", "8", "9", null], rows.Select(r => r["vendorName"]));

        IReadOnlyList<DefinitionFieldError> Checked(string orId) => new RecordGridProvider(null!).ValidateParameters(Json(
            $$"""{ "model": "shop.order", "fields": ["vendor"], "lookups": [ { "name": "vendorName", "field": "vendor", "label": "name", "orId": {{orId}} } ] }"""));
        Assert.Empty(Checked("true"));
        Assert.Contains(Checked("\"yes\""), e => e.Pointer == "/lookups/0/orId");
    }

    [Fact]
    public void A_whole_decimal_is_a_row_id() => Assert.Equal(7, RecordLookups.Id(7m));

    [Fact]
    public void A_choice_or_status_lookup_may_leave_out_its_label()   // SCRUM-1203
    {
        Assert.Empty(Aggregate("""{ "model": "risk", "groupBy": "status", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "statusName", "field": "status" } ] }"""));
        Assert.Empty(Aggregate("""{ "model": "risk", "groupBy": "criterion", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "criterionName", "field": "criterion", "label": "name" } ] }"""));
        Assert.Contains(Aggregate("""{ "model": "risk", "groupBy": "status", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "statusName", "field": "status", "label": "" } ] }"""), e => e.Pointer == "/lookups/0");
    }

    [Fact]
    public void A_shared_option_type_is_narrowed_by_the_list_name_of_its_rows()   // SCRUM-1203
    {
        Assert.Equal("efqm-criterion", RecordLookups.ListName("""{ "rows": [ { "key": "A", "values": { "list": "efqm-criterion", "code": "C1" } }, { "key": "B", "values": { "list": "efqm-criterion", "code": "C2" } } ] }"""));
        Assert.Null(RecordLookups.ListName("""{ "rows": [ { "key": "A", "values": { "code": "LOW" } } ] }"""));
        Assert.Null(RecordLookups.ListName("""{ "rows": [ { "key": "A", "values": { "list": "a", "code": "1" } }, { "key": "B", "values": { "list": "b", "code": "2" } } ] }"""));
        Assert.Null(RecordLookups.ListName(null));
    }

    [Fact]
    public void A_value_without_a_label_shows_itself()   // SCRUM-1203
    {
        var labels = new Dictionary<string, object?> { ["C4"] = "Creating sustainable value" };
        Assert.Equal("Creating sustainable value", RecordLookups.Labelled("C4", labels));
        Assert.Equal("C9", RecordLookups.Labelled("C9", labels));
        Assert.Null(RecordLookups.Labelled(null, labels));
        Assert.Null(RecordLookups.Labelled("", labels));
    }

    [Fact]
    public void An_aggregate_names_the_fields_a_page_may_filter()   // SCRUM-1204
    {
        Assert.Empty(Aggregate("""{ "model": "row", "groupBy": "level", "measures": [ { "name": "n", "fn": "count" } ], "filterable": ["assessmentId"] }"""));
        Assert.Contains(Aggregate("""{ "model": "row", "groupBy": "level", "measures": [ { "name": "n", "fn": "count" } ], "filterable": "assessmentId" }"""), e => e.Pointer == "/filterable");
        Assert.Contains(Aggregate("""{ "model": "row", "groupBy": "level", "measures": [ { "name": "n", "fn": "count" } ], "filterable": ["the id"] }"""), e => e.Pointer == "/filterable");
    }

    [Fact]
    public async Task No_rows_need_no_labels() => await RecordLookups.ApplyAsync(null!, null!, null!, [], """[ { "name": "x", "field": "y", "label": "z" } ]""", [], null, "en", default);
}
