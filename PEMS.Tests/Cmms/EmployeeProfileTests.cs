using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Cmms;

/// <summary>چهار فیلد افزایشی پروفایل کارمند به‌درستی ذخیره و بازیابی می‌شوند و برای کارمند قبلی NULL می‌مانند.</summary>
public class EmployeeProfileTests
{
    private static PEMS.Persistence.Context.PEMSDbContext CreateContext(string dbName) =>
        PemsDbContextFactory.CreateInMemory($"EmployeeProfile_{dbName}");

    private static async Task<(Department dept, Discipline disc)> SeedOrgAsync(PEMS.Persistence.Context.PEMSDbContext ctx)
    {
        var dept = new Department { Code = "ENG", Name = "Engineering" };
        var disc = new Discipline { Code = "MECH", Name = "Mechanical" };
        ctx.Departments.Add(dept);
        ctx.Disciplines.Add(disc);
        await ctx.SaveChangesAsync();
        return (dept, disc);
    }

    [Fact]
    public async Task NewProfileFields_PersistAndReload_WithRealValues()
    {
        var ctx = CreateContext(nameof(NewProfileFields_PersistAndReload_WithRealValues));
        var (dept, disc) = await SeedOrgAsync(ctx);

        var employee = new Employee
        {
            FirstName = "Marcus",
            LastName = "Thorne",
            DepartmentId = dept.DepartmentId,
            DisciplineId = disc.DisciplineId,
            HireDate = new DateTime(2018, 10, 12),
            Location = "Site A - Main Hub",
            Shift = "Day Shift (08:00 - 16:00)",
            HomeAddress = "123 Industrial Rd, Suite 400, Springfield, IL"
        };
        ctx.Employees.Add(employee);
        await ctx.SaveChangesAsync();

        var reloaded = await CreateContext(nameof(NewProfileFields_PersistAndReload_WithRealValues))
            .Employees.AsNoTracking().FirstAsync(x => x.EmployeeId == employee.EmployeeId);

        Assert.Equal(new DateTime(2018, 10, 12), reloaded.HireDate);
        Assert.Equal("Site A - Main Hub", reloaded.Location);
        Assert.Equal("Day Shift (08:00 - 16:00)", reloaded.Shift);
        Assert.Equal("123 Industrial Rd, Suite 400, Springfield, IL", reloaded.HomeAddress);
    }

    [Fact]
    public async Task NewProfileFields_DefaultToNull_ForExistingEmployeeShape()
    {
        // طبق رول ۸.۳ سند: فیلدهای افزایشی باید داده‌ی قبلی را نشکنند - کارمندی که با این
        // فیلدها ساخته نشده باید NULL برگرداند، نه یک مقدار جعلی
        var ctx = CreateContext(nameof(NewProfileFields_DefaultToNull_ForExistingEmployeeShape));
        var (dept, disc) = await SeedOrgAsync(ctx);

        var employee = new Employee
        {
            FirstName = "Sarah",
            LastName = "Jenkins",
            DepartmentId = dept.DepartmentId,
            DisciplineId = disc.DisciplineId
        };
        ctx.Employees.Add(employee);
        await ctx.SaveChangesAsync();

        var reloaded = await ctx.Employees.AsNoTracking().FirstAsync(x => x.EmployeeId == employee.EmployeeId);

        Assert.Null(reloaded.HireDate);
        Assert.Null(reloaded.Location);
        Assert.Null(reloaded.Shift);
        Assert.Null(reloaded.HomeAddress);
    }
}
