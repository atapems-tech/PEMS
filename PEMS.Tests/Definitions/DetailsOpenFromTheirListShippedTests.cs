using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: a details page is reached from the row it shows, and a list behind the forms from the page of its module.</summary>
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

    [Theory]
    [InlineData("accommodation-item")]
    [InlineData("cleaning-item")]
    [InlineData("kitchen-item")]
    [InlineData("pantry-item")]
    [InlineData("staff-criterion")]
    [InlineData("work-time")]
    public void The_lists_behind_the_forms_of_the_services_have_a_link(string list)
    {
        Assert.Contains($"\"/services/{list}\"", ShippedDefinitions.Payload("page", "services-value-lists").ToJsonString());
        Assert.Contains($"\"services.{list}.write\"", ShippedDefinitions.Payload("permission-set", "services-access").ToJsonString());   // the right was there already
    }
}
