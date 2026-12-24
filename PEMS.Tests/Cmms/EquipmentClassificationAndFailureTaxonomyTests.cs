using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Domain.Entities;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Assets;
using PEMS.Web.Functions.Reliability;

namespace PEMS.Tests.Cmms;

/// <summary>
/// طبق «PEMS Phase 2 — Equipment Classification + ISO 14224 Failure Taxonomy + PM/Job Plan
/// Intelligence» بند ۴۳: تست‌های Seed (خط‌مبنای موجود، Idempotent)، طبقه‌بندی (قطعی، بدون حدس،
/// هرگز بازنویسی نمی‌کند)، تاکسونومی خرابی (روابط معتبر)، PM Template (JobPlanId=Null در
/// خط‌مبنا)، و Maintenance Intelligence Service (تجمیع بدون N+1).
/// </summary>
public class EquipmentClassificationAndFailureTaxonomyTests
{
    private static async Task<PEMS.Persistence.Context.PEMSDbContext> SeedFullBaselineAsync(string dbName)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"Phase2_{dbName}");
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

    // ================= Equipment Class Hierarchy =================

    [Fact]
    public async Task Seed_EquipmentClass_Phase1CodesUnchanged_NowHaveParent()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_EquipmentClass_Phase1CodesUnchanged_NowHaveParent));

        var pumpCent = await ctx.EquipmentClasses.SingleAsync(x => x.Code == "PUMP_CENT");
        Assert.NotNull(pumpCent.ParentEquipmentClassId);

        var parent = await ctx.EquipmentClasses.SingleAsync(x => x.EquipmentClassId == pumpCent.ParentEquipmentClassId);
        Assert.Equal("PUMP", parent.Code);
    }

    [Fact]
    public async Task Seed_EquipmentClass_NewParentCategoriesExist()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_EquipmentClass_NewParentCategoriesExist));

        Assert.True(await ctx.EquipmentClasses.AnyAsync(x => x.Code == "ROTATING_EQUIPMENT" && x.ParentEquipmentClassId == null));
        Assert.True(await ctx.EquipmentClasses.AnyAsync(x => x.Code == "INSTRUMENTATION_EQUIPMENT" && x.ParentEquipmentClassId == null));
    }

    [Fact]
    public async Task Seed_EquipmentClass_RunningTwice_IsIdempotent_NeverOverwritesManualParent()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_EquipmentClass_RunningTwice_IsIdempotent_NeverOverwritesManualParent));
        var services = BuildProvider(ctx);

        var pumpCent = await ctx.EquipmentClasses.SingleAsync(x => x.Code == "PUMP_CENT");
        var staticEquipment = await ctx.EquipmentClasses.SingleAsync(x => x.Code == "STATIC_EQUIPMENT");

        // شبیه‌سازی یک انتساب دستی کاربر - باید حفظ شود
        pumpCent.ParentEquipmentClassId = staticEquipment.EquipmentClassId;
        await ctx.SaveChangesAsync();

        await EquipmentClassSeeder.SeedAsync(services);

        var reloaded = await ctx.EquipmentClasses.AsNoTracking().SingleAsync(x => x.Code == "PUMP_CENT");
        Assert.Equal(staticEquipment.EquipmentClassId, reloaded.ParentEquipmentClassId);

        var countBefore = await ctx.EquipmentClasses.CountAsync();
        await EquipmentClassSeeder.SeedAsync(services);
        Assert.Equal(countBefore, await ctx.EquipmentClasses.CountAsync());
    }

    // ================= Failure Taxonomy =================

    [Fact]
    public async Task Seed_FailureTaxonomy_DefaultsExist()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_FailureTaxonomy_DefaultsExist));

        Assert.True(await ctx.FailureCauses.AnyAsync(x => x.Code == "CORROSION"));
        Assert.True(await ctx.FailureMechanisms.AnyAsync(x => x.Code == "PITTING"));
        Assert.True(await ctx.FailureEffects.AnyAsync(x => x.Code == "LOSS_OF_FUNCTION"));
        Assert.True(await ctx.FailureConsequences.AnyAsync(x => x.Code == "SAFETY"));
        Assert.True(await ctx.FailureModes.AnyAsync(x => x.Code == "PUMP_SEAL_LEAKAGE"));
    }

    [Fact]
    public async Task Seed_FailureTaxonomy_ModeHasValidEquipmentClassAndEffectLinks()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_FailureTaxonomy_ModeHasValidEquipmentClassAndEffectLinks));

        var mode = await ctx.FailureModes
            .Include(x => x.EquipmentClass)
            .Include(x => x.FailureEffect)
            .Include(x => x.FailureConsequence)
            .SingleAsync(x => x.Code == "PUMP_SEAL_LEAKAGE");

        Assert.Equal("PUMP", mode.EquipmentClass!.Code);
        Assert.Equal("LEAKAGE", mode.FailureEffect!.Code);
        Assert.Equal("ENVIRONMENT", mode.FailureConsequence!.Code);
    }

    [Fact]
    public async Task Seed_FailureTaxonomy_ModeCauseLinks_AreNotEmpty()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_FailureTaxonomy_ModeCauseLinks_AreNotEmpty));

        var mode = await ctx.FailureModes.SingleAsync(x => x.Code == "PUMP_BEARING_FAILURE");
        var causeLinks = await ctx.FailureModeCauses.Where(x => x.FailureModeId == mode.FailureModeId).ToListAsync();

        Assert.True(causeLinks.Count >= 2);
    }

    [Fact]
    public async Task Seed_FailureTaxonomy_CauseMechanismLinks_Exist()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_FailureTaxonomy_CauseMechanismLinks_Exist));

        var corrosion = await ctx.FailureCauses.SingleAsync(x => x.Code == "CORROSION");
        var links = await ctx.FailureCauseMechanisms.Where(x => x.FailureCauseId == corrosion.FailureCauseId).ToListAsync();

        Assert.True(links.Count >= 2);
    }

    [Fact]
    public async Task Seed_FailureTaxonomy_DuplicateCodeRejectedByUniqueBusinessRule()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_FailureTaxonomy_DuplicateCodeRejectedByUniqueBusinessRule));
        var services = BuildProvider(ctx);

        var countBefore = await ctx.FailureCauses.CountAsync();
        await ShippedSeedRows.ApplyAsync(ctx, "maintenance-failure-causes"); // اجرای دوباره - نباید ردیف تکراری اضافه کند
        Assert.Equal(countBefore, await ctx.FailureCauses.CountAsync());
    }

    // ================= PM Template =================

    [Fact]
    public async Task Seed_PMTemplate_DefaultsExist_WithNullJobPlanId()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_PMTemplate_DefaultsExist_WithNullJobPlanId));

        var template = await ctx.PMTemplates.SingleAsync(x => x.Code == "PMT_PUMP_CENT_MONTHLY");
        Assert.Null(template.JobPlanId); // طبق بند ۴۴: هرگز یک Job Plan فرضی/ساختگی متصل نمی‌شود
        Assert.Equal("Calendar", template.TriggerType);
        Assert.Equal(30, template.IntervalDays);
    }

    [Fact]
    public async Task Seed_PMTemplate_IsIdempotent()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_PMTemplate_IsIdempotent));
        var services = BuildProvider(ctx);

        var countBefore = await ctx.PMTemplates.CountAsync();
        await PMTemplateSeeder.SeedAsync(services);
        Assert.Equal(countBefore, await ctx.PMTemplates.CountAsync());
    }

    // ================= Equipment Classification Backfill =================

    // ================= Maintenance Intelligence Service =================

    // ================= Hierarchy-Aware Intelligence (Phase 3 بند ۱۷-۲۱) =================

    // ================= Phase 3.5: پروفایل مجدد داده + قاعده‌ی پیشوندی + توضیح قاعده =================

    // ================= Phase 3.5: Maintenance Intelligence Coverage Matrix =================

    [Fact]
    public async Task CoverageMatrix_DirectVsInherited_AreCorrectlySeparated()
    {
        var ctx = await SeedFullBaselineAsync(nameof(CoverageMatrix_DirectVsInherited_AreCorrectlySeparated));

        var pumpCentClass = await ctx.EquipmentClasses.SingleAsync(x => x.Code == "PUMP_CENT");
        var pumpClass = await ctx.EquipmentClasses.SingleAsync(x => x.Code == "PUMP");
        var group = await ctx.MaintenanceGroups.FirstAsync();

        var parentActivity = new MaintenanceActivity
        {
            Code = "TEST_COVERAGE_PARENT_ACT", Name = "Parent Activity", MaintenanceGroupId = group.MaintenanceGroupId,
            IsActive = true, IsSystemDefault = false, CreatedDate = DateTime.Now
        };
        ctx.MaintenanceActivities.Add(parentActivity);
        await ctx.SaveChangesAsync();

        ctx.MaintenanceActivityEquipmentClasses.Add(new MaintenanceActivityEquipmentClass
        {
            MaintenanceActivityId = parentActivity.MaintenanceActivityId,
            EquipmentClassId = pumpClass.EquipmentClassId
        });

        ctx.Equipments.Add(new Equipment
        {
            EquipmentId = 1, TagNumber = "EQ-1", Name = "EQ-1", EquipmentType = "pump",
            EquipmentClassId = pumpCentClass.EquipmentClassId,
            ProjectId = 1, DisciplineId = 1, IsActive = true, CreatedDate = DateTime.Now
        });
        await ctx.SaveChangesAsync();

        var service = new EquipmentClassCoverageService(ctx);
        var matrix = await service.GetCoverageMatrixAsync();

        var pumpCentRow = matrix.Classes.Single(x => x.Code == "PUMP_CENT");
        Assert.Equal(1, pumpCentRow.EquipmentCount);
        Assert.True(pumpCentRow.InheritedActivityCount >= 1); // از PUMP به ارث رسیده

        var pumpRow = matrix.Classes.Single(x => x.Code == "PUMP");
        Assert.True(pumpRow.DirectActivityCount >= 1); // مستقیماً روی خودِ PUMP تعریف شده
    }

    [Fact]
    public async Task CoverageMatrix_ClassWithEquipmentButNoActivities_FlagsGap()
    {
        var ctx = await SeedFullBaselineAsync(nameof(CoverageMatrix_ClassWithEquipmentButNoActivities_FlagsGap));

        // CHILLER (زیر HVAC_EQUIPMENT، فاز ۲) هیچ Activity/PMTemplate/FailureMode ای ندارد - نه
        // مستقیم نه به‌ارث‌رسیده، چون MaintenanceActivitySeeder فاز ۱ فقط تجهیزات دوار/ثابت/برقی
        // را هدف گرفته بود، نه HVAC.
        var chillerClass = await ctx.EquipmentClasses.SingleAsync(x => x.Code == "CHILLER");

        ctx.Equipments.Add(new Equipment
        {
            EquipmentId = 1, TagNumber = "EQ-1", Name = "EQ-1", EquipmentType = "chiller",
            EquipmentClassId = chillerClass.EquipmentClassId,
            ProjectId = 1, DisciplineId = 1, IsActive = true, CreatedDate = DateTime.Now
        });
        await ctx.SaveChangesAsync();

        var service = new EquipmentClassCoverageService(ctx);
        var matrix = await service.GetCoverageMatrixAsync();

        var chillerRow = matrix.Classes.Single(x => x.Code == "CHILLER");
        Assert.Equal(1, chillerRow.EquipmentCount);
        Assert.Equal(0, chillerRow.TotalActivityCoverage);
        Assert.Contains(chillerRow.GapReasons, g => g.Contains("Missing applicability"));
        Assert.Contains(chillerRow.GapReasons, g => g.Contains("Missing PM template"));
        Assert.Contains(chillerRow.GapReasons, g => g.Contains("Missing failure taxonomy"));
    }

    [Fact]
    public async Task CoverageMatrix_ClassWithNoEquipmentAndNoMasterData_IsMarkedIntentional()
    {
        var ctx = await SeedFullBaselineAsync(nameof(CoverageMatrix_ClassWithNoEquipmentAndNoMasterData_IsMarkedIntentional));

        var service = new EquipmentClassCoverageService(ctx);
        var matrix = await service.GetCoverageMatrixAsync();

        // یک کلاس خیلی خاص که هیچ‌وقت Equipment/Activity ندارد (مثلاً یکی از کلاس‌های تازه‌ی فاز ۳)
        var emptyRow = matrix.Classes.Single(x => x.Code == "BATTERY");
        Assert.Equal(0, emptyRow.EquipmentCount);
        Assert.Contains(emptyRow.GapReasons, g => g.StartsWith("Intentional"));
    }

    [Fact]
    public async Task CoverageMatrix_SummaryPercentages_OnlyCountClassesWithEquipment()
    {
        var ctx = await SeedFullBaselineAsync(nameof(CoverageMatrix_SummaryPercentages_OnlyCountClassesWithEquipment));

        var pumpCentClass = await ctx.EquipmentClasses.SingleAsync(x => x.Code == "PUMP_CENT");
        ctx.Equipments.Add(new Equipment
        {
            EquipmentId = 1, TagNumber = "EQ-1", Name = "EQ-1", EquipmentType = "pump",
            EquipmentClassId = pumpCentClass.EquipmentClassId,
            ProjectId = 1, DisciplineId = 1, IsActive = true, CreatedDate = DateTime.Now
        });
        await ctx.SaveChangesAsync();

        var service = new EquipmentClassCoverageService(ctx);
        var matrix = await service.GetCoverageMatrixAsync();

        Assert.Equal(1, matrix.ClassesWithEquipment);
        // PUMP_CENT از قبل PMT_PUMP_CENT_MONTHLY و MaintenanceActivity های فاز ۱ را دارد
        Assert.True(matrix.PMTemplateCoveragePercent > 0);
    }
}
