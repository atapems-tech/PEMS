using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Team : BaseEntity
{
    public int TeamId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int MaintenanceGroupId { get; set; }
    public MaintenanceGroup? MaintenanceGroup { get; set; }

    public int? SupervisorEmployeeId { get; set; }
    public Employee? SupervisorEmployee { get; set; }

    public string? Shift { get; set; }

    public int? ParentTeamId { get; set; }
    public Team? ParentTeam { get; set; }
    public ICollection<Team> Children { get; set; } = new List<Team>();

    public string NodeKind { get; set; } = "Team";

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<TeamMember> Members { get; set; } = new List<TeamMember>();

    public ICollection<Position> Positions { get; set; } = new List<Position>();
}
