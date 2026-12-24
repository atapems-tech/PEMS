using Microsoft.EntityFrameworkCore;
using PEMS.Application.Organization;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>SCRUM-1111: the positions, assignments and charts are the models organization.position and organization.assignment. What is left here is the one write the user administration still
/// asks for (a position for a new account's employee); an error is a resx key (Org_Err_*), not an exception.</summary>
public class OrganizationHierarchyService(PEMSDbContext _ctx) : IOrganizationHierarchyService
{
    public async Task<OrgOpResult> AssignAsync(OrganizationAssignmentRequest r, CancellationToken ct = default)
    {
        var pos = await _ctx.Positions.AsNoTracking().FirstOrDefaultAsync(p => p.PositionId == r.PositionId, ct);
        if (pos == null) return OrgOpResult.Fail("Org_Err_PositionNotFound");
        if (!pos.IsActive) return OrgOpResult.Fail("Org_Err_PositionInactive");
        var emp = await _ctx.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.EmployeeId == r.EmployeeId, ct);
        if (emp == null) return OrgOpResult.Fail("Org_Err_EmployeeNotFound");
        if (!emp.IsActive) return OrgOpResult.Fail("Org_Err_EmployeeInactive");
        if (r.EndDate.HasValue && r.EndDate.Value < r.StartDate) return OrgOpResult.Fail("Org_Err_InvalidDates");
        if (await _ctx.EmployeeAssignments.AnyAsync(a => a.PositionId == r.PositionId && a.IsActive, ct)) return OrgOpResult.Fail("Org_Err_PositionOccupied");
        if (r.IsPrimary && await _ctx.EmployeeAssignments.AnyAsync(a => a.EmployeeId == r.EmployeeId && a.IsActive && a.IsPrimary, ct))
            return OrgOpResult.Fail("Org_Err_DuplicatePrimary");

        _ctx.EmployeeAssignments.Add(new EmployeeAssignment
        {
            PositionId = r.PositionId, EmployeeId = r.EmployeeId, IsActive = true, IsPrimary = r.IsPrimary,
            AssignmentType = r.IsPrimary ? EmployeeAssignmentTypes.Primary : EmployeeAssignmentTypes.Secondary,
            StartDate = r.StartDate, EndDate = r.EndDate, Notes = r.Notes, CreatedDate = DateTime.Now
        });
        try { await _ctx.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return OrgOpResult.Fail("Org_Err_DuplicatePrimary"); }
        return OrgOpResult.Ok();
    }
}
