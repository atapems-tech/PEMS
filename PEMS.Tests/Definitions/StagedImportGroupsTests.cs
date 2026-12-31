using System.Globalization;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using Xunit;
using C = PEMS.Web.Definitions.StagedImportClassifier;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, E1): the staged import parts the VDR register import is built from, as spec tests on the SHIPPED definition (action vdr-import-stage of the model vdr.item) and on a
/// synthetic model: repeated column blocks (groups), lookups that create a missing row, the loose match and the "else first" fallback, the "*" value, derived fields, lenient fields.
/// Pure: a workbook built in the test, no database.
/// </summary>
public sealed class StagedImportGroupsTests
{
    private static JsonObject Profile() => (JsonObject)ShippedDefinitions.Payload("action", "vdr-import-stage")["parameters"]!;

    [Fact]
    public void The_shipped_vdr_profile_is_valid_and_every_input_it_uses_is_known()
    {
        Assert.Empty(new StagedImportStageAction(null!, null!).ValidateParameters(Profile()));
        foreach (var verb in new[] { "commit", "discard", "reject", "errors", "template" })
            Assert.True(ShippedDefinitions.Exists("action", "vdr-import-" + verb));
    }

    [Fact]
    public void A_register_that_comes_again_updates_a_revision_by_its_number_and_adds_the_new_ones()
    {
        var group = (JsonObject)Profile()["groups"]!["submissions"]!;
        var key = StagedImportRelations.KeyOf(group);
        Assert.Equal("revision-no", key);
        Dictionary<string, object?> Revision(int id, int number, string? sheet)
            => new() { ["id"] = id, ["vdr-item"] = 7, ["revision-no"] = number, ["comment-sheet-no"] = sheet, ["main-file"] = 40 + id };
        Dictionary<string, object?>[] saved = [Revision(1, 0, "CS-0"), Revision(2, 1, "CS-1")];

        var known = StagedImportRelations.KeyedChanges(key, saved,
            new Dictionary<string, object?> { ["vdr-item"] = 7, ["revision-no"] = 1, ["comment-sheet-no"] = null, ["review-category"] = "AP" });
        Assert.Equal(2, known!.Value.Saved["id"]);
        Assert.Equal(["review-category"], known.Value.Changes.Keys);   // an empty cell clears nothing, and the file of the revision stays

        Assert.Null(StagedImportRelations.KeyedChanges(key, saved, new Dictionary<string, object?> { ["revision-no"] = 2 }));   // a new one
        Assert.Empty(StagedImportRelations.KeyedChanges(key, saved, Revision(0, 0, "CS-0").Where(v => v.Key != "id" && v.Key != "main-file").ToDictionary())!.Value.Changes);
    }

    [Fact]
    public void The_key_of_a_group_names_a_field()
    {
        var profile = Profile();
        profile["groups"]!["submissions"]!["unique"] = new JsonObject { ["prefer"] = new JsonArray("review-category") };
        Assert.Contains(new StagedImportStageAction(null!, null!).ValidateParameters(profile), e => e.Pointer == "/groups/submissions/unique");
    }

    private static MemoryStream Book()
    {
        using var wb = new XLWorkbook();
        wb.Worksheets.Add("Cover");
        var ws = wb.Worksheets.Add("VDR Register");
        string[] head = ["Item", "Disc", "MR No", "Comm", "Eng", "Vendor", "FTP", "PO", "Package", "x", "Type", "Doc No", "Description", "Resp", "Class", "y", "Vendor Transmittal No.", "Planned First Issue",
            "Vendor Transmittal No.", "Client Transmittal No.", "Vendor Actual Issued Date", "Rev.", "POI", "CS No.", "Actual Issue Date of Eng.", "Status", "Reply Sheet No.", "Reply Sheet Date",
            "Vendor Transmittal No.", "Client Transmittal No.", "Vendor Actual Issued Date", "Rev.", "POI", "CS No.", "Actual Issue Date of Eng.", "Status"];
        for (var c = 0; c < head.Length; c++) ws.Cell(3, c + 1).Value = head[c];
        // column 17 holds the first "vendortransmittal" header: the fixed one: it is skipped as a block start, the second "vendortransmittal" opens the first block
        ws.Cell(4, 1).Value = "1"; ws.Cell(4, 2).Value = "PM"; ws.Cell(4, 6).Value = "Acme  Ltd"; ws.Cell(4, 12).Value = "DOC-1"; ws.Cell(4, 13).Value = "Pump datasheet"; ws.Cell(4, 15).Value = "9x";
        ws.Cell(4, 18).Value = new DateTime(2026, 1, 5);
        ws.Cell(4, 19).Value = "VT-1"; ws.Cell(4, 20).Value = "CT-1"; ws.Cell(4, 21).Value = new DateTime(2026, 2, 1); ws.Cell(4, 22).Value = "0"; ws.Cell(4, 23).Value = "ifa"; ws.Cell(4, 26).Value = "ap*";
        ws.Cell(4, 29).Value = "VT-2"; ws.Cell(4, 31).Value = new DateTime(2026, 3, 1); ws.Cell(4, 32).Value = "1"; ws.Cell(4, 36).Value = "co";
        ws.Cell(5, 1).Value = ""; ws.Cell(5, 12).Value = "DOC-IGNORED";   // no item number: the row is skipped
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void The_vdr_workbook_reads_the_vdr_sheet_by_column_number_and_each_revision_block_into_a_child_row()
    {
        var profile = Profile();
        var result = StagedImportReader.Read(Book(), ".xlsx", StagedImportReader.Options.From(profile, ["planned-first-issue-date"]));

        Assert.False(result.Refused);
        var row = Assert.Single(result.Rows);
        Assert.Equal("VDR Register", row.Sheet);
        Assert.Equal("DOC-1", row.Values["document-number"]);
        Assert.Equal("PM", row.Values["multi-discipline"]);   // the "*" value map is the classifier's: the reader keeps the text
        Assert.Equal("Acme  Ltd", row.Values["vendor"]);

        var blocks = row.Groups!["submissions"];
        Assert.Equal(2, blocks.Count);
        Assert.Equal("VT-1", blocks[0]["vendor-transmittal-no"]);
        Assert.Equal("CT-1", blocks[0]["client-transmittal-no"]);
        Assert.Equal("0", blocks[0]["revision-no"]);
        Assert.Equal("IFA", blocks[0]["purpose-code"]);
        Assert.Equal("AP", blocks[0]["review-category"]);   // upper case, the trailing * dropped
        Assert.Equal("VT-2", blocks[1]["vendor-transmittal-no"]);
        Assert.Equal("1", blocks[1]["revision-no"]);
        Assert.Equal("CO", blocks[1]["review-category"]);
        Assert.Equal(new DateTime(2026, 1, 5).ToString("O", CultureInfo.InvariantCulture)[..10], row.Values["planned-first-issue-date"][..10]);   // the column before the first block
    }

    private const string TicketJson = """
        { "titleField": "name",
          "fields": [
            { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } },
            { "slug": "vendor", "type": "lookup", "target": "desk.vendor", "title": { "fa": "فروشنده", "en": "Vendor" } },
            { "slug": "discipline", "type": "lookup", "target": "desk.discipline", "title": { "fa": "دیسیپلین", "en": "Discipline" } },
            { "slug": "multi", "type": "bool", "title": { "fa": "چند", "en": "Multi" } },
            { "slug": "grade", "type": "number", "title": { "fa": "درجه", "en": "Grade" } },
            { "slug": "last-status", "type": "text", "maxLength": 20, "title": { "fa": "آخرین وضعیت", "en": "Last status" } },
            { "slug": "state", "type": "text", "maxLength": 20, "title": { "fa": "حالت", "en": "State" } } ] }
        """;
    private const string StepJson = """
        { "titleField": "category",
          "fields": [
            { "slug": "ticket", "type": "text", "maxLength": 10, "title": { "fa": "برگه", "en": "Ticket" } },
            { "slug": "rev", "type": "number", "title": { "fa": "نسخه", "en": "Rev" } },
            { "slug": "category", "type": "text", "maxLength": 10, "title": { "fa": "دسته", "en": "Category" } } ] }
        """;
    private static readonly RecordModel Ticket = ModelRecords.Parse("desk", "ticket", TicketJson);
    private static readonly RecordModel Step = ModelRecords.Parse("desk", "step", StepJson);

    private static JsonObject P(string json) => JsonNode.Parse(json)!.AsObject();

    private static C.Data Data(IReadOnlyDictionary<string, IReadOnlyList<C.LookupCandidate>> lookups)
        => new(null, lookups, null, null, new Dictionary<string, RecordModel> { ["steps"] = Step });

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<C.LookupCandidate>> Pools = new Dictionary<string, IReadOnlyList<C.LookupCandidate>>
    {
        ["vendor"] = [new(1, null, "Acme Ltd"), new(2, null, "Twin"), new(3, null, "twin")],
        ["discipline"] = [new(7, "ME", "Mechanical", ["Mech"]), new(8, "EL", "Electrical")],
    };

    [Fact]
    public void A_lookup_that_finds_no_row_keeps_the_text_to_create_it_and_two_rows_of_one_name_are_ambiguous()
    {
        var p = P("""{ "lookups": { "vendor": { "match": ["name"], "missing": "create", "create": { "values": { "name": "{text}" } } }, "discipline": { "match": ["code", "name"], "else": "first" } } }""");
        var rows = new[]
        {
            new C.SourceRow("S", 4, new Dictionary<string, string?> { ["name"] = "a", ["vendor"] = "New  Vendor", ["discipline"] = "zzz" }),
            new C.SourceRow("S", 5, new Dictionary<string, string?> { ["name"] = "b", ["vendor"] = "Twin", ["discipline"] = "EL" }),
            new C.SourceRow("S", 6, new Dictionary<string, string?> { ["name"] = "c", ["vendor"] = "acme ltd", ["discipline"] = "" }),
        };

        var result = C.Classify(Ticket, p, rows, Data(Pools)).Rows;

        Assert.True(result[0].Include);
        Assert.Equal("New Vendor", result[0].Creates!["vendor"]);   // spaces collapsed; the commit finds or creates it once for the whole file
        Assert.Equal(7, result[0].Values["discipline"]);             // no match: the first active row
        Assert.False(result[1].Include);
        Assert.Equal(C.Outcomes.Ambiguous, result[1].Outcome);
        Assert.Equal(1, result[2].Values["vendor"]);
        Assert.Equal(7, result[2].Values["discipline"]);
    }

    [Fact]
    public void The_loose_match_and_the_star_value_map_find_one_or_several_disciplines()
    {
        var p = P("""{ "lookups": { "discipline": { "match": ["code", "aliases", "name", "loose"], "else": "first" } }, "values": { "multi": { "PM": "true", "*": "false" }, "discipline": { "PM": "" } } }""");
        var rows = new[]
        {
            new C.SourceRow("S", 4, new Dictionary<string, string?> { ["name"] = "a", ["discipline"] = "Mechanical Eng", ["multi"] = "Mechanical Eng" }),
            new C.SourceRow("S", 5, new Dictionary<string, string?> { ["name"] = "b", ["discipline"] = "PM", ["multi"] = "PM" }),
        };

        var result = C.Classify(Ticket, p, rows, Data(Pools)).Rows;

        Assert.Equal(7, result[0].Values["discipline"]);   // "Mechanical Eng" holds the name "Mechanical"
        Assert.Equal(false, result[0].Values["multi"]);
        Assert.Equal(7, result[1].Values["discipline"]);   // the PM text is dropped, so the first active row is taken
        Assert.Equal(true, result[1].Values["multi"]);
    }

    [Fact]
    public void Child_rows_are_converted_and_the_derived_fields_come_from_them()
    {
        var p = P("""
            { "lenient": ["grade"],
              "groups": { "steps": { "model": "desk.step", "link": "ticket" } },
              "derive": [
                { "field": "last-status", "group": "steps", "from": "category", "pick": "last-filled", "order": "rev", "ifGroup": "steps" },
                { "field": "state", "from": "last-status", "ifGroup": "steps", "blank": "Submitted", "else": "UnderReview", "cases": { "AP": "Closed", "CO": "Pending" } } ] }
            """);
        IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string>>> Blocks(params (string Rev, string Cat)[] b)
            => new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string>>> { ["steps"] = b.Select(x => (IReadOnlyDictionary<string, string>)new Dictionary<string, string> { ["rev"] = x.Rev, ["category"] = x.Cat }).ToList() };
        var rows = new[]
        {
            new C.SourceRow("S", 4, new Dictionary<string, string?> { ["name"] = "a", ["grade"] = "high" }, Blocks(("0", "AP"), ("1", "CO"), ("2", ""))),
            new C.SourceRow("S", 5, new Dictionary<string, string?> { ["name"] = "b" }, Blocks(("0", ""))),
            new C.SourceRow("S", 6, new Dictionary<string, string?> { ["name"] = "c" }, Blocks(("0", "XX"))),
            new C.SourceRow("S", 7, new Dictionary<string, string?> { ["name"] = "d" }, Blocks()),
        };

        var result = C.Classify(Ticket, p, rows, Data(new Dictionary<string, IReadOnlyList<C.LookupCandidate>>())).Rows;

        Assert.Equal(3, result[0].Groups!["steps"].Count);
        Assert.Equal("CO", result[0].Values["last-status"]);        // the last block that has a category
        Assert.Equal("Pending", result[0].Values["state"]);
        Assert.Contains(result[0].Messages, m => m.Field == "grade" && m.Level == C.Levels.Warning);   // lenient: a warning, the row stays
        Assert.True(result[0].Include);
        Assert.Equal("Submitted", result[1].Values["state"]);      // no category yet
        Assert.Equal("UnderReview", result[2].Values["state"]);    // any other category
        Assert.Null(result[3].Values.GetValueOrDefault("state"));   // a row without blocks keeps its state
    }
}
