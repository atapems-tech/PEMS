namespace PEMS.Application.Interfaces;

public sealed record JobPlanRow(int JobPlanId, string JobPlanNumber, string Title, decimal? EstimatedDurationHours, int TaskCount, int PlanUsageCount, bool IsActive, string EquipmentClass, bool PermitRequired, bool LotoRequired);
public sealed record JobPlanHeadRow(int JobPlanId, string JobPlanNumber, string Title, string Scope, decimal? EstimatedDurationHours, string SafetyRequirements, bool IsActive, string EquipmentClass, bool PermitRequired, bool LotoRequired);

/// <summary>
/// Job plans (SCRUM-711) as read operations (list, head, the class and material choices of the forms; the tasks and required skills are the entity grids job-plan-tasks and job-plan-required-skills, the skill choices are entity-options).
/// Create and update are attributes on IJobPlanService (JobPlan.Create and JobPlan.Edit as before); adding and removing tasks, skills and materials are the generic entity actions (SCRUM-1127).
/// </summary>
public interface IJobPlanOperations
{
    [PEMS.Application.Common.PemsOperation("JobPlanPage", "List", "JobPlan.View")]
    Task<List<JobPlanRow>> ListAsync();

    [PEMS.Application.Common.PemsOperation("JobPlanPage", "Head", "JobPlan.View")]
    Task<List<JobPlanHeadRow>> HeadAsync(int id);

    [PEMS.Application.Common.PemsOperation("JobPlanPage", "EquipmentClassChoices", "JobPlan.View")]
    Task<List<ReportChoiceRow>> EquipmentClassChoicesAsync();

    [PEMS.Application.Common.PemsOperation("JobPlanPage", "MaterialChoices", "JobPlan.View")]
    Task<List<ReportChoiceRow>> MaterialChoicesAsync();
}
