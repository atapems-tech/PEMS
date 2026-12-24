using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1350 (e13): a staged import that finds a row by several texts (find), asks data sources and a rule set before the commit (check, rules) and commits by running an action
/// (commit.action). Synthetic profiles; the pure parts of the engine, no database.</summary>
public sealed class StagedImportRunsTests
{
    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    private static List<string> Problems(string profile)
    {
        var errors = new List<DefinitionFieldError>();
        StagedImportRuns.Validate(Json(profile), errors);
        return errors.Select(e => e.Pointer).ToList();
    }

    private const string Whole = """
        {
          "find": { "shelf": { "source": "shelves", "by": [ { "shelf-id": "id" }, { "hall": "hallCode", "bay": "bayCode" } ],
            "messages": { "blank": { "en": "Name a shelf.", "fa": "قفسه را بنویسید." }, "none": { "en": "No such shelf.", "fa": "قفسه‌ای نیست." }, "many": { "en": "Several shelves.", "fa": "چند قفسه." } } } },
          "check": [ { "source": "box-fit", "args": { "shelfId": "param:shelf" }, "match": { "boxId": "box" },
            "refuse": [ { "when": "row.fits == false", "message": { "en": "Box {code} does not fit.", "fa": "جعبه {code} جا نمی‌شود." } } ] } ],
          "commit": { "mode": "group", "groupBy": "shelf", "action": { "key": "put-boxes", "values": { "shelfId": "shelf", "ids": "box" }, "done": "r.put" } }
        }
        """;

    [Fact]
    public void A_whole_profile_is_valid_and_each_wrong_part_is_named_at_its_place()
    {
        Assert.Empty(Problems(Whole));
        Assert.Contains("/find/shelf/by", Problems("""{ "find": { "shelf": { "source": "shelves", "by": [] } } }"""));
        Assert.Contains("/find/shelf", Problems("""{ "lookups": { "shelf": {} }, "find": { "shelf": { "source": "shelves", "by": [ { "a": "b" } ] } } }"""));
        Assert.Contains("/find/shelf/near", Problems("""{ "find": { "shelf": { "source": "shelves", "by": [ { "a": "b" } ], "near": 1 } } }"""));
        Assert.Contains("/check/0/refuse", Problems("""{ "check": [ { "source": "box-fit", "match": { "boxId": "box" } } ] }"""));
        Assert.Contains("/check/0/refuse/0/when", Problems("""{ "check": [ { "source": "box-fit", "match": { "boxId": "box" }, "refuse": [ { "when": "row.(", "message": { "en": "a", "fa": "b" } } ] } ] }"""));
        Assert.Contains("/commit/action/id", Problems("""{ "commit": { "action": { "key": "make-box", "values": { "code": "code" } } } }"""));
        Assert.Contains("/existing", Problems("""{ "existing": {}, "commit": { "action": { "key": "make-box", "values": { "code": "code" }, "id": "n.id" } } }"""));
    }

    private static readonly List<Dictionary<string, object?>> Shelves =
    [
        new() { ["id"] = 7, ["hallCode"] = "H1", ["bayCode"] = "B 1" }, new() { ["id"] = 8, ["hallCode"] = "H1", ["bayCode"] = "B2" }, new() { ["id"] = 9, ["hallCode"] = "h1", ["bayCode"] = "b2" },
    ];

    private static (string? Value, string? Problem) Found(params (string Name, string Text)[] cells)
    {
        var (value, problem) = StagedImportRuns.Found((JsonObject)Json(Whole)["find"]!["shelf"]!, name => cells.FirstOrDefault(c => c.Name == name).Text ?? "", Shelves);
        return (value, problem?.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public void The_first_way_whose_cells_are_filled_decides()
    {
        Assert.Equal(("7", null), Found(("shelf-id", "7")));
        Assert.Equal(("7", null), Found(("hall", " h1 "), ("bay", "b  1")));   // without case and runs of spaces
        Assert.Equal((null, "Several shelves."), Found(("hall", "H1"), ("bay", "B2")));
        Assert.Equal((null, "No such shelf."), Found(("shelf-id", "99"), ("hall", "H1"), ("bay", "B 1")));   // the id is given, so the codes are not asked
        Assert.Equal((null, "Name a shelf."), Found(("hall", "H1")));
    }

    [Fact]
    public void A_check_refuses_with_the_text_of_the_first_condition_that_holds()
    {
        var check = (JsonObject)Json(Whole)["check"]![0]!;
        string? Refused(params (string Name, object? Value)[] row) => StagedImportRuns.Refused(check, row.ToDictionary(r => r.Name, r => r.Value), new Dictionary<string, object?>())
            ?.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en"));

        Assert.Equal("Box X-1 does not fit.", Refused(("fits", false), ("code", "X-1")));
        Assert.Null(Refused(("fits", true), ("code", "X-1")));
        Assert.Null(Refused());   // the source has no row for it: the action decides
    }

    [Fact]
    public void The_values_of_a_group_are_posted_once_and_differing_ones_joined()
    {
        var run = StagedImportRuns.ActionOf(Json(Whole))!;
        var posted = StagedImportRuns.Posted(run, [Json("""{ "shelf": 7, "box": 1 }"""), Json("""{ "shelf": 7, "box": 2 }""")]);

        Assert.Equal("7", posted["shelfId"]);
        Assert.Equal("1,2", posted["ids"]);
        Assert.Equal("true", StagedImportRuns.Posted(run, [Json("""{ "shelf": true }""")])["shelfId"]);
        Assert.Null(StagedImportRuns.Posted(run, [Json("""{ "shelf": 7 }""")])["ids"]);
        Assert.Null(StagedImportRuns.ActionOf(Json("""{ "commit": { "mode": "rows" } }""")));
    }

    [Fact]
    public void A_cell_is_read_after_its_normalizer_and_its_value_map_and_a_preview_may_show_it()
    {
        Assert.Equal("runtofailure", StagedImportParser.Normalize("run-to_fail ure", "compact"));
        var p = Json("""{ "normalizers": { "kind": "lower,compact" }, "values": { "kind": { "smallbox": "Small" } } }""");
        Assert.Equal("Small", StagedImportClassifier.CellText(p, "kind", " Small-Box "));

        var texts = new Dictionary<string, string?> { ["hall"] = "H1" };
        Assert.Equal("H1/Small", StagedImportRuns.Preview("{hall:text}/{kind}", p, new Dictionary<string, object?> { ["kind"] = "Small" }, texts));
        Assert.Equal("", StagedImportRuns.Preview("{bay:text}", p, new Dictionary<string, object?>(), texts));
    }
}
