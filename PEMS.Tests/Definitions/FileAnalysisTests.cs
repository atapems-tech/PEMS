using System.Text.Json.Nodes;
using PEMS.Application.AI.Models;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1374: what the AI reads in a file is a data source (file-analysis), so the intake, the analysis of a document's file and the table extraction are definitions over it. The steps that go with it:
/// another action in the background (action.queue) and one run per uploaded file (file.upload-each).
/// </summary>
public sealed class FileAnalysisTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 9, 30, 0);

    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static JsonObject Step(string action, int index) => (JsonObject)ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]![index]!;

    private static Task<ActionOutcome> Compute(JsonObject step, params (string Name, string? Value)[] values)
        => new ValuesComputeStep().ExecuteAsync(new ActionInvocation(values.ToDictionary(v => v.Name, v => v.Value), "en", [], "tester", step["parameters"] as JsonObject), CancellationToken.None);

    // ---- the source ----

    [Theory]
    [InlineData("nai", "table-text")]
    [InlineData("ai", "table")]
    [InlineData(null, "table")]
    public void The_way_to_read_is_the_first_condition_that_holds_or_the_named_one(string? mode, string expected)
        => Assert.Equal(expected, FileAnalysisProvider.ReadOf("table", """{ "table-text": "param.mode == 'nai'" }""", mode is null ? new Dictionary<string, string?>() : new Dictionary<string, string?> { ["mode"] = mode }));

    [Fact]
    public void The_head_has_every_column_whether_a_document_a_table_or_nothing_was_read()
    {
        var document = FileAnalysisProvider.Head(new AIAnalysisResult
        {
            Confidence = 0.9, Keywords = ["a", "b"], ExtractedTags = ["P-1"],
            ExtractedData = new() { DocumentInfo = new() { DocumentNo = "D-1", RelatedMRNumber = "MR-2" }, EquipmentTags = [new() { TagNumber = "P-1" }] },
        });
        var table = FileAnalysisProvider.Head(new AIAnalysisResult { ExtractedTableData = new() { DocumentInfo = new() { DocumentNo = "T-1", Area = "A" }, RowCount = 3 }, Warnings = ["cut"] });
        var failed = FileAnalysisProvider.Head(new AIAnalysisResult { Success = false, ErrorMessage = "no text" });

        Assert.Equal((true, "D-1", "MR-2", "P-1", "a, b"), (document["described"], document["documentNo"], document["relatedMRNumber"], document["firstTag"], document["keywords"]));
        Assert.Equal((true, "T-1", "A", 3, 1), (table["described"], table["documentNo"], table["area"], table["rowCount"], table["warningCount"]));
        Assert.Equal((false, false, "no text", null), (failed["described"], failed["success"], failed["error"], failed["documentNo"]));
        Assert.Equal(document.Keys.Order(), failed.Keys.Order());
        Assert.Equal(document.Keys.Order(), table.Keys.Order());
    }

    [Theory]
    [InlineData("""{ "source": "scan-file", "args": { "id": "param:id" }, "file": "path", "name": "name", "read": "document", "part": "tags" }""", true)]
    [InlineData("""{ "source": "scan-file", "file": "path", "name": "name", "read": "picture", "part": "tags" }""", false)]
    [InlineData("""{ "source": "scan-file", "file": "path", "name": "name", "read": "document", "part": "colours" }""", false)]
    [InlineData("""{ "source": "scan-file", "file": "path", "name": "name", "read": "table", "part": "rows", "readWhen": { "table-text": "param.mode ==" } }""", false)]
    [InlineData("""{ "file": "path", "name": "name", "read": "document", "part": "tags" }""", false)]
    public void The_inputs_are_checked(string parameters, bool valid) => Assert.Equal(valid, new FileAnalysisProvider(null!).ValidateParameters(Obj(parameters)).Count == 0);

    [Theory]
    [InlineData("""{ "action": "scan-read", "pass": ["id"], "failed": "scan-failed" }""", true)]
    [InlineData("""{ "action": "scan-read" }""", false)]
    [InlineData("""{ "action": "Scan Read", "pass": ["id"] }""", false)]
    public void A_queued_action_names_what_it_is_given(string parameters, bool valid) => Assert.Equal(valid, new ActionQueueStep(null!).ValidateParameters(Obj(parameters)).Count == 0);

    [Fact]
    public void An_upload_of_many_files_names_the_steps_of_one()
    {
        var step = new FileUploadEachStep(null!, null!, null);
        Assert.Empty(step.ValidateParameters(Obj("""{ "field": "files", "profile": "attachment", "folder": "scans", "maxFiles": 5, "steps": [ { "handler": "record.create" } ] }""")));
        Assert.NotEmpty(step.ValidateParameters(Obj("""{ "field": "files", "profile": "attachment", "folder": "scans" }""")));
        Assert.NotEmpty(step.ValidateParameters(Obj("""{ "field": "files", "profile": "attachment", "folder": "scans", "maxFiles": 0, "steps": [ { "handler": "record.create" } ] }""")));
    }

    [Fact]
    public void Only_a_record_the_condition_holds_for_is_found_by_the_semantic_search()
    {
        var type = ModelRecords.Parse("ai", "file", ShippedDefinitions.Payload("model", "ai.file"));
        Assert.NotNull(RecordIndex.Plan(type, ShippedRows.Row(("id", 1), ("file-name", "a.pdf"), ("intake-stage", "Uploaded"))));
        Assert.Null(RecordIndex.Plan(type, ShippedRows.Row(("id", 1), ("file-name", "a.pdf"), ("intake-stage", null))));
        Assert.Equal("not isEmpty(row['intake-stage'])", (string?)ShippedDefinitions.ContainerPayload("model", "ai.file")["index"]!["when"]);   // the attachments of letters stay out
    }

    // ---- the intake ----

    [Theory]
    [InlineData("1", "1", "MDR", "High", "MDR", "PendingManualClassification")]
    [InlineData("0", "1", "MDR", "Medium", "MDR", "PendingEngineeringReview")]
    [InlineData("0", "0", null, "Low", "Unrouted", "PendingManualClassification")]
    public async Task The_confidence_and_the_rule_decide_where_a_file_waits(string high, string medium, string? target, string level, string module, string stage)
    {
        var outcome = await Compute(Step("intake-classify", 5), ("high", high), ("medium", medium), ("routed", target));
        Assert.True(outcome.Ok, outcome.FormError?.ToString());
        Assert.Equal((level, module, stage), (outcome.Returned!["level"], outcome.Returned["target"], outcome.Returned["stage"]));
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_is_refused_with_the_reason_and_the_failure_is_noted()
    {
        var refused = await Compute(Step("intake-classify", 2), ("success", "false"), ("described", "false"), ("error", "no text"), ("read", null));
        Assert.Equal("no text", refused.FormError!.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
        Assert.False((await Compute(Step("intake-classify", 2), ("success", "true"), ("described", "false"), ("error", null), ("read", null))).Ok);
        Assert.Equal("Other", (await Compute(Step("intake-classify", 2), ("success", "true"), ("described", "true"), ("error", null), ("read", null))).Returned!["category"]);
        Assert.Equal("intake-failed", (string?)Step("intake-start", 2)["parameters"]!["failed"]);
        Assert.Equal("'PendingManualClassification'", (string?)Step("intake-failed", 0)["parameters"]!["set"]!["intake-stage"]);
    }

    [Fact]
    public async Task A_routed_file_gives_its_record_the_name_of_the_file_and_the_words_of_what_is_missing()
    {
        (string, string?)[] given = [("targetModule", "MDR"), ("projectId", null), ("own", "4"), ("routed", null), ("file", "D-100.rev1.PDF"), ("ending", ".pdf"), ("type", null), ("revision", null), ("vendor", null)];
        var made = await Compute(Step("intake-route", 1), given);
        Assert.True(made.Ok, made.FormError?.ToString());
        Assert.Equal(("4", "D-100.rev1", "Other", "00", "Unknown Vendor"), (made.Returned!["project"], made.Returned["number"], made.Returned["docType"], made.Returned["rev"], made.Returned["by"]));

        Assert.False((await Compute(Step("intake-route", 1), [.. given.Select(g => g.Item1 == "own" ? ("own", null) : g)])).Ok);       // no project
        Assert.False((await Compute(Step("intake-route", 1), [.. given.Select(g => g.Item1 == "routed" ? ("routed", "12") : g)])).Ok);   // a record was made before
    }

    [Fact]
    public void The_summary_names_the_documents_it_holds_the_number_of()
    {
        var rows = new ShippedRows(Now, new()
        {
            ["intake-summary"] = [ShippedRows.Row(("id", 1), ("ai-summary", "Replaces d-100 of unit 5"))],
            ["intake-project-documents"] = [ShippedRows.Row(("id", 11), ("document-no", "D-100")), ShippedRows.Row(("id", 12), ("document-no", "D-200")), ShippedRows.Row(("id", 13), ("document-no", null))],
        }).Read("intake-named-documents", ("id", "1"), ("project", "4"));
        var found = Assert.Single(rows);
        Assert.Equal((11, "Document"), (found["target"], found["type"]));
    }

    [Fact]
    public void The_reading_of_a_file_keeps_its_rights()
    {
        string[] uploaders = ["SystemAdmin", "EngineeringManager", "DisciplineEngineer", "DocumentController", "ContractManager"];
        foreach (var action in new[] { "document-upload", "intake-start", "intake-classify", "intake-failed" })
            Assert.Equal(uploaders, ShippedDefinitions.Payload("action", action)["roles"]!.AsArray().Select(r => (string?)r));
        foreach (var action in new[] { "ai-file-analyse", "ai-file-read", "ai-file-failed" }) Assert.Equal("analyse", (string?)Step(action, 0)["parameters"]!["gate"]);
        Assert.Equal("analyse", (string?)ShippedRows.Source("ai-file-content")["parameters"]!["gate"]);
        Assert.Equal("EngineeringDocuments.Edit", (string?)ShippedDefinitions.Payload("action", "eng-doc-upload-attachment")["permission"]);
        Assert.Equal("TableExtraction.Create", (string?)ShippedDefinitions.Payload("action", "table-extraction-stage")["permission"]);
    }

    // ---- the tables ----

    [Fact]
    public void An_extracted_row_is_shown_with_a_dash_for_what_is_empty()
    {
        var row = ShippedRows.Row(("id", 1), ("tagNumber", "FT-1"), ("description", null), ("service", "Feed"), ("signalType", "AI"), ("signalClass", "IS"), ("junctionBox", "JB1"), ("terminal", null), ("cableNo", null),
            ("marshallingCabinet", null), ("marshallingTerminal", null), ("ioCard", "C1"), ("ioChannel", "2"), ("loopNo", null), ("system", null), ("spareOrHotSpare", null), ("remarks", null), ("rawExtraText", "a=1"));
        var shown = Assert.Single(new ShippedRows(Now, new() { ["table-extraction-read-rows"] = [row] }).Read("table-extraction-rows", ("attachmentId", "1")));
        Assert.Equal(("FT-1", "Feed", "AI (IS)", "JB1 / -", "-", "C1 / 2", "-", "a=1"), (shown["tag"], shown["description"], shown["signal"], shown["junctionBoxTerminal"], shown["cable"], shown["ioCard"], shown["spare"], shown["rawExtra"]));
    }

    [Fact]
    public void A_staged_row_finds_its_equipment_by_the_letters_and_digits_of_the_tag()
    {
        var rows = new ShippedRows(Now, new()
        {
            ["table-extraction-read-rows"] = [ShippedRows.Row(("id", 1), ("tagNumber", "80_zsx_1")), ShippedRows.Row(("id", 2), ("tagNumber", "80-ZSX-2")), ShippedRows.Row(("id", 3), ("tagNumber", null))],
            ["table-extraction-equipment"] = [ShippedRows.Row(("id", 7), ("tag-number", "80-ZSX-1"), ("instruments", 1)), ShippedRows.Row(("id", 8), ("tag-number", "80 ZSX 2"), ("instruments", 0))],
        }).Read("table-extraction-staged-rows", ("id", "1"), ("mode", "nai"));
        Assert.Equal(["MatchedHasInstrument", "MatchedNoInstrument", "Unmatched"], rows.Select(r => (string?)r["status"]));
        Assert.Equal([7, 8, null], rows.Select(r => (int?)r["equipment"]));
    }
}
