using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Certification : BaseEntity
{
    public int CertificationId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int? DisciplineId { get; set; }
    public Discipline? Discipline { get; set; }

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
