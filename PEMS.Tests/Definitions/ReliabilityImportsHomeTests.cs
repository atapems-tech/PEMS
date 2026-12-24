using PEMS.Application.Common;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1329 (W3-M): the operations of the reliability and import areas run from the named-function home with the model, action and permission each had
/// (an operation that had no permission keeps none: it checks in its own code, like before).
/// </summary>
public class ReliabilityImportsHomeTests
{
    public static TheoryData<string, string, string?> Operations => new()
    {
        { "EquipmentImport", "ToggleRow", "EquipmentImport.Create" },
        { "EquipmentImport", "Commit", "EquipmentImport.Approve" },
        { "EquipmentImport", "Discard", "EquipmentImport.Delete" },
        { "EquipmentImport", "Batches", "EquipmentImport.View" },
        { "EquipmentImport", "Batch", "EquipmentImport.View" },
        { "EquipmentImport", "Rows", "EquipmentImport.View" },
        { "EquipmentImport", "ProjectOptions", "EquipmentImport.View" },
        { "EquipmentImport", "Upload", "EquipmentImport.Create" },
        { "EquipmentTagScan", "Scan", "EquipmentImport.Create" },
        { "EquipmentTagScan", "Candidates", "EquipmentImport.Create" },
        { "EquipmentTagScan", "Create", "EquipmentImport.Approve" },
        { "EquipmentTagScan", "Projects", "EquipmentImport.Create" },
        { "EquipmentTagScan", "Disciplines", "EquipmentImport.Create" },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public void SCRUM_1329_each_operation_of_the_lane_runs_on_the_home_with_the_permission_it_had(string model, string action, string? permission)
    {
        var operation = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly).Get(model, action);

        Assert.NotNull(operation);
        Assert.Equal(permission, operation!.Permission);
        Assert.StartsWith(EngineRegistrations.FunctionNamespace + ".", operation.ServiceType.Namespace);
        Assert.False(operation.ServiceType.IsInterface);
    }
}
