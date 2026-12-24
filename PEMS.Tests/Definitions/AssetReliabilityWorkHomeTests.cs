using PEMS.Application.Common;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1323 (W2-M): the operations of the asset, reliability and work areas run from the named-function home with the model, action and permission each had
/// (an operation that had no permission keeps none: it checks in its own code, like before).
/// </summary>
public class AssetReliabilityWorkHomeTests
{
    public static TheoryData<string, string, string?> Operations => new()
    {
        { "Instrument", "GenerateCalibrationWorkOrder", null },
        { "WorkRequestPage", "List", "WorkRequest.View" },
        { "WorkRequestPage", "DisciplineChoices", "WorkRequest.Create" },
        { "WorkRequestPage", "LocationChoices", "WorkRequest.Create" },
        { "WorkRequestPage", "FailureModeChoices", "WorkRequest.Create" },
        { "WorkRequestPage", "AdvanceStatus", null },
        { "WorkRequestPage", "Reject", "WorkRequest.Approve" },
        { "WorkRequestPage", "Cancel", "WorkRequest.Create" },
        { "WorkRequestPage", "ConvertToWorkOrder", "WorkRequest.Approve" },
        { "WorkRequestDetails", "Head", "WorkRequest.View" },
        { "WorkRequestDetails", "Stages", "WorkRequest.View" },
        { "WorkRequestDetails", "WorkflowActions", "WorkRequest.View" },
        { "WorkRequestDetails", "WorkflowHistory", "WorkRequest.View" },
        { "WorkRequestDetails", "StatusHistory", "WorkRequest.View" },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public void SCRUM_1323_each_operation_of_the_three_areas_runs_on_the_home_with_the_permission_it_had(string model, string action, string? permission)
    {
        var operation = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly).Get(model, action);

        Assert.NotNull(operation);
        Assert.Equal(permission, operation!.Permission);
        Assert.StartsWith(EngineRegistrations.FunctionNamespace + ".", operation.ServiceType.Namespace);
        Assert.False(operation.ServiceType.IsInterface);
    }
}
