using PEMS.Persistence.Seed;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The Administration audit pages and the separation-of-duties page (SCRUM-629, 630, 647) are read and written through their models (PlatformModelsShippedTests); here their order and their old addresses.</summary>
public sealed class AdminAuditDefinitionsTests
{
    /// <summary>The case the old controller test guarded: many rows saved in the same instant; the id decides, so no page repeats or skips a row.</summary>
    [Theory]
    [InlineData("audit-log-grid", "-timestamp,-id")]
    [InlineData("authorization-audit-grid", "-timestamp,-id")]
    [InlineData("security-events-grid", "-occurred-at-utc")]
    public void A_log_is_shown_newest_first(string source, string sort)
        => Assert.Equal(sort, string.Join(",", EntityJson.Names(ShippedDefinitions.Payload("data-source", source)["parameters"]!["sort"])));

    [Theory]
    [InlineData("Admin/AuditLog", "audit-log")]
    [InlineData("Admin/AuditLog/Index", "audit-log")]
    [InlineData("Admin/AuthorizationAudit/Index", "authorization-audit")]
    [InlineData("Admin/SoDPolicy/Create", "sod-policies")]
    [InlineData("Admin/SecurityEvents", "security-events")]
    public void The_address_of_a_deleted_controller_still_reaches_its_definition_page(string oldAddress, string page)
    {
        // SCRUM-1231: a row of the route list or the naming rule serves the old address
        Assert.Equal("/p/" + page, ShippedRouteTable.Resolve(oldAddress));
        Assert.True(ShippedDefinitions.Exists("page", page));     // the page the old address leads to ships
    }
}
