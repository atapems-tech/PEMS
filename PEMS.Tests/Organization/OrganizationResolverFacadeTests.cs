using Microsoft.EntityFrameworkCore;
using PEMS.Application.Organization;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Persistence.Workflow;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Organization;

/// <summary>
/// Characterization of the CURRENT organizational resolution behavior (Work Order governance identity: Employee → Department →
/// OrganizationDomain, plus Discipline; manager resolution) and proof that the IOrganizationResolver facade is equivalent.
/// Expectations are literal values so they stay valid when callers are moved behind the facade.
/// </summary>
public class OrganizationResolverFacadeTests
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

    // ------------------------------------------------------------------ characterization: Work Order governance identity

    [Fact]
    public async Task Characterization_EmployeeDomainAndDiscipline_CurrentBehavior()
    {
        var w = await NewWorld();
        w.Db.Employees.AddRange(Emp(1, w.MaintDept, 5), Emp(2, w.ChildDept, 6), Emp(3, w.OrphanDept, 7), Emp(4, w.EngDept, 8));
        await w.Db.SaveChangesAsync();
        var facade = new OrganizationResolver(w.Db);

        // literal expectations (current behavior)
        foreach (var (id, domain, disc) in new[] { (1, "Maintenance", 5), (2, "Maintenance", 6), (3, (string?)null, 7), (4, "Engineering", 8) })
        {
            Assert.Equal((domain, (int?)disc), await WorkOrderWorkflow.ResolveEmployeeAsync(w.Db, id));      // existing static path
            Assert.Equal((domain, (int?)disc), await facade.GetDomainAndDisciplineAsync(id));                  // facade equivalence
        }
        Assert.Equal(((string?)null, (int?)null), await WorkOrderWorkflow.ResolveEmployeeAsync(w.Db, 999));
        Assert.Equal(((string?)null, (int?)null), await facade.GetDomainAndDisciplineAsync(999));
        Assert.Equal(((string?)null, (int?)null), await WorkOrderWorkflow.ResolveEmployeeAsync(w.Db, null));
        Assert.Equal(((string?)null, (int?)null), await facade.GetDomainAndDisciplineAsync(null));
        Assert.Equal("Maintenance", await facade.ResolveDomainAsync(w.ChildDept));       // inherited from parent department
        Assert.Null(await facade.ResolveDomainAsync(w.OrphanDept));
    }

    [Fact]
    public async Task Characterization_ManagerResolution_FacadeEqualsChain()
    {
        var w = await NewWorld();
        w.Db.Employees.AddRange(Emp(1, w.MaintDept), Emp(2, w.MaintDept), Emp(3, w.MaintDept));
        await w.Db.SaveChangesAsync();
        await OrgSeed.ChainAsync(w.Db, 1, 2, 3);
        var facade = new OrganizationResolver(w.Db);

        var direct = await facade.ResolveManagerAsync(1);
        Assert.True(direct.Resolved); Assert.Equal(new[] { 2 }, direct.HolderEmployeeIds);
        Assert.Equal(new[] { 3 }, (await facade.ResolveManagerAsync(1, 2)).HolderEmployeeIds);
        Assert.True((await facade.ResolveManagerAsync(2, 2)).NoSuperior);                          // direct manager is root -> valid, no superior
        Assert.Equal(OrganizationIssueCodes.RootPosition, (await facade.ResolveManagerAsync(3)).IssueCode);
        var viaChain = await OrganizationManagerChain.WalkAsync(w.Db, 1, 1, DateTime.Now);
        Assert.Equal(viaChain.HolderEmployeeIds, direct.HolderEmployeeIds); Assert.Equal(viaChain.Path, direct.Path);
    }

    // ------------------------------------------------------------------ facade context

    [Fact]
    public async Task Context_UsesOnlyActivePrimaryAssignment_AndNeverGuessesWhenAmbiguous()
    {
        var w = await NewWorld();
        w.Db.Employees.AddRange(Emp(1, w.MaintDept), Emp(2, w.MaintDept, active: false));
        await w.Db.SaveChangesAsync();
        var ps = await OrgSeed.ChainAsync(w.Db, 1);
        var facade = new OrganizationResolver(w.Db);

        var ctx = await facade.GetContextAsync(1);
        Assert.True(ctx.Exists); Assert.Equal(ps[0], ctx.PrimaryPositionId); Assert.Equal("Maintenance", ctx.OrganizationDomain); Assert.Equal(5, ctx.DisciplineId);

        var extra = new Position { Title = "extra", IsActive = true }; w.Db.Positions.Add(extra); await w.Db.SaveChangesAsync();
        w.Db.EmployeeAssignments.Add(new EmployeeAssignment { PositionId = extra.PositionId, EmployeeId = 1, IsActive = true, IsPrimary = true, StartDate = DateTime.Now.AddDays(-1) });
        await w.Db.SaveChangesAsync();
        Assert.Null((await facade.GetContextAsync(1)).PrimaryPositionId);                          // two primaries: ambiguous -> none chosen
        Assert.False((await facade.GetContextAsync(404)).Exists);
        Assert.False((await facade.GetContextAsync(2)).IsActive);
    }

    [Fact]
    public async Task PositionHolders_ExcludeInactiveEmployeesAndOutOfRangeAssignments()
    {
        var w = await NewWorld();
        w.Db.Employees.AddRange(Emp(1, w.MaintDept), Emp(2, w.MaintDept, active: false), Emp(3, w.MaintDept));
        await w.Db.SaveChangesAsync();
        var p = new Position { Title = "p", IsActive = true }; w.Db.Positions.Add(p); await w.Db.SaveChangesAsync();
        // (IsPrimary=false on all: InMemory has no unique index; the SQL index is covered elsewhere)
        w.Db.EmployeeAssignments.AddRange(
            new EmployeeAssignment { PositionId = p.PositionId, EmployeeId = 1, IsActive = true, IsPrimary = false, StartDate = DateTime.Now.AddDays(-5) },
            new EmployeeAssignment { PositionId = p.PositionId, EmployeeId = 2, IsActive = true, IsPrimary = false, StartDate = DateTime.Now.AddDays(-5) },
            new EmployeeAssignment { PositionId = p.PositionId, EmployeeId = 3, IsActive = true, IsPrimary = false, StartDate = DateTime.Now.AddDays(5) });
        await w.Db.SaveChangesAsync();
        Assert.Equal(new[] { 1 }, await new OrganizationResolver(w.Db).GetPositionHoldersAsync(p.PositionId));
    }
}
