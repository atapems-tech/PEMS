using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1086, SCRUM-1349: the checks of the placement and the details of an equipment, its counts, its cost and its calibration, run over the shipped definitions without a database.
/// </summary>
public sealed class AssetsEquipmentShippedTests
{
    private static readonly RecordModel Equipment = ModelRecords.Parse("assets", "equipment", ShippedDefinitions.Payload("model", "assets.equipment").ToJsonString());
    private static JsonObject Payload(string kind, string key) => ShippedDefinitions.Payload(kind, key);

    // the step of the action that works out and checks the values before the save
    private static Task<ActionOutcome> CheckedAsync(string action, params (string Name, string? Value)[] values)
    {
        var step = Payload("action", action)["parameters"]!["steps"]!.AsArray().Single(s => (string?)s!["as"] == "v")!;
        return new ValuesComputeStep().ExecuteAsync(new ActionInvocation(values.ToDictionary(v => v.Name, v => v.Value), "en", [], "tester", (JsonObject)step["parameters"]!), default);
    }

    [Theory]
    [InlineData("equipment-assign-foundation")]
    [InlineData("equipment-edit")]
    public async Task An_equipment_is_not_placed_under_itself_or_under_an_unknown_parent(string action)
    {
        Task<ActionOutcome> Under(string? parent, string parents) => CheckedAsync(action, ("equipmentId", "7"), ("tagNumber", "P-1"), ("name", "Pump"), ("equipmentType", "Pump"), ("parentEquipmentId", parent), ("parents", parents));

        Assert.True((await Under("8", "1")).Ok);
        Assert.True((await Under(null, "0")).Ok);
        Assert.Equal("An equipment cannot be its own parent.", (await Under("7", "1")).FormError!.Texts["en"]);
        Assert.Equal("The chosen parent equipment is not valid.", (await Under("8", "0")).FormError!.Texts["en"]);
        Assert.Equal(20, Equipment.Field("parent-equipment")!.TreeDepth);   // the save itself refuses a loop of parents
    }

    [Theory]
    [InlineData("", "Standby")]
    [InlineData(" Active ", "Active")]
    public async Task A_blank_status_keeps_the_stored_one(string status, string saved)
        => Assert.Equal(saved, (await CheckedAsync("equipment-edit", ("equipmentId", "7"), ("tagNumber", "P-1"), ("name", "Pump"), ("equipmentType", "Pump"), ("status", status), ("was", "Standby"))).Returned!["status"]);

    [Fact]
    public void The_edit_form_loads_every_field_it_shows()
    {
        var form = Payload("form", "equipment");
        Assert.Equal("equipment-for-edit", (string?)form["modes"]!["edit"]!["load"]!["source"]);
        var p = Payload("data-source", "equipment-for-edit")["parameters"]!;
        var columns = p["fields"]!.AsArray().Select(f => (string)f!).Concat(p["as"]!.AsObject().Select(a => a.Key)).ToHashSet();
        var hidden = form["modes"]!["edit"]!["fields"]!.AsObject().Where(f => f.Value is null).Select(f => f.Key).ToHashSet();
        Assert.All(form["fields"]!.AsArray().Select(f => (string)f!["name"]!).Where(n => !hidden.Contains(n)), n => Assert.Contains(n, columns));
    }

    [Fact]
    public void Disciplines_are_counted_biggest_first_without_a_blank_name()
    {
        var stages = Payload("data-source", "equipment-discipline-counts")["parameters"]!["stages"]!.AsArray();
        var rows = new[] { ("Piping", 2), ("", 9), ("Civil", 2), ("Electrical", 5) }.Select(r => new Dictionary<string, object?> { ["disciplineName"] = r.Item1, ["count"] = (long)r.Item2 }).ToList();

        var result = RowsPipelineStages.Run(stages, rows, new Dictionary<int, List<Dictionary<string, object?>>>(), new Dictionary<string, object?>(), new DateTime(2026, 12, 23));

        Assert.Equal(new[] { "Electrical", "Civil", "Piping" }, result.Select(r => (string)r["disciplineName"]!));
    }

    [Fact]
    public void The_cost_of_an_asset_is_the_labour_and_the_spare_parts_of_the_work_orders_of_its_equipment()
    {
        var counts = Payload("data-source", "asset-head")["parameters"]!["counts"]!.AsArray();
        Assert.Equal(new[] { "work.work-order-labor", "work.spare-usage" }, counts.Where(c => (string?)c!["parent"] == "work-order.equipment").Select(c => (string)c!["model"]!));
        Assert.All(counts.Where(c => (string?)c!["measure"] == "sum"), c => Assert.True((bool)c!["where"]!["is-active"]!));
    }

    [Theory]
    [InlineData(0, null, null)]
    [InlineData(1, null, "Unknown")]
    [InlineData(1, "2026-05-09", "Overdue")]
    [InlineData(1, "2026-05-10", "DueSoon")]
    [InlineData(1, "2026-06-09", "DueSoon")]
    [InlineData(1, "2026-06-10", "OK")]
    public void The_head_tells_the_calibration_of_the_instrument(int instruments, string? due, string? expected)
    {
        var expression = (string)Payload("data-source", "equipment-head")["parameters"]!["computed"]!.AsArray().Single(c => (string?)c!["name"] == "calibrationStatus")!["expression"]!;
        var row = new Dictionary<string, object?> { ["instruments"] = instruments, ["nextCalibrationDue"] = due };
        Assert.Equal(expected, PEMS.Application.Expressions.ExpressionCompiler.Compile(expression, ["row"])
            .Evaluate(new PEMS.Application.Expressions.ExpressionContext(new Dictionary<string, object?> { ["row"] = row }, new DateTime(2026, 5, 10, 9, 0, 0))));
    }

    private static RecordModel Small(string key, params string[] lookups) => ModelRecords.Parse(key.Split('.')[0], key.Split('.')[1], new JsonObject
    {
        ["model"] = new JsonObject { ["module"] = key.Split('.')[0], ["slug"] = key.Split('.')[1], ["titleField"] = "title" },
        ["fields"] = new JsonArray(lookups.Select(l => (JsonNode)new JsonObject { ["slug"] = l.Split('>')[0], ["type"] = "lookup", ["title"] = "x", ["target"] = l.Split('>')[1] })
            .Append(new JsonObject { ["slug"] = "title", ["type"] = "text", ["title"] = "x" }).Append(new JsonObject { ["slug"] = "amount", ["type"] = "decimal", ["title"] = "x" }).ToArray()),
    }.ToJsonString());

    [Fact]
    public void A_total_may_reach_its_row_through_one_more_lookup()
    {
        var payment = Small("shop.payment", "order>shop.order");
        var order = Small("shop.order", "customer>shop.customer");
        var p = new List<object?>();
        var sql = RecordReadColumns.CountSql(payment, JsonNode.Parse("""{ "name": "n", "model": "shop.payment", "parent": "order.customer", "measure": "sum", "field": "amount" }""")!.AsObject(), [3, 5], [], null, p, between: order);

        Assert.Contains("COALESCE(SUM(c.[v]), 0)", sql);
        Assert.Contains("m ON m.[i] = c.[l] GROUP BY m.[k];", sql);
        Assert.Equal(new object?[] { 3, 5 }, p);
        Assert.True(RecordCountThrough.Fits("order.customer", "sum"));
        Assert.False(RecordCountThrough.Fits("order.customer", "latest"));
        Assert.False(RecordCountThrough.Fits("a.b.c", "sum"));
        Assert.False(RecordCountThrough.Fits("customer", "sum"));
    }

    [Fact]
    public void A_filter_may_name_the_column_of_one_plain_label()
    {
        var lookups = JsonNode.Parse("""[ { "name": "groupName", "field": "group", "label": "title" }, { "name": "path", "field": "place", "label": "code", "path": true }, { "name": "both", "field": "group", "label": "{code} {title}" } ]""")!.AsArray();
        Assert.Equal(("group", "title"), RecordLabelColumns.Of(lookups, "GroupName", "en"));
        Assert.Null(RecordLabelColumns.Of(lookups, "path", "en"));
        Assert.Null(RecordLabelColumns.Of(lookups, "both", "en"));
        Assert.Null(RecordLabelColumns.Of(lookups, "other", "en"));

        var p = new List<object?>();
        string Param(object? v) { p.Add(v); return "@p" + (p.Count - 1); }
        Assert.Equal("LOWER(L) = LOWER(@p0)", RecordLabelColumns.Condition("L", new("groupName", "eq", " Civil "), Param));
        Assert.Equal("L IN (@p1, @p2)", RecordLabelColumns.Condition("L", new("groupName", "in", "a, b"), Param));
        Assert.Equal(new object?[] { "Civil", "a", "b" }, p);
        Assert.Throws<PEMS.Application.Grids.GridQueryException>(() => RecordLabelColumns.Condition("L", new("groupName", "gt", "a"), Param));
    }
}
