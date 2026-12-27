using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class ShiftDefinition : BaseEntity
{
    public int ShiftDefinitionId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public TimeSpan StartTime { get; set; }

    public TimeSpan EndTime { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
