
namespace PEMS.Tests.Organization;

/// <summary>Position master data (Admin/Organization/Positions), employee ↔ position assignment from the Employee UI, discoverability (sidebar), authorization.</summary>
public class PositionManagementUiTests
{
    [Fact]
    public void Sidebar_HasOneEntryEach_ForDisciplineMasterData_Positions_OrganizationStructure()
    {
        // B12 (SCRUM-1142): the sidebar is the menu definition (the former sidebar view is gone). Discipline Master Data is one entry that an
        // administrator sees and a holder of the discipline-master permission alone also sees (the former limited section is its rule)
        var side = PEMS.Web.Navigation.NavigationMenuDefaults.All;
        var discipline = Assert.Single(side, d => d.ExternalPath == "/p/disciplines");   // the discipline master data is a definition page
        Assert.Contains("Flag:DisciplineMaster", discipline.VisibilityRule);
        Assert.Contains("Flag:DisciplineMaster", side.Single(d => d.Key == "sec.admin").VisibilityRule);
        foreach (var path in new[] { "/p/organization-positions", "/p/organization-chart", "/p/employees" })
        {
            var item = Assert.Single(side, d => d.ExternalPath == path);
            Assert.DoesNotContain("Flag:DisciplineMaster", item.VisibilityRule);   // Position management is never exposed through the permission-only path
        }
        Assert.DoesNotContain(side, d => d.Controller == "Organization");
    }
}
