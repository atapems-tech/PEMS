using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1334 (W4-M): the operations of the work order details, work order pages, work order task, calendar, crew, maintenance plan, employee and CMMS operations areas run from the
/// named-function home with the model, action, permission and roles each had on its deleted *Operations interface (the employee operations keep their role list and no permission, like before).
/// The services of the lane moved into the home too; the home registers each as itself and as the contracts it had in Program.cs, so their callers get the same service.
/// </summary>
public class WorkMaintenanceOrganizationHomeTests
{
    public static TheoryData<string, string, string?, string?> Operations => new()
    {
        { "WorkOrderDetail", "Head", "WorkOrder.View", null },
        { "WorkOrderDetail", "Stages", "WorkOrder.View", null },
        { "WorkOrderDetail", "WorkflowActions", "WorkOrder.View", null },
        { "WorkOrderDetail", "WorkflowHistory", "WorkOrder.View", null },
        { "WorkOrderDetail", "StatusHistory", "WorkOrder.View", null },
        { "WorkOrderDetail", "Spares", "WorkOrder.View", null },
        { "WorkOrderDetail", "Tasks", "WorkOrder.View", null },
        { "WorkOrderDetail", "Skills", "WorkOrder.View", null },
        { "WorkOrderDetail", "Materials", "WorkOrder.View", null },
        { "WorkOrderDetail", "Intake", "WorkOrder.View", null },
        { "WorkOrderDetail", "Crews", "WorkOrder.View", null },
        { "WorkOrderDetail", "Review", "WorkOrder.View", null },
        { "WorkOrderDetail", "TeamOptions", "WorkOrder.View", null },
        { "WorkOrderDetail", "EmployeeOptions", "WorkOrder.View", null },
        { "WorkOrderDetail", "FailureModeOptions", "WorkOrder.View", null },
        { "WorkOrderDetail", "LegacyAdvance", "WorkOrder.Edit", null },
        { "WorkOrderPage", "List", "WorkOrder.View", null },
        { "WorkOrderPage", "Mine", "WorkOrder.View", null },
        { "WorkOrderPage", "Counts", "WorkOrder.View", null },
        { "WorkOrderPage", "Create", "WorkOrder.Create", null },
        { "WorkOrderPage", "CalendarItems", "WorkOrder.View", null },
        { "WorkOrderPage", "CalendarUnscheduled", "WorkOrder.View", null },
        { "WorkOrderPage", "MoveDay", "WorkOrder.View", null },
        { "WorkOrderTask", "Complete", "WorkOrder.Edit", null },
        { "WorkOrderTask", "Reopen", "WorkOrder.Edit", null },
        { "WorkOrderLabor", "AddEntry", "WorkOrder.Edit", null },
        { "WorkOrderWarehouse", "SetSupplyCode", "WorkOrder.Edit", null },
        { "WorkOrderWarehouse", "RequestMaterials", "WorkOrder.Edit", null },
        { "CalendarPage", "MyWork", "WorkOrder.View", null },
        { "CrewAdmin", "Crews", "Crew.View", null },
        { "CrewAdmin", "Members", "Crew.View", null },
        { "CrewAdmin", "CreateCrew", "Crew.Create", null },
        { "CrewAdmin", "AddMember", "Crew.Edit", null },
        { "CrewAdmin", "RemoveMember", "Crew.Edit", null },
        { "MaintenancePlanPage", "List", "MaintenancePlan.View", null },
        { "MaintenancePlanPage", "RecordMeterReading", "MaintenancePlan.Edit", null },
        { "MaintenancePlanPage", "GenerateWorkOrder", "MaintenancePlan.Edit", null },
        { "MaintenancePlanPage", "GenerateDueWorkOrders", "MaintenancePlan.Edit", null },
        { "MaintenancePlanPage", "AssignmentChoices", "MaintenancePlan.Create", null },
        { "MaintenancePlanPage", "FormOf", "MaintenancePlan.Create", null },
        { "MaintenancePlanPage", "Create", "MaintenancePlan.Create", null },
        { "Employee", "List", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "Profile", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "Skills", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "Qualifications", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "Certifications", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "LaborRates", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "TeamHistory", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "VacantPositions", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "Create", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "ValidateEdit", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "SetPosition", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "ToggleActive", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "AddSkill", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "RemoveSkill", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "AddQualification", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "RemoveQualification", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "AddCertification", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "RemoveCertification", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "SetLaborRate", null, "SystemAdmin,EngineeringManager" },
        { "Employee", "Export", null, "SystemAdmin,EngineeringManager" },
        { "CmmsOperations", "Totals", "WorkOrder.View", null },
        { "CmmsOperations", "WorkRequestsByStatus", "WorkOrder.View", null },
        { "CmmsOperations", "WorkOrdersByStatus", "WorkOrder.View", null },
        { "CmmsOperations", "PmCompliance", "WorkOrder.View", null },
        { "CmmsOperations", "TypeBreakdown", "WorkOrder.View", null },
        { "CmmsOperations", "TypeSummary", "WorkOrder.View", null },
        { "CmmsOperations", "Backlog", "WorkOrder.View", null },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public void SCRUM_1334_each_operation_of_the_eight_areas_runs_on_the_home_with_the_permission_and_roles_it_had(string model, string action, string? permission, string? roles)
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
        { typeof(PEMS.Web.Functions.Work.WorkOrderLifecycleService), typeof(IWorkOrderLifecycleService) },
        { typeof(PEMS.Web.Functions.Work.WorkOrderReviewService), typeof(IWorkOrderReviewService) },
        { typeof(PEMS.Web.Functions.Work.WorkOrderLaborService), typeof(IWorkOrderLaborService) },
        { typeof(PEMS.Web.Functions.Work.WorkOrderReleaseGateService), typeof(IWorkOrderReleaseGateService) },
        { typeof(PEMS.Web.Functions.Work.WorkOrderChildService), typeof(IWorkOrderChildService) },
        { typeof(PEMS.Web.Functions.Work.CmmsCalendarService), typeof(ICmmsCalendarService) },
        { typeof(PEMS.Web.Functions.Work.MaintenancePlanService), typeof(IMaintenancePlanService) },
        { typeof(PEMS.Web.Functions.Work.MaintenancePlanCommandService), typeof(IMaintenancePlanCommandService) },
        { typeof(PEMS.Web.Functions.Work.PMGenerationService), typeof(IPMGenerationService) },
        { typeof(PEMS.Web.Functions.Work.JobPlanService), typeof(IJobPlanService) },
        { typeof(PEMS.Web.Functions.Work.ShiftHandoverService), typeof(IShiftHandoverService) },
        { typeof(PEMS.Web.Functions.Maintenance.StrategyAssignmentService), typeof(IStrategyAssignmentService) },
        { typeof(PEMS.Web.Functions.Organization.CrewService), typeof(ICrewService) },
        { typeof(PEMS.Web.Functions.Organization.EmployeeLaborRateService), typeof(IEmployeeLaborRateService) },
        { typeof(PEMS.Web.Functions.Organization.EmployeeSkillService), typeof(IEmployeeSkillService) },
        { typeof(PEMS.Web.Functions.Supply.MaterialRequisitionService), typeof(IMaterialRequisitionService) },
        { typeof(PEMS.Web.Functions.Supply.PreProcurementService), typeof(IPreProcurementService) },
        { typeof(PEMS.Web.Functions.Supply.PreProcurementService), typeof(IProcurementPipeline) },
    };

    [Theory]
    [MemberData(nameof(Services))]
    public void SCRUM_1334_each_moved_service_is_a_class_of_the_home_and_serves_the_contract_it_had(Type service, Type contract)
    {
        var home = EngineRegistrations.ModuleClassTypes(typeof(EngineRegistrations).Assembly, EngineRegistrations.FunctionNamespace);

        Assert.Contains(service, home);
        Assert.Contains(contract, EngineRegistrations.ModuleContracts(service));
    }
}
