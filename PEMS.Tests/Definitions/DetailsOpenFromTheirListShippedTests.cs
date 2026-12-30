using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: a details page is reached from the row it shows.</summary>
public sealed class DetailsOpenFromTheirListShippedTests
{
    [Theory]
    [InlineData("core.audit-log", "audit-log")]
    [InlineData("core.authorization-audit", "authorization-audit")]
    [InlineData("core.security-event", "security-events")]
    [InlineData("core.role", "roles")]
    [InlineData("core.sod-policy", "sod-policies")]
    public void A_row_opens_its_details(string model, string page)
    {
        var columns = ShippedDefinitions.ContainerPayload("model", model)["list"]![page]!["columns"]!.AsArray().OfType<JsonObject>();
        Assert.Single(columns, c => (string?)c["href"] == $"/p/{page}-details?id={{id}}");
        Assert.NotNull(ShippedDefinitions.Payload("page", page + "-details"));
    }
}
