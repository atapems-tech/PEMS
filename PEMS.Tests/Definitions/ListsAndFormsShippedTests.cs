using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1385: what lists, forms and pages of shipped definitions gave before their conversion and give again: one test per group of rows.</summary>
public sealed class ListsAndFormsShippedTests
{
    private static JsonObject At(string kind, string key, string path)
    {
        JsonNode node = ShippedDefinitions.ContainerPayload(kind, key);
        foreach (var part in path.Split('/')) node = node[part] ?? throw new InvalidOperationException($"{key}: {part} of {path} is missing.");
        return (JsonObject)node;
    }

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Objects(p.Value)).Prepend(o),
        JsonArray a => a.SelectMany(Objects),
        _ => [],
    };

    private static JsonObject Named(JsonNode? list, string name, string property = "name") => ((JsonArray)list!).OfType<JsonObject>().Single(o => (string?)o[property] == name);

    // ---------------------------------------------------------------- work orders and work requests

    [Fact]
    public void The_completion_form_asks_for_the_failure_only_when_the_kind_of_work_has_one()
    {
        var form = At("module", "work", "forms/work-order-complete/payload");
        Assert.Equal("work-order-head", (string)form["load"]!["source"]!);
        Assert.Equal("work-order-type", (string)At("screen", "core.work-order-details", "sources/work-order-head/payload/parameters/as")["typeCode"]!);
        foreach (var name in new[] { "failureModeCode", "failureCauseCode", "rootCause", "downtimeHours", "failureEffect", "correctiveAction" })
        {
            var visible = (string)Named(form["fields"], name)["visible"]!;
            Assert.Contains("'Corrective'", visible); Assert.Contains("'Emergency'", visible); Assert.DoesNotContain("Preventive", visible);
        }
        Assert.Null(Named(form["fields"], "contractorName")["visible"]);
        Assert.Equal(["display-order", "name"], EntityJson.Names(At("module", "work", "sources/work-order-failure-mode-options-opts/payload/parameters")["order"]));
    }

    [Fact]
    public void A_work_order_shows_its_planned_window_in_one_line_and_a_work_request_is_submitted_with_one_click()
    {
        var head = Objects(ShippedDefinitions.ContainerPayload("screen", "core.work-order-details")).First(o => (string?)o["id"] == "head");
        Assert.Contains("plannedWindow", ((JsonArray)head["inputs"]!["fields"]!).Select(f => (string)f!["key"]!));
        var submit = Objects(ShippedDefinitions.ContainerPayload("screen", "core.work-request-details")).Single(o => (string?)o["key"] == "submit" && o["url"] is not null);
        Assert.Equal(("/a/work-request-workflow-action", "post", "{raw.instanceId}", "{id}"),
            ((string)submit["url"]!, (string)submit["method"]!, (string)submit["values"]!["id"]!, (string)submit["values"]!["actionType"]!));
    }

    // ---------------------------------------------------------------- links shown with a right

    [Fact]
    public void The_links_of_the_quality_pages_stand_in_one_list_each_with_its_own_right()
    {
        foreach (var page in new[] { "qc", "qc-itp-details", "qc-ncr-details" })
        {
            var list = Assert.Single(Objects(ShippedDefinitions.ContainerPayload("screen", "core." + page)), o => (string?)o["component"] == "content-blocks");
            foreach (var link in ((JsonArray)list["inputs"]!["blocks"]!).OfType<JsonObject>().Where(b => ((string?)b["href"])?.StartsWith("/f/", StringComparison.Ordinal) == true))
                Assert.True(link["permission"] is not null || link["showWhen"] is not null, $"{page}: {link["href"]}");
        }
        var plan = Objects(ShippedDefinitions.ContainerPayload("screen", "core.contract-details")).Single(o => ((string?)(o["href"] as JsonValue))?.StartsWith("/f/qc-itp-create", StringComparison.Ordinal) == true);
        Assert.Equal((string)At("model", "quality.itp", "forms/qc-itp-create/payload")["permission"]!, (string)plan["permission"]!);
    }

    // ---------------------------------------------------------------- values as they were kept and shown

    [Theory]
    [InlineData("tag", "color", "purple", "secondary")]
    [InlineData("tag", "color", "danger", "danger")]
    [InlineData("cartable-setting", "page-size", "500", "50")]
    [InlineData("cartable-setting", "page-size", "20", "20")]
    [InlineData("cartable-setting", "frozen-columns", "9", "3")]   // this one goes to the nearest limit, as before
    public void A_value_that_does_not_fit_becomes_the_default_of_its_field(string model, string field, string posted, string kept)
    {
        var target = ModelRecords.Parse("correspondence", model, ShippedDefinitions.Payload("model", "correspondence." + model).ToJsonString()).Field(field)!;
        Assert.Equal(kept, Convert.ToString(RecordValues.OrDefault(target, RecordValues.Convert(target, posted, null), null)));
    }

    [Fact]
    public void A_blank_revision_is_shown_as_00_and_the_advice_names_the_number()
    {
        foreach (var source in new[] { "eng-docs-list", "document-register-list", "document-register-selected", "eng-doc-head" })
            Assert.Contains("'00'", (string)Named(ShippedDefinitions.Payload("data-source", source)["parameters"]!["computed"]!, "revision", "name")["expression"]!, StringComparison.Ordinal);
        Assert.StartsWith("{ncrCount} NCRs", (string)Objects(ShippedDefinitions.Payload("data-source", "ai-insights-ncr")).Single(o => o["propose"] is not null)["propose"]!["en"]!, StringComparison.Ordinal);
    }

    [Fact]
    public void The_instructions_of_a_referral_are_its_text_around_every_quoted_letter()
    {
        var given = Objects(ShippedDefinitions.ContainerPayload("flow", "correspondence.letter")).Select(o => o["instructions"]).OfType<JsonValue>().Select(v => (string)v!).Where(v => v.Contains("blockquote", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, given.Count);
        const string body = "<p>Check it</p><blockquote class=\"q\"><p>one</p><blockquote><p>older</p></blockquote></blockquote><p>and answer</p><blockquote><p>two</p></blockquote><p>today</p>";
        var record = new Dictionary<string, object?> { ["record"] = new Dictionary<string, object?> { ["body"] = body } };
        Assert.All(given, e => Assert.Equal("Check it and answer today", ExpressionCompiler.Compile(e, ["record"]).Evaluate(new ExpressionContext(record, DateTime.Today))));
    }

    [Fact]
    public void The_history_of_a_document_has_a_line_for_each_answer_and_its_decision()
    {
        var history = ShippedDefinitions.Payload("data-source", "eng-doc-history")["parameters"]!;
        Dictionary<string, object?> Step(int id, string title, string when, string? decision) => new() { ["id"] = id, ["title"] = title, ["when"] = when, ["from"] = "Submitted", ["to"] = "IDC Review", ["by"] = "A B", ["comment"] = null, ["decision"] = decision, ["tone"] = "info" };
        Dictionary<string, object?> Answer(int id, string who, string when, string answer) => new() { ["id"] = id, ["title"] = "IDC answer", ["answeredAt"] = when, ["who"] = who, ["comment"] = "ok", ["answer"] = answer, ["tone"] = "success" };
        var stages = history["stages"]!.AsArray();
        var union = Enumerable.Range(0, stages.Count).Single(i => stages[i]!["union"] is not null);
        var rows = RowsPipelineStages.Run(stages, [Step(1, "Check", "2026-12-01T08:00:00", "Approved")],
            new Dictionary<int, List<Dictionary<string, object?>>> { [union] = [Answer(1, "eli", "2026-12-02T08:00:00", "Commented"), Answer(2, "sam", "2026-12-03T08:00:00", "Approved")] },
            new Dictionary<string, object?>(), new DateTime(2026, 12, 23));
        Assert.Equal(["Approved", "Commented", "Approved"], rows.Select(r => r["decision"]));
        Assert.Equal(["sam", "eli", "A B"], rows.Select(r => r["by"]));
        Assert.Equal(3, rows.Select(r => Convert.ToString(r["id"])).Distinct().Count());
        Assert.Equal("Pending", (string?)ShippedDefinitions.Payload("data-source", "eng-doc-history-answers")["parameters"]!["where"]!["decision"]!["ne"]);
    }

    // ---------------------------------------------------------------- names a reader knows

    [Theory]
    [InlineData("strategy-import-template", "rcm-strategies-template")]
    [InlineData("strategy-assignment-import-template", "rcm-assignments-template")]
    public void A_template_is_downloaded_under_its_own_file_name(string action, string file)
        => Assert.Equal(file, (string?)ShippedDefinitions.Payload("action", action)["parameters"]!["fileName"]);

    [Theory]
    [InlineData("document-register-export")]
    [InlineData("document-register-export-selected")]
    [InlineData("letter-export-xlsx")]
    [InlineData("letter-export-csv")]
    public void The_file_name_of_a_register_holds_the_time(string action)
        => Assert.Equal("yyyyMMdd_HHmm", (string?)ShippedDefinitions.Payload("action", action)["parameters"]!["dateFormat"]);

    [Theory]
    [InlineData("eng-docs", "status discipline type project")]
    [InlineData("document-register", "status discipline project")]
    public void A_saved_view_of_a_list_still_knows_its_columns(string page, string former)
    {
        var columns = Objects(ShippedDefinitions.ContainerPayload("screen", "core." + page)).Single(o => o["viewsKey"] is not null)["columns"]!.AsArray().OfType<JsonObject>().ToList();
        Assert.Equal(former.Split(' ').Order(), columns.Select(c => (string?)c["formerKey"]).OfType<string>().Order());
        Assert.DoesNotContain(columns, c => former.Split(' ').Contains((string?)c["key"]));
    }

    [Theory]
    [InlineData("permit-locations")]
    [InlineData("work-request-locations")]
    public void A_location_is_chosen_by_its_code_and_its_path(string source)
        => Assert.True((bool)ShippedDefinitions.Payload("data-source", source)["parameters"]!["path"]!["own"]!);

    [Fact]
    public void The_search_marks_a_part_with_low_stock()
    {
        var mark = At("model", "warehouse.spare-part", "search")["mark"]!;
        Assert.Contains("reorder-point", (string)mark["when"]!, StringComparison.Ordinal);
        Assert.Equal("Low stock", (string)mark["text"]!["en"]!);
    }
}
