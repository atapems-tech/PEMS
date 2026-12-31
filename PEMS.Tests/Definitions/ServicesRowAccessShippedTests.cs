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
            var type = Shipped(key);
            var sql = RecordRowAccess.Condition(type, ["Services.Requester"], "u1", _ => "@p");
            Assert.Contains("[requester]", sql);
            Assert.Contains("[admin].[workflow-candidate]", sql);
            Assert.Contains(" OR ", sql);
            Assert.Null(RecordRowAccess.Condition(type, ["Services.Manager"], "u1", _ => "@p"));   // any other role sees every request
        }
    }

    [Theory]
    [InlineData("services.travel-cost-line", "claim", "services.travel-cost-claim")]
    [InlineData("services.taxi-leg", "taxi-request", "services.taxi-request")]
    public void A_line_is_seen_by_who_sees_its_request(string key, string lookup, string request)
    {
        var type = Shipped(key) with
        {
            RowBound = new RowAccessBound(new HashSet<string>(), new Dictionary<string, AdoptedTable?>()) { Targets = new Dictionary<string, RecordModel> { [request] = Shipped(request) } },
        };

        var own = RecordRowAccess.Condition(type, ["Services.Requester"], "u1", _ => "@p");
        Assert.Contains($"[{lookup}] IN (SELECT", own);
        Assert.Contains("[requester]", own);
        var all = RecordRowAccess.Condition(type, ["Services.Manager"], "u1", _ => "@p");
        Assert.Contains($"[{lookup}] IN (SELECT", all);
        Assert.DoesNotContain("WHERE", all);   // any other role sees every request, so the lines of all
    }

    private static RecordModel Shipped(string key)
    {
        var name = key.Split('.', 2);
        return ModelRecords.Parse(name[0], name[1], ShippedDefinitions.Payload("model", key).ToJsonString());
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
