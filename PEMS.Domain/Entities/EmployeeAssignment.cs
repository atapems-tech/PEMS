using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class EmployeeAssignment : BaseEntity
{
    public int EmployeeAssignmentId { get; set; }

    public int PositionId { get; set; }
    public Position? Position { get; set; }

    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public DateTime StartDate { get; set; } = Clock.Now;

    public DateTime? EndDate { get; set; }

    public bool IsActive { get; set; } = true;

    public bool IsPrimary { get; set; } = true;

    public string AssignmentType { get; set; } = "Primary";

    public string? Notes { get; set; }

    public DateTime CreatedDate { get; set; } = Clock.Now;

    public bool IsEffective(DateTime now) => IsActive && StartDate <= now && (EndDate is null || EndDate.Value.Date >= now.Date);
}
