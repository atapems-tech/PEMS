namespace PEMS.Domain.Entities;

public class RequiredSkill
{
    public int RequiredSkillId { get; set; }

    public int WorkOrderId { get; set; }
    public WorkOrder? WorkOrder { get; set; }

    public int SkillId { get; set; }
    public Skill? Skill { get; set; }

    public string? MinimumProficiencyLevel { get; set; }

    public decimal? PlannedHours { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
