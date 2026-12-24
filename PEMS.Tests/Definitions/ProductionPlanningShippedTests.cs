using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using static PEMS.Tests.Definitions.RecordSetsTests;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1373: the planning reads of production (schedule, work center load, shortage check, run variance, OEE) are row sets of the models production.order and production.run, in place of
/// ProductionPlanningService, ProductionReads and ProductionRecipeService. The figures of their tests on the SHIPPED definitions. Pure: the rows of the tables are given.
/// </summary>
public sealed class ProductionPlanningShippedTests
{
    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key);

    private static async Task<IReadOnlyList<Dictionary<string, object?>>> RowsAsync(string key, Dictionary<string, Dictionary<string, object?>[]> tables, params (string Name, string Value)[] posted)
        => (await RunAsync((JsonObject)Source(key)["parameters"]!["sets"]!, tables, posted.ToDictionary(p => p.Name, p => (object?)p.Value)))["rows"];

    private static string Line(Dictionary<string, object?> row, params string[] columns) => string.Join(" ", columns.Select(c => row[c] is null ? "-" : RecordSets.TextOf(row[c])));

    [Theory]
    [InlineData("production-schedule")]
    [InlineData("production-work-center-load")]
    [InlineData("production-order-shortage")]
    [InlineData("production-run-variance")]
    [InlineData("production-oee")]
    public void Every_planning_read_asks_the_right_the_operation_asked(string key)
    {
        Assert.Equal(("record-sets", "Production.View"), ((string)Source(key)["provider"]!, (string)Source(key)["permission"]!));
        Assert.Empty(new RecordSetsProvider(null!).ValidateParameters((JsonObject)Source(key)["parameters"]!));
    }

    private static Dictionary<string, Dictionary<string, object?>[]> Load() => new()
    {
        ["booked"] = [Booked(1, 100, "2026-12-01", "2026-12-02"), Booked(1, 50, "2026-12-01", "2026-12-02"), Booked(3, 5, "2026-11-01", null), Booked(2, 9, "2026-11-01", "2026-11-20")],
        ["centers"] = [Row(("id", 3), ("code", "WC-03"), ("name", "c")), Row(("id", 1), ("code", "WC-01"), ("name", "a")), Row(("id", 2), ("code", "WC-02"), ("name", "b"))],
    };

    private static Dictionary<string, object?> Booked(int center, int quantity, string start, string? finish) => Row(("center", center), ("quantity", quantity), ("start", start + "T00:00:00"), ("finish", finish is null ? null : finish + "T00:00:00"));

    [Theory]
    [InlineData("2026-12-01", "2026-12-02")]
    [InlineData("2026-12-02", "2026-12-01")]   // the days the wrong way round
    public async Task A_work_center_with_more_hours_than_it_has_is_overloaded(string from, string to)
    {
        var rows = await RowsAsync("production-work-center-load", Load(), ("from", from), ("to", to));
        string[] columns = ["workCenterCode", "scheduledOrderCount", "totalPlannedQuantity", "scheduledHours", "availableHours", "utilizationPercent", "loadStatus"];
        Assert.Equal(["WC-01 2 150 32 16 200 Overloaded", "WC-02 0 0 0 16 0 Normal", "WC-03 1 5 8 16 50 Normal"], rows.Select(r => Line(r, columns)));   // an order without a finish counts one day
    }

    [Fact]
    public async Task Without_days_the_load_is_of_two_weeks_from_today()
        => Assert.All(await RowsAsync("production-work-center-load", new() { ["centers"] = Load()["centers"] }), r => Assert.Equal("112", RecordSets.TextOf(r["availableHours"])));

    private static Dictionary<string, object?> Order(int id, string state, string? start, string? finish)
        => Row(("id", id), ("number", "PO-" + id), ("material", 1), ("state", state), ("quantity", 1), ("uom", 1), ("center", 1), ("start", start is null ? null : start + "T00:00:00"), ("finish", finish is null ? null : finish + "T00:00:00"));

    private static Dictionary<string, Dictionary<string, object?>[]> Orders() => new()
    {
        ["orders"] = [Order(1, "planned", null, null), Order(2, "planned", "2026-12-20", "2026-12-22"), Order(3, "on-hold", "2026-12-01", "2026-12-30"), Order(4, "in-progress", "2026-12-25", null)],
        ["materials"] = [Row(("id", 1), ("code", "M"), ("description", "d"))],
        ["units"] = [Row(("id", 1), ("code", "KG"))],
        ["centers"] = [Row(("id", 1), ("code", "WC"))],
    };

    [Fact]
    public async Task The_schedule_says_what_is_late_at_risk_and_unscheduled_with_the_unscheduled_last()
    {
        string[] columns = ["orderNumber", "status", "scheduleHealth", "materialCode", "uomCode", "workCenterCode"];
        Assert.Equal(["PO-3 OnHold AtRisk M KG WC", "PO-2 Planned Delayed M KG WC", "PO-4 InProgress OnTrack M KG WC", "PO-1 Planned Unscheduled M KG WC"], (await RowsAsync("production-schedule", Orders())).Select(r => Line(r, columns)));
        Assert.Equal("PO-3|PO-1", Column(await RowsAsync("production-schedule", Orders(), ("from", "2026-12-23"), ("to", "2026-12-24")), "orderNumber"));   // an order without a day is in every period
    }

    private static readonly Dictionary<string, object?>[] Recipes = [Row(("id", 1), ("code", "R1"), ("product", "fg-200"), ("version", 1), ("base", 10)), Row(("id", 2), ("code", "R2"), ("product", "other"), ("version", 9), ("base", 1))];

    private static Dictionary<string, object?> Item(int id, string material, string unit, decimal per, decimal scrap = 0, bool critical = false)
        => Row(("id", id), ("sequence", id), ("material", material), ("name", material + "-name"), ("unit", unit), ("per", per), ("scrap", scrap), ("critical", critical));

    [Fact]
    public async Task An_order_is_short_of_what_the_free_stock_does_not_cover()
    {
        Dictionary<string, Dictionary<string, object?>[]> World(string product) => new()
        {
            ["order"] = [Row(("id", 1), ("material", 7), ("quantity", 100))], ["product"] = [Row(("id", 7), ("code", product))], ["recipe"] = Recipes,
            ["items"] = [Item(2, "RM-02", "L", 1, scrap: 10), Item(1, "RM-01", "KG", 10, critical: true)],
            ["materials"] = [Row(("id", 5), ("code", "rm-01"))],
            ["stocks"] = [Row(("item", 5), ("hand", 80), ("reserved", 20)), Row(("item", 5), ("hand", 5), ("reserved", 9))],   // a stock reserved over what it holds takes nothing from another
        };
        string[] columns = ["materialCode", "unit", "requiredQuantity", "availableQuantity", "shortageQuantity", "isCritical", "status"];
        Assert.Equal(["RM-01 KG 100 60 40 true Shortage", "RM-02 L 11 0 11 false Shortage"], (await RowsAsync("production-order-shortage", World("FG-200"), ("id", "1"))).Select(r => Line(r, columns)));

        var other = await RunAsync((JsonObject)Source("production-order-shortage")["parameters"]!["sets"]!, World("FG-999"), new() { ["id"] = "1" });
        Assert.Empty(other["recipe"]);   // no recipe is of this product, so its items are not read
    }

    private static async Task<IEnumerable<string>> VarianceAsync(Dictionary<string, object?>[] items, Dictionary<string, object?>[] inputs, params decimal[] made)
    {
        var rows = await RowsAsync("production-run-variance", new()
        {
            ["run"] = [Row(("id", 1), ("order", 1))], ["order"] = [Row(("id", 1), ("material", 7), ("quantity", 10))], ["product"] = [Row(("id", 7), ("code", "FG-200"))],
            ["recipe"] = [Row(("id", 1), ("code", "R1"), ("product", "FG-200"), ("version", 1), ("base", 1))], ["made"] = made.Select(q => Row(("quantity", q))).ToArray(), ["items"] = items, ["inputs"] = inputs,
            ["materials"] = [Row(("id", 1), ("code", "A")), Row(("id", 2), ("code", "B")), Row(("id", 3), ("code", "C"))], ["units"] = [Row(("id", 1), ("code", "KG")), Row(("id", 2), ("code", "L"))],
        }, ("id", "1"));
        return rows.Select(r => Line(r, "materialCode", "unit", "plannedGrossQuantity", "actualInputQuantity", "varianceQuantity", "variancePercent", "status"));
    }

    private static Dictionary<string, object?> Input(int id, int material, int? unit, int quantity) => Row(("id", id), ("material", material), ("uom", unit is { } u ? (object?)(decimal)u : null), ("quantity", quantity));

    [Fact]
    public async Task A_variance_is_per_material_and_unit_and_never_over_two_units()   // SCRUM-898
        => Assert.Equal(["a kg 20 25 5 25 Over", "B KG 10 0 - - UnitMismatch", "B L 0 4 - - UnitMismatch", "C KG 0 3 3 - Unplanned"],
            await VarianceAsync([Item(1, "a", "kg", 1), Item(2, "A ", "KG", 1), Item(3, "B", "KG", 1)], [Input(1, 1, 1, 25), Input(2, 2, 2, 4), Input(3, 3, 1, 3)]));

    [Fact]
    public async Task The_plan_of_a_run_follows_what_it_made()
        => Assert.Equal(["A KG 4 4 0 0 OnTarget", "B KG 4 0 -4 -100 Under"], await VarianceAsync([Item(1, "A", "KG", 1), Item(2, "B", "KG", 1)], [Input(1, 1, 1, 4)], 3, 1));

    [Fact]
    public async Task An_input_without_a_unit_is_not_lost()
        => Assert.Equal(["A  0 4 4 - Unplanned"], await VarianceAsync([], [Input(1, 1, null, 4)]));

    [Fact]
    public async Task Availability_and_quality_are_worked_out_and_performance_and_oee_stay_unavailable()   // SCRUM-899: no approved rate is stored
    {
        var rows = await RowsAsync("production-oee", new()
        {
            ["centers"] = [Center(1, "WC-FAST"), Center(2, "WC-SLOW"), Center(3, "WC-IDLE")],
            ["runs"] = [Run(1, 1, 1, "2026-12-05T08:00:00", "2026-12-05T09:00:00"), Run(2, 2, null, "2026-12-05T08:00:00", "2026-12-05T18:00:00"), Run(3, 2, 2, "2026-12-23T08:00:00", null)],   // one takes the center of its order, one still runs
            ["orders"] = [Row(("id", 1), ("center", 9), ("quantity", 100)), Row(("id", 2), ("center", 2), ("quantity", 100))],
            ["stops"] = [Row(("runId", 1), ("started", "2026-12-05T08:10:00"), ("ended", "2026-12-05T08:16:00"))],
            ["outputs"] = [Row(("runId", 1), ("quantity", 80), ("kind", "Primary")), Row(("runId", 2), ("quantity", 60), ("kind", "Primary")), Row(("runId", 2), ("quantity", 20), ("kind", "ByProduct"))],
            ["losses"] = [Row(("runId", 1), ("quantity", 20))],
        });
        string[] columns = ["workCenterCode", "runCount", "plannedRunMinutes", "downtimeMinutes", "goodOutputQuantity", "lossQuantity", "orderAttainmentPercent", "availabilityPercent", "performancePercent", "qualityPercent", "oeePercent", "oeeBand"];
        Assert.Equal(["WC-FAST 1 60 6 80 20 80 90 - 80 - Unavailable", "WC-IDLE 0 0 0 0 0 - 0 - 0 - NoData", "WC-SLOW 2 660 0 80 0 60 100 - 100 - Unavailable"], rows.Select(r => Line(r, columns)));   // the order of two runs counts once

        static Dictionary<string, object?> Center(int id, string code) => Row(("id", id), ("code", code), ("name", code));
        static Dictionary<string, object?> Run(int id, int order, int? center, string started, string? ended) => Row(("id", id), ("order", order), ("center", center is { } c ? (object?)(decimal)c : null), ("started", started), ("ended", ended));
    }

    [Fact]
    public void The_rules_of_a_stop_and_a_target_are_kept_in_their_models()
    {
        var stop = ShippedDefinitions.ContainerPayload("model", "production.downtime")["rules"]!["validation"]!.AsArray();
        Assert.Contains("values.cause != 'Utility'", (string)stop[0]!["when"]!);
        Assert.Contains("values['end-time'] <= values['start-time']", (string)stop[1]!["when"]!);
        Assert.Equal("update", (string)stop[2]!["on"]!);
        var target = ShippedDefinitions.ContainerPayload("model", "production.target")["rules"]!["unique"]![0]!["fields"]!.AsArray().Select(f => (string)f!);
        Assert.Equal(["target-date", "work-center", "material", "shift"], target);
    }
}
