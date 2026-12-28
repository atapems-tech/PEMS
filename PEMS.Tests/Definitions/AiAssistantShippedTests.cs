using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.AI.Services;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1374: the insights, the search over what the AI read, the links it proposes and the assistant are SHIPPED definitions. The numbers are worked out from the rows; the local model only writes the
/// words around them, and a model that cannot be reached never stops a page or loses a question. Pure: no database, no model, synthetic rows only.
/// </summary>
public sealed class AiAssistantShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 10, 0, 0);

    private static Dictionary<string, object?> Row(params (string Name, object? Value)[] columns) => ShippedRows.Row(columns);

    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;

    // ---- the insights ----

    [Fact]
    public void Equipment_with_three_NCRs_is_shown_with_its_main_discipline_and_its_open_MOC()
    {
        Dictionary<string, object?> Ncr(int id, int equipment, string? qc) => Row(("id", id), ("ncr-number", "N-" + id), ("equipment", equipment), ("tag", "P-" + equipment), ("equipmentName", "Pump"), ("qc", qc));
        var rows = new ShippedRows(Now, new()
        {
            ["ai-insights-ncr-rows"] = [Ncr(1, 1, "Welding"), Ncr(2, 1, "Paint"), Ncr(3, 1, "Paint"), Ncr(4, 2, null), Ncr(5, 2, null), Ncr(6, 3, "Paint"), Ncr(7, 3, "Paint"), Ncr(8, 3, "Paint"), Ncr(9, 3, "Paint")],
            ["ai-insights-open-mocs"] = [Row(("id", 5), ("related-equipment", 1))],
        }).Read("ai-insights-ncr");

        Assert.Equal([3, 1], rows.Select(r => Convert.ToInt32(r["equipmentId"])));   // the most NCRs first; two are no pattern
        Assert.Equal(("P-1", "N-1, N-2, N-3", "Paint", true), (rows[1]["equipmentTagNumber"], rows[1]["ncrNumbers"], rows[1]["dominantQcDiscipline"], rows[1]["hasOpenMoc"]));
        Assert.Equal(false, rows[0]["hasOpenMoc"]);
    }

    [Fact]
    public void The_page_names_the_number_of_NCRs_the_setting_gives()
    {
        Assert.Equal("Equipment that received at least 3 NCRs in the last 180 days.", (string?)Assert.Single(new ShippedRows(Now, new()).Read("ai-insights-ncr-from"))["text"]);
        var intro = ShippedDefinitions.Payload("page", "ai-insights")["regions"]!["content"]![0]!;
        Assert.Equal("text", (string?)intro["bindings"]!["record"]!["map"]!["blocks.2.text"]);
        Assert.StartsWith("Equipment", (string?)intro["inputs"]!["blocks"]![2]!["text"]!["en"], StringComparison.Ordinal);   // the sentence the setting completes
    }

    private static ShippedRows Delays() => new(Now, new()
    {
        ["ai-insights-planned-documents"] =
        [
            Row(("id", 1), ("status", "IFR"), ("planned-date", "2026-12-14T10:00:00"), ("actual-date", null), ("disciplineName", "Piping")),                        // 10 days late today
            Row(("id", 2), ("status", "IFC"), ("planned-date", "2026-12-01T00:00:00"), ("actual-date", "2026-12-06T12:00:00"), ("disciplineName", null)),            // was 5 days late
            Row(("id", 3), ("status", "IFR"), ("planned-date", "2027-01-10T00:00:00"), ("actual-date", null), ("disciplineName", "Piping")),                        // not due
            Row(("id", 4), ("status", "IFR"), ("planned-date", "2026-12-24T00:00:00"), ("actual-date", null), ("disciplineName", "Piping")),                        // less than one day
        ],
        ["ai-insights-planned-vendor-documents"] = [Row(("id", 9), ("status", "IFR"), ("planned-date", "2026-12-21T10:00:00"), ("actual-date", null), ("disciplineName", "Piping"), ("vendorName", null))],
    });

    [Fact]
    public void The_delay_is_counted_in_whole_days_over_the_engineering_and_the_vendor_documents()
    {
        var total = Assert.Single(Delays().Read("ai-insights-delay-totals"));
        Assert.Equal((3d, 6d), (Convert.ToDouble(total["totalDelayedDocuments"]), Convert.ToDouble(total["averageDelayDays"])));
        Assert.Equal(["Piping", "Unknown"], Delays().Read("ai-insights-delay-discipline").Select(r => (string?)r["groupName"]));
        Assert.Equal(6.5, Convert.ToDouble(Delays().Read("ai-insights-delay-stage")[0]["avgDelayDays"]));
        var vendor = Assert.Single(Delays().Read("ai-insights-delay-vendor"));
        Assert.Equal(("Unknown", 3d), (vendor["groupName"], Convert.ToDouble(vendor["avgDelayDays"])));
    }

    [Fact]
    public void Without_a_delay_the_totals_are_zero()
    {
        var none = Assert.Single(new ShippedRows(Now, new() { ["ai-insights-planned-documents"] = [], ["ai-insights-planned-vendor-documents"] = [] }).Read("ai-insights-delay-totals"));
        Assert.Equal((0d, 0d), (Convert.ToDouble(none["totalDelayedDocuments"]), Convert.ToDouble(none["averageDelayDays"])));
    }

    // ---- the search ----

    private static List<Dictionary<string, object?>> Search(params (string, string?)[] asked) => new ShippedRows(Now, new()
    {
        ["ai-search-documents"] =
        [
            Row(("id", 1), ("document-no", "P-100"), ("title", "Pump sheet"), ("description", null), ("disciplineName", "Piping")),
            Row(("id", 2), ("document-no", "P-1001"), ("title", "Layout"), ("description", "near p-100"), ("disciplineName", "Civil")),
            Row(("id", 3), ("document-no", "X-1"), ("title", "Other"), ("description", null), ("disciplineName", "Civil")),
            Row(("id", 4), ("document-no", "X-2"), ("title", "Other"), ("description", null), ("disciplineName", null)),
        ],
        ["ai-search-files"] = asked.Any(a => a.Item1 == "q") ? [Row(("id", 1), ("document", 3), ("ai-summary", "about P-100"), ("ai-keywords", "p-100, pump"), ("ai-tags", null))] : [],
    }).Read("ai-search-grid", asked);

    [Fact]
    public void A_match_is_scored_by_where_the_text_stands_and_says_why()
    {
        var found = Search(("q", " p-100 "));
        Assert.Equal([1, 2, 3], found.OrderBy(r => Convert.ToInt32(r["documentId"])).Select(r => Convert.ToInt32(r["documentId"])));
        var by = found.ToDictionary(r => Convert.ToInt32(r["documentId"]), r => (Convert.ToInt32(r["relevance"]), (string?)r["reason"]));
        Assert.Equal((100, "exact document number match"), by[1]);
        Assert.Equal((100, "document number contains query, description match"), by[2]);
        Assert.Equal((90, "AI summary match, AI keyword match"), by[3]);
    }

    [Fact]
    public void Filters_alone_list_their_documents_and_nothing_asked_lists_none()
    {
        var civil = Search(("discipline", "Civil"));
        Assert.Equal([2, 3], civil.Select(r => Convert.ToInt32(r["documentId"])).Order());
        Assert.All(civil, r => Assert.Equal((20, "matched by filters"), (Convert.ToInt32(r["relevance"]), (string?)r["reason"])));
        Assert.Empty(Search());
    }

    [Fact]
    public void The_found_entries_are_rows_with_their_likeness_in_percent()
    {
        var row = Assert.Single(SemanticSearchProvider.Rows([new() { SourceType = "Drawing", SourceId = 7, Content = "c", SimilarityScore = 0.91 }]));
        Assert.Equal((1, "Drawing", 7, "c", 91d), (row["id"], row["sourceType"], row["sourceId"], row["content"], row["percent"]));
    }

    [Theory]
    [InlineData("""{ "text": "q", "top": 8, "types": ["Drawing"], "least": 0.6 }""", true)]
    [InlineData("""{ "top": 8 }""", false)]
    [InlineData("""{ "text": "q", "top": 0 }""", false)]
    [InlineData("""{ "text": "q", "least": 2 }""", false)]
    [InlineData("""{ "text": "q", "types": [] }""", false)]
    public void The_inputs_of_the_semantic_search_are_checked(string parameters, bool valid) => Assert.Equal(valid, new SemanticSearchProvider(null!).ValidateParameters(Obj(parameters)).Count == 0);

    // ---- the assistant ----

    private sealed class Part(AiPartResult result) : IAiPart
    {
        public string Key => "grounded-answer";
        public string? Asked { get; private set; }
        public Task<AiPartResult> RunAsync(AiPartInput input, CancellationToken ct) { Asked = input.Prompt; return Task.FromResult(result); }
    }

    private static async Task<(ActionOutcome Outcome, string? Asked)> Generate(AiPartResult result, JsonObject parameters, params (string Name, string? Value)[] values)
    {
        var part = new Part(result);
        var scopes = new ServiceCollection().AddSingleton<IAiPart>(part).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        return (await new AiTextStep(scopes).ExecuteAsync(new ActionInvocation(values.ToDictionary(v => v.Name, v => v.Value), "en", [], "tester", parameters), CancellationToken.None), part.Asked);
    }

    private static JsonObject Chat(string step) => (JsonObject)ShippedDefinitions.Payload("action", "chat-ask")["parameters"]!["steps"]!.AsArray().Single(s => (string?)s!["as"] == step)!["parameters"]!;

    [Fact]
    public async Task A_question_is_answered_from_the_data_and_a_model_that_is_down_is_told_as_the_answer()
    {
        var (good, asked) = await Generate(new AiPartResult("Four.", null, "m"), Chat("ai"), ("data", "Documents by status: IFR: 4"), ("near", null), ("question", "How many {data}?"));
        Assert.Equal(("Four.", "true"), (good.Returned!["text"], good.Returned["answered"]));
        Assert.Contains("DATA:\nDocuments by status: IFR: 4\n\nQUESTION:\nHow many {data}?", asked);   // a place in the question is not filled

        var (down, _) = await Generate(new AiPartResult(null, "no connection"), Chat("ai"));
        Assert.True(down.Ok);
        Assert.Equal("false", down.Returned!["answered"]);
        Assert.Contains("no connection", down.Returned["text"]);
        Assert.False((await Generate(new AiPartResult(null, null), Obj("""{ "part": "grounded-answer", "prompt": "x" }"""))).Outcome.Ok);   // without optional it refuses, as before
    }

    [Fact]
    public async Task An_empty_question_is_refused_and_the_question_is_kept_before_the_model_is_asked()
    {
        var steps = ShippedDefinitions.Payload("action", "chat-ask")["parameters"]!["steps"]!.AsArray();
        var refused = await new ValuesComputeStep().ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["message"] = "  " }, "en", [], "tester", (JsonObject)steps[0]!["parameters"]!), CancellationToken.None);
        Assert.False(refused.Ok);
        Assert.Equal(["User", "Assistant"], steps.Where(s => (string?)s!["handler"] == "record.create").Select(s => (string?)s!["parameters"]!["defaults"]!["role"]));
        Assert.Equal("record.create", (string?)steps[1]!["handler"]);
        Assert.Equal(false, (bool?)ShippedDefinitions.Payload("action", "chat-ask")["parameters"]!["transaction"]);
        Assert.All(steps.Where(s => (string?)s!["handler"] == "rows.read"), s => Assert.Equal(true, (bool?)s!["parameters"]!["optional"]));   // a source the user may not read is left out of the answer
    }

    [Fact]
    public void Only_near_documents_are_proposed_as_links_of_a_document()
    {
        var source = ShippedRows.Source("eng-doc-alike")["parameters"]!;
        Assert.Equal("EngineeringDocument", (string?)Assert.Single(source["types"]!.AsArray()));
        Assert.Equal(0.6, (double?)source["least"]);
        var made = (JsonObject)ShippedDefinitions.Payload("action", "eng-doc-analyze")["parameters"]!["steps"]![2]!["parameters"]!;
        Assert.Equal("'Draft'", (string?)made["values"]!["review-status"]);
        Assert.Equal("text(row.sourceId) != text(values.id)", (string?)made["where"]);
    }
}
