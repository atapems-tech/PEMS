using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1398: the inputs the record engine took over from the old engine: overlap columns, totals as rows, the kept option and the permission of a switch. Synthetic names, no database.</summary>
public class RecordEngineTwinInputsTests
{
    private static JsonObject P(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static IEnumerable<string> Pointers(IEnumerable<DefinitionFieldError> errors) => errors.Select(e => e.Pointer);

    [Fact]
    public void A_record_grid_takes_overlap_columns_over_its_fields()
    {
        static JsonObject Grid(string by) => P($$"""
            { "recordType": "shop.visit", "fields": ["owner", "starts", "ends", "status"],
              "overlaps": [ { "name": "inConflict", "by": "{{by}}", "start": "starts", "end": "ends", "except": { "status": ["cancelled"] }, "over": "all" } ] }
            """);
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(Grid("owner")));
        Assert.Equal(["/overlaps/0/by"], Pointers(new RecordGridProvider(null!).ValidateParameters(Grid("nobody"))));
    }

    [Fact]
    public void Overlap_marks_read_the_rows_by_their_slugs()
    {
        static Dictionary<string, object?> Row(int id, int day, string status = "open")
            => new() { ["id"] = id, ["visit-owner"] = 7, ["planned-start"] = $"2026-12-{day:00}T08:00:00", ["planned-end"] = $"2026-12-{day + 1:00}T12:00:00", ["status"] = status };
        List<Dictionary<string, object?>> rows = [Row(1, 1), Row(2, 2), Row(3, 9), Row(4, 9, "cancelled")];
        GridOverlaps.Mark("""[ { "name": "inConflict", "by": "visit-owner", "start": "planned-start", "end": "planned-end", "except": { "status": ["cancelled"] } } ]""", rows);
        Assert.Equal([true, true, false, false], rows.Select(r => (bool)r["inConflict"]!));
    }

    [Fact]
    public void A_record_aggregate_gives_its_totals_as_rows_without_groups_only()
    {
        const string Measures = """ "recordType": "shop.visit", "measures": [ { "name": "open", "fn": "count", "where": { "status": "open" }, "label": { "en": "Open", "fa": "باز" } } ], "measureRows": { "label": "name", "value": "count" } """;
        Assert.Empty(new RecordAggregateProvider(null!).ValidateParameters(P("{" + Measures + "}")));
        Assert.Contains("/measureRows", Pointers(new RecordAggregateProvider(null!).ValidateParameters(P("{ \"groupBy\": \"status\"," + Measures + "}"))));
    }

    [Theory]
    [InlineData("""{ "id": "param:id", "model": "shop.visit", "field": "owner", "suffix": { "en": "not eligible", "fa": "غیرمجاز" } }""", true)]
    [InlineData("""{ "id": "5", "model": "shop.visit", "field": "owner", "suffix": { "en": "not eligible", "fa": "غیرمجاز" } }""", false)]
    [InlineData("""{ "id": "param:id", "field": "owner", "suffix": { "en": "not eligible", "fa": "غیرمجاز" } }""", false)]
    public void Record_options_keep_the_value_a_stored_row_holds(string keep, bool good)
    {
        var parameters = P("""{ "recordType": "shop.person" }""");
        parameters["keepCurrent"] = JsonNode.Parse(keep);
        var errors = new RecordOptionsProvider(null!).ValidateParameters(parameters);
        Assert.Equal(good ? 0 : 1, Pointers(errors).Count(p => p == "/keepCurrent"));
    }

    [Theory]
    [InlineData(" a ,b,, A , c", "a, b, c")]
    [InlineData(null, null)]
    public void A_list_text_is_stored_clean(string? text, string? expected)
        => Assert.Equal(expected, FieldNormalize.Apply(FieldNormalize.Parse(JsonNode.Parse("""[ { "list": "," } ]""")), text));

    [Fact]
    public void An_entry_of_a_list_is_taken_by_the_value_or_the_list_of_another_row()
    {
        var other = new Dictionary<string, object?> { ["code"] = "PI", ["aliases"] = "Piping, Pipe work" };
        bool Taken(string name, params string[] entries) => RecordListUnique.Holds(other, name, "aliases", entries, ",");
        Assert.True(Taken("code", "x", "pi"));
        Assert.True(Taken("aliases", "pipe work"));
        Assert.False(Taken("aliases", "pipe"));   // a part of an entry is not the entry
        static IEnumerable<string> Errors(string rule) => Pointers(new RecordCreateAction(null!).ValidateParameters(P($$"""{ "recordType": "shop.visit", "map": { "a": "aliases" }, "unique": [ {{rule}} ] }""")));
        Assert.Empty(Errors("""{ "fields": ["aliases"], "separator": ",", "against": ["code", "aliases"] }"""));
        Assert.Equal(["/unique/0/separator"], Errors("""{ "fields": ["aliases"], "separator": "," }"""));
    }

    [Fact]
    public void A_switch_may_name_the_permission_its_row_is_found_under()
    {
        Assert.Empty(new RecordToggleAction(null!).ValidateParameters(P("""{ "recordType": "shop.visit", "permission": "Shop.Edit" }""")));
        Assert.Equal(["/permission"], Pointers(new RecordToggleAction(null!).ValidateParameters(P("""{ "recordType": "shop.visit", "permission": "edit" }"""))));
    }
}
