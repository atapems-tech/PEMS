using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.WorkflowPlatform.Entities;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1120: workflow-rows, the running workflow of a record as rows: its parameters and whose turn it is, and how the approvals of every record went.</summary>
public sealed class WorkflowRowsTests
{
    [Theory]
    [InlineData("""{ "recordType": "shop.order", "rows": "instance", "objectType": "Order" }""", null)]
    [InlineData("""{ "recordType": "shop.order", "rows": "tasks" }""", null)]
    [InlineData("""{ "recordType": "shop.order", "rows": "outcomes", "permission": "Shop.View" }""", null)]
    [InlineData("""{ "recordType": "shop.order", "rows": "outcomes" }""", "/permission")]
    [InlineData("""{ "recordType": "shop.order" }""", "/rows")]
    [InlineData("""{ "recordType": "shop.order", "rows": "all" }""", "/rows")]
    [InlineData("""{ "recordType": "shop.order", "rows": "history", "objectType": " " }""", "/objectType")]
    [InlineData("""{ "recordType": "shop.order", "rows": "history", "colour": "red" }""", "/colour")]
    public void The_parameters_are_checked(string parameters, string? pointer)
    {
        var errors = new WorkflowRowsProvider(null!).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!);
        if (pointer is null) Assert.Empty(errors); else Assert.Contains(errors, e => e.Pointer == pointer);
    }

    [Fact]
    public async Task Outcomes_count_the_runs_and_rejections_of_each_record_and_keep_the_status_of_the_earliest_run()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("outcomes-" + Guid.NewGuid());
        WorkflowInstance Run(int id, string type, int record, int day, string status, params string?[] decisions) => new()
        {
            WorkflowInstanceId = id, BusinessObjectType = type, BusinessObjectId = record, StartDate = new DateTime(2026, 1, day), Status = status, History = decisions.Select(d => new WorkflowHistory { Decision = d }).ToList(),
        };
        db.WorkflowInstances.AddRange(Run(1, "Order", 7, 9, "Completed", "Approve"), Run(2, "Order", 7, 2, "Rejected", "Reject", "Reject", null), Run(3, "Order", 5, 3, "Completed", "Approve"), Run(4, "Invoice", 7, 1, "Rejected", "Reject"));
        await db.SaveChangesAsync();

        var rows = await WorkflowRowsProvider.OutcomesAsync(db, "Order", default);

        Assert.Equal([(5, 1, 0, "Completed"), (7, 2, 2, "Rejected")], rows.Select(r => ((int)r["id"]!, (int)r["runs"]!, (int)r["rejected"]!, (string?)r["firstStatus"])));
    }

    [Theory]
    [InlineData("QAManager, SystemAdmin", true)]
    [InlineData("SystemAdmin", false)]
    [InlineData("QAManagers", false)]
    [InlineData(null, false)]
    public void A_step_is_mine_when_one_of_its_roles_is_mine(string? assigned, bool mine)
        => Assert.Equal(mine, WorkflowRowsProvider.Mine(assigned, ["Viewer", "QAManager"]));
}
