using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Work;

/// <summary>
/// SCRUM-1250 (ERP round 1): the plan create page (the assignment choices, the form values and the create) is definitions now: the steps-row source maintenance-plan-form and the
/// action maintenance-plan-create of the model work.pm-plan, and the record grid maintenance-plan-assignments; only the two work order generation operations are left here.
/// SCRUM-1334 (W4-M): in the named-function home of the module work: the operations of the area MaintenancePlan, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-724: the list and the plan commands of MaintenancePlanController (it used the context inline), as operations.
/// Contract: The maintenance plans (SCRUM-724) as operations: generate one work order, generate every due work order (a generated work order is brought under the work order lifecycle governance like before), and the create form (SCRUM-817): a choice page, a form with the assignment as its record and one create operation. SCRUM-1250 (ERP round 1): the list, the meter reading and the deactivation are the source and the actions of the model work.pm-plan.
/// </summary>
public sealed class MaintenancePlanFunctions(IPMGenerationService generation, IWorkOrderLifecycleService lifecycle)
{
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
}
