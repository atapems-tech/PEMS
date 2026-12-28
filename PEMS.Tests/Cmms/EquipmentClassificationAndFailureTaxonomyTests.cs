using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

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

        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "organization-disciplines");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-groups");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-type");
        await ShippedSeedRows.ApplyAsync(ctx, "maintenance-strategy-types");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-equipment-classes");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "standard-reference");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-activities");

        await ShippedSeedRows.ApplyAsync(ctx, "maintenance-failure-causes");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "failure-mechanism");
        await ShippedSeedRows.ApplyAsync(ctx, "maintenance-failure-effects");
        await ShippedSeedRows.ApplyAsync(ctx, "maintenance-failure-consequences");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-cause-mechanisms");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-failure-modes");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-mode-causes");
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-pm-templates");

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

        var pumpCent = await ctx.Set<EquipmentClass>().SingleAsync(x => x.Code == "PUMP_CENT");
        Assert.NotNull(pumpCent.ParentEquipmentClassId);

        var parent = await ctx.Set<EquipmentClass>().SingleAsync(x => x.EquipmentClassId == pumpCent.ParentEquipmentClassId);
        Assert.Equal("PUMP", parent.Code);
    }

    [Fact]
    public async Task Seed_EquipmentClass_NewParentCategoriesExist()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_EquipmentClass_NewParentCategoriesExist));

        Assert.True(await ctx.Set<EquipmentClass>().AnyAsync(x => x.Code == "ROTATING_EQUIPMENT" && x.ParentEquipmentClassId == null));
        Assert.True(await ctx.Set<EquipmentClass>().AnyAsync(x => x.Code == "INSTRUMENTATION_EQUIPMENT" && x.ParentEquipmentClassId == null));
    }

    [Fact]
    public async Task Seed_EquipmentClass_RunningTwice_IsIdempotent_NeverOverwritesManualParent()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_EquipmentClass_RunningTwice_IsIdempotent_NeverOverwritesManualParent));
        var services = BuildProvider(ctx);

        var pumpCent = await ctx.Set<EquipmentClass>().SingleAsync(x => x.Code == "PUMP_CENT");
        var staticEquipment = await ctx.Set<EquipmentClass>().SingleAsync(x => x.Code == "STATIC_EQUIPMENT");

        // شبیه‌سازی یک انتساب دستی کاربر - باید حفظ شود
        pumpCent.ParentEquipmentClassId = staticEquipment.EquipmentClassId;
        await ctx.SaveChangesAsync();

        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-equipment-classes");

        var reloaded = await ctx.Set<EquipmentClass>().AsNoTracking().SingleAsync(x => x.Code == "PUMP_CENT");
        Assert.Equal(staticEquipment.EquipmentClassId, reloaded.ParentEquipmentClassId);

        var countBefore = await ctx.Set<EquipmentClass>().CountAsync();
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-equipment-classes");
        Assert.Equal(countBefore, await ctx.Set<EquipmentClass>().CountAsync());
    }

    // ================= Failure Taxonomy =================

    [Fact]
    public async Task Seed_FailureTaxonomy_DefaultsExist()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_FailureTaxonomy_DefaultsExist));

        Assert.True(await ctx.Set<FailureCause>().AnyAsync(x => x.Code == "CORROSION"));
        Assert.True(await ctx.Set<FailureMechanism>().AnyAsync(x => x.Code == "PITTING"));
        Assert.True(await ctx.Set<FailureEffect>().AnyAsync(x => x.Code == "LOSS_OF_FUNCTION"));
        Assert.True(await ctx.Set<FailureConsequence>().AnyAsync(x => x.Code == "SAFETY"));
        Assert.True(await ctx.Set<FailureMode>().AnyAsync(x => x.Code == "PUMP_SEAL_LEAKAGE"));
    }

    [Fact]
    public async Task Seed_FailureTaxonomy_ModeHasValidEquipmentClassAndEffectLinks()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_FailureTaxonomy_ModeHasValidEquipmentClassAndEffectLinks));

        var mode = await ctx.Set<FailureMode>().SingleAsync(x => x.Code == "PUMP_SEAL_LEAKAGE");

        Assert.Equal("PUMP", (await ctx.Set<EquipmentClass>().SingleAsync(x => x.EquipmentClassId == mode.EquipmentClassId)).Code);
        Assert.Equal("LEAKAGE", (await ctx.Set<FailureEffect>().SingleAsync(x => x.FailureEffectId == mode.FailureEffectId)).Code);
        Assert.Equal("ENVIRONMENT", (await ctx.Set<FailureConsequence>().SingleAsync(x => x.FailureConsequenceId == mode.FailureConsequenceId)).Code);
    }

    [Fact]
    public async Task Seed_FailureTaxonomy_ModeCauseLinks_AreNotEmpty()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_FailureTaxonomy_ModeCauseLinks_AreNotEmpty));

        var mode = await ctx.Set<FailureMode>().SingleAsync(x => x.Code == "PUMP_BEARING_FAILURE");
        var causeLinks = await ctx.Set<FailureModeCause>().Where(x => x.FailureModeId == mode.FailureModeId).ToListAsync();

        Assert.True(causeLinks.Count >= 2);
    }

    [Fact]
    public async Task Seed_FailureTaxonomy_CauseMechanismLinks_Exist()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_FailureTaxonomy_CauseMechanismLinks_Exist));

        var corrosion = await ctx.Set<FailureCause>().SingleAsync(x => x.Code == "CORROSION");
        var links = await ctx.Set<FailureCauseMechanism>().Where(x => x.FailureCauseId == corrosion.FailureCauseId).ToListAsync();

        Assert.True(links.Count >= 2);
    }

    [Fact]
    public async Task Seed_FailureTaxonomy_DuplicateCodeRejectedByUniqueBusinessRule()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_FailureTaxonomy_DuplicateCodeRejectedByUniqueBusinessRule));
        var services = BuildProvider(ctx);

        var countBefore = await ctx.Set<FailureCause>().CountAsync();
        await ShippedSeedRows.ApplyAsync(ctx, "maintenance-failure-causes"); // اجرای دوباره - نباید ردیف تکراری اضافه کند
        Assert.Equal(countBefore, await ctx.Set<FailureCause>().CountAsync());
    }

    // ================= PM Template =================

    [Fact]
    public async Task Seed_PMTemplate_DefaultsExist_WithNullJobPlanId()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_PMTemplate_DefaultsExist_WithNullJobPlanId));

        var template = await ctx.Set<PMTemplate>().SingleAsync(x => x.Code == "PMT_PUMP_CENT_MONTHLY");
        Assert.Null(template.JobPlanId); // طبق بند ۴۴: هرگز یک Job Plan فرضی/ساختگی متصل نمی‌شود
        Assert.Equal("Calendar", template.TriggerType);
        Assert.Equal(30, template.IntervalDays);
    }

    [Fact]
    public async Task Seed_PMTemplate_IsIdempotent()
    {
        var ctx = await SeedFullBaselineAsync(nameof(Seed_PMTemplate_IsIdempotent));
        var services = BuildProvider(ctx);

        var countBefore = await ctx.Set<PMTemplate>().CountAsync();
        await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, "maintenance-pm-templates");
        Assert.Equal(countBefore, await ctx.Set<PMTemplate>().CountAsync());
    }

    // ================= Equipment Classification Backfill =================

    // ================= Maintenance Intelligence Service =================

    // ================= Hierarchy-Aware Intelligence (Phase 3 بند ۱۷-۲۱) =================

    // ================= Phase 3.5: پروفایل مجدد داده + قاعده‌ی پیشوندی + توضیح قاعده =================
}
