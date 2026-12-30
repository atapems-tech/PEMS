using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-811 (operation arguments), 813 (separation of duties): the pure parts of the providers.</summary>
public sealed class DesignerEditorsTests
{
    [Theory]
    [InlineData("actor", "context:userName")]
    [InlineData("userName", "context:userName")]
    [InlineData("roles", "context:roles")]
    [InlineData("employeeId", "context:employeeId")]
    [InlineData("workOrderId", "field:workOrderId")]
    public void The_designer_suggests_the_source_of_an_argument_by_its_name(string argument, string source)
        => Assert.Equal(source, OperationCatalogGridProvider.Suggest(argument));

    [Theory]
    [InlineData(true, true, "one person can design and publish")]
    [InlineData(true, false, "designs only")]
    [InlineData(false, true, "publishes only")]
    [InlineData(false, false, "")]
    public void A_role_that_holds_edit_and_approve_is_flagged_for_separation_of_duties(bool edit, bool approve, string note)
        => Assert.Equal(note, DefinitionSodGridProvider.Separation(edit, approve)?.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")) ?? "");
}
