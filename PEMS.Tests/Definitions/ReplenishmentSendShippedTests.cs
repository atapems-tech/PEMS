using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using static PEMS.Tests.Definitions.RecordSetsTests;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1377: a recommendation goes to procurement by definitions: when it is refused, what the demand holds, the flow it starts and the step of the recommendation. Pure.</summary>
public sealed class ReplenishmentSendShippedTests
{
    private const string Send = "pre-procurement-send-recommendation";

    private static JsonObject Step(string handler)
        => ((JsonArray)ShippedDefinitions.Payload("action", Send)["parameters"]!["steps"]!).OfType<JsonObject>().Single(s => (string?)s["handler"] == handler);

    [Theory]
    [InlineData("open", true, 5, false, null)]
    [InlineData("dismissed", true, 5, false, "Only an open, definitive recommendation can be sent to procurement.")]
    [InlineData("converted", true, 5, true, "Only an open, definitive recommendation can be sent to procurement.")]
    [InlineData("open", false, 5, false, "Only an open, definitive recommendation can be sent to procurement.")]
    [InlineData("open", true, 0, false, "Only an open, definitive recommendation can be sent to procurement.")]
    [InlineData("open", true, 5, true, "This is already in the procurement cartable.")]
    public async Task Only_an_open_definitive_recommendation_that_procurement_does_not_have_is_sent(string state, bool definitive, int quantity, bool raised, string? message)
    {
        var sets = (JsonObject)ShippedDefinitions.Payload("data-source", "replenishment-demand-line")["parameters"]!["sets"]!;
        var line = Assert.Single((await RunAsync(sets, new()
        {
            ["heads"] = [Row(("id", 1), ("item", 2), ("warehouse", 3), ("unit", 4), ("quantity", quantity), ("state", state), ("definitive", definitive))],
            ["materials"] = [Row(("id", 2), ("code", "M-2"), ("description", null))],
            ["raised"] = raised ? [Row(("id", 70), ("source", 1))] : [],
        }, new() { ["id"] = "1" }))["lines"]);

        Assert.Equal("M-2", line["description"]);   // no description: the code
        Assert.Equal(message, Refusal("1", (string?)line["refusal"]));
    }

    [Fact]
    public void An_unknown_recommendation_is_refused() => Assert.Equal("Item not found.", Refusal("0", null));

    [Fact]
    public void The_demand_starts_its_flow_and_the_recommendation_is_converted_with_a_history_row()
    {
        var create = (JsonObject)Step(RecordCreateRowsAction.HandlerKey)["parameters"]!;
        Assert.Empty(new RecordCreateRowsAction(null!).ValidateParameters(create));
        Assert.Equal(("supply.demand", "supply-pre-procurement"), ((string?)create["recordType"], (string?)create["start"]!["workflow"]));
        Assert.Equal("ReplenishmentRecommendation.Edit", (string?)ShippedDefinitions.Payload("action", Send)["permission"]);

        Assert.Equal("literal:send", (string?)Step("workflow.transition")["values"]!["transition"]);
        var send = ((JsonArray)ShippedDefinitions.ContainerPayload("flow", "warehouse.replenishment")["transitions"]!).Single(t => (string?)t!["slug"] == "send")!;
        Assert.Equal("converted", (string?)send["to"]);
        Assert.Equal("'SentToProcurement'", (string?)send["effects"]![0]!["values"]!["action"]);
    }

    private static string? Refusal(string count, string? refusal)
    {
        var context = new ExpressionContext(new Dictionary<string, object?> { ["values"] = new Dictionary<string, object?> { ["count"] = count, ["refusal"] = refusal } }, DateTime.Now);
        var refused = ((JsonArray)Step("values.compute")["parameters"]!["refuse"]!).FirstOrDefault(r => ExpressionCompiler.Compile((string)r!["when"]!, ["values"]).EvaluateCondition(context));
        return (string?)refused?["message"]!["en"];
    }
}
