namespace PEMS.Domain.Entities;

public class JobPlanRequiredSkill
{
    public int JobPlanRequiredSkillId { get; set; }

    public int JobPlanId { get; set; }
    public JobPlan? JobPlan { get; set; }

    public int SkillId { get; set; }
    public Skill? Skill { get; set; }

    public string? MinimumProficiencyLevel { get; set; }

    public decimal? PlannedHours { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
