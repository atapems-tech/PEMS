using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1552: what is added by hand can be corrected or taken back. That every such model has a way is held by tools/definitions/faults.py (31); here stand the right, the
/// fields and the state each way asks. No database.</summary>
public sealed class CorrectedRecordsShippedTests
{
    private static JsonObject Action(string key) => ShippedDefinitions.Payload("action", key);

    /// <summary>The steps of an action: its own, or the one it is.</summary>
    private static List<JsonObject> Steps(string key)
        => (Action(key)["parameters"]?["steps"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [Action(key)];

    [Theory]
    [InlineData("maintenance-activity", "maintenance.activity")]
    [InlineData("evaluation-limit", "maintenance.evaluation-limit")]
    [InlineData("evaluation-profile", "maintenance.evaluation-profile")]
    [InlineData("standard-reference", "maintenance.standard-reference")]
    public void Master_data_is_corrected_in_the_form_it_was_added_with(string form, string model)
    {
        var (add, edit) = (Action(form + "-create")["parameters"]!, Action(form + "-edit")["parameters"]!);
        Assert.Equal(("create", "edit"), ((string?)add["gate"], (string?)edit["gate"]));
        Assert.Equal((model, model), ((string?)add["model"], (string?)edit["model"]));
        Assert.Contains($"/f/{form}/{{", string.Concat(ShippedDefinitions.All("component").Concat(ShippedDefinitions.All("page")).Select(d => d.Payload.ToJsonString())));
    }

    /// <summary>A row is never moved to another parent: the map names what the person sees.</summary>
    [Theory]
    [InlineData("instrument-alarm", "instrument")]
    [InlineData("instrument-cause-effect", "alarm")]
    [InlineData("contract-document", "contract")]
    [InlineData("irn-line", "irn")]
    [InlineData("store-requisition-line", "store-requisition")]
    [InlineData("stock-limits", "material-item")]
    public void A_line_keeps_its_parent(string form, string parent)
    {
        var map = Assert.IsType<JsonObject>(Steps(form + "-edit")[^1]["parameters"]!["map"]);
        Assert.NotEmpty(map);
        Assert.DoesNotContain(parent, map.Select(m => (string?)m.Value));
    }

    [Theory]
    [InlineData("irn-line-edit")]
    [InlineData("store-requisition-line-edit")]
    public void A_line_is_corrected_under_the_rules_of_its_draft(string action) => Assert.Equal("correct", (string?)Steps(action)[^1]["parameters"]!["rules"]);

    [Theory]
    [InlineData("rcm-fmea-remove-item")]
    [InlineData("rcm-remove-decision")]
    [InlineData("store-requisition-remove-line")]
    [InlineData("tender-take-back-invitation")]
    [InlineData("criticality-assessment-remove-evidence")]
    public void A_line_is_removed_only_from_a_draft(string action)
    {
        var steps = Steps(action);
        var delete = Array.FindIndex(steps.ToArray(), s => (string?)s["handler"] == "record.delete");
        Assert.True(delete > 0);
        Assert.Contains(steps.Take(delete), s => s["parameters"]?["refuse"] is JsonArray rules && rules.Any(r => ((string?)r!["when"])?.Contains("raft'") == true));
    }

    /// <summary>A line that came from a work order leaves its need open again: the message after the removal names the order.</summary>
    [Fact]
    public void The_removal_of_a_line_from_a_work_order_names_the_order()
    {
        var told = Steps("store-requisition-remove-line")[^1];
        Assert.Equal("not isEmpty(steps.order['work-order-number'])", (string?)told["when"]);
        Assert.All(new[] { "en", "fa" }, l => Assert.Contains("{number}", (string?)told["parameters"]!["message"]![l]));
    }

    [Fact]
    public void The_limits_of_a_stock_are_set_by_who_edits_the_master_data_of_the_store()
        => Assert.Equal("InventoryMasterData.Edit", (string?)ShippedDefinitions.Payload("model", "warehouse.stock")["gates"]!["edit"]!["permission"]);
}
