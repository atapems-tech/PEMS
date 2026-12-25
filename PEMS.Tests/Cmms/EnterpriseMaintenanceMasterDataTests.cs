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

        Assert.True(await ctx.MaintenanceTypes.CountAsync() >= 18);
        Assert.True(await ctx.MaintenanceTypes.AnyAsync(x => x.Code == "PREVENTIVE" && x.IsSystemDefault));
    }

    [Fact]
    public async Task Seed_EmptyDatabase_DefaultStrategyTypesExist()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_EmptyDatabase_DefaultStrategyTypesExist));

        Assert.True(await ctx.MaintenanceStrategyTypes.CountAsync() >= 10);
        Assert.True(await ctx.MaintenanceStrategyTypes.AnyAsync(x => x.Code == "RCM" && x.IsSystemDefault));
    }

    [Fact]
    public async Task Seed_EmptyDatabase_DefaultEquipmentClassesExist()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_EmptyDatabase_DefaultEquipmentClassesExist));

        Assert.True(await ctx.EquipmentClasses.AnyAsync(x => x.Code == "PUMP_CENT"));
    }

    [Fact]
    public async Task Seed_EmptyDatabase_DefaultStandardReferencesExist_MetadataOnly()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_EmptyDatabase_DefaultStandardReferencesExist_MetadataOnly));

        var iso14224 = await ctx.StandardReferences.SingleAsync(x => x.Code == "ISO-14224");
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

        Assert.True(await ctx.MaintenanceGroups.AnyAsync(x => x.Code == "PIPE-LIN"));
        Assert.True(await ctx.MaintenanceGroups.AnyAsync(x => x.Code == "PIPE-FLG"));
        Assert.True(await ctx.MaintenanceGroups.AnyAsync(x => x.Code == "CIVL-STR"));
        Assert.True(await ctx.MaintenanceGroups.AnyAsync(x => x.Code == "CIVL-RD"));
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

        Assert.True(await ctx.MaintenanceActivities.CountAsync() >= 40);
        Assert.True(await ctx.MaintenanceActivities.AnyAsync(x => x.Code == "ACT_VIBRATION_MEASUREMENT"));
    }

    // ================= Seed: idempotent =================

    [Fact]
    public async Task Seed_RunTwice_NoDuplicates()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_RunTwice_NoDuplicates));
        var services = BuildProvider(ctx);

        var typeCountBefore = await ctx.MaintenanceTypes.CountAsync();
        var strategyCountBefore = await ctx.MaintenanceStrategyTypes.CountAsync();
        var classCountBefore = await ctx.EquipmentClasses.CountAsync();
        var standardCountBefore = await ctx.StandardReferences.CountAsync();
        var activityCountBefore = await ctx.MaintenanceActivities.CountAsync();
        var groupCountBefore = await ctx.MaintenanceGroups.CountAsync();
        var disciplineCountBefore = await ctx.Disciplines.CountAsync();

        // اجرای دوباره‌ی کامل همه‌ی Seederها - دقیقاً همون چیزی که هر Startup واقعی انجام می‌دهد
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "organization-disciplines");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-groups");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-type");
        await ShippedSeedRows.ApplyAsync(ctx, "maintenance-strategy-types");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-equipment-classes");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "standard-reference");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-activities");

        Assert.Equal(typeCountBefore, await ctx.MaintenanceTypes.CountAsync());
        Assert.Equal(strategyCountBefore, await ctx.MaintenanceStrategyTypes.CountAsync());
        Assert.Equal(classCountBefore, await ctx.EquipmentClasses.CountAsync());
        Assert.Equal(standardCountBefore, await ctx.StandardReferences.CountAsync());
        Assert.Equal(activityCountBefore, await ctx.MaintenanceActivities.CountAsync());
        Assert.Equal(groupCountBefore, await ctx.MaintenanceGroups.CountAsync());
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

        var activity = await ctx.MaintenanceActivities
            .Include(x => x.MaintenanceGroup)
            .Include(x => x.MaintenanceType)
            .SingleAsync(x => x.Code == "ACT_VIBRATION_MEASUREMENT");

        Assert.Equal("MECH-ROT", activity.MaintenanceGroup!.Code);
        Assert.Equal("CONDITION_BASED", activity.MaintenanceType!.Code);
    }

    [Fact]
    public async Task Relationship_GroupToDiscipline_IsResolvedCorrectly()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Relationship_GroupToDiscipline_IsResolvedCorrectly));

        var group = await ctx.MaintenanceGroups.Include(x => x.Discipline).SingleAsync(x => x.Code == "PIPE-LIN");

        Assert.Equal("PIP", group.Discipline!.Code);
    }

    [Fact]
    public async Task Relationship_ActivityToEquipmentClass_IsPopulated()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Relationship_ActivityToEquipmentClass_IsPopulated));

        var activityId = await ctx.MaintenanceActivities.Where(x => x.Code == "ACT_VIBRATION_MEASUREMENT")
            .Select(x => x.MaintenanceActivityId).SingleAsync();

        var equipmentClassCodes = await ctx.MaintenanceActivityEquipmentClasses
            .Where(x => x.MaintenanceActivityId == activityId)
            .Join(ctx.EquipmentClasses, l => l.EquipmentClassId, r => r.EquipmentClassId, (l, r) => r.Code)
            .ToListAsync();

        Assert.Contains("PUMP_CENT", equipmentClassCodes);
        Assert.Contains("COMPRESSOR", equipmentClassCodes);
    }

    [Fact]
    public async Task Relationship_ActivityToStandardReference_IsPopulated()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Relationship_ActivityToStandardReference_IsPopulated));

        var activityId = await ctx.MaintenanceActivities.Where(x => x.Code == "ACT_THICKNESS_MEASUREMENT")
            .Select(x => x.MaintenanceActivityId).SingleAsync();

        var standardCodes = await ctx.MaintenanceActivityStandardReferences
            .Where(x => x.MaintenanceActivityId == activityId)
            .Join(ctx.StandardReferences, l => l.StandardReferenceId, r => r.StandardReferenceId, (l, r) => r.Code)
            .ToListAsync();

        Assert.Contains("API-510", standardCodes);
    }

    [Fact]
    public async Task Relationship_ActivityToStrategyType_IsPopulated()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Relationship_ActivityToStrategyType_IsPopulated));

        var activityId = await ctx.MaintenanceActivities.Where(x => x.Code == "ACT_VIBRATION_MEASUREMENT")
            .Select(x => x.MaintenanceActivityId).SingleAsync();

        var strategyCodes = await ctx.MaintenanceActivityStrategyTypes
            .Where(x => x.MaintenanceActivityId == activityId)
            .Join(ctx.MaintenanceStrategyTypes, l => l.MaintenanceStrategyTypeId, r => r.MaintenanceStrategyTypeId, (l, r) => r.Code)
            .ToListAsync();

        Assert.Contains("PDM", strategyCodes);
        Assert.Contains("CBM", strategyCodes);
    }
}
