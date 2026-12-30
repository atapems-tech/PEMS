using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using static PEMS.Tests.TestSupport.ShippedRows;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1087, SCRUM-1374: the figures of the two KPI pages, run over given rows: no invented zero, the status against a target, the period, and what the save of a target accepts. No database.
/// </summary>
public sealed class KpiPagesShippedTests
{
    private static readonly DateTime Now = DateTime.Today.AddHours(10);   // figures read the clock, so the pipelines get the same day
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static string Day(int days) => DateTime.Today.AddDays(days).ToString("yyyy-MM-dd", Inv);
    private static List<Dictionary<string, object?>> One(params (string Name, object? Value)[] columns) => [Row(columns)];
    private static double? Number(object? value) => value is null ? null : Convert.ToDouble(value, Inv);

    private static JsonArray Kpis => (JsonArray)Source("kpi-catalog")["parameters"]!["rows"]!;

    /// <summary>The stored sources of an installation without any record.</summary>
    private static Dictionary<string, List<Dictionary<string, object?>>> Empty() => new(StringComparer.Ordinal)
    {
        ["kpi-cost-totals"] = One(("totalCost", null)), ["kpi-labor-totals"] = One(("laborCost", null)), ["kpi-material-totals"] = One(("materialCost", null)),
        ["kpi-cost-orders"] = [], ["kpi-maintained-orders"] = [], ["kpi-plan-totals"] = One(("plans", 0), ("plansOverdue", 0)), ["kpi-backlog-orders"] = [], ["kpi-backlog-hours"] = One(("backlogHours", null)),
        ["kpi-order-totals"] = One(("orders", 0), ("ordersDone", 0), ("ordersPlanned", 0), ("ordersUnplanned", 0), ("ordersEmergency", 0)),
        ["rel-fleet-summary"] = One(("equipmentCount", 0), ("failureCount", 0d), ("mtbfCount", 0), ("mtbfHours", null), ("mttrCount", 0), ("mttrHours", null), ("availabilityCount", 0), ("availabilityPercent", null)),
        ["rel-repeat-summary"] = One(("groupCount", 0)), ["rel-critical-coverage"] = [], ["kpi-equipment-total"] = One(("equipment", 0)), ["kpi-stock-items"] = [],
        ["kpi-production-totals"] = One(("productionOrders", 0), ("productionLate", 0)), ["kpi-production-finished"] = [], ["kpi-downtime-events"] = [],
        ["kpi-document-totals"] = One(("documents", 0), ("documentsInReview", 0), ("documentsRejected", 0)),
        ["kpi-target-rows"] = [], ["kpi-equipment-status"] = [], ["kpi-cost-top"] = [],
    };

    private static ShippedRows Over(params (string Source, List<Dictionary<string, object?>> Rows)[] changed)
    {
        var stored = Empty();
        foreach (var (source, rows) in changed) stored[source] = rows;
        return new(Now, stored);
    }

    private static Dictionary<string, object?> Tile(ShippedRows rows, string key)
    {
        var name = Assert.Single(rows.Read("kpi-catalog"), c => (string?)c["key"] == key)["name"];
        return Assert.Single(rows.Read("kpi-tiles-grid"), t => Equals(t["kpi"], name));
    }

    [Fact]
    public void Every_kpi_has_its_own_key_a_name_in_both_languages_and_a_near_threshold_on_the_right_side()
    {
        Assert.Equal(Kpis.Count, Kpis.Select(r => (string)r!["columns"]!["key"]!).Distinct().Count());
        Assert.All(Kpis, r => Assert.All(new[] { "name", "section" }, c => Assert.All(new[] { "en", "fa" }, l => Assert.False(string.IsNullOrWhiteSpace((string?)r!["columns"]![c]![l])))));

        foreach (var kpi in Over().Read("kpi-catalog"))
        {
            Assert.Contains((string)kpi["direction"]!, new[] { "Higher", "Lower" });
            Assert.Equal(kpi["defaultTarget"] is null, kpi["defaultWarn"] is null);
            if (kpi["defaultTarget"] is null) continue;
            Assert.True((string)kpi["direction"]! == "Lower" ? Number(kpi["defaultWarn"]) >= Number(kpi["defaultTarget"]) : Number(kpi["defaultWarn"]) <= Number(kpi["defaultTarget"]), (string)kpi["key"]!);
        }
    }

    [Fact]
    public void A_unit_is_said_in_the_language_of_the_reader()
    {
        var none = new Dictionary<string, object?>();
        var rows = FiguresProvider.Rows(Kpis, none, FiguresProvider.Context(none, none, none, none, []), "fa").ToDictionary(r => (string)r["key"]!);
        Assert.Equal(("ساعت", " ساعت"), ((string)rows["backlog_hours"]["unit"]!, (string)rows["backlog_hours"]["suffix"]!));
        Assert.All(rows.Values, r => Assert.DoesNotMatch("[A-Za-z]", (string)r["unit"]! + r["suffix"]));
    }

    [Fact]
    public void Without_records_every_kpi_is_listed_once_and_no_number_is_invented()
    {
        var tiles = Over().Read("kpi-tiles-grid");

        Assert.Equal(Kpis.Count, tiles.Count);
        var shown = tiles.Where(t => (string)t["statusKey"]! != "NoData").Select(t => (string)t["kpi"]!).ToList();
        Assert.Equal(2, shown.Count);   // the backlog and the repeated failures are real zeros
        Assert.All(tiles.Where(t => (string)t["statusKey"]! == "NoData"), t => Assert.Equal(("", ""), ((string)t["value"]!, (string)t["tone"]!)));
    }

    [Theory]   // MTTR: lower is better, 5 and 8 hours; availability: higher is better, 95 and 90 %
    [InlineData("mttr", 4, "Met", "success")]
    [InlineData("mttr", 5, "Met", "success")]
    [InlineData("mttr", 8, "Near", "warning")]
    [InlineData("mttr", 8.1, "Missed", "danger")]
    [InlineData("availability", 95, "Met", "success")]
    [InlineData("availability", 90, "Near", "warning")]
    [InlineData("availability", 89.9, "Missed", "danger")]
    public void The_status_follows_the_direction_the_target_and_the_near_threshold(string figure, double value, string status, string tone)
    {
        var rows = Over(("rel-fleet-summary", One(("equipmentCount", 3), ("failureCount", 7d), ("mttrCount", 2), ("mttrHours", value), ("availabilityCount", 2), ("availabilityPercent", value), ("mtbfCount", 0), ("mtbfHours", null))));
        var tile = Tile(rows, "fleet_" + figure);

        Assert.Equal((status, tone), ((string)tile["statusKey"]!, (string)tile["tone"]!));
        Assert.Equal("n=2 of 3 equipment with enough data (all-time)", tile["detail"]);
        Assert.Equal(figure == "mttr" ? "<= 5.0 h" : ">= 95.0%", tile["target"]);
        Assert.Equal("NoData", Tile(rows, "fleet_mtbf")["statusKey"]);
    }

    [Fact]
    public void A_saved_target_replaces_the_default_and_a_target_that_is_off_means_none()
    {
        var fleet = ("rel-fleet-summary", One(("equipmentCount", 3), ("failureCount", 7d), ("mttrCount", 2), ("mttrHours", 6d), ("availabilityCount", 0), ("mtbfCount", 0)));
        Dictionary<string, object?> Saved(bool on) => Row(("id", 4), ("key", "fleet_mttr"), ("enabled", on), ("savedTarget", 6m), ("savedWarn", null));

        Assert.Equal("Near", Tile(Over(fleet), "fleet_mttr")["statusKey"]);
        Assert.Equal("Met", Tile(Over(fleet, ("kpi-target-rows", [Saved(true)])), "fleet_mttr")["statusKey"]);
        var off = Over(fleet, ("kpi-target-rows", [Saved(false)]));
        Assert.Equal(("NoTarget", ""), ((string)Tile(off, "fleet_mttr")["statusKey"]!, (string)Tile(off, "fleet_mttr")["target"]!));

        // the form of a target opens with what is in force for the chosen KPI, and empty before one is chosen
        Dictionary<string, object?> Opens(ShippedRows rows) => Assert.Single(rows.Read("kpi-target-now", ("key", "fleet_mttr")), t => (string)t["key"]! == "fleet_mttr");
        Assert.Equal(6d, Number(Opens(Over(fleet, ("kpi-target-rows", [Saved(true)])))["target"]));
        Assert.Null(Opens(off)["target"]);
        Assert.Empty(off.Read("kpi-target-now"));

        var listed = off.Read("kpi-targets-grid");
        Assert.Equal(Kpis.Count, listed.Count);
        Assert.Equal(("Custom", ""), ((string)Assert.Single(listed, t => (string)t["source"]! == "Custom")["source"]!, (string)Assert.Single(listed, t => (string)t["source"]! == "Custom")["target"]!));
        Assert.Contains(listed, t => (string)t["target"]! == "2400" && (string)t["warn"]! == "2000" && (string)t["direction"]! == "Higher is better");
    }

    [Fact]
    public void The_cost_shares_are_of_the_total_and_corrective_takes_the_emergency_work()
    {
        var rows = Over(("kpi-cost-totals", One(("totalCost", 1000m))), ("kpi-labor-totals", One(("laborCost", 400m))), ("kpi-material-totals", One(("materialCost", 250m))),
            ("kpi-cost-orders", [Row(("work-order", 1), ("cost", 500m), ("times", 2)), Row(("work-order", 2), ("cost", 300m), ("times", 1)), Row(("work-order", null), ("cost", 200m), ("times", 1))]),
            ("kpi-maintained-orders", [Row(("id", 1), ("orderType", "Corrective"), ("contractorCost", 50m)), Row(("id", 2), ("orderType", "Emergency"), ("contractorCost", null))]));

        Assert.Equal("1,000", Tile(rows, "cost_total")["value"]);
        Assert.Equal("40.0%", Tile(rows, "cost_labor_share")["value"]);
        Assert.Equal("10.0%", Tile(rows, "cost_contractor_share")["value"]);   // the contractor cost counts for each history of the order
        Assert.Equal("80.0%", Tile(rows, "cost_corrective_share")["value"]);

        var types = rows.Read("kpi-cost-by-type");
        Assert.Equal(new[] { ("Corrective", 500d), ("Emergency", 300d), ("Unknown", 200d) }, types.Select(t => ((string)t["name"]!, Number(t["number"])!.Value)));
        Assert.Equal(new[] { 400d, 250d, 100d }, rows.Read("kpi-cost-split").Select(s => Number(s["number"])!.Value));
        Assert.Equal("1,000.0", Assert.Single(rows.Read("kpi-dashboard-grid"), r => (string)r["field"]! == "TotalCost")["value"]);
    }

    [Fact]
    public void The_maintenance_figures_give_compliance_backlog_age_and_completion()
    {
        var rows = Over(("kpi-plan-totals", One(("plans", 4), ("plansOverdue", 1))), ("kpi-backlog-hours", One(("backlogHours", 12m))),
            ("kpi-backlog-orders", [Row(("id", 1), ("createdAt", DateTime.Today.AddDays(-4).AddHours(23)), ("dueDate", DateTime.Today.AddDays(-1))), Row(("id", 2), ("createdAt", DateTime.Today.AddDays(-2)), ("dueDate", DateTime.Today)), Row(("id", 3), ("createdAt", DateTime.Today), ("dueDate", null))]),
            ("kpi-order-totals", One(("orders", 8), ("ordersDone", 6), ("ordersPlanned", 4), ("ordersUnplanned", 2), ("ordersEmergency", 2))));

        Assert.Equal(("75.0%", "Missed", "4 active plans"), ((string)Tile(rows, "pm_compliance")["value"]!, (string)Tile(rows, "pm_compliance")["statusKey"]!, (string)Tile(rows, "pm_compliance")["detail"]!));
        Assert.Equal("33.3%", Tile(rows, "backlog_overdue_pct")["value"]);   // due today is not overdue
        Assert.Equal("1 of 3 open work orders past due date", Tile(rows, "backlog_overdue_pct")["detail"]);
        Assert.Equal(("2.0 d", "12 h", "3"), ((string)Tile(rows, "wo_aging_days")["value"]!, (string)Tile(rows, "backlog_hours")["value"]!, (string)Tile(rows, "backlog_count")["value"]!));
        Assert.Equal(("75.0%", "25.0%"), ((string)Tile(rows, "wo_completion_rate")["value"]!, (string)Tile(rows, "emergency_share")["value"]!));
        Assert.Equal(new[] { 50d, 25d, 25d }, rows.Read("kpi-work-mix").Select(s => Number(s["number"])!.Value));

        var classic = rows.Read("kpi-dashboard-grid");
        Assert.Equal(75d, Number(Assert.Single(classic, r => (string)r["field"]! == "PmCompliancePercent")["number"]));
        Assert.DoesNotContain(classic, r => (string)r["field"]! == "AverageAvailabilityPercent");   // no data: the gauge says so
    }

    [Fact]
    public void Stock_production_and_documents_are_counted_and_an_open_stop_counts_until_now()
    {
        var rows = Over(("kpi-stock-items", [Row(("material-item", 1), ("onHand", 5m), ("low", 0)), Row(("material-item", 2), ("onHand", 1m), ("low", 1)), Row(("material-item", 3), ("onHand", 0m), ("low", 1))]),
            ("kpi-production-totals", One(("productionOrders", 9), ("productionLate", 2))),
            ("kpi-production-finished", [Row(("id", 1), ("planned", DateTime.Today.AddDays(-3)), ("actual", DateTime.Today.AddDays(-3).AddHours(20))), Row(("id", 2), ("planned", DateTime.Today.AddDays(-3)), ("actual", DateTime.Today.AddDays(-2))), Row(("id", 3), ("planned", null), ("actual", DateTime.Today.AddDays(-2)))]),
            ("kpi-downtime-events", [Row(("id", 1), ("started", DateTime.Today.AddDays(-1)), ("ended", DateTime.Today.AddDays(-1).AddHours(2.5))), Row(("id", 2), ("started", Now.AddHours(-3)), ("ended", null))]),
            ("kpi-document-totals", One(("documents", 12), ("documentsInReview", 3), ("documentsRejected", 1))));

        Assert.Equal(("66.7%", "1", "1"), ((string)Tile(rows, "stock_in_rate")["value"]!, (string)Tile(rows, "low_stock_items")["value"]!, (string)Tile(rows, "out_of_stock_items")["value"]!));
        Assert.Equal(("50.0%", "2 completed orders with a planned date"), ((string)Tile(rows, "po_on_time_rate")["value"]!, (string)Tile(rows, "po_on_time_rate")["detail"]!));   // the day counts, not the hour
        Assert.Equal(("2", "3"), ((string)Tile(rows, "po_overdue_open")["value"]!, (string)Tile(rows, "po_completed")["value"]!));
        Assert.Equal("5.5 h", Tile(rows, "production_downtime_hours")["value"]);
        Assert.Equal(("12", "3", "1"), ((string)Tile(rows, "docs_total")["value"]!, (string)Tile(rows, "docs_under_review")["value"]!, (string)Tile(rows, "docs_rejected")["value"]!));
    }

    [Fact]
    public void The_overview_counts_the_four_statuses_in_their_order_zeros_too()
    {
        var rows = Over(("kpi-plan-totals", One(("plans", 4), ("plansOverdue", 0)))).Read("kpi-overview-grid");

        Assert.Equal(new[] { "Met", "Near", "Missed", "NoData" }, rows.Select(r => (string)r["statusKey"]!));
        Assert.Equal(new[] { 1d, 0d, 0d, Kpis.Count - 4d }, rows.Select(r => Number(r["count"])!.Value));   // the other three have a value and no target
        Assert.Equal(new[] { "success", "warning", "danger", "" }, rows.Select(r => (string)r["tone"]!));
    }

    [Fact]
    public void The_period_is_thirty_days_without_a_question_takes_swapped_dates_and_ends_with_the_whole_last_day()
    {
        (string From, string To) Period(string? from, string? to) { var p = Assert.Single(Over().Read("kpi-period", ("fromDate", from), ("toDate", to))); return ((string)p["from"]!, (string)p["to"]!); }

        Assert.Equal((Day(-29), Day(0) + "T23:59:59"), Period(null, null));
        Assert.Equal(("2026-01-01", "2026-01-31T23:59:59"), Period("2026-01-31", "2026-01-01"));
        Assert.Equal(("2025-12-30", "2026-12-31T23:59:59"), Period("2020-01-01", "2026-12-31"));   // at most 366 days
        Assert.Equal(("2026-01-02", "2026-01-31T23:59:59"), Period("not a date", "2026-01-31"));
    }

    [Theory]
    [InlineData("pm_compliance", "101", "", "Value is out of range (0-100 for percentages).")]
    [InlineData("pm_compliance", "-1", "", "Value is out of range (0-100 for percentages).")]
    [InlineData("pm_compliance", "95", "120", "Value is out of range (0-100 for percentages).")]
    [InlineData("pm_compliance", "90", "95", "For a higher-is-better KPI the near-target threshold must be at or below the target.")]
    [InlineData("fleet_mttr", "5", "3", "For a lower-is-better KPI the near-target threshold must be at or above the target.")]
    [InlineData("fleet_mttr", "2,000,000,000", "", "Value is out of range (0-100 for percentages).")]
    [InlineData("fleet_mttr", "five", "", "Enter numbers only.")]
    [InlineData("nope", "50", "", "Unknown KPI.")]
    [InlineData("cost_tot", "50", "", "Unknown KPI.")]   // part of a key is no key
    public async Task A_wrong_target_is_refused_with_its_reason(string key, string target, string warn, string message)
    {
        var (outcome, _) = await CheckedAsync(key, target, warn);

        Assert.False(outcome.Ok);
        Assert.Equal(message, outcome.FormError!.Texts["en"]);
    }

    [Theory]
    [InlineData("fleet_mtbf", "2,500.12346", "2000", "true", "2500.1235", "2000")]
    [InlineData("fleet_mttr", ".5", " 1 ", "true", "0.5", "1")]
    [InlineData("fleet_mttr", "5.", "+6", "true", "5", "6")]   // SCRUM-1385
    [InlineData("fleet_mttr", "", "3", "false", "0", "")]   // no target: the threshold goes with it
    public async Task A_target_is_kept_with_four_decimals_and_an_empty_one_switches_it_off(string key, string target, string warn, string enabled, string kept, string keptWarn)
    {
        var (outcome, values) = await CheckedAsync(key, target, warn);

        Assert.True(outcome.Ok);
        Assert.Equal((enabled, kept, keptWarn), (values!["enabled"], values["target"], values["warn"]));
    }

    /// <summary>The steps of the save before the write, with the row of the catalog the first step finds.</summary>
    private static async Task<(ActionOutcome Outcome, IReadOnlyDictionary<string, string?>? Values)> CheckedAsync(string key, string target, string warn)
    {
        var steps = (JsonArray)ShippedDefinitions.Payload("action", "kpi-save-target")["parameters"]!["steps"]!;
        async Task<ActionOutcome> Run(string name, Dictionary<string, string?> values)
            => await new ValuesComputeStep().ExecuteAsync(new ActionInvocation(values, "en", [], "tester", (JsonObject)steps.Single(s => (string?)s!["as"] == name)!["parameters"]!.DeepClone()), default);

        var typed = (await Run("typed", new() { ["target"] = target, ["warn"] = warn })).Returned!;
        var given = (await Run("given", new(typed))).Returned!;
        var found = Over().Read("kpi-catalog").Where(k => ((string)k["key"]!).Contains(key, StringComparison.Ordinal)).ToList();   // a filter of a source finds a part of a text
        var outcome = await Run("checked", new() { ["key"] = key, ["found"] = found.FirstOrDefault()?["key"] as string, ["unit"] = found.FirstOrDefault()?["unit"] as string, ["direction"] = found.FirstOrDefault()?["direction"] as string, ["target"] = given["target"], ["warn"] = given["warn"] });
        return (outcome, outcome.Returned);
    }

    [Fact]
    public void A_target_is_written_with_the_right_to_edit_only_and_its_rows_are_open_to_nobody_by_themselves()
    {
        var access = ShippedDefinitions.ContainerPayload("model", "reliability.kpi-target")["access"]!;

        Assert.Contains("read", ModelDerivedOff.Of(access.AsObject()));
        Assert.Equal("none", (string)access["rowAccess"]!["default"]!);
        Assert.Equal(("Reliability.Edit", "Reliability.Edit"), ((string)access["gates"]!["create"]!["permission"]!, (string)access["gates"]!["edit"]!["permission"]!));
    }

    [Fact]
    public void Every_column_a_kpi_source_joins_or_reads_is_given_by_the_source_it_names()
    {
        var rows = Over();
        foreach (var source in new[] { "kpi-dashboard-grid", "kpi-cost-split", "kpi-overview-grid", "kpi-tile-values" })
            foreach (var (name, figure) in (JsonObject)Source(source)["parameters"]!["figures"]!)
                Assert.True(Assert.Single(rows.Read((string)figure!["source"]!)).ContainsKey((string)figure["column"]!), source + ": " + name);
    }
}
