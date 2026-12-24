
namespace PEMS.Tests.Organization;

/// <summary>Position master data (Admin/Organization/Positions), employee ↔ position assignment from the Employee UI, discoverability (sidebar), authorization.</summary>
public class PositionManagementUiTests
{
    [Fact]
    public void Sidebar_HasOneEntryEach_ForDisciplineMasterData_Positions_OrganizationStructure()
    {
        foreach (var path in new[] { "/p/disciplines", "/p/organization-positions", "/p/organization-chart", "/p/employees" })
        {
            var item = Assert.Single(PEMS.Tests.TestSupport.ShippedMenu.All, d => d.ExternalPath == path);
            Assert.Equal("Always", item.VisibilityRule);   // who sees it follows the right of the page, no condition of its own
        }
    }
}
