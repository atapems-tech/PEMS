using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, item master): light spec tests over the shipped definitions in place of the deleted duplicate service of the part catalogue (the existing part search, the
/// duplicate check of the request form, the registered part of a material requisition line) and over the generic part they use (record-code-match). No database.
/// </summary>
public sealed class PartCatalogueDuplicatesShippedTests
{
    private static JsonNode J(string json) => JsonNode.Parse(json)!;
    private static RecordType Type(string module, string slug) => ModelRecords.Parse(module, slug, ShippedDefinitions.Payload("model", module + "." + slug).ToJsonString());
    private static JsonObject Parameters(string key) => (JsonObject)ShippedDefinitions.Payload("data-source", key)["parameters"]!;
    private static readonly string[] Sources = ["pc-duplicate-lines", "pc-existing-parts", "pc-registered-part"];
    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal) { "NOPARTNR", "NA" };

    [Fact]
    public void The_request_and_the_material_item_parse_with_their_tables()
    {
        var request = Type("part-catalogue", "request");
        Assert.NotNull(RecordFields.Of(request, "assigned-part-number"));
        Assert.NotNull(RecordFields.Of(request, "free-format-text"));   // the attribute row named FREE FORMAT TEXT, read as a field
        Assert.NotNull(RecordFields.Of(Type("warehouse", "material-item"), "material-code"));
    }

    [Fact]
    public void The_duplicate_service_its_contract_and_its_answers_are_gone()
    {
        var web = typeof(EngineRegistrations).Assembly;
        var application = typeof(PEMS.Application.Interfaces.IPartCatalogueService).Assembly;
        Assert.Null(web.GetType("PEMS.Web.Functions.PartCatalogue.PartCatalogueDuplicateService"));
        Assert.Null(web.GetType("PEMS.Web.Functions.PartCatalogue.PcDuplicateLine"));
        Assert.Null(application.GetType("PEMS.Application.Interfaces.IPartCatalogueDuplicateService"));
        foreach (var name in new[] { "PcExistingPartHit", "PcDuplicateProbe", "PcDuplicateResult" }) Assert.Null(application.GetType("PEMS.Application.DTOs." + name));
        var module = File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "module", "core", "part-catalogue.json"));
        Assert.DoesNotContain("\"PartCatalogueDedup\"", module);
    }

    [Fact]
    public void The_three_sources_read_the_models_by_code_and_their_parameters_are_accepted()
    {
        var provider = new RecordCodeMatchProvider(null!);
        foreach (var key in Sources)
        {
            Assert.Equal("record-code-match", ShippedDefinitions.Payload("data-source", key)["provider"]!.GetValue<string>());
            Assert.Empty(provider.ValidateParameters(Parameters(key)));
            var sources = Parameters(key)["sources"]!.AsArray();
            // the catalogue first: a material item of the same code is the same part and is not counted twice
            Assert.Equal(new[] { "part-catalogue.request", "warehouse.material-item" }, sources.Select(s => s!["recordType"]!.GetValue<string>()));
            Assert.All(sources, s => Assert.Equal("Completed", s!["recordType"]!.GetValue<string>() == "part-catalogue.request" ? s["where"]!["status"]!.GetValue<string>() : "Completed"));
        }
        // the search and the exact lookup carry the unit of the part (a material requisition line takes it)
        foreach (var key in new[] { "pc-existing-parts", "pc-registered-part" })
            Assert.All(Parameters(key)["sources"]!.AsArray(), s => Assert.Equal("unitCode", s!["columns"]!["unit"]!.GetValue<string>()));
        Assert.Equal("has", Parameters("pc-existing-parts")["mode"]!.GetValue<string>());
        Assert.Equal("excludeRequestId", Parameters("pc-duplicate-lines")["except"]!.GetValue<string>());
    }

    [Fact]
    public void Wrong_parameters_are_refused()
    {
        var provider = new RecordCodeMatchProvider(null!);
        Assert.NotEmpty(provider.ValidateParameters(null));
        Assert.Contains(provider.ValidateParameters((JsonObject)J("""{ "probes": { "code": "q" }, "sources": [] }""")), e => e.Pointer == "/sources");
        var wrong = provider.ValidateParameters((JsonObject)J("""
            { "probes": { "code": "q" }, "mode": "near", "max": 500, "ignore": ["no part"], "other": 1,
              "sources": [ { "name": "A", "recordType": "wq.part", "code": "code", "codes": { "Code": "code" }, "compare": { "other": ["Code"] }, "except": true, "columns": { "id": "code" } } ] }
            """));
        foreach (var pointer in new[] { "/mode", "/max", "/ignore", "/other", "/sources/0/compare", "/sources/0/except", "/sources/0/columns" }) Assert.Contains(wrong, e => e.Pointer == pointer);
        Assert.Empty(provider.ValidateParameters((JsonObject)J("""{ "probes": { "code": "q" }, "sources": [ { "name": "A", "recordType": "wq.part", "code": "code", "codes": { "Code": "code" } } ] }""")));
    }

    [Fact]
    public void A_stored_code_is_compared_in_the_database_without_its_separators()
    {
        var sql = CodeMatches.Stored("[Code]");
        Assert.StartsWith("UPPER(REPLACE(", sql);
        foreach (var dropped in new[] { "N' '", "N'-'", "N'/'", "N'.'", "N'_'" }) Assert.Contains(dropped, sql);
        Assert.True(CodeMatches.Usable("6ES72141AG40", 3, Ignored));
        Assert.False(CodeMatches.Usable("AB", 3, Ignored));
        Assert.False(CodeMatches.Usable(SimilarNames.Key("NO_PART_NR"), 3, Ignored));   // a place holder is never a code
    }

    [Fact]
    public void A_duplicate_is_the_same_code_in_any_spelling_under_the_code_it_was_found_by()
    {
        var probes = new Dictionary<string, string> { ["mpn"] = SimilarNames.Key("6es7214-1ag40"), ["spn"] = SimilarNames.Key("SUP 55") };
        var compare = new Dictionary<string, IReadOnlyCollection<string>> { ["mpn"] = ["ManufacturerPartNumber", "OldManufacturerPartNumber"], ["spn"] = ["SupplierPartNumber"] };
        (string, string?)[] Row(string? mpn, string? old, string? spn) => [("ManufacturerPartNumber", mpn), ("OldManufacturerPartNumber", old), ("SupplierPartNumber", spn)];
        Assert.Equal(("ManufacturerPartNumber", "Exact"), CodeMatches.Classify(false, Row("6ES7 214-1AG40", null, null), probes, compare, [], null));
        Assert.Equal(("OldManufacturerPartNumber", "Exact"), CodeMatches.Classify(false, Row("OTHER", "6ES7214.1AG40", "SUP-55"), probes, compare, [], null));
        Assert.Equal(("SupplierPartNumber", "Exact"), CodeMatches.Classify(false, Row("OTHER", null, "sup/55"), probes, compare, [], null));
        Assert.Null(CodeMatches.Classify(false, Row("6ES7214", null, "6ES72141AG40"), probes, compare, [], null));   // a part of the code is no duplicate; a maker code is not compared with a supplier code
        Assert.Null(CodeMatches.Classify(false, Row(null, null, null), probes, compare, [], null));
        // a probe with an empty list is compared with no code of the source
        Assert.Null(CodeMatches.Classify(false, [("ManufacturerPartNumber", "SUP55")], probes, new Dictionary<string, IReadOnlyCollection<string>> { ["mpn"] = ["ManufacturerPartNumber"], ["spn"] = [] }, [], null));

        Assert.Equal("Same", CodeMatches.Holder("Siemens", "SIEMENS"));
        Assert.Equal("Other", CodeMatches.Holder("ABB", "SIEMENS"));
        Assert.Equal("Unknown", CodeMatches.Holder(null, "SIEMENS"));
        Assert.Equal("Unknown", CodeMatches.Holder("ABB", " "));
    }

    [Fact]
    public void A_search_finds_a_row_by_a_code_or_by_a_text_exact_rows_first()
    {
        var probes = new Dictionary<string, string> { ["code"] = SimilarNames.Key("valve 001") };
        (string, string?)[] codes = [("PartNumber", "VALVE-001"), ("ManufacturerPartNumber", "X1")];
        Assert.Equal(("PartNumber", "Exact"), CodeMatches.Classify(true, codes, probes, null, [("Description", "GATE VALVE")], "VALVE 001"));
        Assert.Equal(("ManufacturerPartNumber", "Partial"), CodeMatches.Classify(true, [("PartNumber", "P-9"), ("ManufacturerPartNumber", "AB-VALVE0019")], probes, null, [], "VALVE 001"));
        var byText = new Dictionary<string, string> { ["code"] = SimilarNames.Key("gate valve") };
        Assert.Equal(("Description", "Partial"), CodeMatches.Classify(true, codes, byText, null, [("Description", "Gate valve 2in")], "GATE VALVE"));
        Assert.Equal(("LongDescription", "Partial"), CodeMatches.Classify(true, codes, byText, null, [("Description", "Valve"), ("LongDescription", "a gate valve of carbon steel")], "GATE VALVE"));
        Assert.Null(CodeMatches.Classify(true, codes, byText, null, [], "GATE VALVE"));

        static Dictionary<string, object?> Row(string code, string match, string holder = "") => new() { ["code"] = code, ["match"] = match, ["holder"] = holder };
        var search = CodeMatches.Ordered([Row("B", "Partial"), Row("c", "Exact"), Row("A", "Partial")], has: true, holder: false, max: 2);
        Assert.Equal(new[] { "c", "A" }, search.Select(r => r["code"]));
        var duplicates = CodeMatches.Ordered([Row("B", "Exact", "Other"), Row("C", "Exact", "Unknown"), Row("A", "Exact", "Same"), Row("D", "Exact", "Same")], has: false, holder: true, max: 10);
        Assert.Equal(new[] { "A", "D", "C", "B" }, duplicates.Select(r => r["code"]));
        var exact = CodeMatches.Ordered([Row("Z", "Exact"), Row("A", "Exact")], has: false, holder: false, max: 10);
        Assert.Equal(new[] { "Z", "A" }, exact.Select(r => r["code"]));   // the sources in their order: the catalogue before the material items
    }
}
