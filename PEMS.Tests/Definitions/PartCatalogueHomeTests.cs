using PEMS.Application.Common;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1336 (W4-S): the operations of the part catalogue request form, the lookups, duplicate checks and report, the administration and the requests run from the named-function home
/// (PEMS.Web.Functions.PartCatalogue) with the model, action and permission each had on its deleted *Operations interface. None had a permission: each checks the PartCatalogue actions
/// of the user in its own code, like before.
/// </summary>
public class PartCatalogueHomeTests
{
    public static TheoryData<string, string, string?> Operations => new()
    {
        { "PcForm", "One", null },
        { "PcForm", "Save", null },
        { "PcForm", "GenerateNumber", null },
        { "PcForm", "LoadPart", null },
        { "PcForm", "AddEquipment", null },
        { "PcForm", "RemoveEquipment", null },
        { "PcForm", "UploadAttachment", null },
        { "PcForm", "RemoveAttachment", null },
        { "PcForm", "Group1", null },
        { "PcForm", "Group2", null },
        { "PartCatalogueLookup", "TechnicalClasses", null },
        { "PartCatalogueLookup", "TechnicalClass", null },
        { "PartCatalogueLookup", "ResolveTechnicalClass", null },
        { "PartCatalogueLookup", "Manufacturers", null },
        { "PartCatalogueLookup", "Suppliers", null },
        { "PartCatalogueLookup", "Equipment", null },
        { "PartCatalogueLookup", "Group1", null },
        { "PartCatalogueLookup", "Group2", null },
        { "PartCatalogueLookup", "ClassSuggestions", null },
        { "PartCatalogueLookup", "ManufacturerMatches", null },
        { "PartCatalogueDedup", "DuplicateLines", null },
        { "PartCatalogueLookup", "CheckManufacturer", null },
        { "PartCatalogueDedup", "ExistingParts", null },
        { "PartCatalogueDedup", "DuplicateCandidates", null },
        { "PartCatalogueReport", "Summary", null },
        { "PartCatalogueReport", "ByStatus", null },
        { "PartCatalogueReport", "ByStep", null },
        { "PartCatalogueReport", "OpenAge", null },
        { "PartCatalogueReport", "Months", null },
        { "PartCatalogueReport", "People", null },
        { "PartCatalogueReport", "Activity", null },
        { "PartCatalogueReport", "Equipment", null },
        { "PartCatalogueReport", "Parts", null },
        { "PartCatalogueReport", "Employees", null },
        { "PartCatalogueReport", "Export", null },
        { "PartCatalogueAdmin", "Counts", null },
        { "PartCatalogueAdmin", "Settings", null },
        { "PartCatalogueAdmin", "SectionGroups", null },
        { "PartCatalogueAdmin", "Approvers", null },
        { "PartCatalogueAdmin", "Responsibilities", null },
        { "PartCatalogueAdmin", "CommodityResponsibles", null },
        { "PartCatalogueAdmin", "Findings", null },
        { "PartCatalogueAdmin", "WorkflowStages", null },
        { "PartCatalogueAdmin", "PreviewLines", null },
        { "PartCatalogueAdmin", "Preview", null },
        { "PartCatalogueAdmin", "CommodityGroups", null },
        { "PartCatalogueAdmin", "Employees", null },
        { "PartCatalogueAdmin", "SaveSettings", null },
        { "PartCatalogueAdmin", "Import", null },
        { "PartCatalogueAdmin", "AddApprover", null },
        { "PartCatalogueAdmin", "SaveResponsibility", null },
        { "PartCatalogueAdmin", "AddCommodityResponsible", null },
        { "PartCatalogueAdmin", "RemoveCommodityResponsible", null },
        { "PartCatalogueRequest", "List", null },
        { "PartCatalogueRequest", "Summary", null },
        { "PartCatalogueRequest", "Head", null },
        { "PartCatalogueRequest", "Attributes", null },
        { "PartCatalogueRequest", "Steps", null },
        { "PartCatalogueRequest", "Approvals", null },
        { "PartCatalogueRequest", "Notes", null },
        { "PartCatalogueRequest", "Equipment", null },
        { "PartCatalogueRequest", "Attachments", null },
        { "PartCatalogueRequest", "NewDraft", null },
        { "PartCatalogueRequest", "Execute", null },
        { "PartCatalogueRequest", "RetryRouting", null },
        { "PartCatalogueRequest", "AddNote", null },
        { "PartCatalogueRequest", "Attachment", null },
        { "PartCatalogueRequest", "ExportXlsx", null },
        { "PartCatalogueRequest", "PrintRecord", null },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public void SCRUM_1336_each_operation_of_the_four_areas_runs_on_the_home_with_the_permission_it_had(string model, string action, string? permission)
    {
        var operation = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly).Get(model, action);

        Assert.NotNull(operation);
        Assert.Equal(permission, operation!.Permission);
        Assert.Equal(EngineRegistrations.FunctionNamespace + ".PartCatalogue", operation.ServiceType.Namespace);
        Assert.False(operation.ServiceType.IsInterface);
    }

    [Fact]
    public void SCRUM_1336_the_moved_part_catalogue_services_are_served_by_the_home_as_their_contracts()
    {
        var home = EngineRegistrations.ModuleClassTypes(typeof(EngineRegistrations).Assembly, EngineRegistrations.FunctionNamespace);

        foreach (var contract in new[] { typeof(PEMS.Application.Interfaces.IPartCatalogueService), typeof(PEMS.Application.Interfaces.IPartCatalogueLookupService),
                     typeof(PEMS.Application.Interfaces.IPartCatalogueReportService), typeof(PEMS.Application.Interfaces.IPartCatalogueSettingsService),
                     typeof(PEMS.Application.Interfaces.IPartCatalogueDuplicateService) })
            Assert.Contains(home, t => EngineRegistrations.ModuleContracts(t).Contains(contract));
    }
}
