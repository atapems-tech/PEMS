using System.Text.Json.Nodes;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1374: the import center is a fixed list of the source import-center-grid, and the imports of employees and instruments are the one-step import record.import. Each role sees the imports it
/// saw from the import catalogue of the code; an import with a module permission also asks that permission. Pure: no database.
/// </summary>
public sealed class ImportCenterShippedTests
{
    private static readonly string[] Views = ["MDRImport.View", "VDR.View", "EquipmentImport.View", "FunctionalLocationImport.View", "EquipmentFunctionalLocationAssignment.View", "MaintenanceHistoryImport.View",
        "ConditionReadingImport.View", "MaintenanceStrategy.View", "MrsImport.View"];

    private static List<string> Seen(string[] permissions, params string[] roles)
        => new ShippedRows(new DateTime(2026, 12, 24), []) { Roles = roles, Permissions = permissions }.Read("import-center-grid").Select(r => (string)r["key"]!).ToList();

    [Theory]
    [InlineData(SystemRoles.SystemAdmin, 14)]
    [InlineData(SystemRoles.EngineeringManager, 11)]
    [InlineData(SystemRoles.Viewer, 2)]
    [InlineData(SystemRoles.DocumentController, 3)]
    [InlineData(SystemRoles.MaintenanceEngineer, 8)]
    [InlineData(SystemRoles.EngineeringSupervisor, 1)]
    [InlineData(SystemRoles.ContractManager, 1)]
    [InlineData(SystemRoles.DisciplineEngineer, 1)]
    [InlineData(SystemRoles.QAManager, 0)]
    public void A_role_sees_the_imports_it_saw_before(string role, int count)
    {
        Assert.Equal(count, Seen(Views, role).Count);
        Assert.Equal(count > 0, ShippedMenu.All.Single(i => i.Key == "importcenter").VisibilityRule.Split('|').Contains("Role:" + role));   // the menu shows the page to the same roles
    }

    [Fact]
    public void An_import_with_a_module_permission_is_left_out_without_it()
    {
        var seen = Seen(Views.Where(v => v != "MDRImport.View").ToArray(), SystemRoles.SystemAdmin);
        Assert.DoesNotContain("Mdr", seen);
        Assert.Contains("Vdr", seen);
        Assert.Equal(["Instrument", "Department", "Employee", "OrganizationStructure", "DocumentUpload"], Seen([], SystemRoles.SystemAdmin));
    }

    [Fact]
    public void Every_import_has_its_texts_in_both_languages_and_a_page_or_a_form()
    {
        foreach (var row in ShippedRows.Source("import-center-grid")["parameters"]!["rows"]!.AsArray())
        {
            var columns = (JsonObject)row!["columns"]!;
            foreach (var name in new[] { "category", "title", "description", "flow" })
                foreach (var language in new[] { "en", "fa" }) Assert.False(string.IsNullOrWhiteSpace((string?)columns[name]![language]), $"{columns["key"]} {name} {language}");
            Assert.Matches("^'/[pf]/[a-z-]+'$", (string)columns["url"]!);
        }
    }

    [Theory]
    [InlineData("employee-import", "organization.employee", new[] { SystemRoles.SystemAdmin })]
    [InlineData("instrument-import", "assets.instrument", new[] { SystemRoles.SystemAdmin, SystemRoles.EngineeringManager, SystemRoles.MaintenanceEngineer, SystemRoles.EngineeringSupervisor })]
    public void The_direct_imports_run_on_the_one_step_import_for_the_roles_of_their_card(string action, string model, string[] roles)
    {
        var payload = (JsonObject)ShippedDefinitions.Load("action", action)["payload"]!;
        Assert.Equal(RecordImportAction.HandlerKey, (string?)payload["handler"]);
        var parameters = (JsonObject)payload["parameters"]!;
        Assert.Empty(new RecordImportAction(null!, null!).ValidateParameters(parameters));
        Assert.Equal(model, (string?)parameters["recordType"]);
        var gate = ShippedDefinitions.ContainerPayload("model", model)["access"]!["gates"]![(string)parameters["gate"]!]!;
        Assert.Equal(roles.Order(), gate["roles"]!.AsArray().Select(r => (string)r!).Order());
    }
}
