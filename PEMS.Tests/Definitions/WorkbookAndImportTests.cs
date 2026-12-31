using System.Globalization;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using PEMS.Application.Expressions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1067, SCRUM-1070: the provider workbook (sheets of grid rows, a shipped form filled in) and the one-step import of a reference list. In memory, synthetic rows only.</summary>
public sealed class WorkbookAndImportTests
{
    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;
    private static XLWorkbook Open(byte[] bytes) => new(new MemoryStream(bytes));

    private const string Workbook = """
        { "fileName": "orders", "datasets": { "lines": { "source": "shop-lines" }, "totals": { "source": "shop-totals" } }, "sheetParam": "sheet",
          "sheets": [
            { "key": "lines", "name": { "fa": "سطرها", "en": "Lines" }, "dataset": "lines", "columns": [ { "field": "no", "header": { "fa": "شماره", "en": "No." } }, { "field": "day", "header": { "fa": "روز", "en": "Day" } } ] },
            { "key": "totals", "name": { "fa": "جمع", "en": "Totals" }, "dataset": "totals", "columns": [ { "field": "n", "header": { "fa": "تعداد", "en": "Count" } } ] } ] }
        """;

    [Fact]
    public void A_file_name_may_carry_the_asked_sheet_and_the_day()
    {
        var all = JsonNode.Parse("""[ { "key": "lines" }, { "key": "totals" } ]""")!.AsArray();
        string Name(string? asked) => PdfLayoutRenderer.FillText("orders-{{file.sheet}}-{{file.date}}",
            WorkbookProvider.Named(new Dictionary<string, JsonArray>(), all, WorkbookProvider.Chosen(all, asked), new DateTime(2026, 12, 24)), CultureInfo.GetCultureInfo("en"));
        Assert.Equal("orders-totals-20261224", Name("totals"));
        Assert.Equal("orders-all-20261224", Name(null));
    }

    [Fact]
    public void Each_sheet_shows_its_rows_with_numbers_and_dates_as_such()
    {
        var parameters = Obj(Workbook);
        Assert.Empty(new WorkbookProvider().ValidateParameters(parameters));
        var data = new Dictionary<string, JsonArray> { ["lines"] = (JsonArray)JsonNode.Parse("""[ { "no": "=1+1", "day": "2026-12-23T00:00:00" } ]""")!, ["totals"] = (JsonArray)JsonNode.Parse("""[ { "n": 4 } ]""")! };
        using var book = Open(WorkbookProvider.Sheets(WorkbookProvider.Chosen((JsonArray)parameters["sheets"]!, null), data, CultureInfo.GetCultureInfo("en")));
        Assert.Equal(["Lines", "Totals"], book.Worksheets.Select(w => w.Name));
        var lines = book.Worksheet("Lines");
        Assert.Equal("No.", lines.Cell(1, 1).GetString());
        Assert.Equal("=1+1", lines.Cell(2, 1).GetString());   // a text is never evaluated
        Assert.False(lines.Cell(2, 1).HasFormula);
        Assert.Equal(new DateTime(2026, 12, 23), lines.Cell(2, 2).GetDateTime());
        Assert.Equal(4, book.Worksheet("Totals").Cell(2, 1).GetDouble());
    }

    [Fact]
    public void One_sheet_may_be_asked_by_its_key_and_an_unknown_key_gives_all()
    {
        var sheets = (JsonArray)Obj(Workbook)["sheets"]!;
        Assert.Equal("totals", Assert.Single(WorkbookProvider.Chosen(sheets, "Totals"))["key"]!.GetValue<string>());
        Assert.Equal(2, WorkbookProvider.Chosen(sheets, "other").Count);
    }

    [Theory]
    [InlineData("\"dataset\": \"totals\", ", "\"dataset\": \"other\", ", "/sheets/1/dataset")]
    [InlineData("\"sheetParam\": \"sheet\"", "\"sheetParams\": \"sheet\"", "/sheetParams")]
    [InlineData("\"source\": \"shop-totals\"", "\"from\": \"shop-totals\"", "/datasets/totals/from")]
    public void A_wrong_workbook_is_refused_at_its_place(string good, string bad, string pointer)
        => Assert.Contains(new WorkbookProvider().ValidateParameters(Obj(Workbook.Replace(good, bad, StringComparison.Ordinal))), e => e.Pointer == pointer);

    [Fact]
    public void A_template_must_be_a_shipped_file()
        => Assert.Contains(new WorkbookProvider().ValidateParameters(Obj("""{ "fileName": "x", "datasets": { "a": { "source": "s" } }, "template": "../secret.xlsx", "cells": { "B7": "{{a.no}}" } }""")), e => e.Pointer == "/template");

    // ---- record.import

    private static MemoryStream Sheet(params object?[][] rows)
    {
        using var book = new XLWorkbook();
        var page = book.Worksheets.Add("List");
        for (var r = 0; r < rows.Length; r++) for (var c = 0; c < rows[r].Length; c++) if (rows[r][c] is { } value) page.Cell(r + 1, c + 1).SetValue(value is int n ? n : XLCellValue.FromObject(value));
        var stream = new MemoryStream();
        book.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void The_lines_of_the_first_sheet_are_read_without_headings_and_empty_rows()
    {
        var lines = StagedImportReader.Lines(Sheet(["The list"], ["Code", "Name"], [10100, " Red "], [null, ""], ["B2", "Blue"]), 2, 1, ["code"], 10)!;
        Assert.Equal([(3, "10100", "Red"), (5, "B2", "Blue")], lines.Select(l => (l.Row, l.Cells[0], l.Cells[1])));
        Assert.Null(StagedImportReader.Lines(Sheet(["a"], ["b"], ["c"]), 1, 0, [], 2));   // more than the largest number of rows
    }

    [Fact]
    public void A_held_row_is_written_only_when_something_differs()
    {
        var held = new Dictionary<string, object?> { ["name"] = "Red", ["is-active"] = true };
        var settle = new Dictionary<string, object?> { ["to-confirm"] = false };
        Assert.Empty(RecordImportAction.ChangedValues(held, new Dictionary<string, object?> { ["name"] = "Red", ["is-active"] = true }, settle));
        var changes = RecordImportAction.ChangedValues(held, new Dictionary<string, object?> { ["name"] = "Dark red", ["is-active"] = true }, settle);
        Assert.Equal(["name", "to-confirm"], changes.Keys.Order());
    }

    [Theory]
    [InlineData("""{ "model": "shop.colour", "file": "file", "columns": ["code", "name"], "key": "code", "header": ["Code"], "values": { "is-old": "endsWith(lower(row.name), '(old)')" } }""", null)]
    [InlineData("""{ "model": "shop.colour", "columns": ["code", "name"], "key": "number" }""", "/key")]
    [InlineData("""{ "model": "shop.colour", "columns": ["code"], "key": "code", "existing": "replace" }""", "/existing")]
    [InlineData("""{ "model": "shop.colour", "columns": ["code"], "key": "code", "values": { "name": "values.code" } }""", "/values/name")]
    public void The_parameters_of_the_import_are_checked(string json, string? pointer)
    {
        var errors = new RecordImportAction(null!, null!).ValidateParameters(Obj(json));
        if (pointer is null) Assert.Empty(errors); else Assert.Contains(errors, e => e.Pointer == pointer);
    }

    [Theory]
    [InlineData("""{ "model": "shop.item", "columns": ["colour", "-", "note", "-"], "key": "colour", "existing": "fill", "lookups": { "colour": { "code": "code", "name": "name", "aliases": "other-names" } } }""", null)]
    [InlineData("""{ "model": "shop.item", "columns": ["code", "colour"], "key": "code", "keyOptional": true }""", null)]
    [InlineData("""{ "model": "shop.item", "columns": ["code", "colour"], "key": "code", "keyOptional": "yes" }""", "/keyOptional")]
    [InlineData("""{ "model": "shop.item", "columns": ["code"], "key": "code", "lookups": { "colour": { "name": "name" } } }""", "/lookups/colour")]
    [InlineData("""{ "model": "shop.item", "columns": ["code"], "key": "code", "lookups": { "code": { "label": "Name" } } }""", "/lookups/code/label")]
    [InlineData("""{ "model": "shop.item", "columns": ["-", "code"], "key": "-" }""", "/key")]
    public void The_lookup_columns_of_the_import_are_checked(string json, string? pointer)
    {
        var errors = new RecordImportAction(null!, null!).ValidateParameters(Obj(json));
        if (pointer is null) Assert.Empty(errors); else Assert.Contains(errors, e => e.Pointer == pointer);
    }

    [Theory]
    [InlineData("pnt", 1, null)]              // the code, without case
    [InlineData("Deep  Blue", 2, null)]       // the name, with a double space
    [InlineData("navy", 2, null)]             // another name
    [InlineData("", null, null)]                // an empty cell stays empty
    [InlineData("Grey", null, "\"Grey\" was not found or is inactive")]
    [InlineData("Old", null, "\"Old\" was not found or is inactive")]
    [InlineData("royal", null, "\"royal\" fits several rows")]   // another name of one row, the code of another
    [InlineData("Twin", null, "\"Twin\" fits several rows")]
    public void A_lookup_cell_names_exactly_one_active_row(string text, int? id, string? problem)
    {
        StagedImportClassifier.LookupCandidate[] colours = [new(1, "PNT", "Paint"), new(2, "B2", "Deep Blue", ["Navy", "Royal"]), new(3, "C3", "Old", Active: false), new(4, "T1", "Twin"), new(5, "T2", "Twin"), new(6, "Royal", "Marine")];
        var item = new RecordModel("shop.item", [new RecordField("code", "text"), new RecordField("colour", "lookup")], "code", null, null, null, null, null, null);
        var texts = new Dictionary<string, string> { ["code"] = "X1", ["colour"] = text };
        var (values, problems) = StagedImportClassifier.ValuesOf(item, texts,
            new Dictionary<string, IReadOnlyList<StagedImportClassifier.LookupCandidate>> { ["colour"] = colours }, null);
        Assert.Equal(problem, RecordImportAction.Unnamed(problems, texts)?.Texts["en"]);
        Assert.Equal("X1", values["code"]);
        Assert.Equal(id, values["colour"]);
    }

    [Fact]
    public void A_wrong_cell_or_worked_out_value_of_the_import_is_told_with_its_title_in_both_languages()   // SCRUM-1469: the line said only the name of the field
    {
        var item = ModelRecords.Parse("shop", "item", Obj("""
            { "fields": [ { "slug": "code", "type": "text", "maxLength": 20 }, { "slug": "check-interval", "type": "number", "title": { "fa": "بازه‌ی بررسی", "en": "Check interval" } } ] }
            """));
        void Told(PEMS.UI.Abstractions.TranslatableText? text)
        {
            Assert.Equal("Check interval: invalid value 'soon'", text?.Texts["en"]);
            Assert.Equal("بازه‌ی بررسی: مقدار «soon» معتبر نیست", text?.Texts["fa"]);
        }

        var (values, problems) = StagedImportClassifier.ValuesOf(item, new Dictionary<string, string> { ["code"] = "X1", ["check-interval"] = "soon" },
            new Dictionary<string, IReadOnlyList<StagedImportClassifier.LookupCandidate>>(), null);
        Told(Assert.Single(problems).Text);
        PEMS.UI.Abstractions.TranslatableText? Worked(string code) => RecordImportAction.WorkOut(item,
            new Dictionary<string, CompiledExpression> { ["check-interval"] = ExpressionCompiler.Compile("row.code", RecordImportAction.Roots) },
            new Dictionary<string, string> { ["code"] = code }, values, null);
        Told(Worked("soon"));
        Assert.Null(Worked("12"));
        Assert.Equal(12, Convert.ToInt32(values["check-interval"]));
    }

    [Fact]
    public void Filling_a_held_row_writes_only_its_empty_fields()
    {
        Assert.True(StagedImportClassifier.FillsBlank("", "L-1"));
        Assert.True(StagedImportClassifier.FillsBlank(null, 12));
        Assert.False(StagedImportClassifier.FillsBlank("Pump", "Valve"));
        Assert.False(StagedImportClassifier.FillsBlank(null, null));
    }

    // ---- record.read

    [Theory]
    [InlineData("""{ "model": "shop.order", "match": { "number": "no" }, "optional": true }""", null)]
    [InlineData("""{ "model": "shop.order", "optional": true }""", "/optional")]
    public void A_read_may_find_nothing_only_with_a_match(string json, string? pointer)
    {
        var errors = new RecordReadAction(null!).ValidateParameters(Obj(json));
        if (pointer is null) Assert.Empty(errors); else Assert.Contains(errors, e => e.Pointer == pointer);
    }
}
