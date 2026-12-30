using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1385: what lists, forms and pages of shipped definitions ask, keep and show: rights of links, values that do not fit, histories, saved views.</summary>
public sealed partial class ListsAndFormsShippedTests
{
    private static JsonObject At(string kind, string key, string path)
    {
        JsonNode node = ShippedDefinitions.Members(kind, key);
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

    // ---------------------------------------------------------------- work orders

    [Theory]
    [InlineData("Corrective", true)]
    [InlineData("Emergency", true)]
    [InlineData("Preventive", false)]
    [InlineData(null, false)]
    public void The_completion_form_asks_for_the_failure_only_when_the_kind_of_work_has_one(string? kind, bool asked)
    {
        var form = ShippedDefinitions.Payload("form", "work-order-complete");
        Assert.Equal("work-order-head", (string)form["load"]!["source"]!);   // gives the form the kind of the work
        var context = new ExpressionContext(new Dictionary<string, object?> { ["values"] = new Dictionary<string, object?> { ["typeCode"] = kind } }, DateTime.Today);
        foreach (var name in new[] { "failureModeCode", "failureCauseCode", "rootCause", "downtimeHours", "failureEffect", "correctiveAction" })
            Assert.Equal(asked, ExpressionCompiler.Compile((string)Named(form["fields"], name)["visible"]!, ["values"]).EvaluateCondition(context));
    }

    // ---------------------------------------------------------------- links shown with a right

    [Fact]
    public void The_links_of_the_quality_pages_stand_in_one_list_each_with_its_own_right()
    {
        foreach (var page in new[] { "qc", "qc-itp-details", "qc-ncr-details" })
        {
            var list = Assert.Single(Objects(ShippedDefinitions.Payload("page", page)), o => (string?)o["component"] == "content-blocks");
            foreach (var link in ((JsonArray)list["inputs"]!["blocks"]!).OfType<JsonObject>().Where(b => ((string?)b["href"])?.StartsWith("/f/", StringComparison.Ordinal) == true))
                Assert.True(link["permission"] is not null || link["showWhen"] is not null, $"{page}: {link["href"]}");
        }
        var plan = Objects(ShippedDefinitions.Payload("page", "contract-details")).Single(o => ((string?)(o["href"] as JsonValue))?.StartsWith("/f/qc-itp-create", StringComparison.Ordinal) == true);
        Assert.Equal((string)At("model", "quality.itp", "forms/qc-itp-create/payload")["permission"]!, (string)plan["permission"]!);
    }

    /// <summary>A button in the head of a page that opens a form asks the right of its action, or has a condition of its own (<c>when</c>).</summary>
    [Fact]
    public void A_button_of_a_page_head_asks_the_right_of_the_form_it_opens()
    {
        var wrong = new List<string>();
        foreach (var page in ShippedDefinitions.All("page"))
            foreach (var button in Objects(page.Payload).Select(o => o["hero"]).OfType<JsonObject>().Select(h => h["actions"]).OfType<JsonArray>().SelectMany(a => a).OfType<JsonObject>())
                if (button["when"] is null && RightOf((button["href"] as JsonValue)?.ToString()) is { } right && right != (string?)button["permission"])
                    wrong.Add($"{page.Key}: {button["href"]} asks {right}");
        Assert.Empty(wrong);
    }

    // the one right of the action behind a form of one way; null when it asks none or a choice of rights
    private static string? RightOf(string? href)
    {
        if (href?.StartsWith("/f/", StringComparison.Ordinal) != true) return null;
        var key = href[3..].Split('?', '/')[0];
        if (!ShippedDefinitions.Exists("form", key) || ShippedDefinitions.Payload("form", key)["actionKey"] is not JsonValue action) return null;
        return ShippedDefinitions.Exists("action", action.ToString()) && ShippedDefinitions.Payload("action", action.ToString())["permission"] is JsonValue right
            && !right.ToString().Contains('|') ? right.ToString() : null;
    }

    /// <summary>A link to the derived form of a model names the right of the form, unless everyone who reads the model may do it.</summary>
    [Fact]
    public void A_link_to_the_form_of_a_model_names_the_right_the_form_asks()
    {
        var links = ShippedDefinitions.Containers("model", "module").SelectMany(Objects).Select(o => o["blocks"]).OfType<JsonArray>().SelectMany(b => b).OfType<JsonObject>()
            .Where(b => b["permission"] is null).Select(b => (b["href"] as JsonValue)?.ToString() ?? "");
        Assert.Empty(links.Where(h => ModelForm().Match(h) is { Success: true } form && !ForEveryone($"{form.Groups[1].Value}.{form.Groups[2].Value}", form.Groups[3].Value == "new" ? "create" : "edit")));
    }

    [System.Text.RegularExpressions.GeneratedRegex("^/([a-z{}-]+)/([a-z{}-]+)/(new(?=$|[?])|.+/edit$)")]
    private static partial System.Text.RegularExpressions.Regex ModelForm();

    private static bool ForEveryone(string model, string verb) => ShippedDefinitions.ContainerExists("model", model)
        && ShippedDefinitions.ContainerPayload("model", model)["access"]?["everyone"] is JsonArray verbs && verbs.Any(v => (string?)v == verb);

    [Theory]
    [InlineData("maintenance-plans", "wo", "isActive", true, true)]
    [InlineData("maintenance-plans", "wo", "isActive", false, false)]
    [InlineData("maintenance-plans", "off", "isActive", false, false)]
    [InlineData("maintenance-plans", "on", "isActive", false, true)]
    [InlineData("maintenance-plans", "on", "isActive", true, false)]
    [InlineData("findings", "close", "status", "Open", true)]
    [InlineData("findings", "close", "status", "Closed", false)]
    [InlineData("findings", "wr", "workRequestId", null, true)]
    [InlineData("findings", "wr", "workRequestId", 7, false)]
    public void A_row_button_shows_when_its_action_is_accepted(string page, string button, string column, object? value, bool shown)
    {
        var condition = Objects(ShippedDefinitions.Payload("page", page)).Select(o => o["actions"]).OfType<JsonArray>().SelectMany(a => a).OfType<JsonObject>()
            .Single(a => (string?)(a["key"] as JsonValue) == button)["showWhen"]!;
        var row = new Dictionary<string, object?> { [column] = value };
        var context = new ExpressionContext(new Dictionary<string, object?> { ["row"] = row }, DateTime.Today);
        Assert.Equal(shown, ExpressionCompiler.Compile((string)condition!, ["row"]).EvaluateCondition(context));
    }

    // ---------------------------------------------------------------- values as they are kept and shown

    [Theory]
    [InlineData("tag", "color", "purple", "secondary")]
    [InlineData("tag", "color", "danger", "danger")]
    [InlineData("cartable-setting", "page-size", "500", "50")]
    [InlineData("cartable-setting", "page-size", "20", "20")]
    [InlineData("cartable-setting", "frozen-columns", "9", "3")]   // this one goes to the nearest limit
    public void A_value_that_does_not_fit_becomes_the_default_of_its_field(string model, string field, string posted, string kept)
    {
        var target = ModelRecords.Parse("correspondence", model, ShippedDefinitions.Payload("model", "correspondence." + model).ToJsonString()).Field(field)!;
        Assert.Equal(kept, Convert.ToString(RecordValues.OrDefault(target, RecordValues.Convert(target, posted, null), null)));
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
    }

    // ---------------------------------------------------------------- saved views and the search

    [Theory]
    [InlineData("eng-docs", "status discipline type project")]
    [InlineData("document-register", "status discipline project")]
    public void A_saved_view_of_a_list_still_knows_its_columns(string page, string former)
    {
        var columns = ShippedDefinitions.ContainerPayload("model", "documents.item")["list"]![page]!["columns"]!.AsArray().OfType<JsonObject>().ToList();
        Assert.Equal(former.Split(' ').Order(), columns.Select(c => (string?)c["formerKey"]).OfType<string>().Order());
        Assert.DoesNotContain(columns, c => former.Split(' ').Contains((string?)c["key"]));
    }

    [Fact]
    public void The_search_marks_a_part_with_low_stock()
    {
        var mark = At("model", "warehouse.spare-part", "search")["mark"]!;
        Assert.Contains("reorder-point", (string)mark["when"]!, StringComparison.Ordinal);
        Assert.Equal("Low stock", (string)mark["text"]!["en"]!);
    }
}
