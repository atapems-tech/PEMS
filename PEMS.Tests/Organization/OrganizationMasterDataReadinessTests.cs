using Microsoft.EntityFrameworkCore;
using PEMS.Application.Organization;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Organization;

/// <summary>The check of the structure (A to J) and the real constraints of the database, on an isolated SQL Server.</summary>
public class OrganizationMasterDataReadinessTests
{
    private static PEMSDbContext Db() => PemsDbContextFactory.CreateInMemory("mdr_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task RootPosition_WithValidDirectManager_SuperiorIsNotApplicable_NotBlocked()
    {
        var db = Db();
        db.Employees.AddRange(new Employee { EmployeeId = 1, FirstName = "a", LastName = "b", IsActive = true }, new Employee { EmployeeId = 2, FirstName = "c", LastName = "d", IsActive = true });
        await db.SaveChangesAsync();
        await OrgSeed.ChainAsync(db, 1, 2);                                        // 1 -> 2 (the root)
        var direct = await OrganizationManagerChain.WalkAsync(db, 1, 1, DateTime.Now);
        Assert.True(direct.Resolved); Assert.Equal(2, Assert.Single(direct.HolderEmployeeIds));
        var superior = await OrganizationManagerChain.WalkAsync(db, 1, 2, DateTime.Now);
        Assert.True(superior.NoSuperior); Assert.Null(superior.IssueCode);        // valid, not blocked
        var rootRequester = await OrganizationManagerChain.WalkAsync(db, 2, 1, DateTime.Now);
        Assert.Equal(OrganizationIssueCodes.RootPosition, rootRequester.IssueCode);   // the requester at the root has no direct manager
    }

    // ------------------------------------------------------------------ The real constraints of SQL Server (isolated)

    [Fact]
    public async Task RealSqlServer_EnforcesUniquePrimary_UniqueHolder_UniquePositionCode_AndParentFk()
    {
        await using var db = PemsDbContextFactory.CreateIsolatedSqlServerOrThrow("PEMSDB_OrgConstraintTest");
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var dept = new Department { Name = "OrgCT " + suffix, IsActive = true };
        var disc = new Discipline { Name = "OrgCT " + suffix, Code = suffix[..6], IsActive = true };
        db.Departments.Add(dept); db.Disciplines.Add(disc); await db.SaveChangesAsync();
        var e1 = new Employee { FirstName = "a", LastName = "b", DepartmentId = dept.DepartmentId, DisciplineId = disc.DisciplineId, IsActive = true };
        var e2 = new Employee { FirstName = "c", LastName = "d", DepartmentId = dept.DepartmentId, DisciplineId = disc.DisciplineId, IsActive = true };
        db.Employees.AddRange(e1, e2);
        var pA = new Position { Title = "A", PositionCode = "CT-A-" + suffix, IsActive = true, DepartmentId = dept.DepartmentId };
        var pB = new Position { Title = "B", PositionCode = "CT-B-" + suffix, IsActive = true, DepartmentId = dept.DepartmentId };
        db.Positions.AddRange(pA, pB); await db.SaveChangesAsync();

        db.EmployeeAssignments.Add(new EmployeeAssignment { PositionId = pA.PositionId, EmployeeId = e1.EmployeeId, IsActive = true, IsPrimary = true, StartDate = DateTime.Now });
        await db.SaveChangesAsync();

        // a second active main position of one employee: the unique index refuses
        db.EmployeeAssignments.Add(new EmployeeAssignment { PositionId = pB.PositionId, EmployeeId = e1.EmployeeId, IsActive = true, IsPrimary = true, StartDate = DateTime.Now });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        // a second active holder of one position: the unique index refuses
        db.EmployeeAssignments.Add(new EmployeeAssignment { PositionId = pA.PositionId, EmployeeId = e2.EmployeeId, IsActive = true, IsPrimary = true, StartDate = DateTime.Now });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        // a position code twice: the unique index refuses
        db.Positions.Add(new Position { Title = "dup", PositionCode = pA.PositionCode, IsActive = true });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        // a parent that does not exist: the foreign key refuses
        var bad = await db.Positions.FirstAsync(p => p.PositionId == pB.PositionId);
        bad.ParentPositionId = int.MaxValue;
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        // an inactive or a side position beside it is allowed; only "active and main" is unique
        db.EmployeeAssignments.Add(new EmployeeAssignment { PositionId = pB.PositionId, EmployeeId = e1.EmployeeId, IsActive = true, IsPrimary = false, AssignmentType = "Secondary", StartDate = DateTime.Now });
        await db.SaveChangesAsync();
    }
}
