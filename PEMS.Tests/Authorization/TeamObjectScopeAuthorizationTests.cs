using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Web.Functions.Organization;
using PEMS.Tests.TestSupport;
using PEMS.Web.Services;

namespace PEMS.Tests.Authorization;

/// <summary>
/// طبق «PEMS — P1 Object-Level Authorization &amp; Data Scope Hardening»: داشتن Team.Edit به‌تنهایی
/// نباید یعنی «هر Team ای قابل‌ویرایش است». این تست‌ها ثابت می‌کنند که Discipline-Scope واقعاً
/// اعمال می‌شود - نه فقط Module Permission - و اینکه SystemAdmin/EngineeringManager (که در تمام
/// PEMS اختیار چند-دیسیپلینه دارند) از این محدودیت معاف‌اند.
/// </summary>
public class TeamObjectScopeAuthorizationTests
{
    private const int MechDisciplineId = 1;
    private const int ElecDisciplineId = 2;

    private class Fixture
    {
        public PEMSDbContext Ctx = null!;
        public IPermissionService Permissions = null!;
        public int MechTeamId;
        public int ElecTeamId;
        public int MechEmployeeId;
        public int ElecEmployeeId;
        public int MechRoleId;
    }

    private static async Task<Fixture> BuildAsync(string dbName)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"TeamScope_{dbName}");

        foreach (var roleName in SystemRoles.All)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });

        ctx.Disciplines.Add(new Discipline { DisciplineId = MechDisciplineId, Code = "MECH", Name = "Mechanical" });
        ctx.Disciplines.Add(new Discipline { DisciplineId = ElecDisciplineId, Code = "ELEC", Name = "Electrical" });

        ctx.MaintenanceGroups.Add(new MaintenanceGroup { MaintenanceGroupId = 1, Code = "MG1", Name = "Mech Group", DisciplineId = MechDisciplineId, IsActive = true });
        ctx.MaintenanceGroups.Add(new MaintenanceGroup { MaintenanceGroupId = 2, Code = "MG2", Name = "Elec Group", DisciplineId = ElecDisciplineId, IsActive = true });

        ctx.Teams.Add(new Team { TeamId = 100, Code = "T-MECH", Name = "Mech Team", MaintenanceGroupId = 1, IsActive = true });
        ctx.Teams.Add(new Team { TeamId = 200, Code = "T-ELEC", Name = "Elec Team", MaintenanceGroupId = 2, IsActive = true });

        ctx.Employees.Add(new Employee { EmployeeId = 10, FirstName = "Mech", LastName = "Tech", DepartmentId = 1, DisciplineId = MechDisciplineId, IsActive = true });
        ctx.Employees.Add(new Employee { EmployeeId = 20, FirstName = "Elec", LastName = "Tech", DepartmentId = 1, DisciplineId = ElecDisciplineId, IsActive = true });

        ctx.MaintenanceRoles.Add(new MaintenanceRole { MaintenanceRoleId = 1, Name = "Technician", IsActive = true });

        await ctx.SaveChangesAsync();

        var accessControl = new AccessControlService(ctx);
        var permissionService = new PermissionService(ctx, accessControl);
        await permissionService.SeedDefaultsAsync();

        var services = new ServiceCollection();
        services.AddSingleton(ctx);
        await AccessControlSeeder.SeedFromLegacyAsync(services.BuildServiceProvider());

        return new Fixture
        {
            Ctx = ctx,
            Permissions = permissionService,
            MechTeamId = 100,
            ElecTeamId = 200,
            MechEmployeeId = 10,
            ElecEmployeeId = 20,
            MechRoleId = 1
        };
    }

    private static (TeamFunctions Controller, List<string> Roles, string UserName) CreateController(Fixture f, string role, int? employeeId, int nextUserId)
    {
        var appUser = new ApplicationUser { Id = nextUserId, UserName = $"user{nextUserId}", EmployeeId = employeeId };
        f.Ctx.Users.Add(appUser);
        f.Ctx.SaveChanges();

        var currentUser = new FakeCurrentUserService { UserId = appUser.Id, Roles = new List<string> { role } };
        var controller = new TeamFunctions(f.Ctx, new OrganizationStructureService(f.Ctx));
        return (controller, new List<string> { role }, appUser.UserName!);
    }

    // SCRUM-1250: the member writes (add, remove, move) are steps over the model organization.team-member; their discipline scope is the gate `scope` of the models
    // organization.team and organization.employee, covered by OrganizationTeamMemberShippedTests.

    // ================= CreateTeam scope (consistency extension) =================

    [Fact]
    public async Task CreateTeam_UnderOutOfScopeMaintenanceGroup_Denied_NoMutation()
    {
        var f = await BuildAsync(nameof(CreateTeam_UnderOutOfScopeMaintenanceGroup_Denied_NoMutation));
        var (controller, roles, userName) = CreateController(f, SystemRoles.MaintenanceEngineer, f.MechEmployeeId, 1);

        // MaintenanceGroupId=2 متعلق به Discipline برق است - کاربر مکانیک است
        var result = await controller.CreateTeamAsync(roles, userName, "NEW-T", "New Team", 2, null, null);

        Assert.False(result.Success); Assert.Equal("You may not do this.", result.Error);
        Assert.DoesNotContain(f.Ctx.Teams, x => x.Code == "NEW-T");
    }

    [Fact]
    public async Task CreateTeam_UnderInScopeMaintenanceGroup_Allowed()
    {
        var f = await BuildAsync(nameof(CreateTeam_UnderInScopeMaintenanceGroup_Allowed));
        var (controller, roles, userName) = CreateController(f, SystemRoles.MaintenanceEngineer, f.MechEmployeeId, 1);

        var result = await controller.CreateTeamAsync(roles, userName, "NEW-T", "New Team", 1, null, null);

        Assert.True(result.Success);
        Assert.Contains(f.Ctx.Teams, x => x.Code == "NEW-T");
    }
}
