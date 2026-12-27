using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>The organization domain of an employee: the domain of the department, else of the nearest department above it that has one.</summary>
public static class OrganizationResolver
{
    private const int MaxDepth = 12;   // a loop in old data ends the walk

    public static async Task<string?> DomainOfAsync(PEMSDbContext db, int employeeId, CancellationToken ct = default)
    {
        var department = await db.Employees.AsNoTracking().Where(e => e.EmployeeId == employeeId).Select(e => (int?)e.DepartmentId).FirstOrDefaultAsync(ct);
        for (var depth = 0; department is not null && depth < MaxDepth; depth++)
        {
            var row = await db.Departments.AsNoTracking().Where(d => d.DepartmentId == department)
                .Select(d => new { d.OrganizationDomain, d.ParentDepartmentId }).FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(row?.OrganizationDomain)) return row.OrganizationDomain;
            department = row?.ParentDepartmentId;
        }
        return null;
    }
}
