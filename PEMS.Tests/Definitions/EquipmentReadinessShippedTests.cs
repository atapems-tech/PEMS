using PEMS.Tests.TestSupport;
using static PEMS.Tests.TestSupport.ShippedRows;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1090: how ready the equipment is to run maintenance, and what each class is covered by, worked out over the equipment, its criticality, strategies and plans.
/// No database, rows made here.
/// </summary>
public sealed class EquipmentReadinessShippedTests
{
    private static double Number(object? value) => Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);

    private static Dictionary<string, object?> Unit(int id, int? classId = 1) => Row(("id", id), ("tagNumber", $"EQ-{id:00}"), ("equipmentClassId", classId), ("equipmentClassName", classId is null ? null : "Class " + classId));

    private static Dictionary<string, object?> Class(int id, string name) => Row(("id", id), ("code", name.ToUpperInvariant().Replace(' ', '_')), ("name", name));

    /// <summary>The shipped sources over the given rows; a kind of row the test does not name has none.</summary>
    private static ShippedRows Rows(params (string Source, List<Dictionary<string, object?>> Rows)[] given)
    {
        var stored = new[] { "equipment-readiness-rows", "equipment-published-criticality", "rcm-strategies-own", "rcm-strategies-assigned", "equipment-active-plans", "class-rows", "class-all-rows",
            "rcm-class-equipment", "rcm-activity-rows", "class-pm-template-rows", "class-job-plan-rows", "rcm-mode-rows" }.ToDictionary(s => s, _ => new List<Dictionary<string, object?>>(), StringComparer.Ordinal);
        foreach (var (source, rows) in given) stored[source] = rows;
        return new(new DateTime(2026, 12, 24, 10, 0, 0), stored);
    }

    private static readonly (string, List<Dictionary<string, object?>>) Assessed = ("equipment-published-criticality", [Row(("id", 7), ("equipmentId", 1), ("criticalityClass", "B"))]);
    private static readonly (string, List<Dictionary<string, object?>>) OwnStrategy = ("rcm-strategies-own", [Row(("id", 3), ("equipmentId", 1), ("code", null))]);

    private static (string, List<Dictionary<string, object?>>) Plan(int? jobPlan) => ("equipment-active-plans", [Row(("id", 5), ("equipmentId", 1), ("jobPlanId", jobPlan))]);

    private static (string, List<Dictionary<string, object?>>) Units(params Dictionary<string, object?>[] units) => ("equipment-readiness-rows", [.. units]);

    [Fact]
    public void The_readiness_pages_ask_the_right_of_the_maintenance_master_data()
    {
        foreach (var key in new[] { "cmms-readiness-totals", "cmms-readiness-classes", "cmms-readiness-equipment-grid", "equipment-readiness", "equipment-readiness-rows", "class-readiness" })
            Assert.Equal("MaintenanceMasterData.View", (string?)Source(key)["permission"]);
    }

    [Fact]
    public void Without_equipment_every_total_is_zero_in_one_row()
    {
        var totals = Assert.Single(Rows().Read("cmms-readiness-totals"));

        Assert.Equal(0d, Number(totals["totalActiveEquipment"]));
        Assert.Equal(0d, Number(totals["executionReadyEquipment"]));
        Assert.Equal(0d, Number(totals["safetyReadyEquipment"]));
    }

    [Fact]
    public void Equipment_without_a_class_is_counted_on_its_own()
    {
        var totals = Assert.Single(Rows(Units(Unit(1), Unit(2, null))).Read("cmms-readiness-totals"));

        Assert.Equal([2d, 1d, 1d], new[] { "totalActiveEquipment", "classifiedEquipment", "unclassifiedEquipment" }.Select(c => Number(totals[c])));
    }

    [Fact]
    public void Execution_ready_needs_class_criticality_strategy_and_a_plan_with_a_job_plan()
    {
        double Ready(params (string, List<Dictionary<string, object?>>)[] rows) => Number(Assert.Single(Rows(rows).Read("cmms-readiness-totals"))["executionReadyEquipment"]);

        Assert.Equal(0d, Ready(Units(Unit(1))));
        Assert.Equal(0d, Ready(Units(Unit(1)), Assessed, OwnStrategy));
        Assert.Equal(0d, Ready(Units(Unit(1)), Assessed, OwnStrategy, Plan(null)));
        Assert.Equal(0d, Ready(Units(Unit(1, null)), Assessed, OwnStrategy, Plan(9)));
        Assert.Equal(1d, Ready(Units(Unit(1)), Assessed, OwnStrategy, Plan(9)));
    }

    [Fact]
    public void A_plan_without_a_job_plan_counts_as_a_plan_only()
    {
        var totals = Assert.Single(Rows(Units(Unit(1)), Assessed, OwnStrategy, Plan(null)).Read("cmms-readiness-totals"));

        Assert.Equal([1d, 0d, 0d], new[] { "pmPlanReadyEquipment", "jobPlanReadyEquipment", "safetyReadyEquipment" }.Select(c => Number(totals[c])));
    }

    [Fact]
    public void A_strategy_assigned_to_the_tag_makes_it_strategy_ready_while_the_strategy_is_active()
    {
        (string, List<Dictionary<string, object?>>) assigned = ("rcm-strategies-assigned", [Row(("id", 1), ("strategyId", 3), ("equipmentId", 1))]);
        double Ready(params (string, List<Dictionary<string, object?>>)[] rows) => Number(Assert.Single(Rows(rows).Read("cmms-readiness-totals"))["strategyReadyEquipment"]);

        Assert.Equal(1d, Ready(Units(Unit(1)), assigned, ("rcm-strategies-own", [Row(("id", 3), ("equipmentId", null), ("code", "LEAK"))])));
        Assert.Equal(0d, Ready(Units(Unit(1)), assigned));   // the strategy is not among the active ones
    }

    [Fact]
    public void A_tag_with_nothing_set_up_is_not_ready_and_its_job_plan_and_safety_do_not_apply()
    {
        var row = Assert.Single(Rows(Units(Unit(1))).Read("cmms-readiness-equipment-grid"));

        Assert.Equal(["READY", "NOT_READY", "NOT_READY", "NOT_READY", "NOT_APPLICABLE", "NOT_APPLICABLE"], new[] { "classification", "criticality", "strategy", "pmPlan", "jobPlan", "safety" }.Select(c => (string)row[c]!));
        Assert.Equal(false, row["executionReady"]);
    }

    [Fact]
    public void A_plan_without_a_job_plan_misses_master_data_and_is_blocked_by_safety()
    {
        var row = Assert.Single(Rows(Units(Unit(1)), OwnStrategy, Plan(null)).Read("cmms-readiness-equipment-grid"));

        Assert.Equal(("MISSING_MASTER_DATA", "BLOCKED_BY_SAFETY"), ((string)row["jobPlan"]!, (string)row["safety"]!));
    }

    [Fact]
    public void A_fully_set_up_tag_is_ready_and_the_rows_stand_in_the_order_of_the_tag()
    {
        var rows = Rows(Units(Unit(2, null), Unit(1)), Assessed, OwnStrategy, Plan(9)).Read("cmms-readiness-equipment-grid");

        Assert.Equal(["EQ-01", "EQ-02"], rows.Select(r => (string)r["tagNumber"]!));
        Assert.Equal(true, rows[0]["executionReady"]);
        Assert.Equal(("READY", "READY"), ((string)rows[0]["jobPlan"]!, (string)rows[0]["safety"]!));
        Assert.Equal("", rows[1]["equipmentClassName"]);
    }

    [Fact]
    public void The_link_of_a_class_shows_only_its_tags()
        => Assert.Equal(["EQ-01"], Rows(Units(Unit(2, null), Unit(1))).Read("cmms-readiness-equipment-grid", ("classId", "1")).Select(r => (string)r["tagNumber"]!));

    [Fact]
    public void The_backlog_leaves_out_classes_without_equipment_and_ranks_a_class_with_a_basis_first()
    {
        var rows = Rows(("class-rows", [Class(1, "With template"), Class(2, "Without basis"), Class(3, "Empty")]), ("class-all-rows", [Class(1, "With template"), Class(2, "Without basis"), Class(3, "Empty")]),
            ("rcm-class-equipment", [Row(("equipmentClassId", 1), ("count", 2)), Row(("equipmentClassId", 2), ("count", 20))]), ("class-pm-template-rows", [Row(("pMTemplateId", 20), ("equipmentClassId", 1))]),
            Units(Unit(1), Unit(2)), Assessed).Read("cmms-readiness-classes");

        Assert.Equal(["WITH_TEMPLATE", "WITHOUT_BASIS"], rows.Select(r => (string)r["code"]!));
        Assert.Equal([1d, 0d, 0d, 0d], new[] { "criticalityReadyCount", "strategyReadyCount", "pmPlanReadyCount", "executionReadyCount" }.Select(c => Number(rows[0][c])));
        Assert.Equal("Strategy required - a defensible basis exists but no maintenance strategy is created yet; Job plan required", rows[0]["missing"]);
        Assert.Equal("Criticality assessment required; No defensible basis yet (no PM Template or Failure Mode defined for this class); Job plan required", rows[1]["missing"]);
    }

    [Fact]
    public void A_class_names_what_is_missing_and_an_empty_one_is_marked_intentional()
    {
        var rows = Rows(("class-rows", [Class(1, "Chiller"), Class(2, "Battery")]), ("class-all-rows", [Class(1, "Chiller"), Class(2, "Battery")]),
            ("rcm-class-equipment", [Row(("equipmentClassId", 1), ("count", 1))])).Read("class-coverage");

        var chiller = (string)rows.Single(r => (string?)r["code"] == "CHILLER")["gaps"]!;
        Assert.Contains("Missing applicability", chiller);
        Assert.Contains("Missing PM template", chiller);
        Assert.Contains("Missing failure taxonomy", chiller);
        Assert.StartsWith("Intentional", (string)rows.Single(r => (string?)r["code"] == "BATTERY")["gaps"]!);
    }
}
