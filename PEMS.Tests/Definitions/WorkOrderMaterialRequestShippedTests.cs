using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using static PEMS.Tests.Definitions.RecordSetsTests;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350: the required materials of a work order on their model: which direct-purchase lines go to procurement, when the request is refused, and the flow each new demand starts
/// (record.create-rows start). In place of the operations of the work order page. Pure: the reads against SQL Server are not covered here.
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
        Assert.Equal("[\"Assigned\",\"InProgress\",\"OnHold\"]", sets["orders"]!["where"]!["status"]!["in"]!.ToJsonString());   // an unreleased order raises nothing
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
        var values = new Dictionary<string, object?> { ["raised"] = raised, ["refusal"] = refusal, ["lines"] = lines, ["stockLines"] = "• M-1 - Seal: 2 / 2", ["purchaseLines"] = "• M-2 - Bearing" };
        var context = new ExpressionContext(new Dictionary<string, object?> { ["values"] = values }, DateTime.Now);
        var refused = ((JsonArray)Step("work-order-request-materials", "values.compute")["parameters"]!["refuse"]!)
            .FirstOrDefault(r => ExpressionCompiler.Compile((string)r!["when"]!, ["values"]).EvaluateCondition(context));
        if (message is null) { Assert.Null(refused); return; }
        Assert.StartsWith(message, (string)refused!["message"]!["en"]!);
        // SCRUM-1383: nothing left to request says why for each line
        if (!message.StartsWith("There is no stock line", StringComparison.Ordinal)) return;
        var told = RefusalTexts.Fill(TranslatableText.Of(("en", (string)refused["message"]!["en"]!), ("fa", (string)refused["message"]!["fa"]!)), new Dictionary<string, object?> { ["values"] = values }, "values");
        Assert.Equal(message + "\nAlready supplied / required:\n• M-1 - Seal: 2 / 2\nDirect purchase, already sent to procurement or without a quantity:\n• M-2 - Bearing", told.Texts["en"]);
        Assert.Contains("• M-2 - Bearing", told.Texts["fa"]);
    }

    [Fact]
    public void The_lines_of_the_request_are_read_for_its_texts_and_one_audit_line_names_them()
    {
        var read = Step("work-order-request-materials", RowsReadStep.HandlerKey)["parameters"]!.AsObject();
        var rows = new List<Dictionary<string, object?>>
        {
            Row(("material", "M-1 - Seal"), ("supply", "Stock"), ("progress", "0 / 2"), ("unsourced", 2m), ("refusal", "")),
            Row(("material", "M-2 - Bearing"), ("supply", "DirectPurchase"), ("progress", "-"), ("unsourced", 0m), ("refusal", "")),
        };
        var returned = RowsReadStep.Returned(read, rows);
        Assert.Equal(("• M-1 - Seal: 0 / 2", "• M-2 - Bearing", "M-1 - Seal x 2"), (returned["stockLines"], returned["purchaseLines"], returned["openLines"]));

        var columns = ShippedDefinitions.Payload("data-source", "work-order-intake-lines")["parameters"]!["columns"]!.AsArray().Select(c => (string)c!).ToList();
        Assert.All(["material", "supply", "progress", "unsourced", "refusal"], c => Assert.Contains(c, columns));
        Assert.Equal("RequestMaterials", (string?)Step("work-order-request-materials", RecordNoteStep.HandlerKey)["parameters"]!["action"]);
    }

    [Fact]
    public void Each_new_demand_starts_its_own_flow()
    {
        var create = (JsonObject)Step("work-order-request-materials", RecordCreateRowsAction.HandlerKey)["parameters"]!;
        Assert.Empty(new RecordCreateRowsAction(null!).ValidateParameters(create));
        var start = RecordCreateRowsAction.StartOf(create);
        Assert.Equal(("supply.demand", "supply.pre-procurement"), ((string?)start["recordType"], (string?)start["flow"]));
        Assert.Null(create["start"]!["recordType"]);   // the definition itself is not changed
    }

    [Theory]
    [InlineData("""{ "objectType": "X" }""", "/start/flow")]
    [InlineData("""{ "flow": "shop.notice", "recordType": "shop.other" }""", "/start/recordType")]
    [InlineData("\"shop-notice\"", "/start")]
    public void A_start_that_names_no_workflow_or_another_model_is_refused(string start, string pointer)
    {
        var parameters = (JsonObject)JsonNode.Parse("""{ "recordType": "shop.notice", "lines": { "of": "text" }, "values": { "note": "row.text" } }""")!;
        parameters["start"] = JsonNode.Parse(start);
        Assert.Contains(new RecordCreateRowsAction(null!).ValidateParameters(parameters), e => e.Pointer == pointer);
    }

    [Fact]
    public void The_supply_code_is_changed_under_the_gate_of_the_requirements_and_only_on_its_own_order()
    {
        var check = ShippedDefinitions.Payload("action", "work-order-set-supply-code")["parameters"]!["steps"]![0]!;
        Assert.Equal(("requirements", "literal:RequiredMaterials", "literal:Edit"), ((string?)check["parameters"]!["gate"], (string?)check["values"]!["part"], (string?)check["values"]!["action"]));
        Assert.Equal("row['work-order'] != number(values.workOrderId)", (string)Step("work-order-set-supply-code", "record.update")["parameters"]!["deny"]![0]!["when"]!);
    }
}
