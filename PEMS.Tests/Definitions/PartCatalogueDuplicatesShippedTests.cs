using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the provider record-code-match behind the existing part search and the duplicate check of the part catalogue: which codes are the same, and the order of what is found.
/// </summary>
public sealed class PartCatalogueDuplicatesShippedTests
{
    private static JsonNode J(string json) => JsonNode.Parse(json)!;
    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal) { "NOPARTNR", "NA" };

    [Fact]
    public void Wrong_parameters_are_refused()
    {
        var provider = new RecordCodeMatchProvider(null!);
        Assert.NotEmpty(provider.ValidateParameters(null));
        Assert.Contains(provider.ValidateParameters((JsonObject)J("""{ "probes": { "code": "q" }, "sources": [] }""")), e => e.Pointer == "/sources");
        var wrong = provider.ValidateParameters((JsonObject)J("""
            { "probes": { "code": "q" }, "mode": "near", "max": 500, "ignore": ["no part"], "other": 1,
              "sources": [ { "name": "A", "model": "wq.part", "code": "code", "codes": { "Code": "code" }, "compare": { "other": ["Code"] }, "except": true, "columns": { "id": "code" } } ] }
            """));
        foreach (var pointer in new[] { "/mode", "/max", "/ignore", "/other", "/sources/0/compare", "/sources/0/except", "/sources/0/columns" }) Assert.Contains(wrong, e => e.Pointer == pointer);
        Assert.Empty(provider.ValidateParameters((JsonObject)J("""{ "probes": { "code": "q" }, "sources": [ { "name": "A", "model": "wq.part", "code": "code", "codes": { "Code": "code" } } ] }""")));
    }

    [Fact]
    public void A_stored_code_is_compared_in_the_database_without_its_separators()
    {
        var sql = CodeMatches.Stored("[Code]");
        Assert.StartsWith("UPPER(REPLACE(", sql);
        foreach (var dropped in new[] { "N' '", "N'-'", "N'/'", "N'.'", "N'_'" }) Assert.Contains(dropped, sql);
        // SCRUM-1469: a limited read takes the rows with the whole code first
        Assert.Equal("CASE WHEN [A] = @p0 OR [B] = @p1 THEN 0 ELSE 1 END, ", CodeMatches.ExactFirst(["[A] = @p0", "[B] = @p1"]));
        Assert.Equal("", CodeMatches.ExactFirst([]));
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
