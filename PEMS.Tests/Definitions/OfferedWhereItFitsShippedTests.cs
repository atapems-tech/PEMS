using System.Text.Json.Nodes;
using PEMS.Application.Common;
using PEMS.Application.Expressions;
using PEMS.Application.Numbering;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: a screen offers what fits its row: no button to the state the row has, no switch an edit does not save, and a stored word is shown as a text.</summary>
public sealed class OfferedWhereItFitsShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 9, 0, 0);

    private static JsonObject Model(string key) => ShippedDefinitions.ContainerPayload("model", key);

    private static bool Holds(string expression, params (string Name, object? Value)[] row)
        => ExpressionCompiler.Compile(expression, ["row"]).EvaluateCondition(new ExpressionContext(new Dictionary<string, object?> { ["row"] = ShippedRows.Row(row) }, Now));

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Objects(p.Value)).Prepend(o),
        JsonArray a => a.SelectMany(Objects),
        _ => []
    };

    private static bool Offered(string model, string url, params (string Name, object? Value)[] row)
        => Holds((string)Objects(Model(model)["list"]).First(o => (string?)o["url"] == url)["showWhen"]!, row);

    [Theory]
    [InlineData("workspace.discipline-task", "/a/discipline-task-open", "status", "Open")]
    [InlineData("workspace.discipline-task", "/a/discipline-task-in-progress", "status", "InProgress")]
    [InlineData("workspace.discipline-task", "/a/discipline-task-completed", "status", "Completed")]
    [InlineData("core.staged-import-row", "/a/avl-import-row-include", "decision", "Include")]
    [InlineData("core.staged-import-row", "/a/avl-import-row-exclude", "decision", "Exclude")]
    public void A_button_to_the_state_a_row_has_is_not_offered(string model, string url, string field, string state)
    {
        Assert.False(Offered(model, url, (field, state)));
        Assert.True(Offered(model, url, (field, "Another")));
    }

    [Theory]
    [InlineData("quality.itp-line", "/a/qc-itp-notify-hold-point", "state", "pending", "notified")]
    [InlineData("quality.itp-line", "/a/qc-itp-notify-hold-point", "state", "pending", "passed")]
    [InlineData("part-catalogue.request", "/f/pc-request-edit?id={id}", "canEdit", true, false)]
    [InlineData("maintenance.strategy-assignment", "/f/maintenance-plan-create/{id}", "canPlan", true, false)]
    [InlineData("reliability.condition-point", "/f/reliability-cbm-strategy-create?conditionMonitoringPointId={id}", "cbmStrategyCount", 0, 1)]
    public void A_button_stands_only_where_its_action_is_accepted(string model, string url, string field, object accepted, object refused)
    {
        bool Shown(object value) => Holds((string)Objects(Model(model)["list"]).First(o => (string?)o["url"] == url && o["showWhen"] is not null)["showWhen"]!, (field, value));
        Assert.True(Shown(accepted));
        Assert.False(Shown(refused));
    }

    [Theory]
    [InlineData("TIME_BASED", null, true)]
    [InlineData("OTHER", "Preventive", true)]
    [InlineData("OTHER", null, false)]
    [InlineData("NO_SCHEDULED_MAINTENANCE", null, false)]
    public void A_decision_that_says_no_strategy_is_not_offered_to_be_applied(string decision, string? type, bool offered)
    {
        var apply = Objects(ShippedDefinitions.Payload("page", "rcm-fmea-class")).Single(o => (o["url"] as JsonValue)?.ToString().StartsWith("/f/rcm-decision-apply", StringComparison.Ordinal) == true);
        Assert.Equal(offered, Holds((string)apply["showWhen"]!, ("status", "APPROVED"), ("decisionType", decision), ("strategyTypeName", type)));
    }

    [Theory]
    [InlineData("production.order", "/f/production-run-create", "state", "released", "planned")]
    [InlineData("production.run", "/f/production-run-record-input", "state", "in-progress", "completed")]
    [InlineData("production.run", "/f/production-run-record-output", "state", "in-progress", "planned")]
    [InlineData("production.run", "/f/production-run-record-loss", "state", "in-progress", "completed")]
    [InlineData("part-catalogue.request", "/f/pc-request-add-equipment", "canEdit", true, false)]
    [InlineData("part-catalogue.request", "/f/pc-request-upload-attachment", "canEdit", true, false)]
    public void A_link_of_a_page_stands_only_where_its_form_is_accepted(string model, string form, string field, object accepted, object refused)
    {
        var asked = ExpressionCompiler.Compile((string)Objects(Model(model)).First(o => ((string?)(o["href"] as JsonValue))?.StartsWith(form + "?", StringComparison.Ordinal) == true && o["showWhen"] is not null)["showWhen"]!, ["record"]);
        bool Shown(object value) => asked.EvaluateCondition(new ExpressionContext(new Dictionary<string, object?> { ["record"] = ShippedRows.Row((field, value)) }, Now));
        Assert.True(Shown(accepted));
        Assert.False(Shown(refused));
    }

    [Theory]
    [InlineData("Active", "Approved", "CBM", true, true)]
    [InlineData("Active", "Draft", "CBM", true, false)]
    [InlineData("Active", "Active", "Corrective", true, false)]
    [InlineData("Active", "Active", "CBM", false, false)]
    [InlineData("Superseded", "Active", "CBM", true, false)]
    public void A_plan_is_offered_for_an_active_assignment_of_a_usable_strategy(string status, string strategy, string kind, bool active, bool offered)
    {
        var asked = (string)Objects(Model("maintenance.strategy-assignment")["list"]).First(o => (string?)(o["name"] as JsonValue) == "canPlan")["expression"]!;
        Assert.Equal(offered, Holds(asked, ("status", status), ("strategyStatus", strategy), ("strategyKind", kind), ("strategyActive", active)));
    }

    [Theory]
    [InlineData("pending", null)]
    [InlineData("notified", "This line item was already notified.")]
    [InlineData("passed", "The inspection of this line item is recorded; it is not notified any more.")]
    [InlineData("failed", "The inspection of this line item is recorded; it is not notified any more.")]
    public void A_hold_point_is_notified_once_and_not_after_its_inspection(string status, string? refusal)
    {
        var deny = Objects(ShippedDefinitions.Payload("action", "qc-itp-notify-hold-point")).First(o => o["deny"] is JsonArray)["deny"];
        var said = EntityJson.Denied(deny, new Dictionary<string, object?> { ["status"] = status }, new Dictionary<string, string?>(), "sara", []);
        Assert.Equal(refusal, said?.Texts["en"]);
        Assert.Equal(refusal is null, string.IsNullOrEmpty(said?.Texts["fa"]));
    }

    [Theory]
    [InlineData("permit-create", "validFrom")]
    [InlineData("permit-create", "validTo")]
    [InlineData("contract-schedule-kickoff", "meetingDate")]
    [InlineData("shift-handover-create", "handoverDate")]
    [InlineData("gas-test-create", "testedAt")]
    [InlineData("mmd-create-evaluation-profile", "effectiveFrom")]
    public void A_date_and_time_is_chosen_from_the_calendar(string form, string field)
        => Assert.Equal("dateTime", (string?)ShippedDefinitions.Payload("form", form)["fields"]!.AsArray().Single(f => (string?)f!["name"] == field)!["kind"]);

    [Fact]
    public void No_form_asks_for_a_date_typed_after_a_pattern()
        => Assert.Empty(ShippedDefinitions.All("form").SelectMany(f => Objects(f.Payload["fields"]).Where(o => ((string?)(o["pattern"] as JsonValue))?.Contains("{4}-") == true)
            .Select(o => $"{f.Key}: {o["name"]}")));

    [Fact]
    public void No_two_columns_of_a_list_have_the_same_title()
        => Assert.Empty(ShippedDefinitions.All("component").Concat(ShippedDefinitions.All("page")).SelectMany(d => Objects(d.Payload).Select(o => o["columns"]).OfType<JsonArray>()
            .SelectMany(columns => new[] { "en", "fa" }.SelectMany(language => columns.OfType<JsonObject>().Select(c => (string?)((c["header"] as JsonObject)?[language] as JsonValue))
                .Where(title => !string.IsNullOrWhiteSpace(title)).GroupBy(title => title).Where(g => g.Count() > 1).Select(g => $"{d.Key}: {g.Key}")))).Distinct());

    [Fact]
    public void No_title_of_a_field_repeats_a_share_of_the_settings()
        => Assert.Empty(ShippedDefinitions.All("model").SelectMany(m => (m.Payload["fields"] as JsonArray ?? []).OfType<JsonObject>().Select(f => $"{m.Key}: {(f["title"] as JsonObject)?["en"]} {(f["title"] as JsonObject)?["fa"]}"))
            .Where(title => System.Text.RegularExpressions.Regex.IsMatch(title, @"\([0-9۰-۹.]+ ?[%٪]\)")));

    [Fact]
    public void A_frozen_document_is_not_offered_for_edit()
    {
        Assert.False(Offered("documents.item", "/f/eng-doc-edit?id={id}", ("frozen", true)));
        Assert.True(Offered("documents.item", "/f/eng-doc-edit?id={id}", ("frozen", false)));
    }

    [Theory]
    [InlineData("cartable-tag-edit")]
    [InlineData("cartable-group-create")]
    public void Personal_or_shared_is_chosen_only_for_a_new_record(string form)
    {
        var fields = ShippedDefinitions.Payload("form", form)["fields"]!.AsArray();
        Assert.Contains(fields, f => (string?)f!["name"] == "id" && (bool?)f["hidden"] == true);   // the condition reads it
        var asked = ExpressionCompiler.Compile((string)fields.Single(f => (string?)f!["name"] == "personal")!["visible"]!, ["values"]);
        bool Asks(string? id) => asked.EvaluateCondition(new ExpressionContext(new Dictionary<string, object?> { ["values"] = new Dictionary<string, object?> { ["id"] = id } }, Now));
        Assert.True(Asks(null));
        Assert.False(Asks("7"));
    }

    [Fact]
    public void A_task_due_today_is_not_late_yet()
    {
        var late = (string)Objects(Model("workspace.discipline-task")["sources"]).First(o => (string?)o["name"] == "overdue")["expression"]!;
        Assert.False(Holds(late, ("status", "Open"), ("due-date", Now.Date)));
        Assert.True(Holds(late, ("status", "Open"), ("due-date", Now.Date.AddDays(-1))));
        Assert.False(Holds(late, ("status", "Completed"), ("due-date", Now.Date.AddDays(-1))));
    }

    [Fact]
    public void An_assignment_holds_until_the_end_of_its_last_day()
    {
        string Asked(string source) => (string)ShippedDefinitions.Payload("data-source", source)["parameters"]!["where"]!["$expr"]!;
        (string, object?)[] Until(int days) => [("start-date", Now.AddDays(-30)), ("end-date", Now.Date.AddDays(days))];
        Assert.True(Holds(Asked("employee-primary-position"), Until(0)));
        Assert.False(Holds(Asked("employee-primary-position"), Until(-1)));
        Assert.False(Holds(Asked("organization-issue-assignment-expired"), Until(0)));
        Assert.True(Holds(Asked("organization-issue-assignment-expired"), Until(-1)));
    }

    [Fact]
    public void A_button_of_a_row_hands_over_the_record_its_action_works_on()
    {
        var grants = (JsonObject)Model("core.definition-grant")["list"]!["definition-grants"]!;
        Assert.True(((JsonObject)grants["rows"]!["as"]!).ContainsKey((string)grants["args"]!["idField"]!));   // the letters count
        var read = ShippedDefinitions.Payload("action", "table-extraction-stage")["parameters"]!["steps"]!.AsArray().Single(s => (string?)s!["as"] == "f")!;
        Assert.Equal("field:id", (string?)read["values"]!["id"]);
    }

    [Fact]
    public void An_instrument_whose_calibration_is_due_today_is_not_late_yet()
    {
        var state = (string)Objects(ShippedSettings.Filled(ShippedDefinitions.Payload("data-source", "permit-gas-tests"))).First(o => (string?)(o["name"] as JsonValue) == "calibrationStatus")["expression"]!;
        Assert.False(Holds($"({state}) == 'Overdue'", ("instrument-calibration-due", Now.Date)));
        Assert.True(Holds($"({state}) == 'Overdue'", ("instrument-calibration-due", Now.Date.AddDays(-1))));
    }

    [Theory]
    [InlineData("pc-report", "equipmentId")]
    [InlineData("reliability-condition-monitoring", "equipmentId")]
    [InlineData("reliability-trend", "pointId")]
    [InlineData("reliability-intelligence", "equipmentClassId")]
    [InlineData("findings", "equipmentId")]
    [InlineData("tenders", "procurementPackageId")]
    [InlineData("cmms-readiness-equipment", "classId")]
    public void A_filter_for_a_record_offers_the_records_by_name(string page, string filter)
    {
        var options = Objects(ShippedDefinitions.Payload("page", page)).Single(o => (string?)(o["field"] as JsonValue) == filter && o["source"] is not null);
        Assert.NotNull(ShippedDefinitions.Payload("data-source", ((string)options["source"]!)["/d/".Length..]));
        Assert.Equal("label", (string?)options["labelField"]);
    }

    [Fact]
    public void Every_recorded_way_of_a_recovery_and_reason_of_its_failure_has_a_text()
    {
        string[] Words(string field) => [.. Model("core.security-event")["fields"]!.AsArray().Single(f => (string?)f!["slug"] == field)!["choices"]!.AsArray().Select(c => (string)c!["value"]!)];
        Assert.Equal(RecoveryMethods.All.Append("Unknown").Order(StringComparer.Ordinal), Words("method").Order(StringComparer.Ordinal));
        Assert.All(Words("failure-reason"), w => Assert.Equal(w, RecoveryFailureReasons.Normalize(w)));
        Assert.Equal(typeof(RecoveryFailureReasons).GetFields().Length, Words("failure-reason").Length);
    }

    [Fact]
    public void The_edit_of_a_numbering_pattern_names_the_words_it_takes()
    {
        var help = ShippedDefinitions.Payload("form", "numbering-edit")["fields"]!.AsArray().Single(f => (string?)f!["name"] == "pattern")!["helpText"]!;
        Assert.All(new[] { "en", "fa" }, language => Assert.All(
            new[] { NumberingPattern.Seq, NumberingPattern.Year4, NumberingPattern.Year2, NumberingPattern.Project, NumberingPattern.Discipline },
            word => Assert.Contains(word, (string)help[language]!)));
    }
}
