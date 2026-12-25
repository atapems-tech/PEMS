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

    // ================= Integrity: duplicate codes rejected (controller-level, mutation-proof) =================

    // SCRUM-1144: the simple creates and toggles are shipped definitions on the generic entity handlers; the tests run the shipped action
    private sealed class AllowAll : PEMS.Application.Definitions.IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    private static readonly EntityCatalog Catalog = EntityCatalog.Default();

    private static IServiceScopeFactory Scopes(string dbName)
        => new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory($"EntMMD_{dbName}")).AddSingleton<PEMS.Application.Definitions.IDefinitionAccess>(new AllowAll()).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();

    private static ActionInvocation Run(string action, params (string, string?)[] values)
        => new(values.ToDictionary(v => v.Item1, v => v.Item2), "en", [SystemRoles.MaintenanceEngineer], "x",
            (JsonObject)PEMS.Tests.TestSupport.ShippedDefinitions.Load("action", action)!["payload"]!["parameters"]!.AsObject());

    [Fact]
    public async Task CreateMaintenanceType_DuplicateCode_Rejected_NoMutation()
    {
        var ctx = await SeedFullBaselineAsync(nameof(CreateMaintenanceType_DuplicateCode_Rejected_NoMutation));
        var countBefore = await ctx.MaintenanceTypes.CountAsync();

        var result = await new EntityCreateAction(Scopes(nameof(CreateMaintenanceType_DuplicateCode_Rejected_NoMutation)), Catalog).ExecuteAsync(Run("mmd-create-maintenance-type", ("code", "PREVENTIVE"), ("name", "Duplicate Attempt")), CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(countBefore, await ctx.MaintenanceTypes.CountAsync());
    }

    [Fact]
    public async Task CreateEquipmentClass_DuplicateCode_Rejected_NoMutation()
    {
        var ctx = await SeedFullBaselineAsync(nameof(CreateEquipmentClass_DuplicateCode_Rejected_NoMutation));
        var countBefore = await ctx.EquipmentClasses.CountAsync();

        var result = await new EntityCreateAction(Scopes(nameof(CreateEquipmentClass_DuplicateCode_Rejected_NoMutation)), Catalog).ExecuteAsync(Run("mmd-create-equipment-class", ("code", "PUMP_CENT"), ("name", "Duplicate Attempt")), CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(countBefore, await ctx.EquipmentClasses.CountAsync());
    }

    [Fact]
    public async Task CreateStandardReference_DuplicateOrganizationAndNumber_Rejected_NoMutation()
    {
        // طبق بند ۱۹: «duplicate standard references are prohibited» - حتی با کد متفاوت، اگر
        // Organization+StandardNumber یکی باشد باید رد شود.
        var ctx = await SeedFullBaselineAsync(nameof(CreateStandardReference_DuplicateOrganizationAndNumber_Rejected_NoMutation));
        var countBefore = await ctx.StandardReferences.CountAsync();

        var result = await new EntityCreateAction(Scopes(nameof(CreateStandardReference_DuplicateOrganizationAndNumber_Rejected_NoMutation)), Catalog).ExecuteAsync(Run("mmd-create-standard-reference", ("code", "ISO-14224-DUP"), ("organization", "ISO"), ("standardNumber", "14224"), ("title", "Duplicate Attempt")), CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(countBefore, await ctx.StandardReferences.CountAsync());
    }

    // SCRUM-1250: the activity, sub-group, move, evaluation profile and limit writes are shipped definitions on the generic entity handlers (exists, tree, fallbacks, deny)
    private static string? Said(ActionOutcome outcome) => (outcome.FormError ?? outcome.FieldErrors?.Values.FirstOrDefault() ?? outcome.Message)?.Texts.GetValueOrDefault("en");
    private static Task<ActionOutcome> Create(string db, string action, params (string, string?)[] values) => new EntityCreateAction(Scopes(db), Catalog).ExecuteAsync(Run(action, values), CancellationToken.None);

    [Fact]
    public async Task CreateMaintenanceActivity_InvalidMaintenanceGroup_Rejected_NoOrphan()
    {
        // طبق بند ۱۹: «orphan Maintenance Activities are prohibited»
        var ctx = await SeedFullBaselineAsync(nameof(CreateMaintenanceActivity_InvalidMaintenanceGroup_Rejected_NoOrphan));
        var countBefore = await ctx.MaintenanceActivities.CountAsync();

        var result = await Create(nameof(CreateMaintenanceActivity_InvalidMaintenanceGroup_Rejected_NoOrphan), "mmd-create-maintenance-activity", ("code", "ACT_ORPHAN_TEST"), ("name", "Orphan Test"), ("maintenanceGroupId", "999999"));

        Assert.False(result.Ok);
        Assert.Equal("The selected maintenance group is not valid or not active.", Said(result));
        Assert.Equal(countBefore, await ctx.MaintenanceActivities.CountAsync());
    }

    [Fact]
    public async Task CreateMaintenanceActivity_InactiveGroup_MissingName_DuplicateCode_Rejected()
    {
        var db = nameof(CreateMaintenanceActivity_InactiveGroup_MissingName_DuplicateCode_Rejected);
        var ctx = await SeedFullBaselineAsync(db);
        var group = await ctx.MaintenanceGroups.SingleAsync(x => x.Code == "MECH-ROT");
        var id = group.MaintenanceGroupId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var existing = await ctx.MaintenanceActivities.Select(x => x.Code).FirstAsync();
        var countBefore = await ctx.MaintenanceActivities.CountAsync();

        var noName = await Create(db, "mmd-create-maintenance-activity", ("code", "ACT_X1"), ("name", " "), ("maintenanceGroupId", id));
        Assert.Equal("The maintenance activity code and name are required.", Said(noName));
        var duplicate = await Create(db, "mmd-create-maintenance-activity", ("code", existing), ("name", "Again"), ("maintenanceGroupId", id));
        Assert.Equal("A maintenance activity with this code already exists.", Said(duplicate));
        group.IsActive = false;
        await ctx.SaveChangesAsync();
        var inactive = await Create(db, "mmd-create-maintenance-activity", ("code", "ACT_X2"), ("name", "X"), ("maintenanceGroupId", id));
        Assert.Equal("The selected maintenance group is not valid or not active.", Said(inactive));
        Assert.Equal(countBefore, await ctx.MaintenanceActivities.CountAsync());
    }

    [Fact]
    public async Task CreateMaintenanceActivity_ValidGroup_Succeeds()
    {
        var ctx = await SeedFullBaselineAsync(nameof(CreateMaintenanceActivity_ValidGroup_Succeeds));
        var groupId = await ctx.MaintenanceGroups.Where(x => x.Code == "MECH-ROT").Select(x => x.MaintenanceGroupId).SingleAsync();

        var result = await Create(nameof(CreateMaintenanceActivity_ValidGroup_Succeeds), "mmd-create-maintenance-activity", ("code", " ACT_CUSTOM_TEST "), ("name", "Custom Activity"), ("maintenanceGroupId", groupId.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        Assert.True(result.Ok);
        Assert.True(await ctx.MaintenanceActivities.AnyAsync(x => x.Code == "ACT_CUSTOM_TEST" && !x.IsSystemDefault && x.IsActive));
    }

    [Fact]
    public async Task CreateSubGroup_NeedsDisciplineParentAndFreeCode()
    {
        var db = nameof(CreateSubGroup_NeedsDisciplineParentAndFreeCode);
        var ctx = await SeedFullBaselineAsync(db);
        var parent = await ctx.MaintenanceGroups.SingleAsync(x => x.Code == "MECH-ROT");
        string P(int v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var made = await Create(db, "mmd-create-sub-group", ("code", "MECH-ROT-SUB"), ("name", "Rotating sub"), ("disciplineId", P(parent.DisciplineId)), ("parentMaintenanceGroupId", P(parent.MaintenanceGroupId)));
        Assert.True(made.Ok);
        Assert.True(await ctx.MaintenanceGroups.AnyAsync(x => x.Code == "MECH-ROT-SUB" && x.ParentMaintenanceGroupId == parent.MaintenanceGroupId && x.IsActive));

        var duplicate = await Create(db, "mmd-create-sub-group", ("code", "MECH-ROT-SUB"), ("name", "Other"), ("disciplineId", P(parent.DisciplineId)), ("parentMaintenanceGroupId", P(parent.MaintenanceGroupId)));
        Assert.Equal("A maintenance group with the same code or name already exists.", Said(duplicate));
        var noParent = await Create(db, "mmd-create-sub-group", ("code", "SUB-2"), ("name", "Sub 2"), ("disciplineId", P(parent.DisciplineId)), ("parentMaintenanceGroupId", "999999"));
        Assert.Equal("The parent group was not found.", Said(noParent));
        var noDiscipline = await Create(db, "mmd-create-sub-group", ("code", "SUB-3"), ("name", "Sub 3"), ("disciplineId", "999999"), ("parentMaintenanceGroupId", P(parent.MaintenanceGroupId)));
        Assert.Equal("The discipline was not found.", Said(noDiscipline));
        var noCode = await Create(db, "mmd-create-sub-group", ("code", ""), ("name", "Sub 4"), ("disciplineId", P(parent.DisciplineId)), ("parentMaintenanceGroupId", P(parent.MaintenanceGroupId)));
        Assert.Equal("The code and the name of the maintenance group are required.", Said(noCode));
    }

    [Fact]
    public async Task MoveGroup_MovesAndRefusesItselfAndItsDescendants()
    {
        var db = nameof(MoveGroup_MovesAndRefusesItselfAndItsDescendants);
        var ctx = await SeedFullBaselineAsync(db);
        var root = await ctx.MaintenanceGroups.SingleAsync(x => x.Code == "MECH-ROT");
        var other = await ctx.MaintenanceGroups.FirstAsync(x => x.MaintenanceGroupId != root.MaintenanceGroupId);
        string P(int v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Task<ActionOutcome> Move(int id, string? parent) => new EntityUpdateAction(Scopes(db), Catalog).ExecuteAsync(Run("mmd-move-group", ("id", P(id)), ("newParentMaintenanceGroupId", parent)), CancellationToken.None);

        Assert.True((await Move(other.MaintenanceGroupId, P(root.MaintenanceGroupId))).Ok);
        ctx.ChangeTracker.Clear();
        Assert.Equal(root.MaintenanceGroupId, (await ctx.MaintenanceGroups.SingleAsync(x => x.MaintenanceGroupId == other.MaintenanceGroupId)).ParentMaintenanceGroupId);

        Assert.False((await Move(root.MaintenanceGroupId, P(root.MaintenanceGroupId))).Ok);    // its own parent
        Assert.False((await Move(root.MaintenanceGroupId, P(other.MaintenanceGroupId))).Ok);   // under its own descendant
        Assert.False((await Move(root.MaintenanceGroupId, "999999")).Ok);                      // a parent that does not exist
        ctx.ChangeTracker.Clear();
        Assert.Null((await ctx.MaintenanceGroups.SingleAsync(x => x.MaintenanceGroupId == root.MaintenanceGroupId)).ParentMaintenanceGroupId);

        Assert.True((await Move(other.MaintenanceGroupId, null)).Ok);                           // back to the root level
        ctx.ChangeTracker.Clear();
        Assert.Null((await ctx.MaintenanceGroups.SingleAsync(x => x.MaintenanceGroupId == other.MaintenanceGroupId)).ParentMaintenanceGroupId);
    }

    [Fact]
    public async Task EvaluationProfileAndLimit_KeepTheRulesOfTheOldOperations()
    {
        var db = nameof(EvaluationProfileAndLimit_KeepTheRulesOfTheOldOperations);
        var ctx = await SeedFullBaselineAsync(db);

        var missing = await Create(db, "mmd-create-evaluation-profile", ("code", "EP-1"), ("name", "Vibration"), ("variableType", ""));
        Assert.Equal("The code, name and variable type are required.", Said(missing));
        var made = await Create(db, "mmd-create-evaluation-profile", ("code", "EP-1"), ("name", "Vibration"), ("variableType", "Vibration"));
        Assert.True(made.Ok);
        var profile = await ctx.EvaluationProfiles.SingleAsync(x => x.Code == "EP-1");
        Assert.Equal(1, profile.Version);
        Assert.True(profile.IsActive);
        Assert.True(profile.EffectiveFrom > DateTime.Now.AddMinutes(-5));   // empty on the form: the moment of the save
        var duplicate = await Create(db, "mmd-create-evaluation-profile", ("code", "EP-1"), ("name", "Again"), ("variableType", "Vibration"));
        Assert.Equal("An evaluation profile with this code already exists.", Said(duplicate));

        var id = profile.EvaluationProfileId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var noStatus = await Create(db, "mmd-add-evaluation-limit", ("evaluationProfileId", id), ("status", " "), ("lowValue", "1"));
        Assert.Equal("The status is required.", Said(noStatus));
        var noValue = await Create(db, "mmd-add-evaluation-limit", ("evaluationProfileId", id), ("status", "Alarm"));
        Assert.StartsWith("Enter at least one of the low or high values", Said(noValue));
        var noProfile = await Create(db, "mmd-add-evaluation-limit", ("evaluationProfileId", "999999"), ("status", "Alarm"), ("highValue", "7.1"));
        Assert.Equal("The evaluation profile is not valid.", Said(noProfile));
        var limit = await Create(db, "mmd-add-evaluation-limit", ("evaluationProfileId", id), ("status", "Alarm"), ("highValue", "7.1"), ("highInclusive", "true"));
        Assert.True(limit.Ok);
        Assert.True(await ctx.EvaluationLimits.AnyAsync(x => x.EvaluationProfileId == profile.EvaluationProfileId && x.Status == "Alarm" && x.HighValue == 7.1m && x.HighInclusive && x.IsActive));
    }

    // ================= Integrity: inactive behavior =================

    [Fact]
    public async Task ToggleMaintenanceTypeActive_SystemDefaultRecord_CanBeDeactivated_NotDeleted()
    {
        // طبق بند ۱۲: کاربر می‌تواند رکورد پیش‌فرض را غیرفعال کند (Deactivate) - اما هرگز
        // Hard-Delete نمی‌شود (این Controller از ابتدا هیچ اکشن Delete ای ندارد).
        var ctx = await SeedFullBaselineAsync(nameof(ToggleMaintenanceTypeActive_SystemDefaultRecord_CanBeDeactivated_NotDeleted));
        var type = await ctx.MaintenanceTypes.SingleAsync(x => x.Code == "PREVENTIVE");
        Assert.True(type.IsSystemDefault);

        var result = await new EntityToggleAction(Scopes(nameof(ToggleMaintenanceTypeActive_SystemDefaultRecord_CanBeDeactivated_NotDeleted)), Catalog).ExecuteAsync(Run("mmd-toggle-maintenance-type-active", ("id", type.MaintenanceTypeId.ToString(System.Globalization.CultureInfo.InvariantCulture))), CancellationToken.None);

        Assert.True(result.Ok);
        ctx.ChangeTracker.Clear();
        var afterToggle = await ctx.MaintenanceTypes.SingleAsync(x => x.MaintenanceTypeId == type.MaintenanceTypeId);
        Assert.False(afterToggle.IsActive); // غیرفعال شد
        Assert.True(afterToggle.IsSystemDefault); // اما رکورد و پرچم System Default همچنان موجودند - حذف نشد
    }

    // ================= Permission (reusing the existing hardened "MaintenanceMasterData" module) =================

}
