using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1120: workflow-rows, the running workflow of a record as rows: its parameters and whose turn it is. No database.</summary>
public sealed class WorkflowRowsTests
{
    [Theory]
    [InlineData("""{ "recordType": "shop.order", "rows": "instance", "objectType": "Order" }""", null)]
    [InlineData("""{ "recordType": "shop.order", "rows": "tasks" }""", null)]
    [InlineData("""{ "recordType": "shop.order" }""", "/rows")]
    [InlineData("""{ "recordType": "shop.order", "rows": "all" }""", "/rows")]
    [InlineData("""{ "recordType": "shop.order", "rows": "history", "objectType": " " }""", "/objectType")]
    [InlineData("""{ "recordType": "shop.order", "rows": "history", "colour": "red" }""", "/colour")]
    public void The_parameters_are_checked(string parameters, string? pointer)
    {
        var errors = new WorkflowRowsProvider(null!).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!);
        if (pointer is null) Assert.Empty(errors); else Assert.Contains(errors, e => e.Pointer == pointer);
    }

    [Theory]
    [InlineData("QAManager, SystemAdmin", true)]
    [InlineData("SystemAdmin", false)]
    [InlineData("QAManagers", false)]
    [InlineData(null, false)]
    public void A_step_is_mine_when_one_of_its_roles_is_mine(string? assigned, bool mine)
        => Assert.Equal(mine, WorkflowRowsProvider.Mine(assigned, ["Viewer", "QAManager"]));
}
