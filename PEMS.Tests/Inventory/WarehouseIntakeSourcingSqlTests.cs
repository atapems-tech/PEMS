using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Warehouse;

namespace PEMS.Tests.Inventory;

/// <summary>
/// SCRUM-588 (audit WH-01): two storekeepers source the same work-order line at the same time on a real SQL Server (an isolated database, the same pattern as
/// StoreRequisitionReservationConcurrencyTests). Each one's early check sees the whole demand; the coverage is read again under the work order's lock, so only one
/// requisition is written and the total never exceeds the demand.
/// </summary>
public class WarehouseIntakeSourcingSqlTests
{
    private const string IsolatedDbName = "PEMSDB_ConcurrencyTest";

    private sealed class Allow : IPermissionService
    {
        public Task<List<RolePermissionDto>> GetMatrixAsync() => Task.FromResult(new List<RolePermissionDto>());
        public Task SetPermissionsAsync(string roleName, IEnumerable<ModulePermissionInput> permissions) => Task.CompletedTask;
        public Task<bool> HasPermissionAsync(IEnumerable<string> userRoles, string moduleName, string action) => Task.FromResult(true);
        public Task SeedDefaultsAsync() => Task.CompletedTask;
    }

    private sealed class Numbers(string tag) : INumberingService
    {
        private static int _n;
        public Task<string> GetNextNumberAsync(string documentType, string? scopeKey = null) => Task.FromResult($"WHI-{tag}-{Interlocked.Increment(ref _n)}");
    }

    private static PEMSDbContext Open() => new(new DbContextOptionsBuilder<PEMSDbContext>()
        .UseSqlServer(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(PemsDbContextFactory.ConnectionString) { InitialCatalog = IsolatedDbName }.ConnectionString, o => o.EnableRetryOnFailure()).Options);

    [Fact]
    public async Task Two_concurrent_sourcings_of_the_same_line_write_one_requisition_and_never_exceed_the_demand()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        int woId, lineId, whId, whId2, empId;

        await using (var seed = PemsDbContextFactory.CreateIsolatedSqlServerOrThrow(IsolatedDbName))
        {
            var dept = new Department { Name = "WI-" + tag, Code = tag, IsActive = true };
            var disc = new Discipline { Name = "WI-" + tag, Code = tag[..6], IsActive = true };
            var project = new Project { ProjectCode = "WI" + tag, ProjectName = "Intake " + tag };
            seed.AddRange(dept, disc, project);
            await seed.SaveChangesAsync();
            var emp = new Employee { FirstName = "WI", LastName = tag, DepartmentId = dept.DepartmentId, DisciplineId = disc.DisciplineId, IsActive = true };
            var equipment = new Equipment { TagNumber = "WI-" + tag, Name = "Pump " + tag, DisciplineId = disc.DisciplineId, ProjectId = project.ProjectId, IsActive = true };
            var wh = new Warehouse { Code = "W" + tag, Name = "WI " + tag, IsActive = true };
            var wh2 = new Warehouse { Code = "V" + tag, Name = "WI site " + tag, IsActive = true };
            var item = new MaterialItem { MaterialCode = "M" + tag, Description = "wi item " + tag, IsActive = true };
            seed.AddRange(emp, equipment, wh, wh2, item);
            await seed.SaveChangesAsync();
            var wo = new WorkOrder { EquipmentId = equipment.EquipmentId, WorkOrderNumber = "WO-WI-" + tag, WorkOrderType = "Corrective", Priority = "Low", Status = "Assigned", IsActive = true };
            seed.WorkOrders.Add(wo);
            await seed.SaveChangesAsync();
            var line = new WorkOrderMaterial { WorkOrderId = wo.WorkOrderId, MaterialItemId = item.MaterialItemId, RequiredQuantity = 8 };
            seed.WorkOrderMaterials.Add(line);
            await seed.SaveChangesAsync();
            woId = wo.WorkOrderId; lineId = line.WorkOrderMaterialId; whId = wh.WarehouseId; whId2 = wh2.WarehouseId; empId = emp.EmployeeId;
        }

        var actor = new WarehouseIntakeActor(empId, new[] { "WH.Storekeeper" }, "keeper");
        await using var c1 = Open();
        await using var c2 = Open();
        var s1 = new WarehouseIntakeService(c1, new FakeWorkflowRuntime(), new Numbers(tag), new Allow());
        var s2 = new WarehouseIntakeService(c2, new FakeWorkflowRuntime(), new Numbers(tag), new Allow());

        var results = await Task.WhenAll(
            Task.Run(() => s1.SourceAsync(woId, whId, new Dictionary<int, decimal> { [lineId] = 5 }, actor)),
            Task.Run(() => s2.SourceAsync(woId, whId2, new Dictionary<int, decimal> { [lineId] = 5 }, actor)));

        Assert.Equal(1, results.Count(r => r.Success));                                   // 5 + 5 > 8
        Assert.Equal("Whi_Err_Quantity", results.Single(r => !r.Success).Error);

        await using var verify = Open();
        Assert.Equal(1, await verify.StoreRequisitions.CountAsync(r => r.WorkOrderId == woId));
        Assert.Equal(5m, await verify.StoreRequisitionLines.Where(l => l.WorkOrderMaterialId == lineId).SumAsync(l => l.RequestedQuantity));
    }
}
