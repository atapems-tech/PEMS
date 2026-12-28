using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The entity layer of the definitions: a row of a registered entity is created and deleted from JSON only; the catalog's permissions are checked by the code and a definition cannot reach what is not registered or not allowed.</summary>
public sealed class EntityDefinitionsTests
{
    private sealed class Access(Func<string?, bool> allow) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(allow(permission));
    }

    private static (IServiceScopeFactory Scopes, string Db) Setup(Func<string?, bool>? allow = null)
    {
        var db = "ent-" + Guid.NewGuid();
        var sp = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new Access(allow ?? (_ => true))).BuildServiceProvider();
        return (sp.GetRequiredService<IServiceScopeFactory>(), db);
    }

    private static readonly EntityCatalog Catalog = EntityCatalog.Default();

    // ---- SCRUM-1054 (E2): the label template

    [Fact]
    public void A_label_is_a_property_or_a_template_whose_empty_parts_drop_with_their_joining_text()
    {
        string Show(string label, Dictionary<string, string?> row) => EntityLabel.Format(label, f => row.GetValueOrDefault(f));
        var unit = new Dictionary<string, string?> { ["Code"] = "KG", ["Name"] = "Kilogram", ["Description"] = "Mass" };
        Assert.Equal("Kilogram", Show("Name", unit));                                                   // a property name, as before
        Assert.Equal("KG - Kilogram", Show("{Code} - {Name}", unit));
        Assert.Equal("Kilogram", Show("{Code} - {Name}", new() { ["Code"] = "", ["Name"] = "Kilogram" }));   // no code: the code and its " - " go
        Assert.Equal("KG", Show("{Code} - {Name}", new() { ["Code"] = "KG" }));
        Assert.Equal("Kilogram", Show("{Name} ({Code})", new() { ["Name"] = "Kilogram" }));              // the closing text belongs to the last part
        Assert.Equal("KG Mass", Show("{Code} {Name} {Description}", new() { ["Code"] = "KG", ["Description"] = "Mass" }));
        Assert.Equal("", Show("{Code} - {Name}", new()));
        Assert.Equal(["Code", "Name"], EntityLabel.Fields("{Code} - {Name} ({Code})"));
        Assert.Equal(["Name"], EntityLabel.Fields("Name"));
        Assert.True(EntityLabel.IsWellFormed("{Code} - {Name}"));
        Assert.True(EntityLabel.IsWellFormed("Name"));
        Assert.False(EntityLabel.IsWellFormed("{Code"));
        Assert.False(EntityLabel.IsWellFormed("{}"));
        Assert.False(EntityLabel.IsWellFormed(" "));
    }

    // ---- create

    private const string UomParameters = """{"entity":"MaterialUOM","map":{"code":"Code","name":"Name","conversionFactor":"ConversionFactor"},"required":["Code","Name"],"unique":[{"fields":["Code"],"message":{"en":"Code taken.","fa":"کد تکراری است."}}]}""";

    private static ActionInvocation Invoke(params (string, string?)[] values) => new(values.ToDictionary(v => v.Item1, v => v.Item2), "en", ["Admin"], "x", JsonNode.Parse(UomParameters)!.AsObject());

    [Fact]
    public async Task Create_trims_converts_and_refuses_a_duplicate_without_regard_to_case()
    {
        var (scopes, db) = Setup();
        var create = new EntityCreateAction(scopes, Catalog);
        var ok = await create.ExecuteAsync(Invoke(("code", " lt "), ("name", " Litre "), ("conversionFactor", "۱٫۵")), CancellationToken.None);
        Assert.True(ok.Ok, ok.FormError?.ToString());
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            var row = await ctx.MaterialUOMs.SingleAsync();
            Assert.Equal(("lt", "Litre", 1.5m, true), (row.Code, row.Name, row.ConversionFactor, row.IsActive));
        }
        var again = await create.ExecuteAsync(Invoke(("code", "LT"), ("name", "Other")), CancellationToken.None);
        Assert.False(again.Ok);
        Assert.Equal("Code taken.", again.FieldErrors!["code"].Resolve(new CultureInfo("en")));
        Assert.Equal("کد تکراری است.", again.FieldErrors["code"].Resolve(new CultureInfo("fa")));
        using var after = PemsDbContextFactory.CreateInMemory(db);
        Assert.Equal(1, await after.MaterialUOMs.CountAsync());
    }

    [Fact]
    public async Task A_missing_required_value_and_a_value_that_does_not_fit_are_refused_on_their_field()
    {
        var (scopes, _) = Setup();
        var create = new EntityCreateAction(scopes, Catalog);
        Assert.Contains("name", (await create.ExecuteAsync(Invoke(("code", "A"), ("name", "  ")), CancellationToken.None)).FieldErrors!.Keys);
        Assert.Contains("conversionFactor", (await create.ExecuteAsync(Invoke(("code", "A"), ("name", "B"), ("conversionFactor", "abc")), CancellationToken.None)).FieldErrors!.Keys);
    }

    [Fact]
    public async Task Without_the_registered_create_permission_nothing_is_written()
    {
        var (scopes, db) = Setup(permission => permission != "InventoryMasterData.Create");
        var refused = await new EntityCreateAction(scopes, Catalog).ExecuteAsync(Invoke(("code", "A"), ("name", "B")), CancellationToken.None);
        Assert.False(refused.Ok);
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        Assert.Empty(await ctx.MaterialUOMs.ToListAsync());
    }

    [Fact]
    public void The_action_parameters_are_checked_at_load_and_only_registered_writable_properties_can_be_set()
    {
        var create = new EntityCreateAction(null!, Catalog);
        JsonObject P(string json) => JsonNode.Parse(json)!.AsObject();
        Assert.Empty(create.ValidateParameters(P(UomParameters)));
        Assert.Contains("unknown-entity", create.ValidateParameters(P("""{"entity":"UserLogin","map":{"a":"B"}}""")).Select(e => e.Code));
        Assert.Contains("required", create.ValidateParameters(P("""{"entity":"MaterialUOM"}""")).Select(e => e.Code));
        Assert.Contains("not-writable", create.ValidateParameters(P("""{"entity":"MaterialUOM","map":{"id":"MaterialUOMId"}}""")).Select(e => e.Code));   // the key is not writable
        Assert.Contains("not-writable", create.ValidateParameters(P("""{"entity":"MaterialUOM","map":{"code":"Code"},"required":["TenantId"]}""")).Select(e => e.Code));
        Assert.Contains("unknown-field", create.ValidateParameters(P("""{"entity":"MaterialUOM","map":{"code":"Code"},"unique":[{"fields":["Ghost"],"message":{"en":"a","fa":"ب"}}]}""")).Select(e => e.Code));
        Assert.Contains("missing-translation", create.ValidateParameters(P("""{"entity":"MaterialUOM","map":{"code":"Code"},"unique":[{"fields":["Code"],"message":{"en":"a"}}]}""")).Select(e => e.Code));
    }

    [Fact]
    public void The_catalog_refuses_a_registration_of_a_property_that_does_not_exist()
        => Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Nope")));

    [Fact]
    public void The_kind_uses_the_handlers_to_refuse_a_bad_action_when_it_is_loaded()
    {
        var actions = new ActionDefinitionKind([new EntityCreateAction(null!, Catalog)]);
        Assert.Empty(actions.Validate("""{"kind":"handler","handler":"entity.create","parameters":{"entity":"Warehouse","map":{"code":"Code"}}}""", new DefinitionLimits()));
        Assert.Contains("unknown-entity", actions.Validate("""{"kind":"handler","handler":"entity.create","parameters":{"entity":"Users","map":{"a":"B"}}}""", new DefinitionLimits()).Select(e => e.Code));
    }

    [Theory]   // SCRUM-1095: the shared equipment and asset tables are registered with the permissions their operations check
    [InlineData("EquipmentClass", "MaintenanceMasterData.View", "MaintenanceMasterData.Create", "MaintenanceMasterData.Edit")]
    [InlineData("MaintenanceType", "MaintenanceMasterData.View", "MaintenanceMasterData.Create", "MaintenanceMasterData.Edit")]
    [InlineData("MaintenanceStrategyType", "MaintenanceMasterData.View", "MaintenanceMasterData.Create", "MaintenanceMasterData.Edit")]
    [InlineData("MaintenanceActivity", "MaintenanceMasterData.View", "MaintenanceMasterData.Create", "MaintenanceMasterData.Edit")]
    [InlineData("FailureMode", "MaintenanceMasterData.View", "MaintenanceMasterData.Create", "MaintenanceMasterData.Edit")]
    [InlineData("PMTemplate", "MaintenanceMasterData.View", "MaintenanceMasterData.Create", "MaintenanceMasterData.Edit")]
    [InlineData("StandardReference", "MaintenanceMasterData.View", "MaintenanceMasterData.Create", "MaintenanceMasterData.Edit")]
    [InlineData("Certification", "MaintenanceMasterData.View", "MaintenanceMasterData.Create", "MaintenanceMasterData.Edit")]
    [InlineData("EvaluationProfile", "MaintenanceMasterData.View", "MaintenanceMasterData.Create", "MaintenanceMasterData.Edit")]
    [InlineData("EvaluationLimit", "MaintenanceMasterData.View", "MaintenanceMasterData.Create", "MaintenanceMasterData.Edit")]
    [InlineData("ConditionPriorityMapping", "MaintenanceMasterData.View", "MaintenanceMasterData.Create", "MaintenanceMasterData.Edit")]
    [InlineData("Alarm", null, null, null)]
    [InlineData("CalibrationHistory", null, null, null)]
    [InlineData("CauseEffect", null, null, null)]
    [InlineData("ControlLoop", null, null, null)]
    [InlineData("IOPoint", null, null, null)]
    [InlineData("EquipmentCriticality", "EquipmentCriticality.View", null, null)]
    public void The_equipment_and_asset_tables_are_registered_with_the_permissions_of_their_operations(string entity, string? read, string? create, string? edit)
    {
        var e = Catalog.Get(entity);
        Assert.NotNull(e);
        Assert.Equal(read, e!.ReadPermission);
        Assert.Equal(create, e.CreatePermission);
        Assert.Equal(edit, e.EditPermission);
        if (create is null) Assert.Empty(e.Writable);
    }

    // ---- SCRUM-1171: narrow read grants (.ReadFields)

    private static readonly EntityCatalog Granted = new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Read("Units.View")
        .Readable("Code", "Name", "Description", "IsActive", "CreatedDate").ReadFields("Orders.Create", "Name", "IsActive"));

    [Fact]
    public void The_catalog_refuses_a_read_grant_outside_the_readable_fields()
    {
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Code", "Name").ReadFields("Orders.Create", "Description")));
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Code", "Name").ReadFields(" ", "Name")));
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Code", "Name").ReadFields("Orders.Create")));
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Name").ReadFieldsForRoles([], "Name")));
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Name").ReadFieldsForRoles([" "], "Name")));
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Name").ReadFieldsForRoles(["Planner"], "Code")));
        Assert.Empty(new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Code")).Get("MaterialUOM")!.ReadGrants!);
        Assert.Equal(["MaterialUOMId", "Name"], Granted.Get("MaterialUOM")!.ReadGrants!.Single().Fields.Where(f => f != "IsActive").Order(StringComparer.Ordinal));   // the key is added
    }

    [Fact]
    public void The_agreed_read_grants_are_registered()
    {
        string[] Fields(string entity, string permission) => Catalog.Get(entity)!.ReadGrants!.Single(g => g.Permission == permission).Fields.Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["IsActive", "Name", "VendorId"], Fields("Vendor", "PurchaseOrder.Create"));
        Assert.Equal(["IsActive", "Name", "VendorId"], Fields("Vendor", "Tender.Edit"));
        Assert.Equal(["Code", "DisciplineId", "IsActive", "Name"], Fields("Discipline", "PreProcurement.View"));
        Assert.Equal(["DisciplineId", "Name"], Fields("Discipline", "ProcurementPackage.View"));
        Assert.Equal(["Description", "IsActive", "IsStockItem", "MaterialCode", "MaterialItemId"], Fields("MaterialItem", "IRN.Create"));
        Assert.Equal(["Description", "EquipmentId", "TagNumber"], Fields("Equipment", "WorkOrder.View"));
        Assert.Equal(["IsActive", "Name", "TeamId"], Fields("Team", "WorkOrder.View"));   // SCRUM-1098: IsActive for the active teams of the maintenance calendar filter
        Assert.Equal(["DocumentId", "DocumentNo", "IsActive", "ModifiedDate", "Status", "Title"], Fields("EngineeringDocument", "DCC.View"));
        // SCRUM-1181
        Assert.Equal(["EmployeeId", "FirstName", "IsActive", "LastName"], Fields("Employee", "ShiftHandover.View"));
        Assert.Equal(["EmployeeId", "FirstName", "IsActive", "LastName"], Fields("Employee", "Team.View"));
        Assert.Equal(["DisciplineId", "IsActive", "MaintenanceGroupId", "Name"], Fields("MaintenanceGroup", "Team.View"));
        Assert.Equal(["IsActive", "Name", "SkillId"], Fields("Skill", "JobPlan.View"));
        Assert.Equal(["DisciplineId", "Name"], Fields("Discipline", "Team.View"));
        foreach (var entity in new[] { "Discipline", "Vendor", "Skill", "Qualification", "Certification" })
        {
            var byRole = Catalog.Get(entity)!.ReadGrants!.Single(g => g.Roles is not null);
            Assert.Equal(["EngineeringManager", "SystemAdmin"], byRole.Roles!.Order(StringComparer.Ordinal));
            Assert.Equal(["IsActive", "Name"], byRole.Fields.Where(f => f != Catalog.Get(entity)!.KeyProperty).Order(StringComparer.Ordinal));
        }
        Assert.Equal(["Description", "IsActive", "MRId", "MRNumber", "ProcurementPackageId", "Status"], Fields("MaterialRequisition", "ProcurementPackage.Edit"));
    }

    // ---- delete

    private static readonly EntityCatalog Crews = new EntityCatalog()
        .Add<Crew>("CrewId", e => e.Read("Crews.List").Delete("Crews.Delete").Edit("Crews.Edit").Readable("Code", "Name", "IsActive"));

    [Fact]
    public async Task A_delete_asks_its_own_right_and_a_deny_rule_over_the_row()
    {
        static ActionInvocation Act(string id) => new(new Dictionary<string, string?> { ["id"] = id }, "en", ["Admin"], "x",
            JsonNode.Parse("""{ "entity": "Crew", "deny": [ { "when": "row.Code == 'C1'", "message": { "en": "Kept.", "fa": "می‌ماند." } } ] }""")!.AsObject());
        async Task<(EntityDeleteAction Delete, string Db)> Crew(Func<string?, bool> allow)
        {
            var (scopes, db) = Setup(allow);
            await using var ctx = PemsDbContextFactory.CreateInMemory(db);
            ctx.Set<Crew>().AddRange(new Crew { CrewId = 1, Code = "C1", Name = "Day" }, new Crew { CrewId = 2, Code = "C2", Name = "Night" });
            await ctx.SaveChangesAsync();
            return (new EntityDeleteAction(scopes, Crews), db);
        }
        var (refused, kept) = await Crew(p => p != "Crews.Delete");   // the right to edit is not the right to delete
        Assert.False(await refused.MayAsync(Act("2"), CancellationToken.None));
        Assert.False((await refused.ExecuteAsync(Act("2"), CancellationToken.None)).Ok);
        using (var ctx = PemsDbContextFactory.CreateInMemory(kept)) Assert.Equal(2, ctx.Set<Crew>().Count());

        var (delete, open) = await Crew(_ => true);
        Assert.Empty(delete.ValidateParameters(Act("1").Parameters));
        Assert.Equal("Kept.", (await delete.ExecuteAsync(Act("1"), CancellationToken.None)).FormError!.Resolve(new CultureInfo("en")));
        Assert.True((await delete.ExecuteAsync(Act("2"), CancellationToken.None)).Ok);
        using (var ctx = PemsDbContextFactory.CreateInMemory(open)) Assert.Equal(["C1"], ctx.Set<Crew>().Select(c => c.Code));
    }
}
