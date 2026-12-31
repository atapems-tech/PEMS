using System.Text.Json.Nodes;
using PEMS.Application.AI.Parser;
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

    private static readonly JsonObject Document = (JsonObject)ShippedSettings.Filled(ShippedDefinitions.Payload("data-source", "ai-file-read-head"))["parameters"]!;
    private static readonly JsonObject Table = (JsonObject)ShippedSettings.Filled(ShippedDefinitions.Payload("data-source", "table-extraction-read-head"))["parameters"]!;

    private static FileAnswer AnswerOf(JsonObject setup) => FileAnswer.Of((JsonObject)setup["answer"]!);

    private static Dictionary<string, object?> Head(JsonObject setup, FileReading reading, string way = "ask") => reading.Head(AnswerOf(setup), (JsonObject)setup["head"]!, way);

    private static FileReading Answered(JsonObject setup, params string[] answers) => FileAsk.Joined(answers.Select(a => FileAsk.Json(a)!.Value).ToList(), AnswerOf(setup));

    [Theory]
    [InlineData("nai", "table")]
    [InlineData("ai", "ask")]
    [InlineData(null, "ask")]
    public void The_way_to_read_is_the_first_condition_that_holds_or_the_named_one(string? mode, string expected)
        => Assert.Equal(expected, FileAnalysisProvider.ReadOf("ask", (JsonObject)Table["readWhen"]!, mode is null ? new Dictionary<string, string?>() : new Dictionary<string, string?> { ["mode"] = mode }));

    [Fact]
    public void A_document_is_read_by_the_fields_of_the_definition()
    {
        var read = Answered(Document, """
            Here it is: { "documentInfo": { "documentNo": "D-1", "discipline": "Piping", "documentType": "Drawing", "relatedMRNumber": 22 },
              "equipmentTags": [ { "tagNumber": "P-1", "colour": "red" }, { "tagNumber": " " }, { "tagNumber": "P-1" } ], "specifications": [ { "fieldName": "Flow", "fieldValue": "3" } ] } Done.
            """);
        var head = Head(Document, read);
        Assert.Equal((true, "D-1", "22", "P-1", "P-1", 2), (head["described"], head["documentNo"], head["relatedMRNumber"], head["equipmentTagsKeys"], head["equipmentTagsFirst"], head["equipmentTagsCount"]));
        Assert.Equal(("Piping, Drawing, P-1", 0.9), (head["keywords"], head["confidence"]));
        Assert.Equal(["area", "description", "service", "tagNumber", "tagType"], read.Lists["equipmentTags"][0].Keys.Order());
    }

    [Fact]
    public void The_head_has_every_column_also_when_nothing_was_read()
    {
        var failed = Head(Table, new FileReading(false, "no text"));
        Assert.Equal((false, false, "no text", null, null, 0), (failed["described"], failed["success"], failed["error"], failed["documentNo"], failed["confidence"], failed["rowsCount"]));
        Assert.Equal(Head(Table, Answered(Table, "{}")).Keys.Order(), failed.Keys.Order());
    }

    [Fact]
    public void The_pieces_of_a_table_are_one_reading()
    {
        var read = Answered(Table, """{ "documentInfo": null, "rows": [ { "tagNumber": "T-1", "rawExtra": { "Core": "2" }, "spareOrHotSpare": true }, { "service": "only this" } ], "warnings": ["cut"] }""",
            """{ "documentInfo": { "documentNo": "T-9" }, "rows": [ { "tagNumber": "T-2" } ] }""");
        Assert.Equal(["T-1", "T-2"], read.Lists["rows"].Select(r => (string?)r["tagNumber"]));      // a row without any field the list needs is left out
        Assert.Equal((true, "Core=2", """{"Core":"2"}"""), (read.Lists["rows"][0]["spareOrHotSpare"], read.Lists["rows"][0]["rawExtraText"], read.Lists["rows"][0]["rawExtra"]));
        var head = Head(Table, read);
        Assert.Equal(("T-9", 1, 2, 0.8), (head["documentNo"], head["warningCount"], head["rowsCount"], head["confidence"]));
    }

    [Fact]
    public void An_answer_that_is_no_JSON_is_no_answer()
    {
        Assert.Null(FileAsk.Json("I cannot read this."));
        Assert.Null(FileAsk.Json("{ broken }"));
    }

    [Fact]
    public void A_long_text_is_cut_at_the_end_of_a_line()
    {
        Assert.Equal(["ab\ncd", "ef", "ghijkl", "m"], FileAsk.Pieces("ab\ncd\nef\nghijklm", 6, all: true).ToArray());
        Assert.Equal(["ab\ncd"], FileAsk.Pieces("ab\ncd\nef", 6, all: false).ToArray());
        Assert.Equal(["short"], FileAsk.Pieces("short", 6, all: true).ToArray());
    }

    [Fact]
    public void A_document_read_only_in_its_first_part_says_so()
    {
        Assert.True(FileAsk.IsCut("ab\ncd\nef", FileAsk.Pieces("ab\ncd\nef", 6, all: false)));
        Assert.False(FileAsk.IsCut("ab\ncd\nef", FileAsk.Pieces("ab\ncd\nef", 6, all: true)));
        Assert.False(FileAsk.IsCut("short\n", FileAsk.Pieces("short\n", 6, all: false)));
        Assert.Equal(6000, FileReadingSetup.Chars(Document["ask"]!["chars"]));   // from the AI settings
        var read = Answered(Document, """{ "documentInfo": { "title": "Pump list" } }""");
        Assert.Equal("Pump list", Head(Document, read)["summary"]);
        Assert.StartsWith("Pump list (", (string)Head(Document, read with { Cut = true })["summary"]!);
    }

    [Fact]
    public void The_prompt_asks_for_the_fields_of_the_answer_and_names_a_hint_only_when_there_is_one()
    {
        var asked = (string)Table["ask"]!["prompt"]!;
        var plain = FileAsk.Prompt(asked, AnswerOf(Table), "TEXT {hint} {shape}", null);
        Assert.Contains("\"cableNo\": string or null", plain);
        Assert.Contains("TEXT {hint} {shape}", plain);      // a place in the text of the file is not filled in
        Assert.DoesNotContain("Document context", plain);
        Assert.Contains("do not invent data): unit 5", FileAsk.Prompt(asked, AnswerOf(Table), "x", "unit 5"));
    }

    [Fact]
    public void A_table_is_read_from_the_places_of_its_words()
    {
        static PdfPiece Word(string text, double left, double bottom) => new(text, left, left + text.Length * 5, bottom);
        PdfPiece[] page =
        [
            Word("No.", 0, 200), Word("Tag", 40, 200), Word("Description", 120, 200), Word("Junction", 260, 200), Word("Box", 302, 200), Word("Cable", 380, 200), Word("Colour", 460, 200),
            Word("1", 0, 180), Word("80-FT-1", 40, 180), Word("Feed", 120, 180), Word("flow", 145, 180), Word("JB-1", 260, 180), Word("17(+)", 285, 180), Word("C-1", 380, 180), Word("red", 460, 180),
            Word("SPARE", 120, 170),
            Word("2", 0, 100), Word("80-FT-2", 40, 100), Word("C-2", 380, 100),
        ];
        var heading = Table["table"]!["heading"]!;
        var lines = PdfTableReader.Table(page, new PdfTableHeading(EntityJson.Names(heading["words"]), (int)heading["least"]!, EntityJson.Names(heading["counting"])))!;
        var rows = FileTable.Rows(lines, (JsonObject)Table["table"]!, AnswerOf(Table).List("rows")!);

        Assert.Equal(["80-FT-1", "80-FT-2"], rows.Select(r => (string?)r["tagNumber"]));
        Assert.Equal(("Feed flow; SPARE", "JB-1", "17(+)", "C-1", true), (rows[0]["description"], rows[0]["junctionBox"], rows[0]["terminal"], rows[0]["cableNo"], rows[0]["spareOrHotSpare"]));
        Assert.Equal("No.=1; Colour=red", rows[0]["rawExtraText"]);
        Assert.Equal(("C-2", null), (rows[1]["cableNo"], rows[1]["spareOrHotSpare"]));
        Assert.Null(PdfTableReader.Table(page[7..], new PdfTableHeading(["tag", "cable"], 2, [])));      // a page without the heading
    }

    private const string Good = """
        { "source": "scan-file", "args": { "id": "param:id" }, "file": "path", "name": "name", "read": "ask", "part": "items", "ask": { "prompt": "Read. {shape} {text}", "chars": 100 },
          "answer": { "lists": { "items": { "fields": { "code": "string", "note": "string" }, "needs": ["code"], "key": "code" } } }, "head": { "title": "row.itemsFirst" } }
        """;

    [Theory]
    [InlineData("{}", true)]
    [InlineData("""{ "part": "colours" }""", false)]
    [InlineData("""{ "read": "picture" }""", false)]
    [InlineData("""{ "read": "table" }""", false)]                                                    // without the input table
    [InlineData("""{ "readWhen": { "ask": "param.mode ==" } }""", false)]
    [InlineData("""{ "source": null }""", false)]
    [InlineData("""{ "ask": { "prompt": "Read this.", "chars": 100 } }""", false)]                    // the text has no place
    [InlineData("""{ "ask": { "prompt": "{text}" } }""", false)]
    [InlineData("""{ "head": { "title": "row." } }""", false)]
    [InlineData("""{ "head": { "title": { "en": "row.itemsFirst", "fa": "row.itemsFirst" } } }""", true)]
    [InlineData("""{ "table": { "list": "items", "heading": { "words": ["code"], "least": 1 }, "columns": { "code": "code" }, "anchor": "code" } }""", true)]
    [InlineData("""{ "table": { "list": "items", "heading": { "words": ["code"], "least": 1 }, "columns": { "colour": "code" } } }""", false)]
    [InlineData("""{ "table": { "list": "items", "heading": { "words": ["code"], "least": 1 }, "columns": { "code": "(" } } }""", false)]
    [InlineData("""{ "table": { "list": "others", "heading": { "words": ["code"], "least": 1 }, "columns": { "code": "code" } } }""", false)]
    public void The_inputs_are_checked(string change, bool valid)
    {
        var parameters = Obj(Good);
        foreach (var (name, value) in Obj(change)) if (value is null) parameters.Remove(name); else parameters[name] = value.DeepClone();
        Assert.Equal(valid, new FileAnalysisProvider(null!).ValidateParameters(parameters).Count == 0);
    }

    [Fact]
    public void A_source_with_the_setup_of_another_names_only_its_part()
    {
        Assert.Empty(new FileAnalysisProvider(null!).ValidateParameters(Obj("""{ "setup": "scan-head", "part": "items" }""")));
        Assert.NotEmpty(new FileAnalysisProvider(null!).ValidateParameters(Obj("""{ "setup": "scan-head" }""")));
        foreach (var (key, setup) in new[] { ("intake-read-head", Document), ("ai-file-read-tags", Document), ("ai-file-read-specifications", Document), ("table-extraction-read-rows", Table), ("table-extraction-read-warnings", Table) })
        {
            var part = (string)ShippedDefinitions.Payload("data-source", key)["parameters"]!["part"]!;
            Assert.True(part is "head" or "warnings" || AnswerOf(setup).List(part) is not null, key);
        }
    }

    [Theory]
    [InlineData("""{ "action": "scan-read", "pass": ["id"], "failed": "scan-failed" }""", true)]
    [InlineData("""{ "action": "scan-read", "pass": ["id"], "tries": 3 }""", true)]
    [InlineData("""{ "action": "scan-read", "pass": ["id"], "tries": 9 }""", false)]
    [InlineData("""{ "action": "scan-read", "pass": ["id"], "tries": "3" }""", false)]
    [InlineData("""{ "action": "scan-read" }""", false)]
    [InlineData("""{ "action": "Scan Read", "pass": ["id"] }""", false)]
    public void A_queued_action_names_what_it_is_given(string parameters, bool valid) => Assert.Equal(valid, new ActionQueueStep(null!).ValidateParameters(Obj(parameters)).Count == 0);

    [Fact]
    public async Task A_run_that_broke_is_started_again_until_its_tries_are_used_up()   // SCRUM-1386
    {
        var jobs = new Jobs();
        // an executor without services: every run breaks
        var job = new QueuedActionJob(null!, jobs, Microsoft.Extensions.Logging.Abstractions.NullLogger<QueuedActionJob>.Instance);
        await job.TryAsync("scan-read", null, new() { ["id"] = "7" }, "en", ["Viewer"], "sara", 3, 1);
        await job.TryAsync("scan-read", null, new() { ["id"] = "7" }, "en", ["Viewer"], "sara", 3, 2);
        Assert.Equal([2, 3], jobs.Runs);
        await Assert.ThrowsAnyAsync<Exception>(() => job.TryAsync("scan-read", null, [], "en", ["Viewer"], "sara", 3, 3));   // the last one: it is a failed job
        await Assert.ThrowsAnyAsync<Exception>(() => job.RunAsync("scan-read", null, [], "en", ["Viewer"], "sara"));         // once when tries is left out
        Assert.Equal(2, jobs.Runs.Count);
    }

    /// <summary>Notes the number of the run each planned job stands for.</summary>
    private sealed class Jobs : Hangfire.IBackgroundJobClient
    {
        public List<int> Runs { get; } = [];
        public string Create(Hangfire.Common.Job job, Hangfire.States.IState state) { Assert.IsType<Hangfire.States.ScheduledState>(state); Runs.Add((int)job.Args[^1]); return "1"; }
        public bool ChangeState(string jobId, Hangfire.States.IState state, string expectedState) => true;
    }

    [Fact]
    public void An_upload_of_many_files_names_the_steps_of_one()
    {
        var step = new FileUploadEachStep(null!, null!, null);
        Assert.Empty(step.ValidateParameters(Obj("""{ "field": "files", "profile": "attachment", "folder": "scans", "steps": [ { "handler": "record.create" } ] }""")));
        Assert.NotEmpty(step.ValidateParameters(Obj("""{ "field": "files", "profile": "attachment", "folder": "scans" }""")));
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
