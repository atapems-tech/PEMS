using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1086, SCRUM-1349: the placement and the details of an equipment are actions of the model <c>assets.equipment</c>, its tree and its counts by discipline are sources, in place of the
/// deleted methods of the equipment service. Spec tests of the where part <c>treeOf</c> and of the shipped definitions; no database.
/// </summary>
public sealed class AssetsEquipmentShippedTests
{
    private static readonly RecordType Equipment = ModelRecords.Parse("assets", "equipment", ShippedDefinitions.Payload("model", "assets.equipment").ToJsonString());
    private static JsonObject Payload(string kind, string key) => ShippedDefinitions.Payload(kind, key);
    private static JsonArray Steps(string action) => Payload("action", action)["parameters"]!["steps"]!.AsArray();

    [Fact]
    public void A_tree_is_everything_under_the_topmost_parent_of_a_row()
    {
        // 1 > 2 > 4, 1 > 3; 5 > 6 is another tree; the parent of 7 is not a row; 8 and 9 are a loop
        var parents = new Dictionary<int, int?> { [1] = null, [2] = 1, [3] = 1, [4] = 2, [5] = null, [6] = 5, [7] = 70, [8] = 9, [9] = 8 };

        Assert.Equal([1, 2, 3, 4], RecordOwnTreeWhere.Find(parents, 4));
        Assert.Equal([1, 2, 3, 4], RecordOwnTreeWhere.Find(parents, 1));
        Assert.Equal([5, 6], RecordOwnTreeWhere.Find(parents, 6));
        Assert.Equal([7], RecordOwnTreeWhere.Find(parents, 7));
        Assert.Equal([8, 9], RecordOwnTreeWhere.Find(parents, 8).Order());
        Assert.Empty(RecordOwnTreeWhere.Find(parents, 99));
    }

    [Theory]
    [InlineData("""{ "parent": { "treeOf": { "id": "param:id", "active": true } } }""", true)]
    [InlineData("""{ "parent": { "treeOf": { "id": 5 } } }""", true)]
    [InlineData("""{ "parent": { "treeOf": "param:id" } }""", false)]
    [InlineData("""{ "parent": { "treeOf": { "active": true } } }""", false)]
    [InlineData("""{ "parent": { "treeOf": { "id": 5, "depth": 2 } } }""", false)]
    [InlineData("""{ "$or": [ { "parent": { "treeOf": { "id": 5 } } } ] }""", false)]
    public void The_tree_part_has_one_shape(string where, bool fits) => Assert.Equal(fits, RecordFilter.IsWhere(JsonNode.Parse(where)));

    [Fact]
    public void The_hierarchy_reads_the_active_tree_of_the_equipment()
    {
        var p = Payload("data-source", "equipment-hierarchy")["parameters"]!;
        Assert.Equal("""{"parent-equipment":{"treeOf":{"id":"param:id","active":true}}}""", p["where"]!.ToJsonString());
        Assert.Equal(new[] { "tag-number" }, p["sort"]!.AsArray().Select(s => (string)s!));
        Assert.Equal(("id", "parent-equipment"), ((string?)p["as"]!["equipmentId"], (string?)p["as"]!["parentEquipmentId"]));
    }

    [Theory]
    [InlineData("equipment-assign-foundation", 3)]
    [InlineData("equipment-edit", 14)]
    public void Placement_and_details_are_saved_with_the_edit_permission_after_the_checks_of_the_parent(string action, int fields)
    {
        Assert.Equal("Equipment.Edit", (string?)Payload("action", action)["permission"]);
        var steps = Steps(action);
        Assert.Equal(new[] { "record.read", "record.measure", "values.compute", "record.update" }, steps.Select(s => (string)s!["handler"]!));
        Assert.NotNull(steps[0]!["parameters"]!["missing"]);
        Assert.Equal("""{"id":"param:parentEquipmentId","is-active":true}""", steps[1]!["parameters"]!["measures"]![0]!["where"]!.ToJsonString());
        Assert.Contains(steps[2]!["parameters"]!["refuse"]!.AsArray(), r => ((string)r!["when"]!).Contains("text(values.parentEquipmentId) == text(values.equipmentId)"));
        var map = steps[3]!["parameters"]!["map"]!.AsObject();
        Assert.Equal(fields, map.Count);
        Assert.All(map, m => Assert.NotNull(Equipment.Field((string)m.Value!)));
        Assert.All(map, m => Assert.True(steps[3]!["values"]!.AsObject().ContainsKey(m.Key), m.Key));
        Assert.Equal(20, Equipment.Field("parent-equipment")!.TreeDepth);   // the save itself refuses a loop of parents
    }

    [Fact]
    public void A_blank_status_keeps_the_stored_one()
    {
        var compute = Steps("equipment-edit")[2]!;
        Assert.Equal("step:now.status", (string?)compute["values"]!["was"]);
        Assert.Equal("isEmpty(trim(coalesce(values.status, ''))) ? values.was : trim(values.status)", (string?)compute["parameters"]!["values"]!["status"]);
    }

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
    public void The_lists_and_the_asset_page_read_models_and_their_totals()
    {
        var types = new[] { "assets.asset", "assets.equipment", "assets.equipment-criticality", "assets.inspection", "documents.item", "vdr.item", "work.work-order", "work.work-order-labor", "work.spare-usage",
            "work.maintenance-history", "reliability.failure-record" }.ToDictionary(k => k, k => ModelRecords.Parse(k.Split('.')[0], k.Split('.')[1], Payload("model", k).ToJsonString()));
        var provider = new RecordGridProvider(null!);
        foreach (var key in new[] { "asset-grid", "asset-head", "asset-work-orders", "asset-inspections", "asset-failures", "equipment-grid", "equipment-hierarchy", "equipment-for-edit" })
        {
            var p = Payload("data-source", key)["parameters"]!.AsObject();
            Assert.Empty(provider.ValidateParameters(p));
            Assert.Empty(RecordReadColumns.Problems(key, p, types[(string)p["recordType"]!], types));
        }
    }

    [Fact]
    public void The_cost_of_an_asset_is_the_labour_and_the_spare_parts_of_the_work_orders_of_its_equipment()
    {
        var counts = Payload("data-source", "asset-head")["parameters"]!["counts"]!.AsArray();
        Assert.Equal(new[] { "work.work-order-labor", "work.spare-usage" }, counts.Where(c => (string?)c!["parent"] == "work-order.equipment").Select(c => (string)c!["recordType"]!));
        Assert.All(counts.Where(c => (string?)c!["measure"] == "sum"), c => Assert.True((bool)c!["where"]!["is-active"]!));
        Assert.Null(counts.Single(c => (string?)c!["name"] == "openWorkOrders")!["where"]!["is-active"]);          // the asset page counts every work order,
        Assert.NotNull(Payload("data-source", "asset-grid")["parameters"]!["counts"]!.AsArray().Single(c => (string?)c!["name"] == "openWorkOrderCount")!["where"]!["is-active"]);   // the list the active ones
    }

    [Fact]
    public void The_lists_of_the_equipment_page_read_their_own_models()
    {
        var types = new[] { "assets.asset", "assets.equipment", "assets.equipment-criticality", "assets.instrument", "assets.mechanical-equipment", "assets.rotating-equipment", "assets.static-equipment", "documents.item",
            "vdr.item", "vdr.submission", "moc.change", "work.work-order", "work.work-request" }.ToDictionary(k => k, k => ModelRecords.Parse(k.Split('.')[0], k.Split('.')[1], Payload("model", k).ToJsonString()));
        var provider = new RecordGridProvider(null!);
        foreach (var key in new[] { "equipment-children", "equipment-asset", "equipment-instrument", "equipment-mechanical", "equipment-documents", "equipment-vdr", "equipment-mocs", "equipment-work-orders", "equipment-work-requests" })
        {
            var p = Payload("data-source", key)["parameters"]!.AsObject();
            Assert.Empty(provider.ValidateParameters(p));
            Assert.Empty(RecordReadColumns.Problems(key, p, types[(string)p["recordType"]!], types));
            Assert.Contains("param:id", p["where"]!.ToJsonString());
        }

        // a request belongs to the equipment, or to the asset of the equipment
        Assert.Equal(2, Payload("data-source", "equipment-work-requests")["parameters"]!["where"]!["$or"]!.AsArray().Count);
    }

    [Fact]
    public void The_head_and_the_requisition_defect_and_query_lists_of_the_equipment_page_are_sources_of_their_models()
    {
        var types = new[] { "assets.equipment", "assets.equipment-criticality", "assets.instrument", "documents.item", "documents.technical-query", "vdr.item", "moc.change", "quality.ncr", "work.work-order",
            "supply.material-requisition", "supply.mr-quotation" }.ToDictionary(k => k, k => ModelRecords.Parse(k.Split('.')[0], k.Split('.')[1], Payload("model", k).ToJsonString()));
        var provider = new RecordGridProvider(null!);
        foreach (var key in new[] { "equipment-head", "equipment-mrs", "equipment-ncrs", "equipment-tqs" })
        {
            var p = Payload("data-source", key)["parameters"]!.AsObject();
            Assert.Empty(provider.ValidateParameters(p));
            Assert.Empty(RecordReadColumns.Problems(key, p, types[(string)p["recordType"]!], types));
            Assert.Contains("param:id", p["where"]!.ToJsonString());
        }

        // the numbers of the tabs: the lists themselves are counted where the rows are found over two ways
        var head = Payload("data-source", "equipment-head")["parameters"]!;
        Assert.Equal(new[] { "equipment-mrs", "equipment-work-requests" }, head["sourceCounts"]!.AsArray().Select(c => (string)c!["source"]!));
        Assert.Null(head["counts"]!.AsArray().Single(c => (string?)c!["name"] == "workOrdersCount")!["where"]);   // every work order, also a closed out one, as before
        Assert.Equal("documents.item", (string?)head["nearest"]![0]!["recordType"]);
        // the linked requisition comes first
        Assert.Equal("-linked", (string?)Payload("data-source", "equipment-mrs")["parameters"]!["sort"]![0]);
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

    private static RecordType Small(string key, params string[] lookups) => ModelRecords.Parse(key.Split('.')[0], key.Split('.')[1], new JsonObject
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
        var sql = RecordReadColumns.CountSql(payment, JsonNode.Parse("""{ "name": "n", "recordType": "shop.payment", "parent": "order.customer", "measure": "sum", "field": "amount" }""")!.AsObject(), [3, 5], [], null, p, between: order);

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
