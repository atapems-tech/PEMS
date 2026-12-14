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
        { "Asset", "List", null },
        { "Asset", "Head", null },
        { "Asset", "WorkOrders", null },
        { "Asset", "Inspections", null },
        { "Asset", "Failures", null },
        { "Asset", "LocationOptions", null },
        { "FunctionalLocation", "List", "FunctionalLocation.View" },
        { "FunctionalLocation", "TreeNodes", "FunctionalLocation.View" },
        { "FunctionalLocation", "Validate", "FunctionalLocation.Edit" },
        { "FunctionalLocation", "Create", "FunctionalLocation.Create" },
        { "FunctionalLocation", "Edit", "FunctionalLocation.Edit" },
        { "Asset", "Create", null },
        { "Asset", "Edit", null },
        { "EquipmentClassification", "Accept", "MaintenanceMasterData.Edit" },
        { "EquipmentClassification", "Reject", "MaintenanceMasterData.Edit" },
        { "MechanicalEquipment", "Counts", null },
        { "MechanicalEquipment", "Head", null },
        { "MechanicalEquipment", "Rotating", null },
        { "MechanicalEquipment", "Static", null },
        { "MechanicalEquipment", "ClassifyRotating", null },
        { "MechanicalEquipment", "ClassifyStatic", null },
        { "Instrument", "Counts", null },
        { "Instrument", "List", null },
        { "Instrument", "Head", null },
        { "Instrument", "Calibrations", null },
        { "Instrument", "CauseEffects", null },
        { "Instrument", "AddCalibration", null },
        { "Instrument", "AddAlarm", null },
        { "Instrument", "AddCauseEffect", null },
        { "Instrument", "AssignControlLoop", null },
        { "Instrument", "RaiseWorkRequest", null },
        { "Instrument", "GenerateCalibrationWorkOrder", null },
        { "CriticalityAssessment", "Queue", "CriticalityAssessment.View" },
        { "CriticalityAssessment", "Head", "CriticalityAssessment.View" },
        { "CriticalityAssessment", "History", "CriticalityAssessment.View" },
        { "CriticalityAssessment", "Dashboard", "CriticalityAssessment.View" },
        { "CriticalityAssessment", "CreateDraft", "CriticalityAssessment.Create" },
        { "CriticalityAssessment", "SetScores", "CriticalityAssessment.Edit" },
        { "CriticalityAssessment", "AddEvidence", "CriticalityAssessment.Edit" },
        { "CriticalityAssessment", "SubmitForReview", "CriticalityAssessment.Edit" },
        { "CriticalityAssessment", "Approve", "CriticalityAssessment.Approve" },
        { "CriticalityAssessment", "Reject", "CriticalityAssessment.Approve" },
        { "EquipmentCriticality", "Assess", "EquipmentCriticality.Create" },
        { "Equipment", "AssignFoundation", "Equipment.Edit" },
        { "Equipment", "UpdateDetails", "Equipment.Edit" },
        { "Relationship", "ConfirmSuggestedLink", "Relationship.Approve" },
        { "EquipmentClassification", "Summary", "MaintenanceMasterData.View" },
        { "EquipmentClassification", "Breakdown", "MaintenanceMasterData.View" },
        { "EquipmentClassification", "ReviewQueue", "MaintenanceMasterData.View" },
        { "EquipmentClassification", "CoverageSummary", "MaintenanceMasterData.View" },
        { "EquipmentClassification", "CoverageClasses", "MaintenanceMasterData.View" },
        { "EquipmentCriticality", "List", "EquipmentCriticality.View" },
        { "EquipmentCriticality", "Counts", "EquipmentCriticality.View" },
        { "RcmFmea", "CreateFmeaDraft", "RCMFMEA.Edit" },
        { "RcmFmea", "AddFmeaItem", "RCMFMEA.Edit" },
        { "RcmFmea", "SubmitFmea", "RCMFMEA.Edit" },
        { "RcmFmea", "ApproveFmea", "RCMFMEA.Approve" },
        { "RcmFmea", "RejectFmea", "RCMFMEA.Approve" },
        { "RcmFmea", "CreateRcmDraft", "RCMFMEA.Edit" },
        { "RcmFmea", "AddRcmDecision", "RCMFMEA.Edit" },
        { "RcmFmea", "ApproveRcmDecision", "RCMFMEA.Approve" },
        { "RcmFmea", "SubmitRcm", "RCMFMEA.Edit" },
        { "RcmFmea", "ApproveRcm", "RCMFMEA.Approve" },
        { "RcmFmea", "RejectRcm", "RCMFMEA.Approve" },
        { "RcmFmea", "ApplyRcmDecision", "RCMFMEA.Approve" },
        { "RcmFmeaPage", "Coverage", "RCMFMEA.View" },
        { "RcmFmeaPage", "Readiness", "RCMFMEA.View" },
        { "RcmFmeaPage", "FmeaItems", "RCMFMEA.View" },
        { "RcmFmeaPage", "RcmDecisions", "RCMFMEA.View" },
        { "RcmFmeaPage", "ApprovedFmeaItemOptions", "RCMFMEA.View" },
        { "WorkRequestPage", "List", "WorkRequest.View" },
        { "WorkRequestPage", "DisciplineChoices", "WorkRequest.Create" },
        { "WorkRequestPage", "LocationChoices", "WorkRequest.Create" },
        { "WorkRequestPage", "FailureModeChoices", "WorkRequest.Create" },
        { "WorkRequestPage", "Create", "WorkRequest.Create" },
        { "WorkRequestPage", "AdvanceStatus", null },
        { "WorkRequestPage", "Reject", "WorkRequest.Approve" },
        { "WorkRequestPage", "Cancel", "WorkRequest.Create" },
        { "WorkRequestPage", "ConvertToWorkOrder", "WorkRequest.Approve" },
        { "WorkRequestDetails", "Head", "WorkRequest.View" },
        { "WorkRequestDetails", "Stages", "WorkRequest.View" },
        { "WorkRequestDetails", "WorkflowActions", "WorkRequest.View" },
        { "WorkRequestDetails", "WorkflowHistory", "WorkRequest.View" },
        { "WorkRequestDetails", "StatusHistory", "WorkRequest.View" },
        { "Finding", "RaiseWorkRequest", "WorkRequest.Create" },
        { "Meeting", "Attendees", null },
        { "Meeting", "ActionItems", null },
        { "Meeting", "AddActionItem", null },
        { "Inspection", "RaiseWorkRequest", "WorkRequest.Create" },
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
