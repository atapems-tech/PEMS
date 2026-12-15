using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Work;

public sealed record MaintenancePlanRow(int MaintenancePlanId, string PlanNumber, int EquipmentId, string EquipmentTag, string EquipmentName, string EquipmentClass, string CriticalityClass, string Title, string StrategyType, int? StrategyId, int? StrategyVersion,
    string FailureMode, string ScheduleMode, bool HasAssignment, string TriggerType, int? IntervalDays, string MeterType, decimal? MeterInterval, decimal? LastExecutionMeterReading, decimal? NextDueMeterReading, DateTime? LastExecutionDate, DateTime? NextDueDate, bool IsOverdue);

public sealed record MaintenancePlanAssignmentRow(int AssignmentId, string Tag, string StrategyType, string FailureMode, int StrategyVersion, string EquipmentClass);

/// <summary>The values of the plan create form for one strategy assignment: the read-only identity (tag, strategy, failure mode) and the suggested values; the property names are the form field names.</summary>
public sealed record MaintenancePlanFormRow(int Id, string Tag, string Strategy, string FailureMode, string Title, string TriggerType, int? IntervalDays, string SuggestedInterval, string ScheduleMode);

/// <summary>Success, or the first rule error: Error is its resource key, Args fill its {0}. NewId is the plan created.</summary>
public sealed record MaintenancePlanCreateStep(bool Success, string? Error, object?[]? Args = null, int? NewId = null);

/// <summary>
/// SCRUM-1334 (W4-M): in the named-function home of the module work: the operations of the area MaintenancePlan, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-724: the list and the plan commands of MaintenancePlanController (it used the context inline), as operations.
/// Contract: The maintenance plans (SCRUM-724) as operations: the list and the four commands of MaintenancePlanController other than the plan form (record a meter reading, generate one work order, generate every due work order, deactivate). A generated work order is brought under the work order lifecycle governance like before. The create form (SCRUM-817) is a choice page, a form with the assignment as its record and one create operation.
/// </summary>
public sealed class MaintenancePlanFunctions(IMaintenancePlanService plans, IPMGenerationService generation, IWorkOrderLifecycleService lifecycle, PEMSDbContext context,
    IMaintenancePlanCommandService commands, IStrategyAssignmentService assignments)
{

    [PEMS.Application.Common.PemsOperation("MaintenancePlanPage", "List", "MaintenancePlan.View")]
    public async Task<List<MaintenancePlanRow>> PlansAsync() => (await plans.GetListAsync(1, 500)).Items.Select(p => new MaintenancePlanRow(p.MaintenancePlanId, p.PlanNumber, p.EquipmentId, p.EquipmentTagNumber, p.EquipmentName, p.EquipmentClassName ?? "", p.CriticalityClass ?? "",
        p.Title, p.StrategyType ?? "", p.StrategyId, p.StrategyVersion, p.FailureModeName ?? "", p.ScheduleMode, p.HasAssignment, p.TriggerType, p.IntervalDays, p.MeterType ?? "", p.MeterInterval, p.LastExecutionMeterReading, p.NextDueMeterReading,
        p.LastExecutionDate, p.NextDueDate, p.IsOverdue)).ToList();

    // a meter-triggered plan is executed by recording the current reading, not only by a date
    [PEMS.Application.Common.PemsOperation("MaintenancePlanPage", "RecordMeterReading", "MaintenancePlan.Edit")]
    public async Task<(bool Success, string? Error)> RecordMeterReadingAsync(int planId, decimal currentReading)
    {
        var plan = await context.MaintenancePlans.FirstOrDefaultAsync(x => x.MaintenancePlanId == planId);
        if (plan is null) return (false, "NotFound");
        if (plan.TriggerType is "Meter" or "Both" && plan.MeterInterval.HasValue)
        {
            plan.LastExecutionMeterReading = currentReading;
            plan.NextDueMeterReading = currentReading + plan.MeterInterval.Value;
        }
        await context.SaveChangesAsync();
        return (true, null);
    }

    // the generated work order is governed (origin snapshot of the user and the start of the lifecycle)
    private async Task<string?> GovernAsync(List<string> roles, int? employeeId)
    {
        var (ok, error, _) = await lifecycle.GovernPendingNewAsync(new WorkOrderActor(employeeId, roles));
        return ok ? null : error;
    }

    [PEMS.Application.Common.PemsOperation("MaintenancePlanPage", "GenerateWorkOrder", "MaintenancePlan.Edit")]
    public async Task<(bool Success, string? Error)> GenerateWorkOrderAsync(List<string> userRoles, int? employeeId, int planId)
    {
        var number = await generation.GenerateForPlanAsync(planId);
        if (number is null) return (false, "این Plan یا وجود ندارد یا از قبل یک Work Order فعال (تکمیل‌نشده) دارد - برای جلوگیری از تکرار، Work Order جدید ساخته نشد.");
        var governError = await GovernAsync(userRoles, employeeId);
        return governError is null ? (true, null) : (false, governError);
    }

    [PEMS.Application.Common.PemsOperation("MaintenancePlanPage", "GenerateDueWorkOrders", "MaintenancePlan.Edit")]
    public async Task<(bool Success, string? Error)> GenerateDueWorkOrdersAsync(List<string> userRoles, int? employeeId)
    {
        await generation.GenerateDueWorkOrdersAsync();
        var governError = await GovernAsync(userRoles, employeeId);
        return governError is null ? (true, null) : (false, governError);
    }

    /// <summary>SCRUM-817: the assignments a plan can be created from (the choice step of the create page); optionally limited to one tag or strategy.</summary>
    [PEMS.Application.Common.PemsOperation("MaintenancePlanPage", "AssignmentChoices", "MaintenancePlan.Create")]
    public async Task<List<MaintenancePlanAssignmentRow>> AssignmentChoicesAsync(int? equipmentId = null, int? strategyId = null) =>
        (await assignments.GetPlanEligibleAssignmentsAsync(equipmentId, strategyId)).Select(c => new MaintenancePlanAssignmentRow(c.AssignmentId, c.Tag, c.StrategyType,
            string.IsNullOrWhiteSpace(c.FailureModeName) ? (c.FailureModeNameFa ?? "") : c.FailureModeName, c.StrategyVersion, c.EquipmentClassName ?? "")).ToList();

    /// <summary>SCRUM-817: the form of one assignment (the tag is read-only and comes from the assignment, never from the client).</summary>
    [PEMS.Application.Common.PemsOperation("MaintenancePlanPage", "FormOf", "MaintenancePlan.Create")]
    public async Task<List<MaintenancePlanFormRow>> FormOfAsync(int id)
    {
        var c = await commands.GetFormContextAsync(id);
        if (c is null) return [];
        return [new MaintenancePlanFormRow(c.AssignmentId, c.Equipment.Tag, $"#{c.StrategyId} v{c.StrategyVersion} {c.StrategyType}", c.FailureModeName ?? c.FailureModeNameFa ?? "",
            c.SuggestedTitle ?? "", c.RecommendedTriggerType ?? "", c.SuggestedIntervalDays,
            c.SuggestedIntervalDays.HasValue ? $"{c.SuggestedIntervalDays.Value} ({c.Equipment.CriticalityClass ?? "-"})" : "", PEMS.Domain.Common.RcmCodes.ScheduleMode.Fixed)];
    }

    /// <summary>SCRUM-817: creates the plan from an assignment; the equipment is derived on the server from the assignment, never accepted from the client.</summary>
    [PEMS.Application.Common.PemsOperation("MaintenancePlanPage", "Create", "MaintenancePlan.Create")]
    public async Task<MaintenancePlanCreateStep> CreateAsync(PlanInputDto input, List<string> userRoles, int? employeeId, string? userName)
    {
        var result = await commands.CreateAsync(input, new StrategyActor(employeeId, userName, userRoles));
        if (result.Success) return new(true, "Rcm_Info_PlanCreated", null, result.Id);
        var first = result.Errors[0];
        return new(false, first.Code, first.Args.Cast<object?>().ToArray());
    }
}
