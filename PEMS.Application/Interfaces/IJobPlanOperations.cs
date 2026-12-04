namespace PEMS.Application.Interfaces;

/// <summary>
/// Job plans (SCRUM-711): the class and material choices of the forms stay operations (their "code - name" labels wait for the label template); the list, head, tasks, required skills and materials are
/// entity grids (job-plan-list, job-plan-head, job-plan-tasks, job-plan-required-skills, job-plan-required-materials) and the skill choices entity-options (SCRUM-1127, SCRUM-1180).
/// Create and update are attributes on IJobPlanService (JobPlan.Create and JobPlan.Edit as before); adding and removing tasks, skills and materials are the generic entity actions (SCRUM-1127).
/// </summary>
public interface IJobPlanOperations
{
    [PEMS.Application.Common.PemsOperation("JobPlanPage", "EquipmentClassChoices", "JobPlan.View")]
    Task<List<ReportChoiceRow>> EquipmentClassChoicesAsync();

    [PEMS.Application.Common.PemsOperation("JobPlanPage", "MaterialChoices", "JobPlan.View")]
    Task<List<ReportChoiceRow>> MaterialChoicesAsync();
}
