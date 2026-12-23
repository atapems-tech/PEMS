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

        Assert.Equal([1, 2, 3, 4], RecordTreeWhere.Find(parents, 4));
        Assert.Equal([1, 2, 3, 4], RecordTreeWhere.Find(parents, 1));
        Assert.Equal([5, 6], RecordTreeWhere.Find(parents, 6));
        Assert.Equal([7], RecordTreeWhere.Find(parents, 7));
        Assert.Equal([8, 9], RecordTreeWhere.Find(parents, 8).Order());
        Assert.Empty(RecordTreeWhere.Find(parents, 99));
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
}
