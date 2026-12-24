using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using static PEMS.Tests.TestSupport.ShippedRows;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1090: the figures of the whole fleet, the repeats and the strategy cover of the class A equipment are SHIPPED sources; ReliabilityService and ReliabilityIntelligenceService are deleted. The rules
/// their tests proved (time between failures from two failures on, repair time only from work orders with both dates, zero is not "no data", class-level strategies count by their active assignment) are
/// proved here on the shipped definitions. Pure: no database, synthetic rows only.
/// </summary>
public sealed class FleetFiguresShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 10, 0, 0), Day = new(2026, 1, 1);

    private static double? Number(object? value) => value is null ? null : Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A failure at <paramref name="at"/> hours after the first day; <paramref name="repair"/> hours of work, none: no finished work order.</summary>
    private static Dictionary<string, object?> Failure(int id, int equipment, double at, double? repair = null, string mode = "X")
        => Row(("id", id), ("failureRecordId", id), ("equipmentId", equipment), ("tagNumber", "P-" + equipment), ("equipmentType", "Pump"), ("equipmentClassId", 1), ("failureDate", Day.AddHours(at)), ("modeName", mode),
            ("failureMode", null), ("downtimeHours", null), ("workStart", repair is null ? null : Day), ("workEnd", repair is null ? null : Day.AddHours(repair.Value)));

    private static ShippedRows Rows(params (string Source, List<Dictionary<string, object?>> Rows)[] stored) => new(Now, stored.ToDictionary(s => s.Source, s => s.Rows, StringComparer.Ordinal));

    private static Dictionary<string, object?> One(params Dictionary<string, object?>[] failures) => Assert.Single(Rows(("failure-rows", [.. failures])).Read("equipment-failure-totals"));

    [Theory]
    [InlineData(new double[] { 0 }, null)]                 // one failure gives no interval
    [InlineData(new double[] { 0, 240 }, 240d)]
    [InlineData(new double[] { 0, 120, 240 }, 120d)]       // the span over the count less one
    [InlineData(new double[] { 8, 8 }, 0d)]                // the same moment twice: a real zero, not "no data"
    [InlineData(new double[] { 0, 35064 }, 35064d)]        // a date in the future is not left out (the data quality list shows it)
    public void The_time_between_failures_needs_two_failures(double[] at, double? expected)
        => Assert.Equal(expected, Number(One([.. at.Select((hours, i) => Failure(i + 1, 1, hours))])["mtbfHours"]));

    [Fact]
    public void The_repair_time_is_the_mean_of_the_work_that_was_done()
    {
        Assert.Equal(3d, Number(One(Failure(1, 1, 0, repair: 2), Failure(2, 1, 744, repair: 4))["mttrHours"]));
        Assert.Equal(5d, Number(One(Failure(1, 1, 0, repair: 5), Failure(2, 1, 744))["mttrHours"]));   // a failure without finished work is left out, not a zero
        Assert.Null(One(Failure(1, 1, 0))["mttrHours"]);
        Assert.Equal(0d, Number(One(Failure(1, 1, 0, repair: 0))["mttrHours"]));
        Assert.Equal(-2d, Number(One(Failure(1, 1, 0, repair: -2))["mttrHours"]));                     // wrong dates are shown by the data quality list, not hidden here
    }

    [Fact]
    public void The_availability_needs_both_times()
    {
        Assert.Equal(90d, Number(One(Failure(1, 4, 0, repair: 10), Failure(2, 4, 90, repair: 10))["availabilityPercent"])!.Value, 4);
        Assert.Null(One(Failure(1, 4, 0, repair: 10))["availabilityPercent"]);
    }

    [Fact]
    public void The_fleet_in_one_row_takes_each_mean_over_the_equipment_that_has_the_figure()
    {
        var fleet = Assert.Single(Rows(("failure-rows", [Failure(1, 1, 0, repair: 10), Failure(2, 1, 90, repair: 10), Failure(3, 2, 0, repair: 30), Failure(4, 3, 0)])).Read("rel-fleet-summary"));

        Assert.Equal((3d, 4d), (Number(fleet["equipmentCount"])!.Value, Number(fleet["failureCount"])!.Value));
        Assert.Equal((1d, 90d), (Number(fleet["mtbfCount"])!.Value, Number(fleet["mtbfHours"])!.Value));
        Assert.Equal((2d, 20d), (Number(fleet["mttrCount"])!.Value, Number(fleet["mttrHours"])!.Value));
        Assert.Equal((1d, 90d), (Number(fleet["availabilityCount"])!.Value, Number(fleet["availabilityPercent"])!.Value));

        var empty = Assert.Single(Rows(("failure-rows", [])).Read("rel-fleet-summary"));
        Assert.Equal(0d, Number(empty["equipmentCount"]));
        Assert.Null(empty["mtbfHours"]);
    }

    [Fact]
    public void The_repeats_are_counted_in_the_period_with_the_whole_last_day()
    {
        var rows = Rows(("failure-rows", [Failure(1, 1, 0), Failure(2, 1, 24 * 30 + 23), Failure(3, 2, 0), Failure(4, 2, 24 * 200)]));

        Assert.Equal(1d, Number(Assert.Single(rows.Read("rel-repeat-summary", ("from", "2026-01-01T00:00:00"), ("to", "2026-01-31T23:59:59")))["groupCount"]));
        Assert.Equal(0d, Number(Assert.Single(rows.Read("rel-repeat-summary", ("from", "2026-01-01T00:00:00"), ("to", "2026-01-30T23:59:59")))["groupCount"]));
    }

    private static Dictionary<string, object?>? ClassA((int Id, int? Equipment)[] strategies, (int Strategy, int Equipment)[] assigned)
        => Rows(("equipment-figures-base", [Row(("id", 1), ("TagNumber", "E1")), Row(("id", 2), ("TagNumber", "E2")), Row(("id", 3), ("TagNumber", "E3"))]),
                ("equipment-published-criticality", [Row(("equipmentId", 1), ("criticalityClass", "A")), Row(("equipmentId", 2), ("criticalityClass", "A")), Row(("equipmentId", 3), ("criticalityClass", "B"))]),
                ("rcm-strategies-own", [.. strategies.Select(s => Row(("id", s.Id), ("equipmentId", s.Equipment), ("code", null)))]),
                ("rcm-strategies-assigned", [.. assigned.Select((a, i) => Row(("id", i + 1), ("strategyId", a.Strategy), ("equipmentId", a.Equipment)))]))
            .Read("rel-critical-coverage").SingleOrDefault();

    [Fact]
    public void A_class_level_strategy_covers_only_the_equipment_it_is_assigned_to()
    {
        Assert.Equal((2d, 2d), Cover(ClassA([(1, null)], [])));                   // a template without an assignment covers nothing
        Assert.Equal((2d, 1d), Cover(ClassA([(1, null)], [(1, 1)])));
        Assert.Equal((2d, 1d), Cover(ClassA([(1, 1)], [(1, 1)])));                // its own strategy and the migrated assignment: one equipment, once
        Assert.Equal((2d, 0d), Cover(ClassA([(1, 1), (2, null)], [(2, 2)])));     // both ways side by side
        Assert.Equal((2d, 2d), Cover(ClassA([], [(1, 1)])));                      // the strategy itself is not active: its assignment does not count

        static (double, double) Cover(Dictionary<string, object?>? row) => (Number(row!["equipmentCount"])!.Value, Number(row["uncoveredCount"])!.Value);
    }

    [Fact]
    public void Only_active_assignments_and_strategies_are_read()
    {
        var assigned = (JsonObject)Source("rcm-strategies-assigned")["parameters"]!["where"]!;
        Assert.Equal((true, "Active"), ((bool)assigned["is-active"]!, (string?)assigned["status"]));
        Assert.True((bool)Source("rcm-strategies-own")["parameters"]!["where"]!["is-active"]!);
    }

    [Fact]
    public void The_module_names_the_three_sources_and_each_asks_the_right_to_view_reliability()
    {
        var roles = (JsonObject)ShippedDefinitions.ContainerPayload("module", "reliability")["settings"]!["roles"]!;
        foreach (var role in new[] { "fleet-summary", "repeat-failure-summary", "critical-coverage" })
            Assert.Equal("Reliability.View", (string?)Source((string)roles[role]!)["permission"]);
    }
}
