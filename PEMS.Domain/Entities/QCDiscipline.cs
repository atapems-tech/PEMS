using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class QCDiscipline : BaseEntity
{
    public int QCDisciplineId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
