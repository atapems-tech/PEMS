using Microsoft.EntityFrameworkCore;
using PEMS.Application.Organization;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Organization;

/// <summary>The organization domain of an employee (from the department or the nearest one above it) and the walk up to a manager.</summary>
public class OrganizationResolverTests
{
    private static PEMSDbContext Db() => PemsDbContextFactory.CreateInMemory("res_" + Guid.NewGuid().ToString("N"));

    private sealed class World
    {
        public required PEMSDbContext Db { get; init; }
        public int MaintDept, ChildDept, OrphanDept, EngDept;
    }

    private static async Task<World> NewWorld()
    {
        var db = Db();
        var maint = new Department { Code = "M", Name = "Maintenance", OrganizationDomain = OrganizationDomains.Maintenance };
        var eng = new Department { Code = "E", Name = "Engineering", OrganizationDomain = OrganizationDomains.Engineering };
        var orphan = new Department { Code = "O", Name = "Orphan" };
        db.Departments.AddRange(maint, eng, orphan);
        await db.SaveChangesAsync();
        var child = new Department { Code = "MC", Name = "Maint child", ParentDepartmentId = maint.DepartmentId };
        db.Departments.Add(child);
        await db.SaveChangesAsync();
        return new World { Db = db, MaintDept = maint.DepartmentId, ChildDept = child.DepartmentId, OrphanDept = orphan.DepartmentId, EngDept = eng.DepartmentId };
    }

    private static Employee Emp(int id, int dept, int disc = 5, bool active = true) =>
        new() { EmployeeId = id, FirstName = "E" + id, LastName = "T", DepartmentId = dept, DisciplineId = disc, IsActive = active };


    [Fact]
    public async Task The_domain_of_an_employee_is_that_of_the_department_or_the_nearest_above()
    {
        var w = await NewWorld();
        w.Db.Employees.AddRange(Emp(1, w.MaintDept, 5), Emp(2, w.ChildDept, 6), Emp(3, w.OrphanDept, 7), Emp(4, w.EngDept, 8));
        await w.Db.SaveChangesAsync();
        foreach (var (id, domain) in new[] { (1, "Maintenance"), (2, "Maintenance"), (3, (string?)null), (4, "Engineering"), (999, null) })   // 2: from the department above
            Assert.Equal(domain, await OrganizationResolver.DomainOfAsync(w.Db, id));
    }

    [Fact]
    public async Task A_manager_is_found_level_by_level()
    {
        var w = await NewWorld();
        w.Db.Employees.AddRange(Emp(1, w.MaintDept), Emp(2, w.MaintDept), Emp(3, w.MaintDept));
        await w.Db.SaveChangesAsync();
        await OrgSeed.ChainAsync(w.Db, 1, 2, 3);
        Task<ManagerChainResult> Walk(int employee, int level) => OrganizationManagerChain.WalkAsync(w.Db, employee, level, DateTime.Now);

        var direct = await Walk(1, 1);
        Assert.True(direct.Resolved); Assert.Equal(new[] { 2 }, direct.HolderEmployeeIds);
        Assert.Equal(new[] { 3 }, (await Walk(1, 2)).HolderEmployeeIds);
        Assert.True((await Walk(2, 2)).NoSuperior);                          // direct manager is root -> valid, no superior
        Assert.Equal(OrganizationIssueCodes.RootPosition, (await Walk(3, 1)).IssueCode);
    }
}
