using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, item master): light spec tests over the shipped definitions in place of the deleted lookup service of the part catalogue and over the generic parts they
/// use (record-text-match, record-similar, an existence without match, a grid choice label from a labels column). No database.
/// </summary>
public sealed class PartCatalogueLookupsShippedTests
{
    private static JsonNode J(string json) => JsonNode.Parse(json)!;
    private static RecordType Type(string slug) => ModelRecords.Parse("part-catalogue", slug, ShippedDefinitions.Payload("model", "part-catalogue." + slug).ToJsonString());
    private static JsonObject Source(string key) => (JsonObject)ShippedDefinitions.Payload("data-source", key);

    [Theory]
    [InlineData("technical-class")]
    [InlineData("manufacturer")]
    [InlineData("commodity-group")]
    [InlineData("section-group")]
    [InlineData("group-child")]
    public void The_reference_models_parse_with_their_table(string slug)
        => Assert.NotEmpty(Type(slug).Fields);

    [Fact]
    public void The_lookup_service_its_contract_and_the_class_matcher_are_gone()
    {
        var web = typeof(EngineRegistrations).Assembly;
        var application = typeof(PEMS.Application.Interfaces.IPartCatalogueService).Assembly;
        Assert.Null(web.GetType("PEMS.Web.Functions.PartCatalogue.PartCatalogueLookupService"));
        Assert.Null(application.GetType("PEMS.Application.Interfaces.IPartCatalogueLookupService"));
        Assert.Null(application.GetType("PEMS.Application.PartCatalogue.TechnicalClassMatcher"));
    }

    [Fact]
    public void The_form_sources_read_the_models_and_no_source_calls_a_lookup_operation()
    {
        Assert.Equal("record-text-match", Source("pc-class-suggestions")["provider"]!.GetValue<string>());
        Assert.Equal("record-similar", Source("pc-manufacturer-matches")["provider"]!.GetValue<string>());
        foreach (var key in new[] { "pc-form-group1", "pc-form-group2" }) Assert.Equal("record", Source(key)["provider"]!.GetValue<string>());
        foreach (var key in new[] { "pc-form-group1-opts", "pc-form-group2-opts" }) Assert.Equal("record-options", Source(key)["provider"]!.GetValue<string>());
        var module = File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "module", "core", "part-catalogue.json"));
        Assert.DoesNotContain("\"PartCatalogueLookup\"", module);
        Assert.DoesNotContain("\"action\": \"Group1\"", module);
        Assert.DoesNotContain("\"action\": \"CommodityGroups\"", module);
    }

    [Fact]
    public void The_shipped_parameters_of_the_two_new_providers_are_accepted()
    {
        Assert.Empty(new RecordTextMatchProvider(null!).ValidateParameters((JsonObject)Source("pc-class-suggestions")["parameters"]!));
        Assert.Empty(new RecordSimilarProvider(null!).ValidateParameters((JsonObject)Source("pc-manufacturer-matches")["parameters"]!));
        Assert.NotEmpty(new RecordSimilarProvider(null!).ValidateParameters((JsonObject)J("""{ "recordType": "a.b", "field": "name", "min": 0, "other": 1 }""")));
        Assert.NotEmpty(new RecordTextMatchProvider(null!).ValidateParameters((JsonObject)J("""{ "recordType": "a.b", "code": "code", "name": "name", "codePattern": "(" }""")));
    }

    [Fact]
    public void A_group_list_is_narrowed_by_its_map_only_while_the_map_has_a_row_for_the_parent()
    {
        var where = Source("pc-form-group1")["parameters"]!["where"]!;
        Assert.True(RecordFilter.IsWhere(where, requireEntry: true));
        var or = where["$or"]!.AsArray();
        Assert.Equal("id", or[0]!["exists"]!["match"]!["commodity-group"]!.GetValue<string>());
        Assert.Null(or[1]!["notExists"]!["match"]);
        Assert.Equal("param:sectionId?", or[1]!["notExists"]!["where"]!["section"]!.GetValue<string>());
        var second = Source("pc-form-group2")["parameters"]!["where"]!["$or"]!.AsArray();
        Assert.Equal("id", second[0]!["exists"]!["match"]!["child-group"]!.GetValue<string>());
        Assert.Equal("param:group1Id?", second[1]!["notExists"]!["where"]!["parent-group"]!.GetValue<string>());
    }

    [Fact]
    public void An_existence_without_match_needs_a_where_and_does_not_depend_on_the_row()
    {
        Assert.True(RecordFilter.IsWhere(J("""{ "notExists": { "model": "wq.map", "where": { "owner": 3 } } }"""), requireEntry: true));
        Assert.False(RecordFilter.IsWhere(J("""{ "notExists": { "model": "wq.map" } }"""), requireEntry: true));
        Assert.False(RecordFilter.IsWhere(J("""{ "notExists": { "model": "wq.map", "match": { }, "where": { "owner": 3 } } }"""), requireEntry: true));

        var type = Type("commodity-group");
        string Param(object? value) => "@p";
        var free = RecordWhere.ExistsSql(type, (JsonObject)J("""{ "model": "wq.map", "where": { "owner": 3 } }"""), null, Param);
        Assert.NotEqual("1 = 0", free);
        Assert.Contains("@p", free);
        Assert.Equal("1 = 0", RecordWhere.ExistsSql(type, (JsonObject)J("""{ "model": "wq.map" }"""), null, Param));
        // the asked value is missing (an optional parameter was dropped): no existence, so "notExists" keeps every row
        Assert.Equal("1 = 0", RecordWhere.ExistsSql(type, (JsonObject)J("""{ "model": "wq.map", "where": { } }"""), null, Param));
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
