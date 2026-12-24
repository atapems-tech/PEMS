using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Workflow;
using PEMS.Tests.TestSupport;
using PEMS.WorkflowPlatform.Interfaces;
using PEMS.WorkflowPlatform.Services;

namespace PEMS.Tests.Cmms;

/// <summary>
/// Two requests that start the discipline review of one work order at the same moment, on a real SQL Server (a temporary database PEMS_CONC_*, dropped at the end): the index of the database alone lets one of
/// them through. Both wait for each other right before their first save, the worst case. SCRUM-1350: the steps of the lifecycle are the flow of the model now, their lock and history are the engine's own tests.
/// </summary>
public class WorkOrderConcurrencyGateTests : IAsyncLifetime
{
    private readonly string _dbName = "PEMS_CONC_" + Guid.NewGuid().ToString("N")[..12];
    private string _connection = "";
    private int _equipment;

    private sealed class BarrierInterceptor : SaveChangesInterceptor
    {
        private readonly Barrier _barrier;
        private int _armed = 1;
        public BarrierInterceptor(Barrier barrier) { _barrier = barrier; }
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
                if (!_barrier.SignalAndWait(TimeSpan.FromSeconds(30)))
                    throw new TimeoutException("Race barrier timed out: the two operations did not reach the critical point together.");
            return base.SavingChangesAsync(eventData, result, ct);
        }
    }

    private DbContextOptions<PEMSDbContext> Options(IInterceptor? interceptor = null)
    {
        var b = new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer(_connection);
        if (interceptor != null) b.AddInterceptors(interceptor);
        return b.Options;
    }

    public async Task InitializeAsync()
    {
        try { await InitializeCoreAsync(); }
        catch { await DisposeAsync(); throw; }
    }

    private async Task InitializeCoreAsync()
    {
        var csb = new SqlConnectionStringBuilder(PemsDbContextFactory.ConnectionString) { InitialCatalog = _dbName };
        _connection = csb.ConnectionString;
        await using var ctx = new PEMSDbContext(Options());
        await ctx.Database.MigrateAsync();

        ctx.Disciplines.Add(new Discipline { Name = "Mechanical", Code = "MECH", IsActive = true });
        ctx.Projects.Add(new Project { ProjectCode = "CONC", ProjectName = "Concurrency" });
        await ctx.SaveChangesAsync();
        var disc = await ctx.Disciplines.FirstAsync(); var prj = await ctx.Projects.FirstAsync();
        ctx.Equipments.Add(new Equipment { TagNumber = "CONC-101", Name = "Pump", DisciplineId = disc.DisciplineId, ProjectId = prj.ProjectId, IsActive = true });
        await ctx.SaveChangesAsync();
        _equipment = (await ctx.Equipments.FirstAsync()).EquipmentId;
        var services = new ServiceCollection().AddSingleton(ctx).BuildServiceProvider();
        await ShippedFlows.ShipAsync(services, ShippedFlows.WorkOrderReview);
        await PEMS.Persistence.Seed.WorkflowBindingBackfillSeeder.SeedAsync(services);   // as the start does: the index counts the runs of a binding
    }

    public async Task DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        var master = new SqlConnectionStringBuilder(_connection) { InitialCatalog = "master" }.ConnectionString;
        await using var c = new SqlConnection(master);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = $"IF DB_ID('{_dbName}') IS NOT NULL BEGIN ALTER DATABASE [{_dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_dbName}]; END";
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Database_index_alone_prevents_a_second_running_review_of_the_same_work_order()
    {
        const string ReviewType = "WorkOrderMultiDisciplineReview";
        for (var i = 1; i <= 20; i++)
        {
            int id;
            await using (var ctx = new PEMSDbContext(Options()))
            {
                var w = new WorkOrder { EquipmentId = _equipment, WorkOrderNumber = "WO-D" + i.ToString("D5"), WorkOrderType = "Preventive", Priority = "Low", Status = "InProgress", IsActive = true };
                ctx.WorkOrders.Add(w); await ctx.SaveChangesAsync(); id = w.WorkOrderId;
            }
            var barrier = new Barrier(2);
            var results = new System.Collections.Concurrent.ConcurrentBag<Exception?>();
            async Task One()
            {
                await using var ctx = new PEMSDbContext(Options(new BarrierInterceptor(barrier)));
                var rt = new WorkflowRuntimeService(ctx);
                try { await rt.StartInstanceAsync(WorkOrderReviewFlow.Module, ReviewType, id, WorkOrderReviewFlow.Category, null, null, ["Discipline:1"]); results.Add(null); }
                catch (Exception ex) { results.Add(ex); }
            }
            await Task.WhenAll(Task.Run(One), Task.Run(One));
            await using var after = new PEMSDbContext(Options());
            var instances = await after.WorkflowInstances.Where(x => x.BusinessObjectType == ReviewType && x.BusinessObjectId == id).Select(x => x.WorkflowInstanceId).ToListAsync();
            var histories = await after.WorkflowHistories.CountAsync(h => instances.Contains(h.WorkflowInstanceId));
            Assert.True(instances.Count == 1 && histories == 1, $"#{i} instances={instances.Count} histories={histories}");
            Assert.Equal(1, results.Count(x => x == null));
            Assert.IsType<WorkflowConcurrencyConflictException>(results.Single(x => x != null));
        }
    }
}
