using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Tests.TestSupport;

/// <summary>The organization of the tests, only in the test context. An explicit chain: employees[0], the direct manager, and so on up to the root.</summary>
public static class OrgSeed
{
    /// <summary>Makes a position for each employee under the next one; each employee is the main holder of the own position. Returns the ids of the positions.</summary>
    public static async Task<List<int>> ChainAsync(PEMSDbContext db, params int[] employees)
    {
        var positions = new List<Position>();
        for (var i = 0; i < employees.Length; i++)
        {
            var p = new Position { Title = "P" + employees[i], PositionCode = "T-" + employees[i], IsActive = true };
            db.Positions.Add(p);
            positions.Add(p);
        }
        await db.SaveChangesAsync();
        for (var i = 0; i < positions.Count - 1; i++) positions[i].ParentPositionId = positions[i + 1].PositionId;
        for (var i = 0; i < positions.Count; i++)
            db.EmployeeAssignments.Add(new EmployeeAssignment
            {
                PositionId = positions[i].PositionId, EmployeeId = employees[i], IsActive = true, IsPrimary = true,
                AssignmentType = "Primary", StartDate = DateTime.Now.AddYears(-1)
            });
        await db.SaveChangesAsync();
        return positions.Select(p => p.PositionId).ToList();
    }
}
