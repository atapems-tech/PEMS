using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1009: two group fields, share-of-total and ratio measures of record-aggregate; the option order of record-options; value and label of a record grid for a dependent select.</summary>
public sealed class RecordDataInputsTests
{
    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    private static IReadOnlyList<DefinitionFieldError> Aggregate(string parameters) => new RecordAggregateProvider(null!).ValidateParameters(Json(parameters));

    [Fact]
    public void GroupBy_is_one_field_or_a_list_of_two()
    {
        Assert.Empty(Aggregate("""{ "recordType": "risk-register", "groupBy": "level", "measures": [ { "name": "n", "fn": "count" } ] }"""));
        Assert.Empty(Aggregate("""{ "recordType": "risk-register", "groupBy": ["likelihood", "impact"], "measures": [ { "name": "n", "fn": "count" } ] }"""));
        Assert.Contains(Aggregate("""{ "recordType": "risk-register", "groupBy": ["a", "b", "c"], "measures": [ { "name": "n", "fn": "count" } ] }"""), e => e.Pointer == "/groupBy");
        Assert.Contains(Aggregate("""{ "recordType": "risk-register", "groupBy": ["a", "a"], "measures": [ { "name": "n", "fn": "count" } ] }"""), e => e.Pointer == "/groupBy");
        Assert.Contains(Aggregate("""{ "recordType": "risk-register", "groupBy": [], "measures": [ { "name": "n", "fn": "count" } ] }"""), e => e.Pointer == "/groupBy");
        Assert.Empty(Aggregate("""{ "recordType": "risk-register", "measures": [ { "name": "n", "fn": "count" } ] }"""));   // left out: one row of totals
    }

    [Fact]
    public void Share_and_ratio_name_earlier_plain_measures()
    {
        Assert.Empty(Aggregate("""
            { "recordType": "kpi", "groupBy": "perspective", "measures": [
              { "name": "n", "fn": "count" }, { "name": "weighted", "fn": "sum", "field": "weightedScore" }, { "name": "weights", "fn": "sum", "field": "weight" },
              { "name": "part", "fn": "share", "of": "n" }, { "name": "average", "fn": "ratio", "of": "weighted", "by": "weights" } ] }
            """));
        Assert.Contains(Aggregate("""{ "recordType": "kpi", "groupBy": "p", "measures": [ { "name": "part", "fn": "share", "of": "n" }, { "name": "n", "fn": "count" } ] }"""), e => e.Pointer == "/measures/0/of");
        Assert.Contains(Aggregate("""{ "recordType": "kpi", "groupBy": "p", "measures": [ { "name": "n", "fn": "count" }, { "name": "r", "fn": "ratio", "of": "n" } ] }"""), e => e.Pointer == "/measures/1/by");
        Assert.Contains(Aggregate("""{ "recordType": "kpi", "groupBy": "p", "measures": [ { "name": "n", "fn": "count" }, { "name": "s", "fn": "share", "of": "s" } ] }"""), e => e.Pointer == "/measures/1/of");
        Assert.Contains(Aggregate("""{ "recordType": "kpi", "groupBy": "p", "measures": [ { "name": "x", "fn": "median", "field": "v" } ] }"""), e => e.Pointer == "/measures/0/fn");
    }

    [Fact]
    public void Two_groups_keep_their_values_and_the_measures_follow()
    {
        object?[] Row(int l, int i, decimal w) => [l, i, w];
        var rows = new[] { Row(5, 4, 2m), Row(5, 4, 3m), Row(1, 2, 5m), Row(5, 3, 0m) };
        var measures = new[] { new AggregateMeasure("n", "count", null), new AggregateMeasure("w", "sum", 2) };
        var derived = new[] { new RecordAggregateProvider.DerivedMeasure("part", "share", "n", null), new RecordAggregateProvider.DerivedMeasure("avg", "ratio", "w", "n") };
        var result = RecordAggregateProvider.Compute(rows, ["likelihood", "impact"], measures, derived);

        Assert.Equal(3, result.Count);
        var cell = result.Single(r => Equals(r["likelihood"], 5) && Equals(r["impact"], 4));
        Assert.Equal(new[] { "likelihood", "impact", "n", "w", "part", "avg" }, cell.Keys.ToArray());
        Assert.Equal(2, cell["n"]);
        Assert.Equal(5m, cell["w"]);
        Assert.Equal(0.5m, cell["part"]);
        Assert.Equal(2.5m, cell["avg"]);
        var zero = result.Single(r => Equals(r["impact"], 3));
        Assert.Equal(0m, zero["avg"]);   // 0 / 1
    }

    [Fact]
    public void One_group_is_unchanged_and_a_division_by_zero_gives_null()
    {
        object?[] Row(string p, decimal? w) => [p, w];
        var rows = new[] { Row("customer", 4m), Row("customer", null), Row("finance", null) };
        var measures = new[] { new AggregateMeasure("w", "sum", 1), new AggregateMeasure("n", "count", null) };
        var derived = new[] { new RecordAggregateProvider.DerivedMeasure("perItem", "ratio", "n", "w"), new RecordAggregateProvider.DerivedMeasure("part", "share", "w", null) };
        var result = RecordAggregateProvider.Compute(rows, ["perspective"], measures, derived);

        var finance = result.Single(r => Equals(r["perspective"], "finance"));
        Assert.Null(finance["w"]);
        Assert.Null(finance["perItem"]);
        Assert.Null(finance["part"]);
        Assert.Equal(1m, result.Single(r => Equals(r["perspective"], "customer"))["part"]);
    }

    [Fact]
    public void No_group_gives_one_row_of_totals_and_a_zero_count_when_nothing_is_read()
    {
        object?[] Row(decimal? v) => [v];
        var measures = new[] { new AggregateMeasure("n", "count", null), new AggregateMeasure("value", "sum", 0) };
        var total = Assert.Single(RecordAggregateProvider.Compute(new[] { Row(2m), Row(3m), Row(null) }, Array.Empty<string>(), measures, Array.Empty<RecordAggregateProvider.DerivedMeasure>()));
        Assert.Equal(new[] { "n", "value" }, total.Keys.ToArray());
        Assert.Equal(3, total["n"]);
        Assert.Equal(5m, total["value"]);
        var none = Assert.Single(RecordAggregateProvider.Compute(Array.Empty<object?[]>(), Array.Empty<string>(), measures, Array.Empty<RecordAggregateProvider.DerivedMeasure>()));
        Assert.Equal(0, none["n"]);
        Assert.Null(none["value"]);
    }

    [Fact]
    public void GroupNames_reads_a_name_a_list_or_its_json_text()
    {
        Assert.Equal(new[] { "level" }, RecordAggregateProvider.GroupNames(JsonValue.Create("level")));
        Assert.Equal(new[] { "a", "b" }, RecordAggregateProvider.GroupNames(JsonNode.Parse("""["a","b"]""")));
        Assert.Equal(new[] { "a", "b" }, RecordAggregateProvider.GroupNames(JsonValue.Create("""["a","b"]""")));
        Assert.Empty(RecordAggregateProvider.GroupNames((JsonNode?)null));
    }

    [Fact]
    public void Options_take_an_order_field_and_a_grid_names_value_and_label()
    {
        Assert.Empty(new RecordOptionsProvider(null!).ValidateParameters(Json("""{ "recordType": "stage", "value": "code", "label": "title", "order": "sortOrder" }""")));
        Assert.Contains(new RecordOptionsProvider(null!).ValidateParameters(Json("""{ "recordType": "stage", "order": "sort order" }""")), e => e.Pointer == "/order");

        var grid = new RecordGridProvider(null!);
        Assert.Empty(grid.ValidateParameters(Json("""{ "recordType": "stage", "fields": ["code", "title", "approachId"], "value": "code", "label": "title" }""")));
        Assert.Empty(grid.ValidateParameters(Json("""{ "recordType": "stage", "fields": ["title"], "value": "id", "label": "title" }""")));
        Assert.Contains(grid.ValidateParameters(Json("""{ "recordType": "stage", "fields": ["code"], "value": "code", "label": "title" }""")), e => e.Pointer == "/label");
    }

    [Fact]
    public void An_expr_measure_works_out_an_expression_over_the_groups_values_and_earlier_measures()   // SCRUM-1209
    {
        Assert.Empty(Aggregate("""
            { "recordType": "kpi", "groupBy": "p", "measures": [ { "name": "w", "fn": "sum", "field": "weight" }, { "name": "r", "fn": "avg", "field": "rating" },
            { "name": "score", "fn": "expr", "expr": "round(measures.w * measures.r, 2)" } ] }
            """));
        Assert.Contains(Aggregate("""{ "recordType": "kpi", "groupBy": "p", "measures": [ { "name": "n", "fn": "count" }, { "name": "x", "fn": "expr" } ] }"""), e => e.Pointer == "/measures/1/expr");
        Assert.Contains(Aggregate("""{ "recordType": "kpi", "groupBy": "p", "measures": [ { "name": "n", "fn": "count" }, { "name": "x", "fn": "expr", "expr": "values.n * (" } ] }"""), e => e.Pointer == "/measures/1/expr");

        object?[] Row(string p, decimal? w, decimal? r) => [p, w, r];
        var rows = new[] { Row("a", 0.2m, 3m), Row("a", 0.1m, 3m), Row("b", null, 4m) };
        var measures = new[] { new AggregateMeasure("w", "sum", 1), new AggregateMeasure("r", "avg", 2) };
        var derived = new[] { new RecordAggregateProvider.DerivedMeasure("score", "expr", "", null, "round(measures.w * measures.r, 2)"),
            new RecordAggregateProvider.DerivedMeasure("broken", "expr", "", null, "measures.w * (") };
        var result = RecordAggregateProvider.Compute(rows, ["p"], measures, derived);

        var a = result.Single(x => Equals(x["p"], "a"));
        Assert.Equal(0.9m, a["score"]);
        Assert.Null(a["broken"]);

        var alpha = new[] { new RecordAggregateProvider.DerivedMeasure("mix", "expr", "", null, "settings.alpha / 100 * measures.w", "x-settings") };
        var settings = new Dictionary<string, IReadOnlyDictionary<string, object?>>(StringComparer.Ordinal) { ["x-settings"] = new Dictionary<string, object?> { ["alpha"] = 50m } };
        Assert.Equal(0.15m, RecordAggregateProvider.Compute(rows, ["p"], measures, alpha, settings).Single(x => Equals(x["p"], "a"))["mix"]);
        Assert.Null(RecordAggregateProvider.Compute(rows, ["p"], measures, alpha).Single(x => Equals(x["p"], "a"))["mix"]);   // no settings row: empty
    }
}
