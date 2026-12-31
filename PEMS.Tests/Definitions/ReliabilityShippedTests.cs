using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using static PEMS.Tests.TestSupport.ShippedRows;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1090: the figures of the reliability analytics (time between failures, Weibull, simulation, Pareto, repeats, compliance, class coverage), run over given rows. No database.
/// </summary>
public sealed class ReliabilityShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 10, 0, 0);

    private static double? Number(object? value) => value is null ? null : Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);

    private static Dictionary<string, object?> Failure(int id, int equipment, DateTime at, string? mode = "Leak", double downtime = 2, double repair = 4)
        => Row(("id", id), ("failureRecordId", id), ("equipmentId", equipment), ("tagNumber", "P-" + equipment), ("equipmentType", "Pump"), ("equipmentClassId", 1), ("failureDate", at), ("modeName", mode),
            ("failureMode", null), ("downtimeHours", downtime), ("workStart", at), ("workEnd", at.AddHours(repair)));

    private static ShippedRows Rows(params (string Source, List<Dictionary<string, object?>> Rows)[] stored) => new(Now, stored.ToDictionary(s => s.Source, s => s.Rows, StringComparer.Ordinal));

    private static ShippedRows Unit(params Dictionary<string, object?>[] failures) => Rows(("equipment-one", [Row(("id", 1), ("tagNumber", "P-1"))]), ("failure-rows", [.. failures]));

    /// <summary>Failures of one unit with the given hours between them.</summary>
    private static Dictionary<string, object?>[] Spaced(params double[] gaps)
    {
        var at = new DateTime(2025, 1, 1); var list = new List<Dictionary<string, object?>> { Failure(1, 1, at) };
        foreach (var gap in gaps) list.Add(Failure(list.Count + 1, 1, at = at.AddHours(gap)));
        return [.. list];
    }

    [Fact]
    public void Only_a_reliability_reader_reads_the_raw_failure_rows()
    {
        var rules = (JsonArray)ShippedDefinitions.ContainerPayload("model", "reliability.failure-record")["access"]!["rowAccess"]!["rules"]!;

        Assert.Equal(["Reliability.View"], rules.Select(r => (string?)r!["permission"]));
        Assert.Equal("Reliability.View", (string?)Source("failure-rows")["permission"]);   // every list of the analytics stands on it, and a refused source refuses the list
    }

    [Fact]
    public void The_time_between_failures_is_the_span_over_the_intervals_and_needs_two_failures()
    {
        var ram = Assert.Single(Unit(Spaced(100, 300)).Read("rel-ram", ("id", "1")));
        Assert.Equal(200d, Number(ram["mtbfHours"])!.Value, 6);
        Assert.Equal(4d, Number(ram["mttrHours"])!.Value, 6);
        Assert.Equal(200d / 204 * 100, Number(ram["availabilityPercent"])!.Value, 6);
        Assert.Equal("READY", ram["reliabilityDataStatus"]);

        var once = Assert.Single(Unit(Spaced()).Read("rel-ram", ("id", "1")));
        Assert.Null(once["mtbfHours"]);
        Assert.Equal("INSUFFICIENT_DATA", once["reliabilityDataStatus"]);

        var never = Assert.Single(Unit().Read("rel-ram", ("id", "1")));
        Assert.Equal("NOT_READY", never["reliabilityDataStatus"]);
    }

    [Theory]
    [InlineData(3, "INSUFFICIENT_DATA")]   // four failures
    [InlineData(4, "PARTIAL")]             // five failures
    [InlineData(7, "READY")]               // eight failures
    public void A_weibull_line_is_fitted_from_five_failures_and_is_ready_from_eight(int intervals, string status)
    {
        var fit = Assert.Single(Unit(Spaced([.. Enumerable.Range(1, intervals).Select(i => 100d + 40 * i)])).Read("rel-weibull", ("id", "1")));

        Assert.Equal(status, fit["dataStatus"]);
        Assert.Equal(status == "INSUFFICIENT_DATA", fit["beta"] is null);
        Assert.Equal(status == "READY", fit["reason"] is null);
        if (fit["beta"] is null) return;
        Assert.InRange(Number(fit["beta"])!.Value, 1.1, 20);   // near-even intervals: a wear-out pattern
        Assert.InRange(Number(fit["rSquared"])!.Value, 0.8, 1.000001);
        Assert.StartsWith("Increasing", (string)fit["betaInterpretation"]!);
    }

    [Fact]
    public void Failures_on_the_same_moment_are_no_interval_of_the_fit()
    {
        var fit = Assert.Single(Unit(Spaced(100, 0, 0, 200)).Read("rel-weibull", ("id", "1")));

        Assert.Equal("INSUFFICIENT_DATA", fit["dataStatus"]);
        Assert.Equal(2d, Number(fit["sampleSize"]));
        Assert.Equal("Without the invalid intervals (same or reversed dates), the valid intervals (2) are fewer than the 4 needed.", fit["reason"]);
    }

    [Fact]
    public void The_sentence_of_a_missing_fit_names_the_limit_of_the_settings()   // SCRUM-1427
    {
        var unit = Unit(Spaced(100));

        Assert.Equal("A Weibull fit needs at least 5 real failure records (2 so far).", Assert.Single(unit.Read("rel-weibull", ("id", "1")))["reason"]);
        Assert.EndsWith("yet - A Weibull fit needs at least 5 real failure records (2 so far).", (string)Assert.Single(unit.Read("rel-simulation", ("id", "1")))["reason"]!);
    }

    [Fact]
    public void A_strategy_is_due_for_review_by_the_limits_of_the_settings()   // SCRUM-1427
    {
        var due = Rows(("rcm-strategy-equipment", [Row(("strategyId", 9), ("equipmentId", 1), ("code", ""))]), ("rcm-pending-reasons", []),
            ("failure-rows", [Failure(1, 1, Now.AddDays(-80), downtime: 20), Failure(2, 1, Now.AddDays(-10), downtime: 4.5), Failure(3, 1, Now.AddDays(-100))])).Read("rcm-evidence-due");

        Assert.Equal(["RepeatFailure", "HighDowntime"], due.Select(r => r["reason"]));   // two failures are repeated, not frequent; the third is older than the window
        Assert.Equal("24.5 hours of recorded downtime in the last 90 days (threshold: 24h).", due[1]["evidence"]);
        Assert.Equal(90d, Number(due[0]["windowDays"]));
    }

    [Fact]
    public void A_failure_is_repeated_only_when_the_same_mode_came_back_within_the_set_gap()
    {
        List<Dictionary<string, object?>> Due(string code, List<Dictionary<string, object?>> pending, params Dictionary<string, object?>[] failures)
            => Rows(("rcm-strategy-equipment", [Row(("strategyId", 9), ("equipmentId", 1), ("code", code))]), ("rcm-pending-reasons", pending), ("failure-rows", [.. failures])).Read("rcm-evidence-due");
        Dictionary<string, object?> At(int id, int days, string mode)
        {
            var failure = Failure(id, 1, Now.AddDays(-days), mode);
            failure["modeCode"] = mode;
            return failure;
        }

        Assert.Equal(["RepeatFailure"], Due("Leak", [], At(1, 38, "Leak"), At(2, 10, "Leak")).Select(r => r["reason"]));
        Assert.Empty(Due("", [], At(1, 38, "Leak"), At(2, 10, "Wear")));       // two modes
        Assert.Empty(Due("", [], At(1, 38, ""), At(2, 10, "")));               // no mode recorded: nobody knows that they are the same
        Dictionary<string, object?> Waits(int equipment) => Row(("id", 5), ("strategyId", 9), ("equipmentId", equipment), ("reason", "RepeatFailure"));
        Assert.Single(Due("Leak", [Waits(2)], At(1, 38, "Leak"), At(2, 10, "Leak")));   // the one that waits is about another equipment
        Assert.Empty(Due("Leak", [Waits(1)], At(1, 38, "Leak"), At(2, 10, "Leak")));
    }

    [Theory]
    [InlineData("accept", "ACCEPTED")]
    [InlineData("reject", "REJECTED")]
    public void A_review_of_a_recommendation_keeps_its_note(string verdict, string status)
    {
        var steps = ShippedDefinitions.Payload("action", "reliability-rcm-recommendation-" + verdict)["parameters"]!["steps"]!.AsArray();
        Assert.Contains(status, (string)steps.Single(s => (string?)s!["as"] == "c")!["parameters"]!["values"]!["status"]!);
        Assert.Contains("review-notes", steps.Single(s => (string?)s!["as"] == "save")!["parameters"]!["map"]!.ToJsonString());
    }

    [Fact]
    public void A_simulation_gives_the_same_numbers_again_and_none_without_a_fit()
    {
        var unit = Unit(Spaced(140, 180, 220, 260, 300, 340, 380));
        var first = Assert.Single(unit.Read("rel-simulation", ("id", "1"), ("iterations", "200")));
        var second = Assert.Single(unit.Read("rel-simulation", ("id", "1"), ("iterations", "200")));

        Assert.Equal("READY", first["dataStatus"]);
        Assert.Equal(first["meanAvailabilityPercent"], second["meanAvailabilityPercent"]);
        Assert.InRange(Number(first["meanAvailabilityPercent"])!.Value, 90, 100);
        Assert.True(Number(first["p10AvailabilityPercent"]) <= Number(first["p90AvailabilityPercent"]));

        var none = Assert.Single(Unit(Spaced(100)).Read("rel-simulation", ("id", "1")));
        Assert.Equal("NOT_READY", none["dataStatus"]);
        Assert.Null(none["meanAvailabilityPercent"]);
        Assert.NotNull(none["reason"]);
    }

    [Fact]
    public void The_pareto_counts_named_modes_in_the_dates_and_shows_the_running_share()
    {
        var rows = Rows(("failure-rows", [Failure(1, 1, new(2026, 1, 1)), Failure(2, 1, new(2026, 2, 1)), Failure(3, 2, new(2026, 3, 1)), Failure(4, 2, new(2026, 3, 1), "Wear"), Failure(5, 2, new(2026, 3, 2), null), Failure(6, 2, new(2024, 3, 2), "Wear")]));
        var pareto = rows.Read("rel-failure-mode-pareto", ("from", "2026-01-01"), ("to", "2026-12-31"));

        Assert.Equal(["Leak", "Wear"], pareto.Select(r => r["key"]));
        Assert.Equal([3d, 1d], pareto.Select(r => Number(r["count"])!.Value));
        Assert.Equal([75d, 100d], pareto.Select(r => Number(r["cumulativePercent"])!.Value));
        Assert.Single(rows.Read("rel-failure-mode-pareto", ("top", "1")));
    }

    [Fact]
    public void A_failure_repeats_when_the_same_mode_comes_back_within_ninety_days()
    {
        var repeats = Rows(("failure-rows",
        [
            Failure(1, 1, new(2026, 1, 1)), Failure(2, 1, new(2026, 3, 1)),                      // 59 days
            Failure(3, 2, new(2026, 1, 1)), Failure(4, 2, new(2026, 6, 1)),                      // 151 days
            Failure(5, 3, new(2026, 1, 1)), Failure(6, 3, new(2026, 1, 5), "Wear")               // two modes
        ])).Read("rel-repeat-failures");

        var row = Assert.Single(repeats);
        Assert.Equal(1, row["equipmentId"]);
        Assert.Equal(2d, Number(row["occurrenceCount"]));
    }

    [Fact]
    public void The_compliance_counts_only_the_orders_whose_result_is_known()
    {
        static Dictionary<string, object?> Order(string status, DateTime? due, DateTime? done) => Row(("equipmentId", 1), ("equipmentClassId", 1), ("status", status), ("dueDate", due), ("completionDate", done));
        var result = Assert.Single(Rows(("pm-work-orders",
        [
            Order("Closed", new(2026, 5, 10), new(2026, 5, 10, 18, 0, 0)), Order("Completed", new(2026, 5, 10), new(2026, 5, 11)), Order("Open", new(2026, 5, 10), null),
            Order("Open", new(2027, 5, 10), null), Order("Cancelled", new(2026, 5, 10), null), Order("Completed", new(2026, 5, 10), null), Order("Open", null, null)
        ])).Read("rel-pm-compliance"));

        Assert.Equal(7d, Number(result["totalQualifyingWorkOrders"]));
        Assert.Equal([1d, 1d, 1d, 1d, 1d, 2d], new[] { "compliantCount", "completedLateCount", "overdueCount", "notYetDueCount", "cancelledCount", "insufficientDataCount" }.Select(c => Number(result[c])!.Value));
        Assert.Equal(33.3, Number(result["compliancePercent"])!.Value, 3);
        Assert.Equal("PARTIAL", result["dataStatus"]);
    }

    [Fact]
    public void Without_a_planned_order_the_compliance_is_not_ready_rather_than_zero()
    {
        var result = Assert.Single(Rows(("pm-work-orders", [])).Read("rel-pm-compliance"));

        Assert.Equal("NOT_READY", result["dataStatus"]);
        Assert.Null(result["compliancePercent"]);
    }

    [Fact]
    public void A_class_is_covered_by_what_is_defined_on_it_or_above_it()
    {
        var rows = Rows(("class-rows", [Row(("id", 1), ("code", "ROT"), ("name", "Rotating")), Row(("id", 2), ("code", "PMP"), ("name", "Pump")), Row(("id", 3), ("code", "VLV"), ("name", "Valve"))]),
            ("class-all-rows", [Row(("id", 1), ("code", "ROT"), ("name", "Rotating"), ("parentId", null)), Row(("id", 2), ("code", "PMP"), ("name", "Pump"), ("parentId", 1)), Row(("id", 3), ("code", "VLV"), ("name", "Valve"), ("parentId", null))]),
            ("rcm-class-equipment", [Row(("equipmentClassId", 2), ("count", 4)), Row(("equipmentClassId", 3), ("count", 1))]),
            ("rcm-activity-rows", [Row(("id", 10), ("classIds", "1"), ("standardIds", "5, 6"), ("strategyTypeIds", null))]),
            ("class-pm-template-rows", [Row(("pMTemplateId", 20), ("equipmentClassId", 2))]), ("class-job-plan-rows", []), ("rcm-mode-rows", []));

        var pump = rows.Read("class-coverage").Single(r => (string?)r["name"] == "Pump");
        Assert.Equal([1d, 1d, 2d, 0d], new[] { "activities", "pmTemplates", "standardReferences", "failureModes" }.Select(c => Number(pump[c])!.Value));
        Assert.Contains("Missing failure taxonomy", (string)pump["gaps"]!);
        Assert.DoesNotContain("Missing PM template", (string)pump["gaps"]!);

        var summary = Assert.Single(rows.Read("classification-coverage-summary"));
        Assert.Equal(2d, Number(summary["classesWithEquipment"]));
        Assert.Equal(50d, Number(summary["activityCoveragePercent"]));
        Assert.Equal(0d, Number(summary["failureModeCoveragePercent"]));
    }

    [Theory]
    [InlineData("7", null, null, 7)]
    [InlineData(null, null, null, 30)]
    [InlineData("custom", "2020-01-01", "2026-01-01", 730)]   // a longer range is cut to two years
    [InlineData("7", "2026-01-01", "2026-01-20", 20)]         // dates that are given count, whatever the range says
    [InlineData(null, "2026-01-01", "2026-01-20", 20)]
    [InlineData("90", null, "2026-06-30", 91)]                // the range before the last date
    public void The_range_of_a_trend_is_bounded(string? range, string? from, string? to, int days)
    {
        var row = Assert.Single(Rows(("condition-point-row", [Row(("id", 1))])).Read("condition-trend-range", ("pointId", "1"), ("range", range), ("from", from), ("to", to)));
        static DateTime At(object? value) => value is DateTime at ? at : DateTime.Parse((string)value!, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(days, (At(row["toDate"]) - At(row["fromDate"])).TotalDays, 1);
    }

    [Fact]
    public void A_long_trend_shows_its_latest_readings_and_the_file_has_them_all()
    {
        var readings = Enumerable.Range(1, 2100).Select(i => Row(("id", i), ("pointId", 1), ("readingDate", Now.AddMinutes(-i)), ("evaluationStatus", "Normal"))).ToList();
        var trend = Rows(("condition-point-row", [Row(("id", 1))]), ("condition-reading-rows", readings));   // the latest first, as the source sorts them
        var shown = trend.Read("rel-trend-points", ("pointId", "1"), ("range", "7"));

        Assert.Equal((2000, Now.AddMinutes(-2000), Now.AddMinutes(-1)), (shown.Count, (DateTime)shown[0]["readingDate"]!, (DateTime)shown[^1]["readingDate"]!));
        Assert.Equal(2100, trend.Read("rel-trend-readings", ("pointId", "1"), ("range", "7")).Count);
    }

    [Fact]
    public void A_reading_outside_the_limits_of_its_point_is_an_alarm_also_without_a_profile()
    {
        Dictionary<string, object?> Point(int id, bool? alarm, string? status) => Row(("id", id), ("tag", "V-" + id), ("variableType", "Vibration"), ("lastIsAlarm", alarm), ("lastStatus", status), ("lastReadingDate", Now), ("cbmStrategyCount", 0));
        var rows = Rows(("condition-point-rows", [Point(1, true, "NotEvaluated"), Point(2, false, "NotEvaluated"), Point(3, true, "Critical"), Point(4, null, null)]), ("cbm-finding-totals", []), ("cbm-plan-totals", []));

        var counts = Assert.Single(rows.Read("rel-cbm-dashboard"));
        Assert.Equal((1d, 1d), (Number(counts["alarmCount"]), Number(counts["criticalCount"])));
        Assert.Equal(["V-3", "V-1"], rows.Read("rel-cbm-attention").Select(r => r["tag"]));
    }

    [Fact]
    public void Condition_monitoring_is_ready_with_a_point_and_live_with_a_reading_taken_online()
    {
        Dictionary<string, object?> Of(int points, int readings, int online)
            => Assert.Single(Rows(("condition-point-total", [Row(("monitoringPointCount", points))]), ("condition-reading-total", [Row(("readingCount", readings), ("onlineCount", online))])).Read("rel-condition-foundation"));

        Assert.Equal(("NOT_READY", "NOT_READY"), (Of(0, 0, 0)["foundationStatus"], Of(0, 0, 0)["liveTelemetryStatus"]));
        Assert.Equal(("READY", "NOT_READY"), (Of(2, 5, 0)["foundationStatus"], Of(2, 5, 0)["liveTelemetryStatus"]));   // typed by hand
        Assert.Equal("PARTIAL", Of(2, 5, 1)["liveTelemetryStatus"]);
    }
}
