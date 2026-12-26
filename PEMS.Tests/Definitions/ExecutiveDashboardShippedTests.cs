using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1087: the data of the executive dashboard is the provider object-json over grid sources; no service of it is left in C#. Its rules are read here from the shipped definitions.</summary>
public sealed class ExecutiveDashboardShippedTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 10, 0, 0);

    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key);
    private static JsonObject Parameters(string key) => Source(key)["parameters"]!.AsObject();
    private static JsonObject Whole => Parameters("executive-dashboard-data")["object"]!.AsObject();
    private static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();

    private static IEnumerable<string> SourcesOf(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => p.Key is "rows" or "source" && p.Value is JsonValue v && v.TryGetValue<string>(out var key) ? [key] : SourcesOf(p.Value)),
        JsonArray a => a.SelectMany(SourcesOf),
        _ => [],
    };

    [Fact]
    public void The_answer_passes_the_check_and_every_source_it_reads_is_shipped()
    {
        Assert.Empty(new ObjectJsonProvider().ValidateParameters(Parameters("executive-dashboard-data").DeepClone().AsObject()));
        var sources = SourcesOf(Whole).Distinct().ToList();
        Assert.True(sources.Count > 20, string.Join(", ", sources));
        Assert.All(sources, s => Assert.True(ShippedDefinitions.Exists("data-source", s), s));
    }

    [Fact]
    public void The_aggregates_pass_the_check_of_their_provider_and_only_a_source_that_reads_past_the_row_rules_names_a_permission()
    {
        var aggregates = SourcesOf(Whole).Append("executive-issued").Append("executive-transmittal-months").Distinct().Where(s => Source(s)["provider"]!.GetValue<string>() == "record-aggregate").ToList();
        Assert.True(aggregates.Count > 15);
        Assert.All(aggregates, s =>
        {
            Assert.Empty(new RecordAggregateProvider(null!).ValidateParameters(Parameters(s).DeepClone().AsObject()));
            // read on its own, a source asks the right of its model; the letters are all counted, also those a reader may not open, so these two ask the right of their section
            Assert.Equal(Parameters(s)["permission"]?.GetValue<string>(), Source(s)["permission"]?.GetValue<string>());
        });
    }

    [Theory]
    [InlineData("executive-letters")]
    [InlineData("executive-referrals")]
    public void The_letters_are_counted_whoever_may_open_them(string source) => Assert.Equal("Correspondence.View", Parameters(source)["permission"]!.GetValue<string>());

    [Theory]
    [InlineData("projects", "EngineeringDocuments.View")]
    [InlineData("engineering", "EngineeringDocuments.View")]
    [InlineData("procurement", "MaterialRequisition.View,ProcurementPackage.View")]
    [InlineData("transmittals", "MaterialRequisition.View,ProcurementPackage.View")]
    [InlineData("operations", "WorkOrder.View")]
    [InlineData("correspondence", "Correspondence.View")]
    public void Each_section_asks_the_view_right_of_its_module_and_fails_alone(string section, string permissions)
    {
        var asked = Whole[section]!["permission"]!;
        Assert.Equal(permissions, asked is JsonArray several ? string.Join(",", several.Select(p => p!.GetValue<string>())) : asked.GetValue<string>());
        Assert.NotNull(Whole[section]!["name"]);
        Assert.Equal("failedSections", Parameters("executive-dashboard-data")["failed"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("executive-documents", "discipline")]
    [InlineData("executive-completeness", "discipline")]
    [InlineData("executive-disciplines", "discipline")]
    [InlineData("executive-projects", "discipline")]
    [InlineData("executive-responses", "discipline")]
    [InlineData("executive-revisions", "document.discipline")]
    [InlineData("executive-issued", "document.discipline")]
    [InlineData("executive-pressure", "document.discipline")]
    public void Without_the_right_to_view_all_disciplines_the_documents_are_those_of_the_own_discipline_or_of_none(string source, string field)
    {
        var where = Parameters(source)["where"]!.AsObject();

        var narrow = RecordWhereWhen.Apply(where, null)!;
        var all = RecordWhereWhen.Apply(where, null, new HashSet<string> { "EngineeringDocuments.ViewAllDisciplines" })!;

        Assert.Equal([$$"""{"{{field}}":"$userDisciplines"}""", $$"""{"{{field}}":null}"""], narrow["$or"]!.AsArray().Select(b => b!.ToJsonString()));
        Assert.False(all.ContainsKey("$or"));
        Assert.False(all.ContainsKey("$when"));
    }

    [Fact]
    public void A_condition_for_a_reader_without_a_permission_names_the_permission_and_may_name_a_parameter()
    {
        Assert.True(RecordWhere.IsWhere(Json("""{ "$when": [ { "without": "Order.ViewAll", "where": { "owner": "$userId" } } ] }"""), requireEntry: true));
        Assert.True(RecordWhere.IsWhere(Json("""{ "$when": [ { "without": "Order.ViewAll", "param": "mine", "where": { "owner": "$userId" } } ] }"""), requireEntry: true));
        Assert.False(RecordWhere.IsWhere(Json("""{ "$when": [ { "without": "all", "where": { "owner": "$userId" } } ] }"""), requireEntry: true));
    }

    private static List<Dictionary<string, object?>> TopProjects(params (int Id, int Total, int Approved)[] projects)
        => RowsPipelineStages.Shown(RowsPipelineStages.Run(Parameters("executive-top-projects")["stages"]!.AsArray(),
            projects.Select(p => new Dictionary<string, object?> { ["project"] = p.Id, ["name"] = "P" + p.Id, ["total"] = p.Total, ["approved"] = p.Approved }).ToList(),
            new Dictionary<int, List<Dictionary<string, object?>>>(), new Dictionary<string, object?>(), Now));

    [Fact]
    public void The_ranking_keeps_five_projects_of_at_least_one_percent_and_folds_the_rest_into_one_row()
    {
        var rows = TopProjects((1, 600, 300), (2, 390, 39), (3, 5, 5), (4, 5, 0));

        Assert.Equal(["P1", "P2", ""], rows.Select(r => (string)r["label"]!));
        Assert.Equal(["50", "10", "50"], rows.Select(r => Convert.ToString(r["approvedPercent"], System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(["0", "0", "2"], rows.Select(r => Convert.ToString(r["othersCount"], System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(6, TopProjects(Enumerable.Range(1, 8).Select(i => (i, 10, 0)).ToArray()).Count);
    }

    [Fact]
    public void A_month_without_rows_between_the_first_and_the_last_counts_nothing_and_the_total_runs_on()
    {
        var rows = new[] { new DateTime(2026, 1, 5), new DateTime(2026, 1, 20), new DateTime(2026, 4, 1) }.Select(d => new object?[] { d });
        var months = AggregateGroups.Months(rows, "issued-date", [new AggregateMeasure("number", "count", null)], null, Now, empty: true);

        var series = RowsPipelineStages.Run(Parameters("executive-issuance")["stages"]!.AsArray(), months, new Dictionary<int, List<Dictionary<string, object?>>>(), new Dictionary<string, object?>(), Now);

        Assert.Equal(["2026-01", "2026-02", "2026-03", "2026-04"], series.Select(r => (string)r["issued-date"]!));
        Assert.Equal([2d, 2d, 2d, 3d], series.Select(r => Convert.ToDouble(r["cumulative"])));
    }

    [Fact]
    public void What_needs_attention_is_ordered_by_severity_then_size_and_leaves_out_what_is_zero_or_not_shown()
    {
        var figures = new Dictionary<string, object?>
        {
            ["engineering"] = new Dictionary<string, object?> { ["rejectedTrue"] = 2, ["overdue"] = 9, ["returnedWithComments"] = 4, ["inReview"] = 50 },
            ["correspondence"] = null,   // a section the reader may not see
            ["operations"] = new Dictionary<string, object?> { ["criticalWorkOrders"] = 0 },
            ["procurement"] = new Dictionary<string, object?> { ["draftRequisitions"] = 3 },
        };
        var attention = Whole["attention"]!;

        var rows = RowsPipelineStages.Sorted(FiguresProvider.Rows(attention["list"]!.AsArray(), figures,
            FiguresProvider.Context(figures, new Dictionary<string, object?>(), new Dictionary<string, object?>(), new Dictionary<string, object?>(), []), "en"), attention["sort"]!.AsArray());

        Assert.Equal(["EngOverdue", "EngRejected", "EngReturned", "EngInReview", "MrDraft"], rows.Select(r => (string)r["key"]!));
        Assert.Equal("""{"key":"EngOverdue","severity":"High","rank":0,"count":9,"module":"Engineering"}""", JsonSerializer.Serialize(rows[0]));
    }

    [Fact]
    public void The_shape_of_an_answer_is_checked_before_it_is_published()
    {
        static List<string> Errors(string parts) => new ObjectJsonProvider().ValidateParameters(Json($$"""{ "object": {{parts}} }""")).Select(e => e.Pointer + ":" + e.Code).ToList();

        Assert.Empty(Errors("""{ "a": "param.x", "b": { "rows": "orders", "columns": { "id": "row.id" } }, "c": { "from": [ { "source": "orders" } ], "object": { "d": "figures.total" } } }"""));
        Assert.Contains("/object/a:wrong-type", Errors("""{ "a": { "rows": "orders", "list": [] } }"""));
        Assert.Contains("/object/a/permission:invalid-name", Errors("""{ "a": { "rows": "orders", "permission": "View" } }"""));
        Assert.Contains("/object/a/sort:wrong-type", Errors("""{ "a": { "rows": "orders", "sort": ["id"] } }"""));
        Assert.Contains("/object/a:unknown-variable", Errors("""{ "a": "row.id" }"""));
        Assert.Contains("/object:required", new ObjectJsonProvider().ValidateParameters([]).Select(e => e.Pointer + ":" + e.Code));
    }
}
