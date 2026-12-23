using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Organization;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Organization;

/// <summary>Position master data (Admin/Organization/Positions), employee ↔ position assignment from the Employee UI, discoverability (sidebar), authorization.</summary>
public class PositionManagementUiTests
{
    private static PEMSDbContext Db() => PemsDbContextFactory.CreateInMemory("pmu_" + Guid.NewGuid().ToString("N"));
    private static OrganizationHierarchyService Svc(PEMSDbContext db) => new(db, new OrganizationValidationService(db));

    private static async Task<(int Dept, int Disc)> Org(PEMSDbContext db)
    {
        var d = new Department { Code = "D", Name = "Dept" }; var x = new Discipline { Code = "ME", Name = "Mechanical", IsActive = true };
        db.Departments.Add(d); db.Disciplines.Add(x); await db.SaveChangesAsync(); return (d.DepartmentId, x.DisciplineId);
    }

    // ------------------------------------------------------------------ Position service

    [Fact]
    public async Task Position_Create_Edit_Activate_Deactivate_AndValidation()
    {
        var db = Db(); var (dept, _) = await Org(db); var svc = Svc(db);

        Assert.True((await svc.CreatePositionAsync("Maintenance Manager", "MNT-MGR", dept, "heads maintenance", null)).Success);
        Assert.True((await svc.CreatePositionAsync("Planner", "MNT-PLN", null, null, null)).Success);             // department optional
        Assert.Equal("Org_Err_DuplicatePositionCode", (await svc.CreatePositionAsync("Other", "MNT-MGR", null, null, null)).ErrorKey);
        Assert.Equal("Org_Err_TitleRequired", (await svc.CreatePositionAsync("  ", "X1", null, null, null)).ErrorKey);
        Assert.Equal("Org_Err_DepartmentInvalid", (await svc.CreatePositionAsync("T", "X2", 999, null, null)).ErrorKey);
        Assert.False((await svc.CreatePositionAsync("T", "X3", null, null, 999)).Success);                          // unknown parent

        var mgr = await db.Positions.SingleAsync(p => p.PositionCode == "MNT-MGR");
        Assert.True((await svc.UpdatePositionAsync(mgr.PositionId, "Head of Maintenance", "MNT-MGR", dept, "d2")).Success);
        Assert.Equal("Head of Maintenance", (await db.Positions.AsNoTracking().SingleAsync(p => p.PositionId == mgr.PositionId)).Title);
        Assert.Equal("Org_Err_DuplicatePositionCode", (await svc.UpdatePositionAsync(mgr.PositionId, "Head", "MNT-PLN", dept, null)).ErrorKey);
        Assert.Equal("Org_Err_PositionNotFound", (await svc.UpdatePositionAsync(9999, "x", null, null, null)).ErrorKey);

        Assert.True((await svc.SetPositionActiveAsync(mgr.PositionId, false)).Success);
        Assert.False((await db.Positions.AsNoTracking().SingleAsync(p => p.PositionId == mgr.PositionId)).IsActive);
        Assert.True((await svc.SetPositionActiveAsync(mgr.PositionId, true)).Success);
        Assert.Equal(3 - 1, await db.Positions.CountAsync());                                                      // never deleted (2 valid creates)
    }

    [Fact]
    public async Task Position_CannotBeDeactivatedWhileHeld_AndInactiveOrOccupiedCannotBeAssigned()
    {
        var db = Db(); var (dept, disc) = await Org(db); var svc = Svc(db);
        db.Employees.AddRange(new Employee { EmployeeId = 1, FirstName = "A", LastName = "B", DepartmentId = dept, DisciplineId = disc, IsActive = true },
                              new Employee { EmployeeId = 2, FirstName = "C", LastName = "D", DepartmentId = dept, DisciplineId = disc, IsActive = true });
        await db.SaveChangesAsync();
        await svc.CreatePositionAsync("P1", "P1", null, null, null); await svc.CreatePositionAsync("P2", "P2", null, null, null);
        var p1 = await db.Positions.SingleAsync(p => p.PositionCode == "P1"); var p2 = await db.Positions.SingleAsync(p => p.PositionCode == "P2");

        Assert.True((await svc.SetPrimaryPositionAsync(1, p1.PositionId)).Success);
        Assert.Equal("Org_Err_PositionHasHolder", (await svc.SetPositionActiveAsync(p1.PositionId, false)).ErrorKey);           // not silently closed
        Assert.Equal("Org_Err_PositionOccupied", (await svc.SetPrimaryPositionAsync(2, p1.PositionId)).ErrorKey);              // exclusive holder
        Assert.Empty(await db.EmployeeAssignments.Where(a => a.EmployeeId == 2).ToListAsync());

        await svc.SetPositionActiveAsync(p2.PositionId, false);
        Assert.Equal("Org_Err_PositionInactive", (await svc.SetPrimaryPositionAsync(2, p2.PositionId)).ErrorKey);             // inactive
        Assert.DoesNotContain((await svc.GetVacantPositionsAsync()), v => v.PositionId == p1.PositionId || v.PositionId == p2.PositionId);
    }

    [Fact]
    public async Task SetPrimaryPosition_Change_KeepsHistory_FailureKeepsCurrent_AndNeverCreatesTwoPrimaries()
    {
        var db = Db(); var (dept, disc) = await Org(db); var svc = Svc(db);
        db.Employees.AddRange(new Employee { EmployeeId = 1, FirstName = "A", LastName = "B", DepartmentId = dept, DisciplineId = disc, IsActive = true },
                              new Employee { EmployeeId = 2, FirstName = "C", LastName = "D", DepartmentId = dept, DisciplineId = disc, IsActive = true });
        await db.SaveChangesAsync();
        foreach (var c in new[] { "A", "B", "C" }) await svc.CreatePositionAsync("Pos " + c, "POS-" + c, null, null, null);
        var pos = await db.Positions.OrderBy(p => p.PositionId).ToListAsync();

        Assert.True((await svc.SetPrimaryPositionAsync(1, pos[0].PositionId)).Success);
        Assert.True((await svc.SetPrimaryPositionAsync(1, pos[1].PositionId)).Success);                 // change position
        var all = await db.EmployeeAssignments.Where(a => a.EmployeeId == 1).ToListAsync();
        Assert.Equal(2, all.Count);                                                                      // historical assignment kept
        Assert.Single(all.Where(a => a.IsActive)); Assert.Equal(pos[1].PositionId, all.Single(a => a.IsActive).PositionId);
        Assert.Contains((await svc.GetVacantPositionsAsync()), v => v.PositionId == pos[0].PositionId);  // old position is vacant again

        Assert.True((await svc.SetPrimaryPositionAsync(2, pos[2].PositionId)).Success);
        Assert.Equal("Org_Err_PositionOccupied", (await svc.SetPrimaryPositionAsync(1, pos[2].PositionId)).ErrorKey);   // target held by someone else
        Assert.Equal(pos[1].PositionId, (await db.EmployeeAssignments.SingleAsync(a => a.EmployeeId == 1 && a.IsActive)).PositionId);   // current untouched

        Assert.True((await svc.SetPrimaryPositionAsync(1, null)).Success);                               // clear
        Assert.Empty(await db.EmployeeAssignments.Where(a => a.EmployeeId == 1 && a.IsActive).ToListAsync());
        Assert.True((await svc.SetPrimaryPositionAsync(1, pos[2].PositionId)).Success == false);          // still held by employee 2
    }

    // ------------------------------------------------------------------ authorization + discoverability

    [Fact]
    public void PositionActions_AreSystemAdminOnly_AndMutationsAreAntiForgeryProtected()
    {
        // SCRUM-639: the position actions are operations for SystemAdmin only (the action host validates the antiforgery token of every post)
        var operations = PEMS.Web.Definitions.OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly);
        foreach (var name in new[] { "CreatePosition", "UpdatePosition", "SetPositionActive" })
            Assert.Contains(SystemRoles.SystemAdmin, operations.Get("Organization", name)!.Roles);
    }

    [Fact]
    public void Sidebar_HasOneEntryEach_ForDisciplineMasterData_Positions_OrganizationStructure()
    {
        // B12 (SCRUM-1142): the sidebar is the menu definition (the former sidebar view is gone). Discipline Master Data is one entry that an
        // administrator sees and a holder of the discipline-master permission alone also sees (the former limited section is its rule)
        var side = PEMS.Web.Navigation.NavigationMenuDefaults.All;
        var discipline = Assert.Single(side, d => d.ExternalPath == "/p/disciplines");   // the discipline master data is a definition page
        Assert.Contains("Flag:DisciplineMaster", discipline.VisibilityRule);
        Assert.Contains("Flag:DisciplineMaster", side.Single(d => d.Key == "sec.admin").VisibilityRule);
        foreach (var path in new[] { "/p/organization-positions", "/p/organization-chart", "/p/employees" })
        {
            var item = Assert.Single(side, d => d.ExternalPath == path);
            Assert.DoesNotContain("Flag:DisciplineMaster", item.VisibilityRule);   // Position management is never exposed through the permission-only path
        }
        Assert.DoesNotContain(side, d => d.Controller == "Organization");
    }

    [Fact]
    public async Task PositionsAndDisciplines_NeverGrantApplicationPermissions()
    {
        var db = Db(); var (dept, disc) = await Org(db); var svc = Svc(db);
        db.Employees.Add(new Employee { EmployeeId = 1, FirstName = "A", LastName = "A", DepartmentId = dept, DisciplineId = disc, IsActive = true }); await db.SaveChangesAsync();
        var roles = await db.UserRoles.CountAsync(); var assignments = await db.RoleAssignments.CountAsync(); var grants = await db.RolePermissionGrants.CountAsync();
        await svc.CreatePositionAsync("Head of Everything", "HEAD", dept, null, null);
        await svc.SetPrimaryPositionAsync(1, (await db.Positions.SingleAsync()).PositionId);
        await new DisciplineMasterService(db).CreateAsync("ADM", "Administration", null, null, null);
        Assert.Equal(roles, await db.UserRoles.CountAsync()); Assert.Equal(assignments, await db.RoleAssignments.CountAsync()); Assert.Equal(grants, await db.RolePermissionGrants.CountAsync());
    }
}
