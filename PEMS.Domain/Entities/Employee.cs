namespace PEMS.Domain.Entities;

public class Employee
{
    public int EmployeeId { get; set; }

    public string? PersonnelCode { get; set; }

    public string FirstName { get; set; } = string.Empty;

    public string LastName { get; set; } = string.Empty;

    public string? Position { get; set; }

    public int? PositionId { get; set; }
    public Position? PositionRef { get; set; }

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public int DepartmentId { get; set; }

    public Department? Department { get; set; }

    public int DisciplineId { get; set; }

    public Discipline? Discipline { get; set; }

    public bool IsActive { get; set; } = true;

    public string? PhotoPath { get; set; }
    public string? SignaturePath { get; set; }

    public string PersonnelType { get; set; } = "Internal";

    public int? VendorId { get; set; }
    public Vendor? VendorRef { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public DateTime? HireDate { get; set; }

    public string? Location { get; set; }

    public string? Shift { get; set; }

    public string? HomeAddress { get; set; }
}
