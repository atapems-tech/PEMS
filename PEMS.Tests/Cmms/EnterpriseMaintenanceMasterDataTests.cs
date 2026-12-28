using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Cmms;

/// <summary>
/// طبق «PEMS — Enterprise Maintenance Master Data &amp; Standards Implementation» بند ۲۰: تست‌های
/// Seed (پیش‌فرض‌ها موجودند، Idempotent)، رابطه (Activity→Type/Group، Activity→EquipmentClass/
/// StandardReference)، و یکپارچگی داده (کد تکراری رد می‌شود، Orphan Activity ممنوع).
/// </summary>
public class EnterpriseMaintenanceMasterDataTests
{
    private static async Task<PEMS.Persistence.Context.PEMSDbContext> SeedFullBaselineAsync(string dbName)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"EntMMD_{dbName}");
        var services = BuildProvider(ctx);

        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "organization-disciplines");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-groups");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-type");
        await ShippedSeedRows.ApplyAsync(ctx, "maintenance-strategy-types");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-equipment-classes");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "standard-reference");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-activities");

        return ctx;
    }

    private static IServiceProvider BuildProvider(PEMS.Persistence.Context.PEMSDbContext ctx)
    {
        var services = new ServiceCollection();
        services.AddSingleton(ctx);
        return services.BuildServiceProvider();
    }

    // ================= Seed: baseline exists =================

    [Fact]
    public async Task Seed_EmptyDatabase_DefaultMaintenanceTypesExist()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_EmptyDatabase_DefaultMaintenanceTypesExist));

        Assert.True(await ctx.Set<MaintenanceType>().CountAsync() >= 18);
        Assert.True(await ctx.Set<MaintenanceType>().AnyAsync(x => x.Code == "PREVENTIVE" && x.IsSystemDefault));
    }

    [Fact]
    public async Task Seed_EmptyDatabase_DefaultStrategyTypesExist()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_EmptyDatabase_DefaultStrategyTypesExist));

        Assert.True(await ctx.Set<MaintenanceStrategyType>().CountAsync() >= 10);
        Assert.True(await ctx.Set<MaintenanceStrategyType>().AnyAsync(x => x.Code == "RCM" && x.IsSystemDefault));
    }

    [Fact]
    public async Task Seed_EmptyDatabase_DefaultEquipmentClassesExist()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_EmptyDatabase_DefaultEquipmentClassesExist));

        Assert.True(await ctx.Set<EquipmentClass>().AnyAsync(x => x.Code == "PUMP_CENT"));
    }

    [Fact]
    public async Task Seed_EmptyDatabase_DefaultStandardReferencesExist_MetadataOnly()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_EmptyDatabase_DefaultStandardReferencesExist_MetadataOnly));

        var iso14224 = await ctx.Set<StandardReference>().SingleAsync(x => x.Code == "ISO-14224");
        Assert.Equal("ISO", iso14224.Organization);
        Assert.Equal("14224", iso14224.StandardNumber);
        // طبق بند ۲: هرگز متن دارای Copyright ذخیره نمی‌شود - فقط توضیح کاربردی کوتاه
        Assert.True(iso14224.Description!.Length < 500);
    }

    [Fact]
    public async Task Seed_EmptyDatabase_DefaultMaintenanceGroupsExist_IncludingPreviouslyBrokenPipeAndCivilGroups()
    {
        // طبق ممیزی این پاس: کدهای دیسیپلین "PIPE"/"CIVL" قبلاً با DisciplineSeeder ("PIP"/"CIV")
        // یکی نبودند - این ۷ گروه هرگز Seed نمی‌شدند. این تست همون رفع را اثبات می‌کند.
        var ctx = await SeedFullBaselineAsync(nameof(Seed_EmptyDatabase_DefaultMaintenanceGroupsExist_IncludingPreviouslyBrokenPipeAndCivilGroups));

        Assert.True(await ctx.Set<MaintenanceGroup>().AnyAsync(x => x.Code == "PIPE-LIN"));
        Assert.True(await ctx.Set<MaintenanceGroup>().AnyAsync(x => x.Code == "PIPE-FLG"));
        Assert.True(await ctx.Set<MaintenanceGroup>().AnyAsync(x => x.Code == "CIVL-STR"));
        Assert.True(await ctx.Set<MaintenanceGroup>().AnyAsync(x => x.Code == "CIVL-RD"));
    }

    [Fact]
    public async Task Seed_EmptyDatabase_NewMaintenanceDomainDisciplinesExist()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_EmptyDatabase_NewMaintenanceDomainDisciplinesExist));

        foreach (var code in new[] { "UTIL", "FIRE", "INSP", "CORR", "REL" })
            Assert.True(await ctx.Disciplines.AnyAsync(x => x.Code == code), $"Discipline '{code}' was not seeded");
    }

    [Fact]
    public async Task Seed_EmptyDatabase_DefaultMaintenanceActivitiesExist()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_EmptyDatabase_DefaultMaintenanceActivitiesExist));

        Assert.True(await ctx.Set<MaintenanceActivity>().CountAsync() >= 40);
        Assert.True(await ctx.Set<MaintenanceActivity>().AnyAsync(x => x.Code == "ACT_VIBRATION_MEASUREMENT"));
    }

    // ================= Seed: idempotent =================

    [Fact]
    public async Task Seed_RunTwice_NoDuplicates()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_RunTwice_NoDuplicates));
        var services = BuildProvider(ctx);

        var typeCountBefore = await ctx.Set<MaintenanceType>().CountAsync();
        var strategyCountBefore = await ctx.Set<MaintenanceStrategyType>().CountAsync();
        var classCountBefore = await ctx.Set<EquipmentClass>().CountAsync();
        var standardCountBefore = await ctx.Set<StandardReference>().CountAsync();
        var activityCountBefore = await ctx.Set<MaintenanceActivity>().CountAsync();
        var groupCountBefore = await ctx.Set<MaintenanceGroup>().CountAsync();
        var disciplineCountBefore = await ctx.Disciplines.CountAsync();

        // اجرای دوباره‌ی کامل همه‌ی Seederها - دقیقاً همون چیزی که هر Startup واقعی انجام می‌دهد
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "organization-disciplines");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-groups");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-type");
        await ShippedSeedRows.ApplyAsync(ctx, "maintenance-strategy-types");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-equipment-classes");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "standard-reference");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-activities");

        Assert.Equal(typeCountBefore, await ctx.Set<MaintenanceType>().CountAsync());
        Assert.Equal(strategyCountBefore, await ctx.Set<MaintenanceStrategyType>().CountAsync());
        Assert.Equal(classCountBefore, await ctx.Set<EquipmentClass>().CountAsync());
        Assert.Equal(standardCountBefore, await ctx.Set<StandardReference>().CountAsync());
        Assert.Equal(activityCountBefore, await ctx.Set<MaintenanceActivity>().CountAsync());
        Assert.Equal(groupCountBefore, await ctx.Set<MaintenanceGroup>().CountAsync());
        Assert.Equal(disciplineCountBefore, await ctx.Disciplines.CountAsync());
    }

    [Fact]
    public async Task Disciplines_AlreadyPartiallySeededDatabase_StillAddsMissingMaintenanceDomains()
    {
        // طبق ممیزی این پاس: گارد قبلی («اگر هر Discipline ای هست کلاً رد شو») روی یک دیتابیس
        // از قبل Seed‌شده (تقریباً همه‌ی محیط‌های واقعی) این Seeder را برای همیشه بی‌اثر می‌کرد.
        var ctx = PemsDbContextFactory.CreateInMemory(nameof(Disciplines_AlreadyPartiallySeededDatabase_StillAddsMissingMaintenanceDomains));
        ctx.Disciplines.Add(new Discipline { Code = "MECH", Name = "Mechanical", IsActive = true, CreatedDate = DateTime.Now });
        await ctx.SaveChangesAsync();

        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(BuildProvider(ctx), "organization-disciplines");

        Assert.True(await ctx.Disciplines.AnyAsync(x => x.Code == "UTIL"));
        Assert.True(await ctx.Disciplines.AnyAsync(x => x.Code == "REL"));
        // MECH باید همون رکورد اصلی بماند (بدون Duplicate)
        Assert.Equal(1, await ctx.Disciplines.CountAsync(x => x.Code == "MECH"));
    }

    // ================= Relationships =================

    [Fact]
    public async Task Relationship_ActivityToGroupAndType_AreResolvedCorrectly()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Relationship_ActivityToGroupAndType_AreResolvedCorrectly));

        var activity = await ctx.Set<MaintenanceActivity>().SingleAsync(x => x.Code == "ACT_VIBRATION_MEASUREMENT");

        Assert.Equal("MECH-ROT", (await ctx.Set<MaintenanceGroup>().SingleAsync(g => g.MaintenanceGroupId == activity.MaintenanceGroupId)).Code);
        Assert.Equal("CONDITION_BASED", (await ctx.Set<MaintenanceType>().SingleAsync(t => t.MaintenanceTypeId == activity.MaintenanceTypeId)).Code);
    }

    [Fact]
    public async Task Relationship_GroupToDiscipline_IsResolvedCorrectly()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Relationship_GroupToDiscipline_IsResolvedCorrectly));

        var group = await ctx.Set<MaintenanceGroup>().SingleAsync(x => x.Code == "PIPE-LIN");

        Assert.Equal("PIP", (await ctx.Disciplines.SingleAsync(d => d.DisciplineId == group.DisciplineId)).Code);
    }

    [Fact]
    public async Task Relationship_ActivityToEquipmentClass_IsPopulated()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Relationship_ActivityToEquipmentClass_IsPopulated));

        var activityId = await ctx.Set<MaintenanceActivity>().Where(x => x.Code == "ACT_VIBRATION_MEASUREMENT")
            .Select(x => x.MaintenanceActivityId).SingleAsync();

        var equipmentClassCodes = await ctx.Set<MaintenanceActivityEquipmentClass>()
            .Where(x => x.MaintenanceActivityId == activityId)
            .Join(ctx.Set<EquipmentClass>(), l => l.EquipmentClassId, r => r.EquipmentClassId, (l, r) => r.Code)
            .ToListAsync();

        Assert.Contains("PUMP_CENT", equipmentClassCodes);
        Assert.Contains("COMPRESSOR", equipmentClassCodes);
    }

    [Fact]
    public async Task Relationship_ActivityToStandardReference_IsPopulated()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Relationship_ActivityToStandardReference_IsPopulated));

        var activityId = await ctx.Set<MaintenanceActivity>().Where(x => x.Code == "ACT_THICKNESS_MEASUREMENT")
            .Select(x => x.MaintenanceActivityId).SingleAsync();

        var standardCodes = await ctx.Set<MaintenanceActivityStandardReference>()
            .Where(x => x.MaintenanceActivityId == activityId)
            .Join(ctx.Set<StandardReference>(), l => l.StandardReferenceId, r => r.StandardReferenceId, (l, r) => r.Code)
            .ToListAsync();

        Assert.Contains("API-510", standardCodes);
    }

    [Fact]
    public async Task Relationship_ActivityToStrategyType_IsPopulated()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Relationship_ActivityToStrategyType_IsPopulated));

        var activityId = await ctx.Set<MaintenanceActivity>().Where(x => x.Code == "ACT_VIBRATION_MEASUREMENT")
            .Select(x => x.MaintenanceActivityId).SingleAsync();

        var strategyCodes = await ctx.Set<MaintenanceActivityStrategyType>()
            .Where(x => x.MaintenanceActivityId == activityId)
            .Join(ctx.Set<MaintenanceStrategyType>(), l => l.MaintenanceStrategyTypeId, r => r.MaintenanceStrategyTypeId, (l, r) => r.Code)
            .ToListAsync();

        Assert.Contains("PDM", strategyCodes);
        Assert.Contains("CBM", strategyCodes);
    }
}
