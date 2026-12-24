using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using static PEMS.Tests.Definitions.RecordSetsTests;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350: the required materials of a work order on their model: which direct-purchase lines go to procurement, when the request is refused, and the flow each new demand starts
/// (record.create-rows start). In place of the operations of the work order page and the raise of PreProcurementService. Pure: the reads against SQL Server are not covered here.
/// </summary>
public sealed class WorkOrderMaterialRequestShippedTests
{
    private static JsonObject Step(string action, string handler)
        => ((JsonArray)ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]!).OfType<JsonObject>().Single(s => (string?)s["handler"] == handler);

    [Fact]
    public async Task Only_direct_purchase_lines_that_procurement_does_not_have_are_raised()
    {
        var sets = (JsonObject)ShippedDefinitions.Payload("data-source", "work-order-direct-purchase-lines")["parameters"]!["sets"]!;
        var lines = (await RunAsync(sets, new()
        {
            ["orders"] = [Row(("id", 1))],
            ["needs"] = [Row(("id", 5), ("order", 1), ("item", 1), ("uom", null), ("quantity", 2)), Row(("id", 6), ("order", 1), ("item", 2), ("uom", 9), ("quantity", 1)), Row(("id", 7), ("order", 1), ("item", 1), ("uom", null), ("quantity", 3))],
            ["materials"] = [Row(("id", 1), ("code", "M-1"), ("description", "Bearing"), ("uom", 4)), Row(("id", 2), ("code", "M-2"), ("description", null), ("uom", 4))],
            ["raised"] = [Row(("id", 70), ("source", 7))],
        }, new() { ["id"] = "1" }))["lines"];

        Assert.Equal("5|6", Column(lines, "id"));
        Assert.Equal("Bearing|M-2", Column(lines, "description"));
        Assert.Equal("4|9", Column(lines, "unit"));
        Assert.Equal("[\"Assigned\",\"InProgress\",\"OnHold\"]", sets["orders"]!["where"]!["Status"]!["in"]!.ToJsonString());   // an unreleased order raises nothing
        Assert.Equal("DirectPurchase", (string)sets["needs"]!["where"]!["supply-code"]!);
    }

    [Theory]
    [InlineData("0", "Whi_Err_NotReleased", "2", "Materials can be requested only while the work order is Assigned, In Progress or On Hold.")]
    [InlineData("0", "Whi_Err_AlreadyRequested", "2", "The materials are already waiting in the warehouse queue.")]
    [InlineData("0", "Whi_Err_NothingToRequest", "2", "There is no stock line left to request.")]
    [InlineData("0", "", "0", "There is no stock line left to request.")]
    [InlineData("0", "", "2", null)]
    [InlineData("1", "Whi_Err_NothingToRequest", "2", null)]   // direct-purchase lines alone are enough
    public void The_request_is_refused_only_when_nothing_was_sent(string raised, string refusal, string lines, string? message)
    {
        var values = new Dictionary<string, object?> { ["raised"] = raised, ["refusal"] = refusal, ["lines"] = lines };
        var context = new ExpressionContext(new Dictionary<string, object?> { ["values"] = values }, DateTime.Now);
        var refused = ((JsonArray)Step("work-order-request-materials", "values.compute")["parameters"]!["refuse"]!)
            .FirstOrDefault(r => ExpressionCompiler.Compile((string)r!["when"]!, ["values"]).EvaluateCondition(context));
        Assert.Equal(message, (string?)refused?["message"]!["en"]);
    }

    [Fact]
    public void Each_new_demand_starts_its_own_flow()
    {
        var create = (JsonObject)Step("work-order-request-materials", RecordCreateRowsAction.HandlerKey)["parameters"]!;
        Assert.Empty(new RecordCreateRowsAction(null!).ValidateParameters(create));
        var start = RecordCreateRowsAction.StartOf(create);
        Assert.Equal(("supply.demand", "supply-pre-procurement", "ProcurementDemand"), ((string?)start["recordType"], (string?)start["workflow"], (string?)start["objectType"]));
        Assert.Null(create["start"]!["recordType"]);   // the definition itself is not changed
    }

    [Theory]
    [InlineData("""{ "objectType": "X" }""", "/start/workflow")]
    [InlineData("""{ "workflow": "shop-notice", "recordType": "shop.other" }""", "/start/recordType")]
    [InlineData("\"shop-notice\"", "/start")]
    public void A_start_that_names_no_workflow_or_another_model_is_refused(string start, string pointer)
    {
        var parameters = (JsonObject)JsonNode.Parse("""{ "recordType": "shop.notice", "lines": { "of": "text" }, "values": { "note": "row.text" } }""")!;
        parameters["start"] = JsonNode.Parse(start);
        Assert.Contains(new RecordCreateRowsAction(null!).ValidateParameters(parameters), e => e.Pointer == pointer);
    }

    [Fact]
    public void The_supply_code_is_changed_under_the_phase_rule_of_the_part_and_only_on_its_own_order()
    {
        var check = Step("work-order-set-supply-code", "phase.check")["parameters"]!;
        Assert.Equal(("RequiredMaterials", "Edit"), ((string)check["part"]!, (string)check["action"]!));
        Assert.Equal("row['work-order'] != number(values.workOrderId)", (string)Step("work-order-set-supply-code", "record.update")["parameters"]!["deny"]![0]!["when"]!);
    }
}
