using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the engine parts behind the lookups of the part catalogue: a text match, a similar name, an existence without a match and a choice label from a labels column. No database.
/// </summary>
public sealed class PartCatalogueLookupsShippedTests
{
    private static JsonNode J(string json) => JsonNode.Parse(json)!;
    private static RecordModel Type(string slug) => ModelRecords.Parse("part-catalogue", slug, ShippedDefinitions.Payload("model", "part-catalogue." + slug).ToJsonString());
    private static JsonObject Source(string key) => (JsonObject)ShippedDefinitions.Payload("data-source", key);

    [Fact]
    public void Wrong_parameters_of_a_text_match_and_of_a_similar_name_are_refused()
    {
        Assert.NotEmpty(new RecordSimilarProvider(null!).ValidateParameters((JsonObject)J("""{ "model": "a.b", "field": "name", "min": 0, "other": 1 }""")));
        Assert.NotEmpty(new RecordTextMatchProvider(null!).ValidateParameters((JsonObject)J("""{ "model": "a.b", "code": "code", "name": "name", "codePattern": "(" }""")));
    }

    [Fact]
    public void An_existence_without_match_needs_a_where_and_does_not_depend_on_the_row()
    {
        Assert.True(RecordFilter.IsWhere(J("""{ "notExists": { "model": "wq.map", "where": { "owner": 3 } } }"""), requireEntry: true));
        Assert.False(RecordFilter.IsWhere(J("""{ "notExists": { "model": "wq.map" } }"""), requireEntry: true));
        Assert.False(RecordFilter.IsWhere(J("""{ "notExists": { "model": "wq.map", "match": { }, "where": { "owner": 3 } } }"""), requireEntry: true));

        var type = Type("commodity-group");
        string Param(object? value) => "@p";
        var free = WhereSql.Membership(type, (JsonObject)J("""{ "model": "wq.map", "where": { "owner": 3 } }"""), null, Param);
        Assert.NotEqual("1 = 0", free);
        Assert.Contains("@p", free);
        Assert.Equal("1 = 0", WhereSql.Membership(type, (JsonObject)J("""{ "model": "wq.map" }"""), null, Param));
        // the asked value is missing (an optional parameter was dropped): no existence, so "notExists" keeps every row
        Assert.Equal("1 = 0", WhereSql.Membership(type, (JsonObject)J("""{ "model": "wq.map", "where": { } }"""), null, Param));
    }

    [Fact]
    public void A_grid_choice_may_take_its_label_from_a_labels_column()
    {
        var provider = new RecordGridProvider(null!);
        var parameters = (JsonObject)Source("pc-form-group1")["parameters"]!;
        Assert.DoesNotContain(provider.ValidateParameters(parameters), e => e.Pointer == "/label");
        var wrong = (JsonObject)parameters.DeepClone();
        wrong["label"] = "nothing";
        Assert.Contains(provider.ValidateParameters(wrong), e => e.Pointer == "/label");
    }

    [Fact]
    public void A_typed_name_is_exact_or_similar_by_its_letters_and_digits()
    {
        Assert.Equal("SCLTD", SimilarNames.Key("S+C Ltd."));
        var existing = new[] { ("SIEMENS AG", "SIEMENSAG"), ("SIEMENS", "SIEMENS"), ("ABB", "ABB"), ("SIEMENZ", "SIEMENZ"), ("KSB", "KSB") }.Select(x => (x.Item1, x.Item2)).ToList();
        var (exact, similar) = SimilarNames.Find("Siemens", existing);
        Assert.Equal(new[] { "SIEMENS" }, exact);
        Assert.Contains("SIEMENS AG", similar);   // one form inside the other
        Assert.Contains("SIEMENZ", similar);      // an edit distance within 15 percent of the longer form
        Assert.DoesNotContain("ABB", similar);
        Assert.Equal(2, SimilarNames.Distance("KITTEN", "SITTIN"));
        Assert.Equal("ACME CO", RecordSimilarProvider.Typed("  ACME   CO "));
    }

    [Fact]
    public void The_rows_of_a_text_match_carry_the_label_and_the_status()
    {
        var matcher = new TextRowMatcher([new TextRow(1, "IR100", "ELBOW GENERIC"), new TextRow(2, "IR200", "DRUM"), new TextRow(3, "IR201", "DRUM")], @"IR\d{3,}");
        var one = RecordTextMatchProvider.Rows(matcher.Resolve("ELBOW GENERIC, 90 DEG"), "{code} - {name}");
        Assert.Single(one);
        Assert.Equal(1, one[0]["id"]);
        Assert.Equal("IR100 - ELBOW GENERIC", one[0]["label"]);
        Assert.Equal("resolved", one[0]["status"]);
        var two = RecordTextMatchProvider.Rows(matcher.Resolve("DRUM 200 L"), null);
        Assert.Equal(2, two.Count);
        Assert.All(two, r => Assert.Equal("candidate", r["status"]));
        Assert.Empty(RecordTextMatchProvider.Rows(matcher.Resolve("   "), null));
    }
}
