using System.Text.Json.Nodes;
using ClosedXML.Excel;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, e04): the MRS ledger import is the import profile mrs-import of the model warehouse.material-item, in place of the deleted MrsImportService, its page operations and
/// its header map. Spec tests on the SHIPPED profile and on the staged import parts it needed (StagedImportUse): the existing record found by a field's text, a repeat that is committed against the
/// record the first line made, the posting per line, the code a new record takes, the cells kept with a line, the sheet the form names, the capture, date and number normalizers.
/// Pure: a workbook built in the test, no database (the commit against SQL Server is not covered here).
/// </summary>
public sealed class MrsImportShippedTests
{
    private static JsonObject Profile() => (JsonObject)ShippedDefinitions.Payload("action", "mrs-import-stage")["parameters"]!;

    private static RecordType Type() => ModelRecords.Parse("warehouse", "material-item", ShippedDefinitions.Payload("model", "warehouse.material-item").ToJsonString());

    private static StagedImportClassifier.SourceRow Line(int number, string? description, string? code = null, string? mrsNo = null, string? received = null, string? supplier = null)
        => new("Sheet1", number, new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["description"] = description, ["material-code"] = code, ["uom"] = null, ["discipline"] = null, ["vendor"] = supplier, ["size"] = null,
            ["mrs-no"] = mrsNo, ["warehouse"] = mrsNo, ["warehouse-code"] = mrsNo, ["qty-received"] = received, ["qty-issued"] = null, ["date-received"] = null,
        });

    private static StagedImportClassifier.ExistingTarget Item(int id, string code, string description)
        => new(id, new Dictionary<string, object?>(StringComparer.Ordinal) { ["material-code"] = code, ["description"] = description });

    private static StagedImportClassifier.Data Data(params StagedImportClassifier.ExistingTarget[] items)
    {
        var profile = Profile();
        var warehouses = StagedImportUse.Normalised([new StagedImportClassifier.LookupCandidate(3, "WH-A", "Store A"), new StagedImportClassifier.LookupCandidate(4, "wh-b", "Store B")],
            (JsonObject)profile["lookups"]!["warehouse"]!);
        return new StagedImportClassifier.Data(
            Lookups: new Dictionary<string, IReadOnlyList<StagedImportClassifier.LookupCandidate>>(StringComparer.Ordinal) { ["warehouse"] = warehouses },
            Existing: items.ToDictionary(i => StagedImportUse.Unkeyed(i.Id), i => i, StringComparer.Ordinal));
    }

    [Fact]
    public void The_shipped_profile_is_valid_and_the_old_operations_are_gone()
    {
        Assert.Empty(new StagedImportStageAction(null!, null!).ValidateParameters(Profile()));
        foreach (var verb in new[] { "commit", "discard", "reject", "errors", "template" })
            Assert.True(ShippedDefinitions.Exists("action", "mrs-import-" + verb));
        foreach (var gone in new[] { "mrs-import-upload", "mrs-import-commit-status", "mrs-import-reject-status" })
            Assert.False(ShippedDefinitions.Exists("action", gone));
        Assert.False(ShippedDefinitions.ContainerExists("screen", "core.mrs-import-review"));
        var screen = ShippedDefinitions.ContainerPayload("screen", "core.mrs-import");
        Assert.Contains("mrs-import-review", ((JsonArray)screen["screen"]!["replaces"]!).Select(n => (string)n!));
        var forms = (JsonObject)screen["forms"]!;
        Assert.Equal("mrs-import-stage", (string)forms["mrs-import-upload"]!["payload"]!["actionKey"]!);
        foreach (var form in new[] { "mrs-import-commit", "mrs-import-discard", "mrs-import-reject" })
            Assert.Equal(form, (string)forms[form]!["payload"]!["actionKey"]!);
        // the old permissions: upload and reject with Create, commit with Approve
        var permissions = (JsonObject)Profile()["permissions"]!;
        Assert.Equal("MrsImport.Create", (string)permissions["stage"]!);
        Assert.Equal("MrsImport.Approve", (string)permissions["commit"]!);
        Assert.Equal("MrsImport.Create", (string)permissions["reject"]!);
        Assert.Equal("MrsImport.View", (string)permissions["read"]!);
    }

    private static MemoryStream Book()
    {
        using var wb = new XLWorkbook();
        var small = wb.Worksheets.Add("Small");
        small.Cell(1, 1).Value = "DESCRIPTION"; small.Cell(2, 1).Value = "only line";
        var ledger = wb.Worksheets.Add("Ledger");
        ledger.Cell(1, 1).Value = "store ledger 1404";
        string[] head = ["MRS NO.", "ITEM CODE", "DESCRIPTION PACKING LIST", "UNT", "QTY RECIVED", "QTY check", "QTY CHECK", "QTY (MIV)", "Odd Column"];
        for (var c = 0; c < head.Length; c++) ledger.Cell(2, c + 1).Value = head[c];
        ledger.Cell(3, 1).Value = "WH-A-0026"; ledger.Cell(3, 2).Value = "G-4"; ledger.Cell(3, 3).Value = "Gasket 4 inch"; ledger.Cell(3, 4).Value = "EA"; ledger.Cell(3, 5).Value = "1,250.5";
        ledger.Cell(3, 6).Value = "ok"; ledger.Cell(3, 7).Value = "12"; ledger.Cell(3, 8).Value = "3"; ledger.Cell(3, 9).Value = "x";
        ledger.Cell(4, 1).Value = "B-0001"; ledger.Cell(4, 3).Value = "Bolt M12";
        ledger.Cell(5, 1).Value = "B-0002";   // a line with an MRS number and no description is kept as an invalid line
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void The_ledger_sheet_is_the_one_with_most_rows_or_the_one_the_form_names_and_its_header_row_is_found_by_the_description_column()
    {
        var profile = Profile();
        var read = StagedImportReader.Read(Book(), ".xlsx", StagedImportReader.Options.From(profile, []));

        Assert.False(read.Refused);
        var sheet = Assert.Single(read.Sheets);
        Assert.Equal("Ledger", sheet.Name);
        Assert.Equal(2, sheet.HeaderRow);
        Assert.Equal(3, read.Rows.Count);
        var first = read.Rows[0];
        Assert.Equal("Gasket 4 inch", first.Values["description"]);
        Assert.Equal("G-4", first.Values["material-code"]);
        Assert.Equal("WH-A-0026", first.Values["mrs-no"]);
        Assert.Equal("WH-A-0026", first.Values["warehouse"]);   // the same column is read for the warehouse and its code
        Assert.Equal("1,250.5", first.Values["qty-received"]);
        Assert.Equal("", read.Rows[2].Values["description"]);

        Assert.Null(StagedImportUse.SheetFrom(profile, new Dictionary<string, string?> { ["sheetName"] = " " }));
        var named = StagedImportUse.SheetFrom(profile, new Dictionary<string, string?> { ["sheetName"] = " small " });
        Assert.Equal("small", named);
        var other = StagedImportReader.Read(Book(), ".xlsx", StagedImportReader.Options.From(profile, []) with { SheetMode = "named", SheetName = named });
        Assert.Equal("Small", Assert.Single(other.Sheets).Name);
    }

    [Fact]
    public void Every_filled_cell_of_a_line_is_kept_with_the_stable_name_of_its_header()
    {
        var profile = Profile();
        var read = StagedImportReader.Read(Book(), ".xlsx", StagedImportReader.Options.From(profile, []));
        var kept = StagedImportUse.Kept.From(profile["cells"] as JsonObject, read)!;

        var cells = kept.Of("Ledger", 3)!.Select(c => ((string)c!["header"]!, (string?)c["name"], (string)c["value"]!, (int)c["column"]!)).ToList();
        Assert.Equal(9, cells.Count);
        Assert.Contains(("MRS NO.", "MRSNumber", "WH-A-0026", 1), cells);
        Assert.Contains(("DESCRIPTION PACKING LIST", "Description", "Gasket 4 inch", 3), cells);
        Assert.Contains(("UNT", "Unit", "EA", 4), cells);
        Assert.Contains(("QTY check", "QtyCheck", "ok", 6), cells);            // the exact text first: two headers that differ only by case mean two things
        Assert.Contains(("QTY CHECK", "CheckedQuantity", "12", 7), cells);
        Assert.Contains(("QTY (MIV)", "MIVQuantity", "3", 8), cells);          // the ignored characters are left out before the name is looked up
        Assert.Contains(("Odd Column", null, "x", 9), cells);                  // a header without a name is kept, not dropped and not guessed
        Assert.Equal(2, kept.Of("Ledger", 4)!.Count);                          // empty cells are not kept
        Assert.Null(StagedImportUse.Kept.From(null, read));
    }

    [Fact]
    public void A_line_is_matched_to_the_item_by_its_code_then_by_its_description_else_it_is_new_and_a_repeat_uses_the_first_line()
    {
        var rows = StagedImportClassifier.Classify(Type(), Profile(),
        [
            Line(3, "anything at all", code: "g-4", mrsNo: "WH-A-0026", received: "10"),         // the code of item 11, whatever the description
            Line(4, "GASKET  4 INCH spiral wound", mrsNo: "wh-b-7"),                            // near the description of item 11
            Line(5, "Bolt M12", mrsNo: "ZZ-1", supplier: "Acme"),                               // new; ZZ is no warehouse
            Line(6, "bolt   m12", mrsNo: "0026-A"),                                             // a repeat of line 5; no warehouse token
            Line(7, null, mrsNo: "WH-A-1"),                                                     // no description
        ], Data(Item(11, "G-4", "Gasket 4 inch spiral wound"), Item(12, "X-1", "Flange 2 inch"))).Rows;

        Assert.Equal(["MatchedExisting", "MatchedExisting", "New", "DuplicateInBatch", "Invalid"], rows.Select(r => r.Status));
        Assert.Equal(new int?[] { 11, 11, null, null, null }, rows.Select(r => r.TargetRecordId).ToArray());
        Assert.All(rows.Take(2), r => { Assert.Equal(StagedImportClassifier.Outcomes.Update, r.Outcome); Assert.Null(r.Changes); Assert.True(r.Include); });   // nothing of the item changes
        Assert.Equal(3, rows[0].Values["warehouse"]);
        Assert.Equal("A", rows[0].Values["warehouse-code"]);
        Assert.Equal("10", rows[0].Values["qty-received"]);
        Assert.Equal("WH-A-0026", rows[0].Values["mrs-no"]);
        Assert.Equal(4, rows[1].Values["warehouse"]);

        var fresh = rows[2];
        Assert.Equal(StagedImportClassifier.Outcomes.New, fresh.Outcome);
        Assert.Equal(StagedImportClassifier.Levels.Warning, fresh.Level);   // the warehouse was not found: said at the stage, the line can still be committed
        Assert.False(fresh.Values.ContainsKey("warehouse"));
        Assert.Equal("ZZ", fresh.Values["warehouse-code"]);
        Assert.Equal("Acme", fresh.Creates!["vendor"]);
        Assert.Equal(true, fresh.Values["is-stock-item"]);

        var repeat = rows[3];
        Assert.Equal(StagedImportClassifier.Outcomes.DuplicateInFile, repeat.Outcome);
        Assert.True(repeat.Use);
        Assert.True(repeat.Include);
        Assert.Equal(fresh.IdentityKey, repeat.IdentityKey);
        Assert.Equal("", repeat.Values["warehouse-code"]);   // no token: the made code says GEN

        Assert.Equal(StagedImportClassifier.Levels.Error, rows[4].Level);
        Assert.False(rows[4].Include);
    }

    [Fact]
    public void A_partial_commit_takes_the_lines_of_a_status_plans_a_repeat_as_a_write_and_refuses_invalid_lines()
    {
        var classified = StagedImportClassifier.Classify(Type(), Profile(),
            [Line(3, "Bolt M12"), Line(4, "bolt m12"), Line(5, null, mrsNo: "A-1"), Line(6, "anything", code: "G-4")], Data(Item(11, "G-4", "Gasket"))).Rows;
        var staged = classified.Select((r, i) => StagedImportCommit.StagedRow.FromStaged(new Dictionary<string, object?>
        {
            ["id"] = i + 1, ["rowNumber"] = r.SourceRowNumber, ["decision"] = r.Include ? StagedImportCommit.Include : "Exclude", ["level"] = r.Level, ["rowStatus"] = r.Status,
            ["classification"] = r.Status, ["targetRecordId"] = r.TargetRecordId, ["resolvedJson"] = StagedImportCommit.ResolvedJson(r, null),
        })).ToList();
        var options = StagedImportCommit.Options.From(Profile());
        Assert.True(options.Partial);

        Assert.NotNull(StagedImportCommit.Plan(staged, options, null).Refusal);   // the lines are chosen, never the whole batch by default
        StagedImportCommit.Planned By(string status) => StagedImportCommit.Plan(staged, options, StagedImportCommit.Selection.From(new Dictionary<string, string?> { ["status"] = status }));
        Assert.Equal([(StagedImportCommit.Steps.Create, 1)], By("New").Steps.Where(s => s.RowId is not null).Select(s => (s.Kind, s.RowId!.Value)));
        Assert.Equal([(StagedImportCommit.Steps.Create, 2)], By("DuplicateInBatch").Steps.Where(s => s.RowId is not null).Select(s => (s.Kind, s.RowId!.Value)));   // it uses the record of its key at the commit
        Assert.Equal([(StagedImportCommit.Steps.Update, 4)], By("MatchedExisting").Steps.Where(s => s.RowId is not null).Select(s => (s.Kind, s.RowId!.Value)));
        Assert.NotNull(By("Invalid").Refusal);
    }

    [Fact]
    public void The_posting_of_a_line_receives_and_issues_on_the_stock_row_of_the_item_and_the_warehouse()
    {
        var profile = Profile();
        var errors = new List<DefinitionFieldError>();
        RecordPosting.Check(profile["post"], "/post", errors, action: false);
        Assert.Empty(errors);

        var legs = (JsonArray)profile["post"]!["legs"]!;
        Assert.Equal(["Receipt", "Issue"], legs.Select(l => ((string)l!["ledger"]!["values"]!["transaction-type"]!).Trim('\'')));
        Assert.All(legs, l => Assert.Equal("warehouse.stock", (string)l!["balance"]!));
        Assert.All(legs, l => Assert.Equal("null", (string)l!["key"]!["storage-location"]!));   // the row without a location, as the old import
        Assert.All(legs, l => Assert.Equal("'MrsImport'", (string)l!["ledger"]!["values"]!["reference-type"]!));

        var payload = new JsonObject { ["description"] = "Bolt", ["warehouse"] = 3, ["qty-received"] = "1250.5", ["mrs-no"] = "WH-A-1", ["size"] = null, [StagedImportUse.CellsKey] = new JsonArray() };
        var posted = StagedImportUse.Posted(payload, 7, 42);
        Assert.Equal("3", posted["warehouse"]);
        Assert.Equal("7", posted["batchId"]);
        Assert.Equal("42", posted["stagedRowId"]);
        Assert.Null(posted["size"]);
        Assert.False(posted.ContainsKey(StagedImportUse.CellsKey));

        var stock = ShippedDefinitions.Payload("model", "warehouse.stock");
        stock.Remove("adopt");
        var stockType = ModelRecords.Parse("warehouse", "stock", stock);
        var roots = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["record"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = 11 },
            ["posted"] = posted.ToDictionary(p => p.Key, p => (object?)p.Value, StringComparer.Ordinal),
            ["user"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = "u" },
        };
        var balance = new Dictionary<string, object?>(StringComparer.Ordinal) { ["on-hand-quantity"] = 4m };
        var (changes, delta, problem) = RecordPosting.Change((JsonObject)legs[0]!, stockType, balance, roots, "u", DateTime.Now);
        Assert.Null(problem);
        Assert.Equal(1254.5m, RecordPosting.Number(changes!["on-hand-quantity"]));
        Assert.Equal(1250.5m, RecordPosting.Number(delta["on-hand-quantity"]));

        // a line without a received quantity changes nothing on the receipt leg (the stock row is still made by the leg, as the old import made it)
        ((Dictionary<string, object?>)roots["posted"]!).Remove("qty-received");
        var (none, _, _) = RecordPosting.Change((JsonObject)legs[0]!, stockType, balance, roots, "u", DateTime.Now);
        Assert.Empty(none!);
    }

    [Theory]
    [InlineData("WH-A-0026", "A")]
    [InlineData("wh-kh-12", "KH")]
    [InlineData("pip-0007", "PIP")]
    [InlineData("WH", "WH")]
    [InlineData("0026-A", "")]
    [InlineData("A12-7", "")]
    public void The_warehouse_token_of_an_mrs_number_is_captured_as_the_old_import_read_it(string mrsNo, string token)
        => Assert.Equal(token, StagedImportParser.Normalize(mrsNo, (string)Profile()["normalizers"]!["warehouse"]!));

    [Fact]
    public void The_capture_date_and_number_normalizers()
    {
        Assert.Equal("12", StagedImportParser.Normalize(" ab-12,x ", "trim,capture:^[a-z]+-(\\d+),x$"));   // the pattern is the rest of the spec, commas included
        Assert.Equal("", StagedImportParser.Normalize("zz", "capture:^(\\d+)$"));
        Assert.Equal("ab", StagedImportParser.Normalize("ab", "capture:^[a-z]+$"));   // a pattern without a group gives the match
        Assert.Equal("", StagedImportParser.Normalize("ab", "capture:("));          // a pattern that is no pattern captures nothing

        Assert.Equal("2022-08-03T00:00:00", StagedImportParser.Normalize("1401/05/12", "date"));   // a Jalali year, month and day
        Assert.Equal("2026-03-01T00:00:00", StagedImportParser.Normalize("2026-03-01", "date"));
        Assert.Equal("", StagedImportParser.Normalize("soon", "date"));
        Assert.Equal("", StagedImportParser.Normalize("1401/13/40", "date"));

        Assert.Equal("1250.5", StagedImportParser.Normalize(" 1,250.5 ", "number"));
        Assert.Equal("", StagedImportParser.Normalize("ten", "number"));
    }

    [Fact]
    public void A_new_item_takes_the_made_code_when_its_own_is_empty_or_held()
    {
        var template = (string)Profile()["taken"]!["material-code"]!;
        object? With(string name) => name switch { StagedImportUse.StagedId => 42, "warehouse-code" => "KH", _ => null };
        object? Without(string name) => name == StagedImportUse.StagedId ? 42 : null;
        Assert.Equal("MRS-KH-42", StagedImportTemplates.Text(template, With));
        Assert.Equal("MRS-GEN-42", StagedImportTemplates.Text(template, Without));
        Assert.Equal(100, Type().Field("material-code")!.MaxLength);   // a longer code is refused by the item's own field, the line stays pending with the reason
    }

    [Fact]
    public void The_existing_record_of_a_line_is_the_first_one_a_rule_finds()
    {
        var existing = JsonNode.Parse("""{ "mode": "use", "match": [ { "field": "code", "how": "same" }, { "field": "name", "how": "near" } ] }""");
        StagedImportClassifier.ExistingTarget Row(int id, string code, string name) => new(id, new Dictionary<string, object?> { ["code"] = code, ["name"] = name });
        var pool = new StagedImportUse.Pool(existing, [Row(2, "B", "Pipe 2 inch sch 40"), Row(1, "a", "Pipe 2 inch"), Row(3, "A", "Valve")]);
        Dictionary<string, object?> Of(string? code, string? name) => new() { ["code"] = code, ["name"] = name };

        Assert.True(pool.Any);
        Assert.Equal(1, pool.Find(Of(" A ", "Valve"))!.Id);        // the code first, the lowest id of the rows that hold it
        Assert.Equal(3, pool.Find(Of(null, "valve"))!.Id);
        Assert.NotNull(pool.Find(Of("zz", "pipe  2 INCH")));       // spaces and case do not count
        Assert.Null(pool.Find(Of("zz", "gasket")));
        Assert.False(new StagedImportUse.Pool(JsonNode.Parse("\"update\""), []).Any);
        Assert.True(StagedImportUse.Uses(Profile()));
        Assert.True(StagedImportUse.Matches(Profile()));
    }

    [Fact]
    public void The_check_refuses_a_profile_that_names_these_parts_wrongly()
    {
        JsonObject With(Action<JsonObject> change) { var p = (JsonObject)Profile().DeepClone(); change(p); return p; }
        IReadOnlyList<DefinitionFieldError> Check(JsonObject p) => new StagedImportStageAction(null!, null!).ValidateParameters(p);

        Assert.Contains(Check(With(p => p["existing"]!["match"]![0]!["how"] = "like")), e => e.Pointer == "/existing/match/0/how");
        Assert.Contains(Check(With(p => p["existing"]!["match"] = new JsonArray())), e => e.Pointer == "/existing/match");
        Assert.Contains(Check(With(p => p["inFileDuplicate"] = "merge")), e => e.Pointer == "/inFileDuplicate");
        Assert.Contains(Check(With(p => p["cells"]!["other"] = new JsonObject())), e => e.Pointer == "/cells");
        Assert.Contains(Check(With(p => p["taken"] = "x")), e => e.Pointer == "/taken");
        Assert.Contains(Check(With(p => p["sheets"]!["nameFrom"] = "")), e => e.Pointer == "/sheets/nameFrom");
        Assert.Contains(Check(With(p => p["post"]!["legs"] = new JsonArray())), e => e.Pointer == "/post/legs");
        Assert.Contains(Check(With(p => p["lookups"]!["warehouse"]!["codeNormalizer"] = " ")), e => e.Pointer == "/lookups/warehouse/codeNormalizer");
    }
}
