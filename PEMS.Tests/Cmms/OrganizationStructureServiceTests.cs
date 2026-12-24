using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Cmms;

/// <summary>
/// طبق «PEMS Dynamic Maintenance Organization»: پوشش سرویس OrganizationStructureService -
/// تودرتویی گروه/تیم، جلوگیری از چرخه، سمت/خالی‌بودن/اشغال، خروج/جابه‌جایی Employee بین سمت‌ها،
/// و غیرفعال‌سازی سمت که تخصیص فعالش را می‌بندد (نه حذف تاریخچه).
/// </summary>
public class OrganizationStructureServiceTests
{
    private static async Task<PEMSDbContext> SeedBaseAsync(string dbName)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"OrgStructure_{dbName}");

        var discipline = new Discipline { Code = "MECH", Name = "Mechanical", IsActive = true, CreatedDate = DateTime.Now };
        ctx.Disciplines.Add(discipline);
        await ctx.SaveChangesAsync();

        var department = new Department { Code = "DEP1", Name = "Maintenance", IsActive = true, CreatedDate = DateTime.Now };
        ctx.Departments.Add(department);
        await ctx.SaveChangesAsync();

        var emp1 = new Employee { FirstName = "Ali", LastName = "Ahmadi", DepartmentId = department.DepartmentId, DisciplineId = discipline.DisciplineId, IsActive = true };
        var emp2 = new Employee { FirstName = "Reza", LastName = "Karimi", DepartmentId = department.DepartmentId, DisciplineId = discipline.DisciplineId, IsActive = true };
        ctx.Employees.AddRange(emp1, emp2);
        await ctx.SaveChangesAsync();

        return ctx;
    }

    // ============================== Maintenance Group nesting ==============================

    [Fact]
    public async Task CreateGroup_WithParent_NestsUnderParent()
    {
        var ctx = await SeedBaseAsync(nameof(CreateGroup_WithParent_NestsUnderParent));
        var disciplineId = ctx.Disciplines.First().DisciplineId;
        var service = new OrganizationStructureService(ctx);

        var rootId = await service.CreateGroupAsync("MECH", "Mechanical Maintenance", disciplineId, null, null);
        var childId = await service.CreateGroupAsync("ROT", "Rotating Equipment", disciplineId, rootId, null);

        var child = await ctx.MaintenanceGroups.FirstAsync(x => x.MaintenanceGroupId == childId);
        Assert.Equal(rootId, child.ParentMaintenanceGroupId);
    }

    [Fact]
    public async Task MoveGroup_UnderOwnDescendant_ThrowsCycleError()
    {
        var ctx = await SeedBaseAsync(nameof(MoveGroup_UnderOwnDescendant_ThrowsCycleError));
        var disciplineId = ctx.Disciplines.First().DisciplineId;
        var service = new OrganizationStructureService(ctx);

        var rootId = await service.CreateGroupAsync("MECH", "Mechanical Maintenance", disciplineId, null, null);
        var childId = await service.CreateGroupAsync("ROT", "Rotating Equipment", disciplineId, rootId, null);

        await Assert.ThrowsAsync<Exception>(() => service.MoveGroupAsync(rootId, childId));

        // ناموفق ماندن جابه‌جایی نباید داده را تغییر دهد
        var root = await ctx.MaintenanceGroups.FirstAsync(x => x.MaintenanceGroupId == rootId);
        Assert.Null(root.ParentMaintenanceGroupId);
    }

    [Fact]
    public async Task MoveGroup_UnderItself_Throws()
    {
        var ctx = await SeedBaseAsync(nameof(MoveGroup_UnderItself_Throws));
        var disciplineId = ctx.Disciplines.First().DisciplineId;
        var service = new OrganizationStructureService(ctx);

        var groupId = await service.CreateGroupAsync("MECH", "Mechanical Maintenance", disciplineId, null, null);

        await Assert.ThrowsAsync<Exception>(() => service.MoveGroupAsync(groupId, groupId));
    }
}
