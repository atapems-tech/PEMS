using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The entity layer of the definitions: a registered entity is listed, offered as options and created from JSON only; the catalog's permissions are checked by the code and a definition cannot reach what is not registered or not allowed.</summary>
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

    private static GridDataRequest Grid(string entity, string fields, string search, params (string, string)[] query)
        => new(GridRequest.FromQuery(query.Select(q => new KeyValuePair<string, string?>(q.Item1, q.Item2))), "en", ["Admin"], "x",
            new Dictionary<string, string?> { ["entity"] = entity, ["fields"] = fields, ["search"] = search });

    private static void SeedUnits(string db)
    {
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        ctx.MaterialUOMs.AddRange(new MaterialUOM { Code = "KG", Name = "Kilogram", Description = "Mass", IsActive = true, CreatedDate = new DateTime(2026, 1, 1) },
            new MaterialUOM { Code = "M", Name = "Metre", ConversionFactor = 1, IsActive = true, CreatedDate = new DateTime(2026, 2, 1) },
            new MaterialUOM { Code = "OLD", Name = "Old unit", IsActive = false, CreatedDate = new DateTime(2026, 3, 1) });
        ctx.SaveChanges();
    }

    // ---- grid

    [Fact]
    public async Task The_grid_lists_the_exposed_fields_with_the_standard_query()
    {
        var (scopes, db) = Setup(); SeedUnits(db);
        var grid = new EntityGridProvider(scopes, Catalog);
        const string fields = """["Code","Name","IsActive","MaterialUOMId"]""", search = """["Code","Name"]""";

        var all = await grid.QueryAsync(Grid("MaterialUOM", fields, search, ("sort", "-name"), ("pageSize", "2")), CancellationToken.None);
        Assert.Equal(3, all.Total);
        var first = (Dictionary<string, object?>)all.Items[0];
        Assert.Equal("Old unit", first["name"]);
        Assert.Equal(["code", "name", "isActive", "materialUOMId", "id"], first.Keys);       // only the exposed fields, camel case, and the key also as id (SCRUM-1350)
        Assert.False(first.ContainsKey("description"));                                  // a column not in fields never leaves the server
        Assert.Equal(2, all.Items.Count);
        Assert.Equal(["M"], (await grid.QueryAsync(Grid("MaterialUOM", fields, search, ("q", "metre")), CancellationToken.None)).Items.Cast<Dictionary<string, object?>>().Select(r => (string)r["code"]!));
        Assert.Equal(2, (await grid.QueryAsync(Grid("MaterialUOM", fields, search, ("f.isActive", "eq:true")), CancellationToken.None)).Total);
        await Assert.ThrowsAsync<GridQueryException>(() => grid.QueryAsync(Grid("MaterialUOM", fields, search, ("sort", "description")), CancellationToken.None));   // not exposed: not sortable either
    }

    [Fact]
    public async Task Without_the_registered_read_permission_nothing_is_read()
    {
        var (scopes, db) = Setup(permission => permission != "Secret.View");
        SeedUnits(db);
        var catalog = new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Read("Secret.View").Readable("Code"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new EntityGridProvider(scopes, catalog).QueryAsync(Grid("MaterialUOM", """["Code"]""", "[]"), CancellationToken.None));
        Assert.Empty(await new EntityOptionsProvider(scopes, catalog).LoadAsync(new DataSourceRequest("en", ["x"], "x", new Dictionary<string, string?> { ["entity"] = "MaterialUOM", ["value"] = "Code", ["label"] = "Code" }), CancellationToken.None));
    }

    [Fact]
    public void The_grid_parameters_are_checked_at_load()
    {
        var grid = new EntityGridProvider(null!, Catalog);
        JsonObject P(string json) => JsonNode.Parse(json)!.AsObject();
        Assert.Empty(grid.ValidateParameters(P("""{"entity":"Warehouse","fields":["Code","Name"],"search":["Name"]}""")));
        Assert.Contains("unknown-entity", grid.ValidateParameters(P("""{"entity":"AspNetUsers","fields":["Id"]}""")).Select(e => e.Code));
        Assert.Contains("unknown-entity", grid.ValidateParameters(null).Select(e => e.Code));
        Assert.Contains("not-readable", grid.ValidateParameters(P("""{"entity":"Warehouse","fields":["Code","Locations"]}""")).Select(e => e.Code));
        Assert.Contains("required", grid.ValidateParameters(P("""{"entity":"Warehouse","fields":[]}""")).Select(e => e.Code));
        Assert.Contains("not-text", grid.ValidateParameters(P("""{"entity":"Warehouse","fields":["Code"],"search":["IsActive"]}""")).Select(e => e.Code));
    }

    // ---- options

    [Fact]
    public async Task The_options_come_from_the_entity_active_rows_only_ordered_by_label()
    {
        var (scopes, db) = Setup(); SeedUnits(db);
        var options = new EntityOptionsProvider(scopes, Catalog);
        var list = await options.LoadAsync(new DataSourceRequest("en", ["x"], "x", new Dictionary<string, string?> { ["entity"] = "MaterialUOM", ["value"] = "MaterialUOMId", ["label"] = "Name", ["active"] = "IsActive" }), CancellationToken.None);
        Assert.Equal(["Kilogram", "Metre"], list.Select(o => o.Label.Resolve(new CultureInfo("en"))));
        Assert.All(list, o => Assert.True(int.TryParse(o.Value, out _)));
        Assert.Contains("not-readable", options.ValidateParameters(JsonNode.Parse("""{"entity":"MaterialUOM","value":"MaterialUOMId","label":"Nope"}""")!.AsObject()).Select(e => e.Code));
        Assert.Contains("not-bool", options.ValidateParameters(JsonNode.Parse("""{"entity":"MaterialUOM","value":"MaterialUOMId","label":"Name","active":"Name"}""")!.AsObject()).Select(e => e.Code));
    }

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

    private const string UomParameters = """{"entity":"MaterialUOM","map":{"code":"Code","name":"Name","conversionFactor":"ConversionFactor"},"required":["Code","Name"],"defaults":{"IsActive":true,"CreatedDate":"$now"},"unique":[{"fields":["Code"],"message":{"en":"Code taken.","fa":"کد تکراری است."}}]}""";

    private static ActionInvocation Invoke(params (string, string?)[] values) => new(values.ToDictionary(v => v.Item1, v => v.Item2), "en", ["Admin"], "x", JsonNode.Parse(UomParameters)!.AsObject());

    [Fact]
    public async Task Create_trims_converts_applies_the_defaults_and_refuses_a_duplicate_without_regard_to_case()
    {
        var (scopes, db) = Setup();
        var create = new EntityCreateAction(scopes, Catalog);
        var ok = await create.ExecuteAsync(Invoke(("code", " lt "), ("name", " Litre "), ("conversionFactor", "۱٫۵")), CancellationToken.None);
        Assert.True(ok.Ok, ok.FormError?.ToString());
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            var row = await ctx.MaterialUOMs.SingleAsync();
            Assert.Equal(("lt", "Litre", 1.5m, true), (row.Code, row.Name, row.ConversionFactor, row.IsActive));
            Assert.True((DateTime.Now - row.CreatedDate).TotalMinutes < 5);              // "$now"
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
        Assert.Contains("wrong-type", create.ValidateParameters(P("""{"entity":"MaterialUOM","map":{"code":"Code"},"defaults":{"IsActive":"maybe"}}""")).Select(e => e.Code));
        Assert.Contains("unknown-field", create.ValidateParameters(P("""{"entity":"MaterialUOM","map":{"code":"Code"},"unique":[{"fields":["Ghost"],"message":{"en":"a","fa":"ب"}}]}""")).Select(e => e.Code));
        Assert.Contains("missing-translation", create.ValidateParameters(P("""{"entity":"MaterialUOM","map":{"code":"Code"},"unique":[{"fields":["Code"],"message":{"en":"a"}}]}""")).Select(e => e.Code));
    }

    [Fact]
    public void The_catalog_refuses_a_registration_of_a_property_that_does_not_exist()
        => Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Nope")));

    [Fact]
    public void The_kinds_use_the_providers_to_refuse_a_bad_data_source_or_action_when_it_is_loaded()
    {
        var sources = new DataSourceDefinitionKind([new EntityOptionsProvider(null!, Catalog)], [new EntityGridProvider(null!, Catalog)]);
        Assert.Empty(sources.Validate("""{"kind":"grid","provider":"entity","parameters":{"entity":"Warehouse","fields":["Code"]}}""", new DefinitionLimits()));
        Assert.Contains("/parameters/fields", sources.Validate("""{"kind":"grid","provider":"entity","parameters":{"entity":"Warehouse","fields":["Secret"]}}""", new DefinitionLimits()).Select(e => e.Pointer));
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
    public async Task A_read_grant_reads_only_its_fields_on_every_read_path()
    {
        var (scopes, db) = Setup(permission => permission != "Units.View");   // Orders.Create, not the units' own read
        SeedUnits(db);
        var grid = new EntityGridProvider(scopes, Granted);
        Assert.Equal(2, (await grid.QueryAsync(Grid("MaterialUOM", """["Name","IsActive"]""", """["Name"]""", ("f.isActive", "eq:true")), CancellationToken.None)).Total);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => grid.QueryAsync(Grid("MaterialUOM", """["Name","Code"]""", "[]"), CancellationToken.None));     // Code is not granted
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => grid.QueryAsync(Grid("MaterialUOM", """["Name"]""", """["Description"]"""), CancellationToken.None));   // nor searched

        var options = new EntityOptionsProvider(scopes, Granted);
        DataSourceRequest Options(string label) => new("en", ["x"], "x", new Dictionary<string, string?> { ["entity"] = "MaterialUOM", ["value"] = "MaterialUOMId", ["label"] = label, ["active"] = "IsActive" });
        Assert.Equal(["Kilogram", "Metre"], (await options.LoadAsync(Options("Name"), CancellationToken.None)).Select(o => o.Label.Resolve(new CultureInfo("en"))));
        Assert.Empty(await options.LoadAsync(Options("Code"), CancellationToken.None));

        GridDataRequest Count(string more = "false") => new(GridRequest.FromQuery([]), "en", ["x"], "x",
            new Dictionary<string, string?> { ["entity"] = "MaterialUOM", ["measures"] = """[{"name":"units","fn":"count"}]""", ["openCounts"] = more });
        var aggregate = new EntityAggregateProvider(scopes, Granted);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => aggregate.QueryAsync(Count(), CancellationToken.None));   // a count is over every row: the read of the table
        Assert.False(await aggregate.MayAsync(Count(), CancellationToken.None));
        Assert.Equal(3, ((Dictionary<string, object?>)(await aggregate.QueryAsync(Count("true"), CancellationToken.None)).Items.Single())["units"]);   // open counts: every signed-in user

        int kg; using (var ctx = PemsDbContextFactory.CreateInMemory(db)) kg = ctx.MaterialUOMs.Single(u => u.Code == "KG").MaterialUOMId;
        var loader = new EntityRecordLoader(scopes, Granted);
        Assert.Equal("Kilogram", (await loader.LoadAsync(JsonNode.Parse("""{"entity":"MaterialUOM","map":{"name":"Name"}}""")!.AsObject(), kg.ToString(CultureInfo.InvariantCulture), ["x"], CancellationToken.None))!["name"]);
        Assert.Null(await loader.LoadAsync(JsonNode.Parse("""{"entity":"MaterialUOM","map":{"code":"Code"}}""")!.AsObject(), kg.ToString(CultureInfo.InvariantCulture), ["x"], CancellationToken.None));

        var (none, noneDb) = Setup(_ => false);   // neither the read nor the grant
        SeedUnits(noneDb);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new EntityGridProvider(none, Granted).QueryAsync(Grid("MaterialUOM", """["Name"]""", "[]"), CancellationToken.None));
        var (full, fullDb) = Setup();   // the full read: every readable field, unchanged
        SeedUnits(fullDb);
        Assert.Equal(3, (await new EntityGridProvider(full, Granted).QueryAsync(Grid("MaterialUOM", """["Name","Code"]""", "[]"), CancellationToken.None)).Total);
    }

    [Fact]
    public void The_catalog_refuses_a_read_grant_outside_the_readable_fields()
    {
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Code", "Name").ReadFields("Orders.Create", "Description")));
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Code", "Name").ReadFields(" ", "Name")));
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Code", "Name").ReadFields("Orders.Create")));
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

    [Fact]
    public async Task A_role_read_grant_reads_its_fields_for_the_roles_only()   // SCRUM-1181
    {
        var (scopes, db) = Setup(_ => false);   // no permission at all: only the role decides
        SeedUnits(db);
        var catalog = new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Read("Units.View").Readable("Code", "Name", "IsActive").ReadFieldsForRoles(["Planner"], "Name", "IsActive"));
        var options = new EntityOptionsProvider(scopes, catalog);
        DataSourceRequest Options(string label, params string[] roles) => new("en", roles, "x", new Dictionary<string, string?> { ["entity"] = "MaterialUOM", ["value"] = "MaterialUOMId", ["label"] = label, ["active"] = "IsActive" });
        Assert.Equal(["Kilogram", "Metre"], (await options.LoadAsync(Options("Name", "planner"), CancellationToken.None)).Select(o => o.Label.Resolve(new CultureInfo("en"))));   // roles match without regard to case
        Assert.Empty(await options.LoadAsync(Options("Name", "Staff"), CancellationToken.None));
        Assert.Empty(await options.LoadAsync(Options("Code", "Planner"), CancellationToken.None));   // Code is not granted
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Name").ReadFieldsForRoles([], "Name")));
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Name").ReadFieldsForRoles([" "], "Name")));
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Name").ReadFieldsForRoles(["Planner"], "Code")));
    }

    // ---- SCRUM-1398: what a table without a model still has: lookups and counts of a list, the search of its choices, a delete and a switch

    private static readonly EntityCatalog Crews = new EntityCatalog()
        .Add<Crew>("CrewId", e => e.Read("Crews.List").Delete("Crews.Delete").Edit("Crews.Edit").Readable("Code", "Name", "IsActive").Writable("IsActive"))
        .Add<CrewMember>("CrewMemberId", e => e.Read("Crews.Members").Readable("CrewId", "IsActive"));

    private static void SeedCrews(string db)
    {
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        ctx.Crews.AddRange(new Crew { CrewId = 1, Code = "C1", Name = "Day", IsActive = true }, new Crew { CrewId = 2, Code = "C2", Name = "Night", IsActive = true });
        ctx.CrewMembers.AddRange(new CrewMember { CrewMemberId = 1, CrewId = 1, EmployeeId = 7, IsActive = true }, new CrewMember { CrewMemberId = 2, CrewId = 1, EmployeeId = 8, IsActive = false });
        ctx.SaveChanges();
    }

    private static GridDataRequest With(string entity, string fields, string columns, string json)
    {
        var request = Grid(entity, fields, "[]");
        return request with { Parameters = new Dictionary<string, string?>(request.Parameters) { ["sort"] = $"[\"{Crews.Get(entity)!.KeyProperty}\"]", [columns] = json } };
    }

    [Fact]
    public async Task A_list_counts_related_rows_and_shows_the_name_a_key_points_to_when_the_reader_may_read_them()
    {
        const string counts = """[{"name":"all","entity":"CrewMember","foreignKey":"CrewId"},{"name":"active","entity":"CrewMember","foreignKey":"CrewId","where":{"IsActive":true}}]""";
        const string lookups = """[{"name":"crew","entity":"Crew","foreignKey":"CrewId","label":"Name"}]""";
        var (scopes, db) = Setup(); SeedCrews(db);
        var rows = (await new EntityGridProvider(scopes, Crews).QueryAsync(With("Crew", """["Name"]""", "counts", counts), CancellationToken.None)).Items.Cast<Dictionary<string, object?>>().ToList();
        Assert.Equal([(2, 1), (0, 0)], rows.Select(r => ((int)r["all"]!, (int)r["active"]!)));
        var members = (await new EntityGridProvider(scopes, Crews).QueryAsync(With("CrewMember", """["CrewId"]""", "lookups", lookups), CancellationToken.None)).Items.Cast<Dictionary<string, object?>>();
        Assert.All(members, m => Assert.Equal("Day", m["crew"]));

        var (some, someDb) = Setup(p => p != "Crews.Members"); SeedCrews(someDb);   // no right to the related table: the column is empty, not a count that tells
        Assert.All((await new EntityGridProvider(some, Crews).QueryAsync(With("Crew", """["Name"]""", "counts", counts), CancellationToken.None)).Items.Cast<Dictionary<string, object?>>(), r => Assert.Null(r["all"]));
    }

    [Theory]
    [InlineData("""{"entity":"Crew","fields":["Name"],"sort":["Code"]}""", "/sort")]
    [InlineData("""{"entity":"CrewMember","fields":["IsActive"],"lookups":[{"name":"crew","entity":"Crew","foreignKey":"CrewId","label":"Name"}]}""", "/lookups/0/foreignKey")]
    [InlineData("""{"entity":"CrewMember","fields":["CrewId"],"lookups":[{"name":"crew","entity":"Crew","foreignKey":"CrewId","label":"Secret"}]}""", "/lookups/0/label")]
    [InlineData("""{"entity":"Crew","fields":["Name"],"counts":[{"name":"n","entity":"Nobody","foreignKey":"CrewId"}]}""", "/counts/0/entity")]
    [InlineData("""{"entity":"Crew","fields":["Name"],"counts":[{"name":"n","entity":"CrewMember","foreignKey":"CrewId","where":{"IsActive":"maybe"}}]}""", "/counts/0/where/IsActive")]
    [InlineData("""{"entity":"Crew","fields":["Name"],"counts":[{"name":"n","entity":"CrewMember","foreignKey":"CrewId","where":{"IsActive":{"ne":true}}}]}""", "/counts/0/where/IsActive")]   // equal values only
    public void A_wrong_part_of_a_list_is_refused_where_it_stands(string parameters, string pointer)
        => Assert.Contains(pointer, new EntityGridProvider(null!, Crews).ValidateParameters(JsonNode.Parse(parameters)!.AsObject()).Select(e => e.Pointer));

    [Fact]
    public async Task A_searched_field_reads_a_page_of_the_choices_that_hold_every_word_or_the_chosen_ones()
    {
        var (scopes, db) = Setup(); SeedUnits(db);
        var options = new EntityOptionsProvider(scopes, Catalog);
        async Task<string[]> Found(OptionSearch search) => (await options.LoadAsync(new DataSourceRequest("en", ["x"], "x", new Dictionary<string, string?>
            { ["entity"] = "MaterialUOM", ["value"] = "Code", ["label"] = "{Code} - {Name}", ["active"] = "IsActive" }, Search: search), CancellationToken.None)).Select(o => o.Value).ToArray();
        Assert.Equal(["KG"], await Found(new OptionSearch("Kilo")));
        Assert.Equal(["KG", "M"], await Found(new OptionSearch(null)));
        Assert.Equal(["M"], await Found(new OptionSearch(null, Values: ["M", "OLD"])));   // a row that is not active is no choice
    }

    [Fact]
    public async Task A_delete_and_a_switch_ask_their_own_right_and_a_deny_rule_over_the_row()
    {
        static ActionInvocation Act(string id, string more) => new(new Dictionary<string, string?> { ["id"] = id }, "en", ["Admin"], "x",
            JsonNode.Parse($$"""{ "entity": "Crew", "deny": [ { "when": "row.Code == 'C1'", "message": { "en": "Kept.", "fa": "می‌ماند." } } ]{{more}} }""")!.AsObject());
        var (scopes, db) = Setup(p => p != "Crews.Delete"); SeedCrews(db);
        var toggle = new EntityToggleAction(scopes, Crews);
        Assert.Empty(toggle.ValidateParameters(Act("1", """, "property": "IsActive" """).Parameters));
        Assert.Contains("/property", toggle.ValidateParameters(Act("1", """, "property": "Name" """).Parameters).Select(e => e.Pointer));
        Assert.Equal("Kept.", (await toggle.ExecuteAsync(Act("1", """, "property": "IsActive" """), CancellationToken.None)).FormError!.Resolve(new CultureInfo("en")));
        Assert.True((await toggle.ExecuteAsync(Act("2", """, "property": "IsActive" """), CancellationToken.None)).Ok);
        Assert.False((await new EntityDeleteAction(scopes, Crews).ExecuteAsync(Act("2", ""), CancellationToken.None)).Ok);   // the right to edit is not the right to delete
        Assert.False(await new EntityDeleteAction(scopes, Crews).MayAsync(Act("2", ""), CancellationToken.None));
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        Assert.Equal([true, false], ctx.Crews.OrderBy(c => c.CrewId).Select(c => c.IsActive).ToArray());
    }
}
