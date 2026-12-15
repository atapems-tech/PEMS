using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1339 (W5-M): the operations of the equipment pages, functional location import, equipment to functional location assignment, relationship pages, reliability pages and CMMS readiness
/// areas run from the named-function home with the model, action, permission and roles each had on its deleted *Operations (or ICmmsReadinessReads) interface. The equipment pages keep no
/// permission (signed-in users only, like before). The services of the lane moved into the home too; the home registers each as itself and as the contract it had in Program.cs.
/// </summary>
public class AssetsReliabilityHomeTests
{
    public static TheoryData<string, string, string?, string?> Operations => new()
    {
        { "EquipmentPage", "List", null, null },
        { "EquipmentPage", "Passport", null, null },
        { "EquipmentPage", "Inspections", null, null },
        { "EquipmentPage", "ClassificationSuggestion", null, null },
        { "EquipmentPage", "ClassificationExplanation", null, null },
        { "EquipmentPage", "MaintenanceIntelligence", null, null },
        { "EquipmentPage", "ProjectOptions", null, null },
        { "EquipmentPage", "DisciplineOptions", null, null },
        { "EquipmentPage", "DisciplineCounts", null, null },
        { "EquipmentPage", "ByFunctionalLocation", null, null },
        { "EquipmentPage", "Hierarchy", null, null },
        { "EquipmentPage", "GetForEdit", null, null },
        { "FunctionalLocationImport", "Batches", "FunctionalLocationImport.View", null },
        { "FunctionalLocationImport", "Batch", "FunctionalLocationImport.View", null },
        { "FunctionalLocationImport", "Rows", "FunctionalLocationImport.View", null },
        { "FunctionalLocationImport", "Upload", "FunctionalLocationImport.Create", null },
        { "FunctionalLocationImport", "ToggleRow", "FunctionalLocationImport.Create", null },
        { "FunctionalLocationImport", "Commit", "FunctionalLocationImport.Approve", null },
        { "FunctionalLocationImport", "Discard", "FunctionalLocationImport.Delete", null },
        { "EquipmentFunctionalLocationAssignment", "Batches", "EquipmentFunctionalLocationAssignment.View", null },
        { "EquipmentFunctionalLocationAssignment", "Batch", "EquipmentFunctionalLocationAssignment.View", null },
        { "EquipmentFunctionalLocationAssignment", "Rows", "EquipmentFunctionalLocationAssignment.View", null },
        { "EquipmentFunctionalLocationAssignment", "Upload", "EquipmentFunctionalLocationAssignment.Create", null },
        { "EquipmentFunctionalLocationAssignment", "ToggleRow", "EquipmentFunctionalLocationAssignment.Create", null },
        { "EquipmentFunctionalLocationAssignment", "ReplaceExisting", "EquipmentFunctionalLocationAssignment.Approve", null },
        { "EquipmentFunctionalLocationAssignment", "Commit", "EquipmentFunctionalLocationAssignment.Approve", null },
        { "EquipmentFunctionalLocationAssignment", "Discard", "EquipmentFunctionalLocationAssignment.Delete", null },
        { "RelationshipPage", "Explore", "Relationship.View", null },
        { "RelationshipPage", "GapReport", "Relationship.View", null },
        { "RelationshipPage", "Suggested", "Relationship.View", null },
        { "RelationshipPage", "SuggestionChoices", "Relationship.View", null },
        { "RelationshipPage", "BulkConfirm", "Relationship.Approve", null },
        { "ReliabilityPage", "Fleet", "Reliability.View", null },
        { "ReliabilityPage", "ClassReliability", "Reliability.View", null },
        { "ReliabilityPage", "ClassReliabilityOne", "Reliability.View", null },
        { "ReliabilityPage", "FailureModePareto", "Reliability.View", null },
        { "ReliabilityPage", "FailureCausePareto", "Reliability.View", null },
        { "ReliabilityPage", "BadActors", "Reliability.View", null },
        { "ReliabilityPage", "MonthlyTrend", "Reliability.View", null },
        { "ReliabilityPage", "Equipment", "Reliability.View", null },
        { "ReliabilityPage", "FailureHistory", "Reliability.View", null },
        { "ReliabilityPage", "DataQuality", "Reliability.View", null },
        { "ReliabilityPage", "PmCompliance", "Reliability.View", null },
        { "ReliabilityPage", "MaintenanceTypes", "Reliability.View", null },
        { "ReliabilityPage", "EmergencyWork", "Reliability.View", null },
        { "ReliabilityPage", "RepeatFailures", "Reliability.View", null },
        { "ReliabilityPage", "Effectiveness", "Reliability.View", null },
        { "ReliabilityPage", "CriticalityMatrix", "Reliability.View", null },
        { "ReliabilityPage", "CriticalityMaintenanceMatrix", "Reliability.View", null },
        { "ReliabilityPage", "Recommendations", "Reliability.View", null },
        { "ReliabilityPage", "Ram", "Reliability.View", null },
        { "ReliabilityPage", "Weibull", "Reliability.View", null },
        { "ReliabilityPage", "Simulation", "Reliability.View", null },
        { "ReliabilityPage", "EquipmentIntelligence", "Reliability.View", null },
        { "ReliabilityPage", "ClassIntelligence", "Reliability.View", null },
        { "ReliabilityPage", "CbmDashboard", "Reliability.View", null },
        { "ReliabilityPage", "ConditionFoundation", "Reliability.View", null },
        { "ReliabilityPage", "ConditionPoints", "Reliability.View", null },
        { "ReliabilityPage", "Trend", "Reliability.View", null },
        { "ReliabilityPage", "PredictiveReadiness", "Reliability.View", null },
        { "ReliabilityPage", "PredictiveModels", "Reliability.View", null },
        { "ReliabilityPage", "AiInsights", "Reliability.View", null },
        { "CmmsReadiness", "Totals", "MaintenanceMasterData.View", null },
        { "CmmsReadiness", "ClassBacklog", "MaintenanceMasterData.View", null },
        { "CmmsReadiness", "Equipment", "MaintenanceMasterData.View", null },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public void SCRUM_1339_each_operation_of_the_six_areas_runs_on_the_home_with_the_permission_and_roles_it_had(string model, string action, string? permission, string? roles)
    {
        var operation = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly).Get(model, action);

        Assert.NotNull(operation);
        Assert.Equal(permission, operation!.Permission);
        Assert.Equal((roles ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Order(), operation.Roles.Order());
        Assert.StartsWith(EngineRegistrations.FunctionNamespace + ".", operation.ServiceType.Namespace);
        Assert.False(operation.ServiceType.IsInterface);
    }

    public static TheoryData<Type, Type> Services => new()
    {
        { typeof(PEMS.Web.Functions.Assets.EquipmentService), typeof(IEquipmentService) },
        { typeof(PEMS.Web.Functions.Assets.EquipmentClassificationService), typeof(IEquipmentClassificationService) },
        { typeof(PEMS.Web.Functions.Assets.EquipmentFunctionalLocationAssignmentService), typeof(IEquipmentFunctionalLocationAssignmentService) },
        { typeof(PEMS.Web.Functions.Assets.FunctionalLocationImportService), typeof(IFunctionalLocationImportService) },
        { typeof(PEMS.Web.Functions.Assets.FunctionalLocationService), typeof(IFunctionalLocationService) },
        { typeof(PEMS.Web.Functions.Assets.InspectionService), typeof(IInspectionService) },
        { typeof(PEMS.Web.Functions.Reliability.ConditionMonitoringService), typeof(IConditionMonitoringService) },
        { typeof(PEMS.Web.Functions.Reliability.MaintenanceIntelligenceService), typeof(IMaintenanceIntelligenceService) },
        { typeof(PEMS.Web.Functions.Reliability.EquipmentIntelligenceService), typeof(IEquipmentIntelligenceService) },
        { typeof(PEMS.Web.Functions.Reliability.EquipmentClassCoverageService), typeof(IEquipmentClassCoverageService) },
        { typeof(PEMS.Web.Functions.Reliability.RcmFmeaReadinessService), typeof(IRcmFmeaReadinessService) },
        { typeof(PEMS.Web.Functions.Reliability.ReliabilityAnalyticsService), typeof(IReliabilityAnalyticsService) },
        { typeof(PEMS.Web.Functions.Reliability.ReliabilityDataQualityService), typeof(IReliabilityDataQualityService) },
        { typeof(PEMS.Web.Functions.Reliability.RcmFeedbackService), typeof(IRcmFeedbackService) },
        { typeof(PEMS.Web.Functions.Reliability.RamWeibullService), typeof(IRamWeibullService) },
        { typeof(PEMS.Web.Functions.Reliability.ReliabilitySimulationService), typeof(IReliabilitySimulationService) },
        { typeof(PEMS.Web.Functions.Reliability.PredictiveMaintenanceService), typeof(IPredictiveMaintenanceService) },
        { typeof(PEMS.Web.Functions.Reliability.AIReliabilityInsightService), typeof(IAIReliabilityInsightService) },
        { typeof(PEMS.Web.Functions.Reliability.ClassIntelligenceService), typeof(IClassIntelligenceService) },
        { typeof(PEMS.Web.Functions.Reliability.RelationshipService), typeof(IRelationshipService) },
        { typeof(PEMS.Web.Functions.Reliability.ReliabilityIntelligenceService), typeof(IReliabilityIntelligenceService) },
        { typeof(PEMS.Web.Functions.Reliability.ReliabilityService), typeof(IReliabilityService) },
        { typeof(PEMS.Web.Functions.Maintenance.EquipmentReadinessService), typeof(IEquipmentReadinessService) },
    };

    [Theory]
    [MemberData(nameof(Services))]
    public void SCRUM_1339_each_moved_service_is_a_class_of_the_home_and_serves_the_contract_it_had(Type service, Type contract)
    {
        var home = EngineRegistrations.ModuleClassTypes(typeof(EngineRegistrations).Assembly, EngineRegistrations.FunctionNamespace);

        Assert.Contains(service, home);
        Assert.Contains(contract, EngineRegistrations.ModuleContracts(service));
    }

    [Fact]
    public void SCRUM_1339_the_inspection_operations_stay_on_their_service_interface()
    {
        var catalog = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly);
        var marked = typeof(IInspectionService).GetMethods().Where(m => m.IsDefined(typeof(PemsOperationAttribute), false)).ToList();

        Assert.NotEmpty(marked);
        foreach (var method in marked)
        {
            var attr = (PemsOperationAttribute)method.GetCustomAttributes(typeof(PemsOperationAttribute), false)[0];
            Assert.Equal(typeof(IInspectionService), catalog.Get(attr.Model, attr.Action)!.ServiceType);
        }
    }
}
