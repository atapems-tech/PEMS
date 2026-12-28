using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Skill : BaseEntity
{
    public int SkillId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int? DisciplineId { get; set; }
    public Discipline? Discipline { get; set; }

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
