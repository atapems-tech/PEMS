using PEMS.Domain.Entities;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Assets;
using PEMS.Web.Functions.Reliability;

namespace PEMS.Tests.Cmms;

/// <summary>
/// Digital Equipment Passport → Maintenance History باید بر پایه‌ی Work Request باشد (نه Work Order).
/// Work Order فقط به‌عنوان بخش جداگانه‌ی فقط‌خواندنی می‌آید.
/// </summary>
public class EquipmentPassportWorkRequestTests
{
    [Fact]
    public async Task The_head_counts_work_requests_and_work_orders_separately()
    {
        var ctx = PemsDbContextFactory.CreateInMemory(nameof(The_head_counts_work_requests_and_work_orders_separately));
        ctx.Projects.Add(new Project { ProjectId = 1, ProjectCode = "TP", ProjectName = "P" });
        ctx.Disciplines.Add(new Discipline { DisciplineId = 1, Code = "MECH", Name = "Mechanical" });
        ctx.Employees.Add(new Employee { EmployeeId = 1, FirstName = "A", LastName = "B" });
        ctx.Equipments.AddRange(
            new Equipment { EquipmentId = 1, TagNumber = "P-101", Name = "Pump", EquipmentType = "Pump", ProjectId = 1, DisciplineId = 1 },
            new Equipment { EquipmentId = 2, TagNumber = "P-102", Name = "Other", EquipmentType = "Pump", ProjectId = 1, DisciplineId = 1 });
        ctx.WorkRequests.AddRange(
            new WorkRequest { WorkRequestId = 1, RequestNumber = "WR-1", Title = "Mine", EquipmentId = 1, RequestedById = 1 },
            new WorkRequest { WorkRequestId = 2, RequestNumber = "WR-2", Title = "Other equipment", EquipmentId = 2, RequestedById = 1 },
            new WorkRequest { WorkRequestId = 3, RequestNumber = "WR-3", Title = "Inactive", EquipmentId = 1, RequestedById = 1, IsActive = false });
        ctx.WorkOrders.Add(new WorkOrder { WorkOrderId = 1, WorkOrderNumber = "WO-1", EquipmentId = 1, Status = "Open" });
        await ctx.SaveChangesAsync();

        var svc = new EquipmentService(ctx, new FunctionalLocationService(ctx));
        var passport = await svc.GetPassportAsync(1);

        Assert.NotNull(passport);
        Assert.Equal(1, passport!.Equipment.WorkRequestsCount);
        Assert.Equal(1, passport.Equipment.WorkOrdersCount);
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;
}
