using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class TeamMember : BaseEntity
{
    public int TeamMemberId { get; set; }

    public int TeamId { get; set; }
    public Team? Team { get; set; }

    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public int RoleId { get; set; }
    public MaintenanceRole? Role { get; set; }

    public DateTime JoinedDate { get; set; } = DateTime.Now;

    public DateTime? LeftDate { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
