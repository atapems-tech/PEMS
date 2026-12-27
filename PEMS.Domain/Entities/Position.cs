namespace PEMS.Domain.Entities;

public class Position
{
    public int PositionId { get; set; }

    public string? PositionCode { get; set; }

    public int? ParentPositionId { get; set; }
    public Position? ParentPosition { get; set; }
    public ICollection<Position> ChildPositions { get; set; } = new List<Position>();

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }

    public int? TeamId { get; set; }
    public Team? Team { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<EmployeeAssignment> Assignments { get; set; } = new List<EmployeeAssignment>();
}
