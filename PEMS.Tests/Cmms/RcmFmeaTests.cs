using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Domain.Entities;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Reliability;

namespace PEMS.Tests.Cmms;

/// <summary>
/// The FMEA and RCM readiness of a class as the class and equipment intelligence still read it (RcmFmeaReadinessService). The lifecycle of the analyses is in the shipped definitions
/// (RcmFmeaShippedTests, SCRUM-1089).
/// </summary>
public class RcmFmeaTests
{
    private static async Task<PEMS.Persistence.Context.PEMSDbContext> SeedFullBaselineAsync(string dbName)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"Phase4_{dbName}");
        var services = BuildProvider(ctx);

        await DisciplineSeeder.SeedAsync(services);
        await MaintenanceGroupSeeder.SeedAsync(services);
        await MaintenanceTypeSeeder.SeedAsync(services);
        await ShippedSeedRows.ApplyAsync(ctx, "maintenance-strategy-types");
        await EquipmentClassSeeder.SeedAsync(services);
        await StandardReferenceSeeder.SeedAsync(services);
        await MaintenanceActivitySeeder.SeedAsync(services);

        await ShippedSeedRows.ApplyAsync(ctx, "maintenance-failure-causes");
        await FailureMechanismSeeder.SeedAsync(services);
        await ShippedSeedRows.ApplyAsync(ctx, "maintenance-failure-effects");
        await ShippedSeedRows.ApplyAsync(ctx, "maintenance-failure-consequences");
        await FailureCauseMechanismSeeder.SeedAsync(services);
        await FailureModeSeeder.SeedAsync(services);
        await PMTemplateSeeder.SeedAsync(services);

        return ctx;
    }

    private static IServiceProvider BuildProvider(PEMS.Persistence.Context.PEMSDbContext ctx)
    {
        var services = new ServiceCollection();
        services.AddSingleton(ctx);
        return services.BuildServiceProvider();
    }

    // ================= Readiness =================

    [Fact]
    public async Task Readiness_ClassWithNoEquipment_IsNotApplicable()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Readiness_ClassWithNoEquipment_IsNotApplicable));

        var service = new RcmFmeaReadinessService(ctx);
        var batteryClass = await ctx.EquipmentClasses.SingleAsync(x => x.Code == "BATTERY");
        var readiness = await service.GetForEquipmentClassAsync(batteryClass.EquipmentClassId);

        Assert.NotNull(readiness);
        Assert.Equal(0, readiness!.EquipmentCount);
        Assert.Equal("NOT_APPLICABLE", readiness.FMEAReadiness);
        Assert.Equal("NOT_APPLICABLE", readiness.RCMReadiness);
    }

    [Fact]
    public async Task Readiness_ClassWithEquipmentButNoFailureModes_IsInsufficientData()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Readiness_ClassWithEquipmentButNoFailureModes_IsInsufficientData));

        // TRANSFORMER در خط‌مبنای فاز ۱-۳.۵ هیچ FailureMode مستقیمی ندارد (FailureModeSeeder
        // فاز ۲ فقط Pump/Motor/Valve/Compressor/Fan/Gearbox/HeatExchanger/PressureVessel/
        // StorageTank/Instrumentation را پوشش داد - نه Transformer/Switchgear)
        var transformerClass = await ctx.EquipmentClasses.SingleAsync(x => x.Code == "TRANSFORMER");
        ctx.Equipments.Add(new Equipment
        {
            EquipmentId = 1, TagNumber = "EQ-1", Name = "EQ-1", EquipmentType = "transformer",
            EquipmentClassId = transformerClass.EquipmentClassId,
            ProjectId = 1, DisciplineId = 1, IsActive = true, CreatedDate = DateTime.Now
        });
        await ctx.SaveChangesAsync();

        var service = new RcmFmeaReadinessService(ctx);
        var readiness = await service.GetForEquipmentClassAsync(transformerClass.EquipmentClassId);

        Assert.NotNull(readiness);
        Assert.Equal(1, readiness!.EquipmentCount);
        Assert.Equal(0, readiness.FailureModeCount);
        Assert.Equal("INSUFFICIENT_DATA", readiness.FMEAReadiness);
    }

    [Fact]
    public async Task Readiness_RCM_RequiresApprovedFMEA_BeforeBecomingReady()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Readiness_RCM_RequiresApprovedFMEA_BeforeBecomingReady));
        var pumpCentClass = await ctx.EquipmentClasses.SingleAsync(x => x.Code == "PUMP_CENT");

        ctx.Equipments.Add(new Equipment
        {
            EquipmentId = 1, TagNumber = "EQ-1", Name = "EQ-1", EquipmentType = "pump",
            EquipmentClassId = pumpCentClass.EquipmentClassId,
            ProjectId = 1, DisciplineId = 1, IsActive = true, CreatedDate = DateTime.Now
        });
        await ctx.SaveChangesAsync();

        var readinessService = new RcmFmeaReadinessService(ctx);
        var before = await readinessService.GetForEquipmentClassAsync(pumpCentClass.EquipmentClassId);
        Assert.Equal("INSUFFICIENT_DATA", before!.RCMReadiness); // هنوز FMEA تاییدشده‌ای نیست

        ctx.FMEAAnalyses.Add(new FMEAAnalysis { EquipmentClassId = pumpCentClass.EquipmentClassId, Title = "FMEA", Revision = 1, Status = "APPROVED", IsActive = true });
        await ctx.SaveChangesAsync();

        var after = await readinessService.GetForEquipmentClassAsync(pumpCentClass.EquipmentClassId);
        Assert.NotEqual("INSUFFICIENT_DATA", after!.RCMReadiness); // حالا حداقل PARTIALLY_READY
    }

    [Fact]
    public async Task CoverageMatrix_NeverMassGeneratesAnalyses_OnlyReadsExisting()
    {
        // طبق بند ۵۵: هیچ‌جا نباید خودکار FMEA/RCM بسازد - فقط می‌خواند
        var ctx = await SeedFullBaselineAsync(nameof(CoverageMatrix_NeverMassGeneratesAnalyses_OnlyReadsExisting));

        var service = new RcmFmeaReadinessService(ctx);
        await service.GetCoverageMatrixAsync();

        Assert.Equal(0, await ctx.FMEAAnalyses.CountAsync());
        Assert.Equal(0, await ctx.RCMAnalyses.CountAsync());
    }
}
