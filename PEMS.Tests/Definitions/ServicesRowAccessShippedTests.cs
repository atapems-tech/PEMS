using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1416: a role that sees only its own requests also opens the request it has to decide.</summary>
public sealed class ServicesRowAccessShippedTests
{
    private static readonly string[] Approved = ["services.taxi-request", "services.travel-cost-claim", "services.vehicle-request"];

    [Fact]
    public void A_requester_sees_the_own_requests_and_those_that_wait_for_this_person()
    {
        foreach (var key in Approved)
        {
            var type = ModelRecords.Parse("services", key["services.".Length..], ShippedDefinitions.Payload("model", key).ToJsonString());
            var sql = RecordRowAccess.Condition(type, ["Services.Requester"], "u1", _ => "@p");
            Assert.Contains("[requester]", sql);
            Assert.Contains("[admin].[workflow-candidate]", sql);
            Assert.Contains(" OR ", sql);
            Assert.Null(RecordRowAccess.Condition(type, ["Services.Manager"], "u1", _ => "@p"));   // any other role sees every request, as before
        }
    }

    [Fact]
    public void Every_shipped_model_with_an_approver_and_own_rows_lets_the_approver_in()
    {
        var closed = ShippedDefinitions.All("model")
            .Where(m => ShippedDefinitions.Payload("model", m.Key)["rowAccess"]?.ToJsonString() is { } rows && rows.Contains("\"$user", StringComparison.Ordinal) && !rows.Contains("\"candidate\"", StringComparison.Ordinal)
                && ShippedDefinitions.ContainerExists("flow", m.Key) && ShippedDefinitions.ContainerText("flow", m.Key).Contains("\"responsible\"", StringComparison.Ordinal))
            .Select(m => m.Key);
        Assert.Empty(closed);
    }
}
