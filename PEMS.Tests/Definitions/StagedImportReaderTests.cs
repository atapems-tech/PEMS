using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1288 (E2-A, slice IA1): the staged import reader v2. Pure: a workbook built in the test, the reader options read from
/// the stage action's parameters, no database. Parity with the old per-pipeline readers (Equipment, MDR, MRS, history) and with the AVL stage.
/// </summary>
public sealed class StagedImportReaderTests
{
    private static MemoryStream Book(Action<XLWorkbook> build)
    {
        using var wb = new XLWorkbook();
        build(wb);
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    private static void Fill(IXLWorksheet ws, params object?[][] rows)
    {
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                if (rows[r][c] is { } v)
                    ws.Cell(r + 1, c + 1).Value = v is DateTime d ? d : v.ToString();
    }

    private static StagedImportReader.Options Options(string json, IEnumerable<string>? dateFields = null)
        => StagedImportReader.Options.From(JsonNode.Parse(json)!.AsObject(), dateFields);

    private static StagedImportReader.Result Read(MemoryStream ms, string json, IEnumerable<string>? dateFields = null)
        => StagedImportReader.Read(ms, ".xlsx", Options(json, dateFields));

    private const string EquipmentDetect =
        """{ "detect": { "scan": 6, "keys": ["tag", "itemname", "description", "eqtype", "devicetype"], "match": "contains" } }""";

    [Fact]
    public void The_header_row_is_the_best_scoring_of_the_first_rows_by_substring_key_words()
    {
        using var ms = Book(wb => Fill(wb.Worksheets.Add("Mechanical"),
            ["Project tag list", null, null],
            ["Tag No", "Item Name", "Description"],
            ["P-101", "Pump", "Feed pump"]));

        var result = Read(ms, $$"""{ "header": {{EquipmentDetect}}, "columns": { "tag-number": ["Tag No"], "name": ["Item Name"] } }""");

        Assert.False(result.Refused);
        Assert.Equal(2, Assert.Single(result.Sheets).HeaderRow);
        var row = Assert.Single(result.Rows);
        Assert.Equal(3, row.RowNumber);
        Assert.Equal("P-101", row.Values["tag-number"]);
        Assert.Equal("Pump", row.Values["name"]);
    }

    [Fact]
    public void On_a_tie_the_earlier_header_row_wins()
    {
        using var ms = Book(wb => Fill(wb.Worksheets.Add("Mechanical"),
            ["Tag", "Remarks"],
            ["Tag No", "Remarks"],
            ["P-101", "x"]));

        var result = Read(ms, $$"""{ "header": {{EquipmentDetect}}, "columns": { "tag-number": ["Tag"] } }""");

        Assert.Equal(1, Assert.Single(result.Sheets).HeaderRow);
        Assert.Equal(["Tag No", "P-101"], result.Rows.Select(r => r.Values["tag-number"]));
    }

    [Fact]
    public void With_equals_matching_a_cell_that_only_contains_a_key_word_does_not_count()
    {
        using var ms = Book(wb => Fill(wb.Worksheets.Add("Mechanical"),
            ["Tag No", "Remarks"],
            ["Tag", "Remarks"],
            ["P-101", "x"]));

        var equals = Read(ms, """{ "header": { "detect": { "scan": 6, "keys": ["tag"] } }, "columns": { "tag-number": ["Tag"] } }""");
        Assert.Equal(2, Assert.Single(equals.Sheets).HeaderRow);
        Assert.Equal("P-101", Assert.Single(equals.Rows).Values["tag-number"]);

        ms.Position = 0;
        var contains = Read(ms, """{ "header": { "detect": { "scan": 6, "keys": ["tag"], "match": "contains" } }, "columns": { "tag-number": ["Tag"] } }""");
        Assert.Equal(1, Assert.Single(contains.Sheets).HeaderRow);
    }

    [Fact]
    public void A_header_matches_an_alias_after_removing_spaces_dots_dashes_underscores_and_newlines()
    {
        using var ms = Book(wb => Fill(wb.Worksheets.Add("Data"),
            ["Tag\nNo.", "ITEM_NAME", "Pkg - Sub & Equip"],
            ["P-101", "Pump", "Skid A"]));

        var result = Read(ms, """{ "columns": { "tag-number": ["tag no"], "name": ["Item Name"], "package": ["PKG Sub Equip"] } }""");

        var row = Assert.Single(result.Rows);
        Assert.Equal("P-101", row.Values["tag-number"]);
        Assert.Equal("Pump", row.Values["name"]);
        Assert.Equal("Skid A", row.Values["package"]);
        Assert.Equal("tagno", StagedImportReader.NormaliseHeader(" Tag\r\nN-o. "));
    }

    [Fact]
    public void The_first_alias_with_a_value_wins()
    {
        using var ms = Book(wb => Fill(wb.Worksheets.Add("Data"),
            ["Tag", "Item Name", "Description"],
            ["P-101", null, "Feed pump"],
            ["P-102", "Pump", "Spare pump"]));

        var result = Read(ms, """{ "columns": { "tag-number": ["Tag"], "name": ["Item Name", "Description"] } }""");

        Assert.Equal(["Feed pump", "Pump"], result.Rows.Select(r => r.Values["name"]));
    }

    [Theory]
    [InlineData("""{ "mode": "all", "skip": ["report", "annex"] }""", "Main|Big")]
    [InlineData("""{ "mode": "first", "skip": ["report", "annex"] }""", "Main")]
    [InlineData("""{ "mode": "named", "name": "big", "skip": ["report", "annex"] }""", "Big")]
    [InlineData("""{ "mode": "most-rows", "skip": ["report", "annex"] }""", "Big")]
    [InlineData("""{ "mode": "all" }""", "Annex A|Main|Big|Weekly Report")]
    public void All_sheets_are_read_except_those_with_a_skip_word(string sheets, string expected)
    {
        using var ms = Book(wb =>
        {
            Fill(wb.Worksheets.Add("Annex A"), ["Tag"], ["A-1"]);
            Fill(wb.Worksheets.Add("Main"), ["Tag"], ["M-1"], ["M-2"]);
            Fill(wb.Worksheets.Add("Big"), ["Tag"], ["B-1"], ["B-2"], ["B-3"]);
            Fill(wb.Worksheets.Add("Weekly Report"), ["Tag"], ["R-1"], ["R-2"], ["R-3"], ["R-4"], ["R-5"]);
        });

        var result = Read(ms, $$"""{ "sheets": {{sheets}}, "columns": { "tag-number": ["Tag"] } }""");

        Assert.False(result.Refused);
        Assert.Equal(expected, string.Join("|", result.Sheets.Select(s => s.Name)));
        Assert.Equal(expected, string.Join("|", result.Rows.Select(r => r.Sheet).Distinct()));
    }

    [Fact]
    public void Without_a_name_most_rows_takes_the_sheet_with_the_most_used_rows_and_the_first_on_a_tie()
    {
        using var ms = Book(wb =>
        {
            Fill(wb.Worksheets.Add("Small"), ["Tag"], ["S-1"]);
            Fill(wb.Worksheets.Add("Large"), ["Tag"], ["L-1"], ["L-2"], ["L-3"]);
            Fill(wb.Worksheets.Add("Large copy"), ["Tag"], ["C-1"], ["C-2"], ["C-3"]);
        });

        var result = Read(ms, """{ "sheets": { "mode": "most-rows" }, "columns": { "tag-number": ["Tag"] } }""");

        Assert.Equal("Large", Assert.Single(result.Sheets).Name);
        Assert.Equal(["L-1", "L-2", "L-3"], result.Rows.Select(r => r.Values["tag-number"]));
    }

    [Fact]
    public void A_named_sheet_is_matched_case_insensitively()
    {
        using var ms = Book(wb =>
        {
            Fill(wb.Worksheets.Add("Cover"), ["Tag"], ["X-1"]);
            Fill(wb.Worksheets.Add("DATA"), ["Tag"], ["D-1"]);
        });

        var result = Read(ms, """{ "sheets": { "mode": "named", "name": "data" }, "columns": { "tag-number": ["Tag"] } }""");

        Assert.Equal("DATA", Assert.Single(result.Rows).Sheet);
        Assert.Equal("D-1", result.Rows[0].Values["tag-number"]);
    }

    [Fact]
    public void A_named_sheet_that_does_not_exist_is_refused()
    {
        using var ms = Book(wb => Fill(wb.Worksheets.Add("Cover"), ["Tag"], ["X-1"]));

        var result = Read(ms, """{ "sheets": { "mode": "named", "name": "Data" }, "columns": { "tag-number": ["Tag"] } }""");

        Assert.True(result.Refused);
        Assert.Equal("sheet-not-found", result.RefusalCode);
        Assert.Empty(result.Rows);
        Assert.Empty(result.Refusal!.MissingLanguages(["fa", "en"]));
    }

    [Fact]
    public void In_all_mode_a_sheet_with_no_header_is_skipped_and_the_others_are_read()
    {
        using var ms = Book(wb =>
        {
            Fill(wb.Worksheets.Add("Notes"), ["Read me first"], ["Nothing here"]);
            Fill(wb.Worksheets.Add("Electrical"), ["Tag No", "Description"], ["E-1", "Panel"]);
        });

        var result = Read(ms, $$"""{ "sheets": { "mode": "all" }, "header": {{EquipmentDetect}}, "columns": { "tag-number": ["Tag No"] } }""");

        Assert.False(result.Refused);
        Assert.Equal(["Notes"], result.SkippedSheets);
        Assert.Equal("E-1", Assert.Single(result.Rows).Values["tag-number"]);
    }

    [Fact]
    public void A_sheet_with_fewer_than_two_used_rows_is_skipped()
    {
        using var ms = Book(wb =>
        {
            Fill(wb.Worksheets.Add("Header only"), ["Tag No", "Description"]);
            wb.Worksheets.Add("Empty");
            Fill(wb.Worksheets.Add("Instruments"), ["Tag No", "Description"], ["I-1", "Gauge"]);
        });

        var result = Read(ms, $$"""{ "sheets": { "mode": "all" }, "header": {{EquipmentDetect}}, "columns": { "tag-number": ["Tag No"] } }""");

        Assert.False(result.Refused);
        Assert.Equal(["Instruments"], result.Sheets.Select(s => s.Name));
        Assert.Equal(["Header only", "Empty"], result.SkippedSheets);
        Assert.Equal("I-1", Assert.Single(result.Rows).Values["tag-number"]);
    }

    [Fact]
    public void A_row_with_a_blank_key_field_is_skipped_silently()
    {
        using var ms = Book(wb => Fill(wb.Worksheets.Add("Data"),
            ["Tag", "Item Name"],
            ["P-101", "Pump"],
            [null, "Orphan line"],
            ["P-103", "Valve"]));

        var result = Read(ms, """{ "skipRowWhen": { "blank": "tag-number" }, "columns": { "tag-number": ["Tag"], "name": ["Item Name"] } }""");

        Assert.False(result.Refused);
        Assert.Equal([2, 4], result.Rows.Select(r => r.RowNumber));
        Assert.DoesNotContain(result.Rows, r => r.Values["name"] == "Orphan line");
    }

    [Fact]
    public void A_date_cell_is_read_as_a_date_and_a_text_date_invariant_then_culture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            using var ms = Book(wb => Fill(wb.Worksheets.Add("History"),
                ["Tag", "Done On", "Remarks"],
                ["P-1", new DateTime(2026, 3, 15), "2026-01-01"],
                ["P-2", "2026-03-16", null],
                ["P-3", "17.03.2026", null],
                ["P-4", "soon", null]));

            var result = Read(ms, """{ "columns": { "tag-number": ["Tag"], "done-on": ["Done On"], "remarks": ["Remarks"] } }""", ["done-on"]);

            Assert.Equal(["2026-03-15T00:00:00", "2026-03-16T00:00:00", "2026-03-17T00:00:00", "soon"], result.Rows.Select(r => r.Values["done-on"]));
            Assert.Equal("2026-01-01", result.Rows[0].Values["remarks"]); // not a date field: the text stays as written
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Unrecognised_columns_are_reported_per_sheet()
    {
        using var ms = Book(wb =>
        {
            Fill(wb.Worksheets.Add("Area 1"), ["Tag", "Colour"], ["A-1", "red"]);
            Fill(wb.Worksheets.Add("Area 2"), ["Tag", "Weight", "Item Name"], ["B-1", "4", "Pump"]);
        });

        var result = Read(ms, """{ "sheets": { "mode": "all" }, "columns": { "tag-number": ["Tag"], "name": ["Item Name"] } }""");

        Assert.Equal(["Colour"], result.Sheets.Single(s => s.Name == "Area 1").UnrecognisedColumns);
        Assert.Equal(["Weight"], result.Sheets.Single(s => s.Name == "Area 2").UnrecognisedColumns);
    }

    [Fact]
    public void A_column_by_position_still_reads()
    {
        using var noHeader = Book(wb => Fill(wb.Worksheets.Add("Employees"), ["E-01", "Sara", "Mechanical"], ["E-02", "Reza", "Electrical"]));
        var byIndex = Read(noHeader, """{ "header": { "row": 0 }, "columns": { "code": 1, "name": 2, "discipline": 3 } }""");
        Assert.Equal(["E-01", "E-02"], byIndex.Rows.Select(r => r.Values["code"]));
        Assert.Equal([1, 2], byIndex.Rows.Select(r => r.RowNumber));
        Assert.Equal("Electrical", byIndex.Rows[1].Values["discipline"]);

        using var withHeader = Book(wb => Fill(wb.Worksheets.Add("Employees"), ["Code", "Full name"], ["E-01", "Sara"]));
        var oldForm = Read(withHeader, """{ "columns": { "1": "code", "Full name": "name" } }""");
        Assert.Equal("E-01", Assert.Single(oldForm.Rows).Values["code"]);
        Assert.Equal("Sara", oldForm.Rows[0].Values["name"]);
    }

    [Fact]
    public void The_sheet_name_can_fill_a_field()
    {
        using var ms = Book(wb =>
        {
            Fill(wb.Worksheets.Add("Unit 100"), ["Doc No"], ["D-1"]);
            Fill(wb.Worksheets.Add("Unit 200"), ["Doc No"], ["D-2"]);
        });

        var result = Read(ms, """{ "sheets": { "mode": "all" }, "sheetField": "area", "columns": { "document-number": ["Doc No"] } }""");

        Assert.Equal(["Unit 100", "Unit 200"], result.Rows.Select(r => r.Values["area"]));
    }

    [Fact]
    public void With_missing_refuse_a_single_sheet_without_a_required_header_refuses_the_file()
    {
        using var ms = Book(wb => Fill(wb.Worksheets.Add("Strategies"), ["Code", "Title"], ["S-1", "Lube"]));

        var required = Read(ms, """{ "header": { "row": 1, "required": ["code", "frequency"] }, "columns": { "code": ["Code"], "frequency": ["Frequency", "Interval"] } }""");
        Assert.True(required.Refused);
        Assert.Equal("header-missing", required.RefusalCode);
        Assert.Contains("frequency", required.Refusal!.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.Empty(required.Refusal.MissingLanguages(["fa", "en"]));
        Assert.Empty(required.Rows);

        ms.Position = 0;
        var undetected = Read(ms, """{ "header": { "detect": { "scan": 6, "keys": ["tag"] } }, "columns": { "code": ["Code"] } }""");
        Assert.Equal("header-missing", undetected.RefusalCode);

        ms.Position = 0;
        var skipped = Read(ms, """{ "header": { "detect": { "scan": 6, "keys": ["tag"] }, "missing": "skip-sheet" }, "columns": { "code": ["Code"] } }""");
        Assert.False(skipped.Refused);
        Assert.Equal(["Strategies"], skipped.SkippedSheets);
    }

    [Fact]
    public void The_avl_profile_reads_exactly_as_before()
    {
        var parameters = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "definitions-system", "action", "core", "avl-import-stage.json")))!["payload"]!["parameters"]!.AsObject();
        var columns = parameters["columns"]!.AsObject().Select(c => (Source: c.Key, Field: c.Value!.GetValue<string>())).ToList();
        var options = StagedImportReader.Options.From(parameters);

        using var xlsx = Book(wb => Fill(wb.Worksheets.Add("AVL"),
            ["Discipline", "EquipmentGroupCode", "EquipmentGroupName", "CompanyName", "Origin", "Notes"],
            ["Instrumentation", "in-01", "Transmitters", "Yokogawa", "Japan", null],
            [null, null, null, null, null, null],
            ["Mechanical", "ME-02", "Pumps, Centrifugal", "  Flowserve ", "USA", "rev 8"]));
        var csv = "Discipline,EquipmentGroupCode,EquipmentGroupName,CompanyName,Origin\r\n" +
                  "Mechanical,ME-01,\"Pumps, Centrifugal\",\"Sulzer \"\"AG\"\"\",Switzerland\r\n" +
                  "Electrical,EL-02,Switchgear,Siemens,Germany\r\n";

        foreach (var (ext, bytes) in new[] { (".xlsx", xlsx.ToArray()), (".csv", Encoding.UTF8.GetBytes(csv)) })
        {
            var before = StagedImportParser.Read(new MemoryStream(bytes), ext, skipRows: 1, maxRows: StagedImportStageAction.DefaultMaxRows);
            var after = StagedImportReader.Read(new MemoryStream(bytes), ext, options);

            Assert.False(after.Refused);
            Assert.Equal(before.Select(r => r.RowNumber), after.Rows.Select(r => r.RowNumber));
            for (var i = 0; i < before.Count; i++)
                foreach (var (source, field) in columns)
                    Assert.Equal(before[i].Cells.GetValueOrDefault(source) ?? "", after.Rows[i].Values.GetValueOrDefault(field) ?? "");
        }

        // the old row cap still refuses the file
        var capped = StagedImportReader.Read(new MemoryStream(xlsx.ToArray()), ".xlsx", options with { MaxRows = 1 });
        Assert.Equal("max-rows", capped.RefusalCode);
    }
}
