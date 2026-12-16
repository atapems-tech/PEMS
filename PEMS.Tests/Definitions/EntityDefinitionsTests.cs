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
        Assert.Equal(["code", "name", "isActive", "materialUOMId"], first.Keys);       // only the exposed fields, camel case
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

    [Fact]
    public async Task A_grid_limit_caps_the_rows_under_the_default_sort_and_the_user_works_within_them()
    {
        var (scopes, db) = Setup(); SeedUnits(db);
        var grid = new EntityGridProvider(scopes, Catalog);
        GridDataRequest Capped(string? limit, params (string, string)[] query)
            => new(GridRequest.FromQuery(query.Select(q => new KeyValuePair<string, string?>(q.Item1, q.Item2))), "en", ["Admin"], "x",
                new Dictionary<string, string?> { ["entity"] = "MaterialUOM", ["fields"] = """["Code","CreatedDate"]""", ["search"] = "[]", ["sort"] = """["-CreatedDate"]""", ["limit"] = limit });
        List<string> Codes((IReadOnlyList<object> Items, int Total) page) => Rows(page).Select(r => (string)r["code"]!).ToList();

        // the newest two units only (SCRUM-1076): the total and the pages never pass the cap
        var newest = await grid.QueryAsync(Capped("2"), CancellationToken.None);
        Assert.Equal(2, newest.Total);
        Assert.Equal(["OLD", "M"], Codes(newest));
        var second = await grid.QueryAsync(Capped("2", ("pageSize", "1"), ("page", "2")), CancellationToken.None);
        Assert.Equal(2, second.Total);
        Assert.Equal(["M"], Codes(second));
        Assert.Empty(Codes(await grid.QueryAsync(Capped("2", ("pageSize", "1"), ("page", "3")), CancellationToken.None)));
        // the user's sort and filters work within the capped rows: the oldest unit never comes back
        Assert.Equal(["M", "OLD"], Codes(await grid.QueryAsync(Capped("2", ("sort", "code")), CancellationToken.None)));
        Assert.Empty(Codes(await grid.QueryAsync(Capped("2", ("f.code", "eq:KG")), CancellationToken.None)));
        // without a limit every row is reached
        Assert.Equal(3, (await grid.QueryAsync(Capped(null), CancellationToken.None)).Total);

        // the limit is checked at load: a whole number from 1 to 5000, as the entity-options limit
        string[] Errors(string limit) => grid.ValidateParameters(JsonNode.Parse($$"""{ "entity": "Warehouse", "fields": ["Code"], "limit": {{limit}} }""")!.AsObject()).Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Errors("20"));
        Assert.Empty(Errors("5000"));
        Assert.Equal(["/limit wrong-type"], Errors("0"));
        Assert.Equal(["/limit wrong-type"], Errors("5001"));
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

    // ---- SCRUM-1054: the label template (E2) and the options' where, order and cap (E4)

    [Fact]
    public void A_label_is_a_property_or_a_template_whose_empty_parts_drop_with_their_joining_text()
    {
        string Show(string label, Dictionary<string, string?> row, string? fallback = null) => EntityLabel.Format(label, f => row.GetValueOrDefault(f), fallback);
        var unit = new Dictionary<string, string?> { ["Code"] = "KG", ["Name"] = "Kilogram", ["Description"] = "Mass" };
        Assert.Equal("Kilogram", Show("Name", unit));                                                   // a property name, as before
        Assert.Equal("KG - Kilogram", Show("{Code} - {Name}", unit));
        Assert.Equal("Kilogram", Show("{Code} - {Name}", new() { ["Code"] = "", ["Name"] = "Kilogram" }));   // no code: the code and its " - " go
        Assert.Equal("KG", Show("{Code} - {Name}", new() { ["Code"] = "KG" }));
        Assert.Equal("Kilogram", Show("{Name} ({Code})", new() { ["Name"] = "Kilogram" }));              // the closing text belongs to the last part
        Assert.Equal("KG Mass", Show("{Code} {Name} {Description}", new() { ["Code"] = "KG", ["Description"] = "Mass" }));
        Assert.Equal("Mass", Show("{Code} - {Name}", new() { ["Description"] = "Mass" }, fallback: "Description"));   // nothing shown: the fallback
        Assert.Equal("", Show("{Code} - {Name}", new()));
        Assert.Equal(["Code", "Name"], EntityLabel.Fields("{Code} - {Name} ({Code})"));
        Assert.Equal(["Name"], EntityLabel.Fields("Name"));
        Assert.True(EntityLabel.IsWellFormed("{Code} - {Name}"));
        Assert.True(EntityLabel.IsWellFormed("Name"));
        Assert.False(EntityLabel.IsWellFormed("{Code"));
        Assert.False(EntityLabel.IsWellFormed("{}"));
        Assert.False(EntityLabel.IsWellFormed(" "));
    }

    private static DataSourceRequest UnitOptions(params (string Key, string Value)[] extra)
    {
        var parameters = new Dictionary<string, string?> { ["entity"] = "MaterialUOM", ["value"] = "MaterialUOMId", ["label"] = "Name" };
        foreach (var (k, v) in extra) parameters[k] = v;
        return new DataSourceRequest("en", ["x"], "x", parameters);
    }

    private static async Task<string[]> Labels(EntityOptionsProvider options, params (string Key, string Value)[] extra)
        => (await options.LoadAsync(UnitOptions(extra), CancellationToken.None)).Select(o => o.Label.Resolve(new CultureInfo("en"))).ToArray();

    [Fact]
    public async Task The_options_take_a_label_template_a_where_an_order_and_a_cap()
    {
        var (scopes, db) = Setup(); SeedUnits(db);
        var options = new EntityOptionsProvider(scopes, Catalog);
        Assert.Equal(["KG - Kilogram", "M - Metre"], await Labels(options, ("label", "{Code} - {Name}"), ("active", "IsActive")));
        Assert.Equal(["Mass", "Metre", "Old unit"], await Labels(options, ("label", "{Description}"), ("labelFallback", "Name")));
        // where: a plain value is equality, an operator goes through the grid's filters
        Assert.Equal(["Metre"], await Labels(options, ("where", """{ "Code": "M" }""")));
        Assert.Equal(["Kilogram", "Old unit"], await Labels(options, ("where", """{ "Code": { "ne": "M" } }""")));
        // orderBy keeps its order instead of the label's; limit caps the rows
        Assert.Equal(["Old unit", "Metre", "Kilogram"], await Labels(options, ("orderBy", """["-CreatedDate"]""")));
        Assert.Equal(["Kilogram", "Metre"], await Labels(options, ("orderBy", "CreatedDate"), ("limit", "2")));
        Assert.Equal(["Old unit"], await Labels(options, ("orderBy", """["IsActive","Name"]"""), ("limit", "1")));

        IEnumerable<string> Errors(string json) => options.ValidateParameters(JsonNode.Parse(json)!.AsObject()).Select(e => e.Pointer + " " + e.Code);
        Assert.Empty(Errors("""{"entity":"MaterialUOM","value":"MaterialUOMId","label":"{Code} - {Name}","labelFallback":"Name","where":{"IsActive":true},"orderBy":["-CreatedDate"],"limit":200}"""));
        Assert.Contains("/label not-readable", Errors("""{"entity":"MaterialUOM","value":"MaterialUOMId","label":"{Code} - {Nope}"}"""));
        Assert.Contains("/label not-readable", Errors("""{"entity":"MaterialUOM","value":"MaterialUOMId","label":"{Code"}"""));
        Assert.Contains("/labelFallback not-readable", Errors("""{"entity":"MaterialUOM","value":"MaterialUOMId","label":"Name","labelFallback":"Nope"}"""));
        Assert.Contains("/orderBy not-readable", Errors("""{"entity":"MaterialUOM","value":"MaterialUOMId","label":"Name","orderBy":["-Nope"]}"""));
        Assert.Contains("/limit wrong-type", Errors("""{"entity":"MaterialUOM","value":"MaterialUOMId","label":"Name","limit":0}"""));
        Assert.Contains("/limit wrong-type", Errors("""{"entity":"MaterialUOM","value":"MaterialUOMId","label":"Name","limit":5001}"""));
        Assert.Empty(Errors("""{"entity":"MaterialUOM","value":"MaterialUOMId","label":"Name","limit":5000}"""));   // SCRUM-1076: up to 5000 (a list capped at 3000 before keeps its cap)
        Assert.Equal((5000, 2000), (EntityOptionsProvider.MaxRows, EntityOptionsProvider.DefaultRows));   // the default without a limit stays 2000
        Assert.NotEmpty(Errors("""{"entity":"MaterialUOM","value":"MaterialUOMId","label":"Name","where":{"Nope":1}}"""));
    }

    [Fact]
    public async Task Under_a_read_grant_the_options_read_only_granted_fields_in_the_label_where_and_order()
    {
        var (scopes, db) = Setup(permission => permission != "Units.View");   // Orders.Create grants Name and IsActive only
        SeedUnits(db);
        var options = new EntityOptionsProvider(scopes, Granted);
        Assert.Equal(["Kilogram", "Metre"], await Labels(options, ("label", "{Name}"), ("where", """{ "IsActive": true }"""), ("orderBy", "Name")));
        Assert.Empty(await Labels(options, ("label", "{Code} - {Name}")));            // Code is not granted
        Assert.Empty(await Labels(options, ("labelFallback", "Code")));
        Assert.Empty(await Labels(options, ("where", """{ "Code": "M" }""")));
        Assert.Empty(await Labels(options, ("orderBy", "-CreatedDate")));
    }

    [Fact]
    public async Task SCRUM_1301_the_options_gate_answers_for_the_where_and_its_lookups_as_the_load_does()
    {
        var (scopes, db) = Setup(permission => permission != "Units.View");   // Orders.Create grants Name and IsActive only
        SeedUnits(db);
        var options = new EntityOptionsProvider(scopes, Granted);
        var full = new EntityOptionsProvider(Setup().Scopes, Granted);
        Task<bool> May(EntityOptionsProvider provider, string where, string? unit = null)
            => provider.MayAsync(UnitOptions(("where", where)) with { Query = unit is null ? null : new Dictionary<string, string?> { ["unit"] = unit } }, CancellationToken.None);

        Assert.True(await May(options, """{ "IsActive": true }"""));
        Assert.False(await May(options, """{ "Code": "M" }"""));                                         // Code is not granted
        Assert.False(await May(options, """{ "$or": [ { "Name": "Metre" }, { "Code": "KG" } ] }"""));   // nor in a branch of an OR group
        Assert.True(await May(full, """{ "Code": "M" }"""));

        // a parameter the request does not give yet: no value of it would open an ungranted field; an optional one is dropped with its condition until it is given
        Assert.True(await May(options, """{ "Name": "param:unit" }"""));
        Assert.False(await May(options, """{ "Code": "param:unit" }"""));
        Assert.True(await May(options, """{ "Code": "param:unit?" }"""));
        Assert.False(await May(options, """{ "Code": "param:unit?" }""", "M"));

        // a lookup of the where: its entity must be readable for the property it gives
        const string ofCode = """{ "Name": { "eq": { "entity": "MaterialUOM", "key": "param:unit", "property": "Code" } } }""";
        const string ofName = """{ "Name": { "eq": { "entity": "MaterialUOM", "key": "param:unit", "property": "Name" } } }""";
        int metre; using (var ctx = PemsDbContextFactory.CreateInMemory(db)) metre = ctx.MaterialUOMs.Single(u => u.Code == "M").MaterialUOMId;
        var key = metre.ToString(CultureInfo.InvariantCulture);
        Assert.True(await May(options, ofName, key));
        Assert.True(await May(options, ofName));
        Assert.False(await May(options, ofCode, key));
        Assert.False(await May(options, ofCode));
        Assert.True(await May(full, ofCode, key));
        async Task<string[]> Loaded(string where) => (await options.LoadAsync(UnitOptions(("where", where)) with { Query = new Dictionary<string, string?> { ["unit"] = key } }, CancellationToken.None))
            .Select(o => o.Label.Resolve(new CultureInfo("en"))).ToArray();
        Assert.Equal(["Metre"], await Loaded(ofName));
        Assert.Empty(await Loaded(ofCode));
        Assert.Empty(await Loaded("""{ "Code": "param:unit" }"""));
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

    // ---- SCRUM-1064 (B2): the write transform (a default when blank) and the signed-in user values of a write

    [Fact]
    public async Task A_transform_default_fills_a_blank_value_before_the_required_check_and_keeps_a_given_one()
    {
        var (scopes, db) = Setup();
        var create = new EntityCreateAction(scopes, Catalog);
        var p = JsonNode.Parse("""{"entity":"MaterialUOM","map":{"code":"Code","name":"Name","conversionFactor":"ConversionFactor"},"required":["Code","Name"],"transform":{"Name":[{"kind":"default","value":"Unnamed"}],"ConversionFactor":[{"kind":"default","value":1,"blankBelow":0.001}]}}""")!.AsObject();
        ActionInvocation Act(params (string, string?)[] values) => new(values.ToDictionary(v => v.Item1, v => v.Item2), "en", ["Admin"], "x", p);
        Assert.Empty(create.ValidateParameters(p));
        Assert.True((await create.ExecuteAsync(Act(("code", "A"), ("name", " "), ("conversionFactor", "")), CancellationToken.None)).Ok);   // blank: the defaults, and Name passes required
        Assert.True((await create.ExecuteAsync(Act(("code", "B"), ("name", "Bee"), ("conversionFactor", "0")), CancellationToken.None)).Ok);  // 0 is below blankBelow
        Assert.True((await create.ExecuteAsync(Act(("code", "C"), ("name", "Sea"), ("conversionFactor", "2.5")), CancellationToken.None)).Ok); // given values stay
        Assert.Contains("code", (await create.ExecuteAsync(Act(("code", " "), ("name", "x")), CancellationToken.None)).FieldErrors!.Keys);   // a property without steps is required as posted
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        var rows = await ctx.MaterialUOMs.OrderBy(u => u.Code).Select(u => new { u.Code, u.Name, u.ConversionFactor }).ToListAsync();
        Assert.Equal(["A Unnamed 1", "B Bee 1", "C Sea 2.5"], rows.Select(r => $"{r.Code} {r.Name} {r.ConversionFactor?.ToString(CultureInfo.InvariantCulture)}"));
    }

    [Fact]
    public async Task A_write_takes_the_signed_in_user_s_values_and_a_user_without_an_employee_leaves_it_empty()
    {
        var db = "ent-" + Guid.NewGuid();
        var user = new FakeCurrentUserContext { EmployeeId = 11 };
        var sp = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new Access(_ => true))
            .AddSingleton<ICurrentUserContext>(user).BuildServiceProvider();
        var scopes = sp.GetRequiredService<IServiceScopeFactory>();
        var catalog = new EntityCatalog().Add<TaskItem>("TaskItemId", e => e.Readable("Title", "AssignedToEmployeeId", "AssignedByName").Writable("Title", "AssignedToEmployeeId", "AssignedByName"));
        var p = JsonNode.Parse("""{"entity":"TaskItem","map":{"title":"Title","assignee":"AssignedToEmployeeId"},"transform":{"AssignedToEmployeeId":[{"kind":"default","value":"$user.employeeId"}]},"defaults":{"AssignedByName":"$user.name"}}""")!.AsObject();
        ActionInvocation Act(params (string, string?)[] values) => new(values.ToDictionary(v => v.Item1, v => v.Item2), "en", ["Admin"], "ana", p);
        var create = new EntityCreateAction(scopes, catalog);
        Assert.True((await create.ExecuteAsync(Act(("title", "mine"), ("assignee", "")), CancellationToken.None)).Ok);
        Assert.True((await create.ExecuteAsync(Act(("title", "given"), ("assignee", "12")), CancellationToken.None)).Ok);
        user.EmployeeId = null;
        Assert.True((await create.ExecuteAsync(Act(("title", "nobody's"), ("assignee", null)), CancellationToken.None)).Ok);
        int id;
        using (var before = PemsDbContextFactory.CreateInMemory(db)) id = (await before.TaskItems.SingleAsync(t => t.Title == "nobody's")).TaskItemId;
        user.EmployeeId = 13;
        Assert.True((await new EntityUpdateAction(scopes, catalog).ExecuteAsync(Act(("id", id.ToString(CultureInfo.InvariantCulture)), ("title", "now mine"), ("assignee", " ")), CancellationToken.None)).Ok);
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        var rows = await ctx.TaskItems.OrderBy(t => t.TaskItemId).Select(t => new { t.Title, t.AssignedToEmployeeId, t.AssignedByName }).ToListAsync();
        Assert.Equal(["mine 11 ana", "given 12 ana", "now mine 13 ana"], rows.Select(r => $"{r.Title} {r.AssignedToEmployeeId?.ToString(CultureInfo.InvariantCulture)} {r.AssignedByName}"));

        IEnumerable<string> Errors(string json) => create.ValidateParameters(JsonNode.Parse(json)!.AsObject()).Select(e => e.Pointer + " " + e.Code);
        Assert.Empty(Errors(p.ToJsonString()));
        Assert.Contains("/transform/Title/0/value wrong-type", Errors("""{"entity":"TaskItem","map":{"title":"Title"},"transform":{"Title":[{"kind":"default","value":"$user.employeeId"}]}}"""));
        Assert.Contains("/defaults/AssignedToEmployeeId wrong-type", Errors("""{"entity":"TaskItem","map":{"title":"Title"},"defaults":{"AssignedToEmployeeId":"$user.name"}}"""));
        Assert.Contains("/transform/Title/0/kind unknown-kind", Errors("""{"entity":"TaskItem","map":{"title":"Title"},"transform":{"Title":[{"kind":"shout"}]}}"""));
        Assert.Contains("/transform/Title/0/value required", Errors("""{"entity":"TaskItem","map":{"title":"Title"},"transform":{"Title":[{"kind":"default"}]}}"""));
        Assert.Contains("/transform/Title/0/blankBelow wrong-type", Errors("""{"entity":"TaskItem","map":{"title":"Title"},"transform":{"Title":[{"kind":"default","value":"x","blankBelow":1}]}}"""));
        Assert.Contains("/transform/Nope not-writable", Errors("""{"entity":"TaskItem","map":{"title":"Title"},"transform":{"Nope":[]}}"""));
        Assert.Contains("/transform wrong-type", Errors("""{"entity":"TaskItem","map":{"title":"Title"},"transform":[]}"""));
    }

    // ---- SCRUM-1093 (B5): the normalize kinds of a transform (upper, lower, list) and a unique separated list against other properties

    [Fact]
    public async Task Normalize_steps_and_a_unique_list_check_the_items_against_the_other_rows()
    {
        var (scopes, db) = Setup();
        var catalog = new EntityCatalog().Add<Discipline>("DisciplineId", e => e.Readable("Code", "Name", "ImportAliases").Writable("Code", "Name", "ImportAliases"));
        var create = new EntityCreateAction(scopes, catalog);
        var p = JsonNode.Parse("""{"entity":"Discipline","map":{"code":"Code","name":"Name","aliases":"ImportAliases"},"required":["Code"],"transform":{"Code":[{"kind":"lower"}],"ImportAliases":[{"kind":"list","separator":";"}]},"unique":[{"fields":["ImportAliases"],"separator":";","against":["Code","ImportAliases"],"ignoreEmpty":true,"message":{"en":"Taken.","fa":"تکراری است."}}]}""")!.AsObject();
        ActionInvocation Act(params (string, string?)[] values) => new(values.ToDictionary(v => v.Item1, v => v.Item2), "en", ["Admin"], "x", p);
        Assert.Empty(create.ValidateParameters(p));
        Assert.True((await create.ExecuteAsync(Act(("code", " AB "), ("name", "First"), ("aliases", " x ;; Y;x ")), CancellationToken.None)).Ok);   // joined with the separator
        Assert.True((await create.ExecuteAsync(Act(("code", "CD"), ("name", "Second"), ("aliases", " ; ")), CancellationToken.None)).Ok);             // no item: blank, not checked
        Assert.Equal("Taken.", (await create.ExecuteAsync(Act(("code", "EF"), ("name", "Third"), ("aliases", "z;y")), CancellationToken.None)).FieldErrors!["aliases"].Resolve(new CultureInfo("en")));
        Assert.False((await create.ExecuteAsync(Act(("code", "EF"), ("name", "Third"), ("aliases", "AB")), CancellationToken.None)).Ok);   // another row's code
        Assert.True((await create.ExecuteAsync(Act(("code", "EF"), ("name", "Third"), ("aliases", "first;a")), CancellationToken.None)).Ok);   // Name is not compared; "a" is only part of "ab"
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            var rows = await ctx.Disciplines.OrderBy(d => d.Name).Select(d => new { d.Code, d.ImportAliases }).ToListAsync();
            Assert.Equal(["ab x;Y", "cd ", "ef first;a"], rows.Select(r => $"{r.Code} {r.ImportAliases}"));
        }

        IEnumerable<string> Errors(string json) => create.ValidateParameters(JsonNode.Parse(json)!.AsObject()).Select(e => e.Pointer + " " + e.Code);
        Assert.Contains("/transform/ConversionFactor/0/kind wrong-type", new EntityCreateAction(scopes, Catalog).ValidateParameters(JsonNode.Parse("""{"entity":"MaterialUOM","map":{"code":"Code"},"transform":{"ConversionFactor":[{"kind":"upper"}]}}""")!.AsObject()).Select(e => e.Pointer + " " + e.Code));
        Assert.Contains("/transform/Code/0/separator required", Errors("""{"entity":"Discipline","map":{"code":"Code"},"transform":{"Code":[{"kind":"list"}]}}"""));
        Assert.Contains("/transform/Code/0/join wrong-type", Errors("""{"entity":"Discipline","map":{"code":"Code"},"transform":{"Code":[{"kind":"list","separator":",","join":1}]}}"""));
        Assert.Contains("/unique/0/separator wrong-fields", Errors("""{"entity":"Discipline","map":{"code":"Code"},"unique":[{"fields":["Code","Name"],"separator":",","against":["Code"]}]}"""));
        Assert.Contains("/unique/0/against unknown-field", Errors("""{"entity":"Discipline","map":{"code":"Code"},"unique":[{"fields":["ImportAliases"],"separator":",","against":["Nope"]}]}"""));
        Assert.Contains("/unique/0/against wrong-fields", Errors("""{"entity":"Discipline","map":{"code":"Code"},"unique":[{"fields":["ImportAliases"],"against":["Code"]}]}"""));
    }

    // ---- SCRUM-1083 (B8): the compute and copyFrom kinds of a transform

    [Fact]
    public async Task CopyFrom_copies_a_related_row_s_value_through_a_hop_with_its_own_read_right_and_falls_back_when_blank()
    {
        var (scopes, db) = Setup();
        using (var seed = PemsDbContextFactory.CreateInMemory(db))
        {
            var point = new ConditionMonitoringPoint { EquipmentId = 7, VariableType = "Vibration", Tag = "P-1" };
            seed.ConditionMonitoringPoints.Add(point);
            seed.SaveChanges();
            seed.ConditionReadings.AddRange(new ConditionReading { ConditionMonitoringPointId = point.ConditionMonitoringPointId, ReadingDate = new DateTime(2026, 5, 1, 8, 30, 0), Value = 4, EvaluationStatus = "Alarm" },
                new ConditionReading { ConditionMonitoringPointId = point.ConditionMonitoringPointId, ReadingDate = new DateTime(2026, 5, 2), Value = 1, Notes = "Seen leak" });
            seed.SaveChanges();
        }
        int[] readings;
        using (var ctx = PemsDbContextFactory.CreateInMemory(db)) readings = await ctx.ConditionReadings.OrderBy(r => r.ReadingDate).Select(r => r.ConditionReadingId).ToArrayAsync();
        var catalog = new EntityCatalog()
            .Add<ConditionMonitoringPoint>("ConditionMonitoringPointId", e => e.Read("Points.View").Readable("EquipmentId", "Tag"))
            .Add<ConditionReading>("ConditionReadingId", e => e.Read("Readings.View").Readable("ConditionMonitoringPointId", "ReadingDate", "EvaluationStatus", "Notes"))
            .Add<Finding>("FindingId", e => e.Readable("EquipmentId", "ConditionReadingId", "ObservedAt", "Description", "Condition", "Status").Writable("ConditionReadingId", "Description", "Condition", "Status"));
        var p = JsonNode.Parse("""
            {"entity":"Finding","map":{"reading":"ConditionReadingId","description":"Description"},"required":["Description","Condition"],"defaults":{"Status":"Open"},
             "transform":{
               "EquipmentId":[{"kind":"copyFrom","entity":"ConditionMonitoringPoint","key":{"entity":"ConditionReading","key":"reading","property":"ConditionMonitoringPointId"},"property":"EquipmentId"}],
               "ObservedAt":[{"kind":"copyFrom","entity":"ConditionReading","key":"reading","property":"ReadingDate"}],
               "Condition":[{"kind":"copyFrom","entity":"ConditionReading","key":"reading","property":"Notes"},{"kind":"copyFrom","entity":"ConditionReading","key":"reading","property":"EvaluationStatus","whenBlank":true},{"kind":"default","value":"Unknown"}]}}
            """)!.AsObject();
        ActionInvocation Act(params (string, string?)[] values) => new(values.ToDictionary(v => v.Item1, v => v.Item2), "en", ["Admin"], "x", p);
        var create = new EntityCreateAction(scopes, catalog);
        Assert.Empty(create.ValidateParameters(p));
        Assert.True((await create.ExecuteAsync(Act(("reading", readings[0].ToString(CultureInfo.InvariantCulture)), ("description", "alarm")), CancellationToken.None)).Ok);   // no notes: the status
        Assert.True((await create.ExecuteAsync(Act(("reading", readings[1].ToString(CultureInfo.InvariantCulture)), ("description", "noted")), CancellationToken.None)).Ok);   // notes given: the fallback is not used
        Assert.True((await create.ExecuteAsync(Act(("reading", ""), ("description", "none")), CancellationToken.None)).Ok);                                                     // a blank id copies nothing
        var missing = await create.ExecuteAsync(Act(("reading", "999"), ("description", "lost")), CancellationToken.None);
        Assert.Equal("The related record was not found.", missing.FormError!.Resolve(new CultureInfo("en")));
        Assert.Equal("رکورد مرتبط پیدا نشد.", missing.FormError.Resolve(new CultureInfo("fa")));
        var denied = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new Access(permission => permission != "Readings.View"))
            .BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var unread = await new EntityCreateAction(denied, catalog).ExecuteAsync(Act(("reading", readings[0].ToString(CultureInfo.InvariantCulture)), ("description", "x")), CancellationToken.None);
        Assert.Equal("The related record was not found.", unread.FormError!.Resolve(new CultureInfo("en")));   // the source's own read right: not read, so not found
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            var rows = await ctx.Findings.OrderBy(f => f.FindingId).Select(f => new { f.Description, f.EquipmentId, f.ObservedAt, f.Condition, f.Status }).ToListAsync();
            Assert.Equal(["alarm 7 2026-05-01T08:30:00 Alarm Open", "noted 7 2026-05-02T00:00:00 Seen leak Open"], rows.Take(2).Select(r => $"{r.Description} {r.EquipmentId} {r.ObservedAt:s} {r.Condition} {r.Status}"));
            Assert.Equal("none 0 Unknown", $"{rows[2].Description} {rows[2].EquipmentId} {rows[2].Condition}");
            Assert.Equal(3, rows.Count);
        }

        IEnumerable<string> Errors(string json) => create.ValidateParameters(JsonNode.Parse(json)!.AsObject()).Select(e => e.Pointer + " " + e.Code);
        Assert.Contains("/transform/Condition/0/entity unknown-entity", Errors("""{"entity":"Finding","map":{"reading":"ConditionReadingId"},"transform":{"Condition":[{"kind":"copyFrom","entity":"Nope","key":"reading","property":"Notes"}]}}"""));
        Assert.Contains("/transform/Condition/0/property not-readable", Errors("""{"entity":"Finding","map":{"reading":"ConditionReadingId"},"transform":{"Condition":[{"kind":"copyFrom","entity":"ConditionReading","key":"reading","property":"Value"}]}}"""));
        Assert.Contains("/transform/Condition/0/key required", Errors("""{"entity":"Finding","map":{"reading":"ConditionReadingId"},"transform":{"Condition":[{"kind":"copyFrom","entity":"ConditionReading","property":"Notes"}]}}"""));
        Assert.Contains("/transform/EquipmentId/0/key/property not-readable", Errors("""{"entity":"Finding","map":{"reading":"ConditionReadingId"},"transform":{"EquipmentId":[{"kind":"copyFrom","entity":"ConditionMonitoringPoint","key":{"entity":"ConditionReading","key":"reading","property":"Source"},"property":"EquipmentId"}]}}"""));
        Assert.Contains("/transform/Condition/0/whenBlank wrong-type", Errors("""{"entity":"Finding","map":{"reading":"ConditionReadingId"},"transform":{"Condition":[{"kind":"copyFrom","entity":"ConditionReading","key":"reading","property":"Notes","whenBlank":"yes"}]}}"""));
    }

    [Fact]
    public async Task CopyFrom_reads_with_a_field_grant_that_covers_the_copied_property_while_the_grid_keeps_the_rest_of_the_record_to_the_full_read()
    {
        // SCRUM-1086 (B8): an inspection is read with Inspection.View; a finding creator holds a grant on the fields a finding copies, and copies them, but does not read the record
        var (scopes, db) = Setup(permission => permission is null || permission == "CMFinding.Create");
        using (var seed = PemsDbContextFactory.CreateInMemory(db))
        {
            seed.InspectionRecords.Add(new InspectionRecord { EquipmentId = 7, InspectionType = "Visual", InspectionDate = new DateTime(2026, 6, 1), Condition = "Poor", Inspector = "A. Inspector" });
            seed.SaveChanges();
        }
        int inspection;
        using (var ctx = PemsDbContextFactory.CreateInMemory(db)) inspection = await ctx.InspectionRecords.Select(r => r.InspectionRecordId).SingleAsync();
        var catalog = new EntityCatalog()
            .Add<InspectionRecord>("InspectionRecordId", e => e.Read("Inspection.View").Readable("EquipmentId", "InspectionDate", "Condition", "Result", "Inspector")
                .ReadFields("CMFinding.Create", "EquipmentId", "InspectionDate", "Condition", "Result"))
            .Add<Finding>("FindingId", e => e.Readable("EquipmentId", "InspectionRecordId", "ObservedAt", "Description", "Condition", "Status").Writable("InspectionRecordId", "Description", "Condition", "Status"));
        JsonObject Def(string copied) => JsonNode.Parse("""{"entity":"Finding","map":{"inspection":"InspectionRecordId","description":"Description"},"defaults":{"Status":"Open"},"transform":{"EquipmentId":[{"kind":"copyFrom","entity":"InspectionRecord","key":"inspection","property":"EquipmentId"}],"Condition":[{"kind":"copyFrom","entity":"InspectionRecord","key":"inspection","property":"COPIED"}]}}""".Replace("COPIED", copied))!.AsObject();
        ActionInvocation Act(JsonObject p) => new(new Dictionary<string, string?> { ["inspection"] = inspection.ToString(CultureInfo.InvariantCulture), ["description"] = "seen" }, "en", ["Planner"], "x", p);
        var create = new EntityCreateAction(scopes, catalog);
        Assert.True((await create.ExecuteAsync(Act(Def("Condition")), CancellationToken.None)).Ok);                         // the granted fields copy
        var outside = await create.ExecuteAsync(Act(Def("Inspector")), CancellationToken.None);                            // a field outside the grant does not
        Assert.Equal("The related record was not found.", outside.FormError!.Resolve(new CultureInfo("en")));
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
            Assert.Equal("7 Poor", await ctx.Findings.Select(f => f.EquipmentId + " " + f.Condition).SingleAsync());
        // the grid: the finding creator reads the granted fields only; the full read sees the rest, as before
        GridDataRequest Fields(string fields) => new(GridRequest.FromQuery([]), "en", ["Planner"], "x", new Dictionary<string, string?> { ["entity"] = "InspectionRecord", ["fields"] = fields, ["search"] = "[]" });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new EntityGridProvider(scopes, catalog).QueryAsync(Fields("""["Inspector"]"""), CancellationToken.None));
        Assert.Equal(1, (await new EntityGridProvider(scopes, catalog).QueryAsync(Fields("""["Condition"]"""), CancellationToken.None)).Total);
        var viewer = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new Access(permission => permission is null || permission == "Inspection.View"))
            .BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        Assert.Equal(1, (await new EntityGridProvider(viewer, catalog).QueryAsync(Fields("""["Inspector"]"""), CancellationToken.None)).Total);
        Assert.True((await new EntityCreateAction(viewer, catalog).ExecuteAsync(Act(Def("Inspector")), CancellationToken.None)).Ok);   // the full read copies any readable field, as before
    }

    [Fact]
    public async Task Compute_sets_a_value_from_an_expression_over_the_row_and_the_posted_values_and_refuses_one_that_cannot_be_worked_out()
    {
        var (scopes, db) = Setup();
        var create = new EntityCreateAction(scopes, Catalog);
        var p = JsonNode.Parse("""{"entity":"MaterialUOM","map":{"code":"Code","name":"Name"},"required":["Code","Name"],"transform":{"Name":[{"kind":"compute","expression":"lower(row.Code) + ' unit'","whenBlank":true}],"ConversionFactor":[{"kind":"compute","expression":"number(values.factor) * 2"}]}}""")!.AsObject();
        ActionInvocation Act(JsonObject parameters, params (string, string?)[] values) => new(values.ToDictionary(v => v.Item1, v => v.Item2), "en", ["Admin"], "x", parameters);
        Assert.Empty(create.ValidateParameters(p));
        Assert.True((await create.ExecuteAsync(Act(p, ("code", " KG "), ("name", ""), ("factor", "1.5")), CancellationToken.None)).Ok);    // blank name: worked out, and it passes required
        Assert.True((await create.ExecuteAsync(Act(p, ("code", "M"), ("name", "Metre"), ("factor", "2")), CancellationToken.None)).Ok);    // whenBlank keeps a given name
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            var rows = await ctx.MaterialUOMs.OrderBy(u => u.Code).Select(u => new { u.Code, u.Name, u.ConversionFactor }).ToListAsync();
            Assert.Equal(["KG kg unit 3", "M Metre 4"], rows.Select(r => $"{r.Code} {r.Name} {r.ConversionFactor?.ToString(CultureInfo.InvariantCulture)}"));
        }
        foreach (var expression in new[] { "-values.code", "['a', 'b']" })   // a type error, and a list for a text
        {
            var bad = JsonNode.Parse($$$"""{"entity":"MaterialUOM","map":{"code":"Code","name":"Name"},"transform":{"Name":[{"kind":"compute","expression":"{{{expression}}}"}]}}""")!.AsObject();
            var refused = await create.ExecuteAsync(Act(bad, ("code", "X"), ("name", "y")), CancellationToken.None);
            Assert.Equal("The value could not be worked out.", refused.FormError!.Resolve(new CultureInfo("en")));
            Assert.Equal("مقدار محاسبه نشد.", refused.FormError.Resolve(new CultureInfo("fa")));
        }
        using (var after = PemsDbContextFactory.CreateInMemory(db)) Assert.Equal(2, await after.MaterialUOMs.CountAsync());

        IEnumerable<string> Errors(string json) => create.ValidateParameters(JsonNode.Parse(json)!.AsObject()).Select(e => e.Pointer + " " + e.Code);
        Assert.Contains("/transform/Name/0/expression required", Errors("""{"entity":"MaterialUOM","map":{"code":"Code"},"transform":{"Name":[{"kind":"compute"}]}}"""));
        Assert.Contains("/transform/Name/0/expression syntax", Errors("""{"entity":"MaterialUOM","map":{"code":"Code"},"transform":{"Name":[{"kind":"compute","expression":"upper(("}]}}"""));
        Assert.Contains("/transform/Name/0/expression unknown-variable", Errors("""{"entity":"MaterialUOM","map":{"code":"Code"},"transform":{"Name":[{"kind":"compute","expression":"item.Code"}]}}"""));
        Assert.Contains("/transform/Name/0/whenBlank wrong-type", Errors("""{"entity":"MaterialUOM","map":{"code":"Code"},"transform":{"Name":[{"kind":"compute","expression":"'a'","whenBlank":1}]}}"""));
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
    [InlineData("BarcodeIdentity", "Barcode.View", null, null)]
    [InlineData("CriticalityAssessment", "CriticalityAssessment.View", null, null)]
    [InlineData("CriticalityAssessmentEvidence", "CriticalityAssessment.View", null, null)]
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

    [Fact]
    public void Equipment_reads_its_class_location_and_parent_for_the_maintenance_and_reliability_definitions()
    {
        var e = Catalog.Get("Equipment")!;
        foreach (var name in new[] { "EquipmentClassId", "FunctionalLocationId", "ParentEquipmentId", "DisciplineId", "ProjectId", "Area", "InstallationDate" })
            Assert.Contains(name, e.Readable);
        Assert.Equal("Equipment.View", e.ReadPermission);
    }

    // ---- row scope (SCRUM-1154): the rows of one user, the bypass permission, one query root for every read and write by id

    /// <summary>The bypass permissions are held by one role each ("Admin", "Manager"): the access of a real user, by role.</summary>
    private sealed class RoleAccess : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
            => Task.FromResult(permission switch
            {
                "Correspondence.Admin" => roles.Contains("Admin"), "Tasks.ViewAll" => roles.Contains("Manager"), "Correspondence.Approve" => roles.Contains("Approver"), _ => true
            });
    }

    private static readonly EntityCatalog Owned = new EntityCatalog()
        .Add<LetterContactGroup>("LetterContactGroupId", e => e.Owner("OwnerUserId", "Correspondence.Admin", sharedWhenEmpty: true)
            .Readable("Name", "OwnerUserId", "IsActive").Writable("Name", "OwnerUserId", "IsActive"))
        .Add<LetterReminder>("LetterReminderId", e => e.Owner("OwnerUserId", "Correspondence.Admin").Readable("LetterId", "OwnerUserId", "IsDone", "Note").Writable("Note", "IsDone"));

    private static (IServiceScopeFactory Scopes, string Db) SetupOwned()
    {
        var db = "own-" + Guid.NewGuid();
        var sp = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new RoleAccess()).BuildServiceProvider();
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        ctx.Users.AddRange(new ApplicationUser { Id = 1, UserName = "ana", FullName = "Ana", EmployeeId = 11 }, new ApplicationUser { Id = 2, UserName = "ben", FullName = "Ben", EmployeeId = 12 });
        ctx.LetterContactGroups.AddRange(new LetterContactGroup { LetterContactGroupId = 1, Name = "Ana's", OwnerUserId = 1 }, new LetterContactGroup { LetterContactGroupId = 2, Name = "Ben's", OwnerUserId = 2 },
            new LetterContactGroup { LetterContactGroupId = 3, Name = "Everyone", OwnerUserId = null });
        ctx.LetterReminders.AddRange(new LetterReminder { LetterReminderId = 1, LetterId = 7, OwnerUserId = 1, Note = "a1" }, new LetterReminder { LetterReminderId = 2, LetterId = 7, OwnerUserId = 1, Note = "a2", IsDone = true },
            new LetterReminder { LetterReminderId = 3, LetterId = 8, OwnerUserId = 2, Note = "b1" });
        ctx.SaveChanges();
        return (sp.GetRequiredService<IServiceScopeFactory>(), db);
    }

    private static GridDataRequest OwnedGrid(string entity, string fields, string? user, params string[] roles)
        => new(GridRequest.FromQuery([]), "en", roles, user, new Dictionary<string, string?> { ["entity"] = entity, ["fields"] = fields, ["search"] = "[]" });

    private static async Task<List<string>> Names(IServiceScopeFactory scopes, string? user, params string[] roles)
        => (await new EntityGridProvider(scopes, Owned).QueryAsync(OwnedGrid("LetterContactGroup", """["Name"]""", user, roles), CancellationToken.None)).Items
            .Cast<Dictionary<string, object?>>().Select(r => (string)r["name"]!).Order().ToList();

    private static ActionInvocation Act(string json, string? user, string[] roles, params (string, string?)[] values)
        => new(values.ToDictionary(v => v.Item1, v => v.Item2), "en", roles, user, JsonNode.Parse(json)!.AsObject());

    [Fact]
    public async Task A_row_scope_shows_the_own_rows_and_the_shared_ones_and_the_bypass_shows_all()
    {
        var (scopes, _) = SetupOwned();
        Assert.Equal(["Ana's", "Everyone"], await Names(scopes, "ana", "Staff"));
        Assert.Equal(["Ben's", "Everyone"], await Names(scopes, "ben", "Staff"));
        Assert.Equal(["Everyone"], await Names(scopes, "nobody", "Staff"));        // an unknown user has no rows of their own (fail closed)
        Assert.Equal(["Everyone"], await Names(scopes, null, "Staff"));
        Assert.Equal(["Ana's", "Ben's", "Everyone"], await Names(scopes, "ana", "Admin"));   // the bypass permission
        // without shared rows nothing is visible to an unknown user
        var reminders = await new EntityGridProvider(scopes, Owned).QueryAsync(OwnedGrid("LetterReminder", """["Note"]""", "nobody", "Staff"), CancellationToken.None);
        Assert.Equal(0, reminders.Total);
    }

    [Fact]
    public async Task The_options_and_the_record_loader_read_only_the_rows_of_the_scope()
    {
        var (scopes, _) = SetupOwned();
        var options = await new EntityOptionsProvider(scopes, Owned).LoadAsync(new DataSourceRequest("en", ["Staff"], "ben", new Dictionary<string, string?> { ["entity"] = "LetterReminder", ["value"] = "LetterReminderId", ["label"] = "Note" }), CancellationToken.None);
        Assert.Equal(["b1"], options.Select(o => o.Label.Resolve(new CultureInfo("en"))));
        var loader = new EntityRecordLoader(scopes, Owned);
        var edit = JsonNode.Parse("""{"entity":"LetterReminder","map":{"note":"Note"}}""")!.AsObject();
        Assert.Null(await loader.LoadAsync(edit, "3", ["Staff"], CancellationToken.None, "ana"));                 // ben's row: not found for ana
        Assert.Equal("b1", (await loader.LoadAsync(edit, "3", ["Staff"], CancellationToken.None, "ben"))!["note"]);
        Assert.Null(await loader.LoadAsync(edit, "3", ["Staff"], CancellationToken.None));                         // no user: no row
        Assert.Equal("b1", (await loader.LoadAsync(edit, "3", ["Admin"], CancellationToken.None, "ana"))!["note"]);
    }

    [Fact]
    public async Task The_aggregate_counts_only_the_rows_of_the_scope()
    {
        var (scopes, _) = SetupOwned();
        var aggregate = new EntityAggregateProvider(scopes, Owned);
        GridDataRequest Count(string user, string role) => new(GridRequest.FromQuery([]), "en", [role], user,
            new Dictionary<string, string?> { ["entity"] = "LetterReminder", ["groupBy"] = "LetterId", ["measures"] = """[{"name":"reminders","fn":"count"}]""" });
        async Task<List<(int, int)>> Groups(string user, string role) => (await aggregate.QueryAsync(Count(user, role), CancellationToken.None)).Items.Cast<Dictionary<string, object?>>()
            .Select(r => (System.Convert.ToInt32(r["letterId"], CultureInfo.InvariantCulture), (int)r["reminders"]!)).ToList();
        Assert.Equal([(7, 2)], await Groups("ana", "Staff"));             // ana's two reminders, on letter 7
        Assert.Equal([(8, 1)], await Groups("ben", "Staff"));
        Assert.Equal([(7, 2), (8, 1)], await Groups("ana", "Admin"));     // the bypass: every row
    }

    [Fact]
    public async Task A_write_by_id_outside_the_scope_is_not_found_and_changes_nothing()
    {
        var (scopes, db) = SetupOwned();
        const string update = """{"entity":"LetterContactGroup","map":{"name":"Name"}}""", toggle = """{"entity":"LetterContactGroup","property":"IsActive"}""", delete = """{"entity":"LetterContactGroup"}""";
        Assert.False((await new EntityUpdateAction(scopes, Owned).ExecuteAsync(Act(update, "ana", ["Staff"], ("id", "2"), ("name", "Mine now")), CancellationToken.None)).Ok);
        Assert.False((await new EntityToggleAction(scopes, Owned).ExecuteAsync(Act(toggle, "ana", ["Staff"], ("id", "2")), CancellationToken.None)).Ok);
        Assert.False((await new EntityDeleteAction(scopes, Owned).ExecuteAsync(Act(delete, "ana", ["Staff"], ("id", "2")), CancellationToken.None)).Ok);
        Assert.False((await new EntityUpdateAction(scopes, Owned).ExecuteAsync(Act(update, "ana", ["Staff"], ("id", "3"), ("name", "Mine now")), CancellationToken.None)).Ok);   // a shared row is read only
        Assert.True((await new EntityUpdateAction(scopes, Owned).ExecuteAsync(Act(update, "ana", ["Staff"], ("id", "1"), ("name", "Ana's list")), CancellationToken.None)).Ok);
        Assert.True((await new EntityUpdateAction(scopes, Owned).ExecuteAsync(Act(update, "ana", ["Admin"], ("id", "3"), ("name", "All of us")), CancellationToken.None)).Ok);   // the bypass writes it
        // the owner cannot be handed to another user without the bypass
        var handOver = await new EntityUpdateAction(scopes, Owned).ExecuteAsync(Act("""{"entity":"LetterContactGroup","map":{"owner":"OwnerUserId"}}""", "ana", ["Staff"], ("id", "1"), ("owner", "2")), CancellationToken.None);
        Assert.False(handOver.Ok);
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        var rows = await ctx.LetterContactGroups.OrderBy(g => g.LetterContactGroupId).ToListAsync();
        Assert.Equal([("Ana's list", (int?)1, true), ("Ben's", 2, true), ("All of us", null, true)], rows.Select(r => (r.Name, r.OwnerUserId, r.IsActive)));
    }

    [Fact]
    public async Task A_create_gets_the_owner_of_the_user_and_the_bypass_may_create_a_shared_row()
    {
        var (scopes, db) = SetupOwned();
        const string create = """{"entity":"LetterContactGroup","map":{"name":"Name","owner":"OwnerUserId"}}""";
        var action = new EntityCreateAction(scopes, Owned);
        Assert.True((await action.ExecuteAsync(Act(create, "ben", ["Staff"], ("name", "Ben 2"), ("owner", "1")), CancellationToken.None)).Ok);   // the posted owner is ignored: ben's own id
        Assert.True((await action.ExecuteAsync(Act(create, "ana", ["Admin"], ("name", "Team")), CancellationToken.None)).Ok);                  // the bypass, no owner: a shared row
        Assert.True((await action.ExecuteAsync(Act(create, "ana", ["Admin"], ("name", "For Ben"), ("owner", "2")), CancellationToken.None)).Ok); // the bypass names the owner
        Assert.False((await action.ExecuteAsync(Act(create, "nobody", ["Staff"], ("name", "Ghost")), CancellationToken.None)).Ok);             // no user id: nothing is written
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        Assert.Equal([("Ben 2", (int?)2), ("Team", null), ("For Ben", 2)], await ctx.LetterContactGroups.Where(g => g.LetterContactGroupId > 3).OrderBy(g => g.LetterContactGroupId).Select(g => ValueTuple.Create(g.Name, g.OwnerUserId)).ToListAsync());
    }

    [Fact]
    public async Task The_rules_of_a_scope_are_ORed_and_an_owner_may_be_matched_by_the_employee_id()
    {
        var (scopes, db) = SetupOwned();   // ana: user 1, employee 11; ben: user 2, employee 12
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            ctx.TaskItems.AddRange(new TaskItem { TaskItemId = 1, Title = "assigned to ana", AssignedToEmployeeId = 11 }, new TaskItem { TaskItemId = 2, Title = "reported by ana", ReporterEmployeeId = 11 },
                new TaskItem { TaskItemId = 3, Title = "assigned by ana", AssignedByApplicationUserId = 1 },
                new TaskItem { TaskItemId = 4, Title = "ben's", AssignedToEmployeeId = 12, ReporterEmployeeId = 12, AssignedByApplicationUserId = 2 }, new TaskItem { TaskItemId = 5, Title = "nobody's" });
            ctx.SaveChanges();
        }
        var catalog = new EntityCatalog().Add<TaskItem>("TaskItemId", e => e.Rows(s => s.Owner("AssignedToEmployeeId", EntityUserKey.EmployeeId).Owner("ReporterEmployeeId", EntityUserKey.EmployeeId)
            .Owner("AssignedByApplicationUserId", stamp: true).Bypass("Correspondence.Admin", "Tasks.ViewAll")).Readable("Title").Writable("Title", "AssignedToEmployeeId"));
        async Task<List<string>> Titles(string user, string role) => (await new EntityGridProvider(scopes, catalog).QueryAsync(OwnedGrid("TaskItem", """["Title"]""", user, role), CancellationToken.None)).Items
            .Cast<Dictionary<string, object?>>().Select(r => (string)r["title"]!).Order().ToList();
        Assert.Equal(["assigned by ana", "assigned to ana", "reported by ana"], await Titles("ana", "Staff"));
        Assert.Equal(["ben's"], await Titles("ben", "Staff"));
        Assert.Equal(5, (await Titles("ben", "Manager")).Count);                   // either bypass permission is enough
        // the stamped owner is the user id; reassigning the task (an owner rule that does not stamp) is an ordinary write
        var create = await new EntityCreateAction(scopes, catalog).ExecuteAsync(Act("""{"entity":"TaskItem","map":{"title":"Title"}}""", "ben", ["Staff"], ("title", "new")), CancellationToken.None);
        Assert.True(create.Ok);
        var reassign = await new EntityUpdateAction(scopes, catalog).ExecuteAsync(Act("""{"entity":"TaskItem","map":{"to":"AssignedToEmployeeId"}}""", "ana", ["Staff"], ("id", "1"), ("to", "12")), CancellationToken.None);
        Assert.True(reassign.Ok);
        using var after = PemsDbContextFactory.CreateInMemory(db);
        Assert.Equal(2, (await after.TaskItems.SingleAsync(t => t.Title == "new")).AssignedByApplicationUserId);
        Assert.Equal(12, (await after.TaskItems.SingleAsync(t => t.TaskItemId == 1)).AssignedToEmployeeId);
    }

    [Fact]
    public void The_catalog_refuses_a_row_scope_that_does_not_fit_the_entity()
    {
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<LetterReminder>("LetterReminderId", e => e.Owner("Ghost")));
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<LetterReminder>("LetterReminderId", e => e.Owner("Note")));                          // not a user id
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<LetterReminder>("LetterReminderId", e => e.Owner("OwnerUserId", sharedWhenEmpty: true)));   // never empty
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<LetterReminder>("LetterReminderId", e => e.Rows(s => s.Bypass("Correspondence.Admin"))));            // no rule
        Assert.Null(new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Readable("Code")).Get("MaterialUOM")!.RowScope);                                 // no scope: nothing changes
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

        var aggregate = new EntityAggregateProvider(scopes, Granted);
        GridDataRequest Count(string groupBy) => new(GridRequest.FromQuery([]), "en", ["x"], "x",
            new Dictionary<string, string?> { ["entity"] = "MaterialUOM", ["groupBy"] = groupBy, ["measures"] = """[{"name":"units","fn":"count"}]""" });
        Assert.Equal(3, (await aggregate.QueryAsync(Count("Name"), CancellationToken.None)).Items.Count);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => aggregate.QueryAsync(Count("Code"), CancellationToken.None));
        // SCRUM-1301: the gate covers the group, the measured values and the plain where as the query does
        Assert.True(await aggregate.MayAsync(Count("Name"), CancellationToken.None));
        Assert.False(await aggregate.MayAsync(Count("Code"), CancellationToken.None));
        GridDataRequest Where(string where) => new(GridRequest.FromQuery([]), "en", ["x"], "x",
            new Dictionary<string, string?> { ["entity"] = "MaterialUOM", ["groupBy"] = "Name", ["measures"] = """[{"name":"units","fn":"count"}]""", ["where"] = where });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => aggregate.QueryAsync(Where("""{ "Code": "KG" }"""), CancellationToken.None));
        Assert.False(await aggregate.MayAsync(Where("""{ "Code": "KG" }"""), CancellationToken.None));
        Assert.True(await aggregate.MayAsync(Where("""{ "IsActive": true }"""), CancellationToken.None));
        Assert.True(await new EntityAggregateProvider(Setup().Scopes, Granted).MayAsync(Where("""{ "Code": "KG" }"""), CancellationToken.None));   // the full read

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

    // ---- SCRUM-1176: membership rules (a related membership table, an attribute of the user's employee)

    private static async Task<List<string>> Read(IServiceScopeFactory scopes, EntityCatalog catalog, string entity, string field, string? user, string role = "Staff")
        => (await new EntityGridProvider(scopes, catalog).QueryAsync(OwnedGrid(entity, $"[\"{field}\"]", user, role), CancellationToken.None)).Items
            .Cast<Dictionary<string, object?>>().Select(r => (string)r[char.ToLowerInvariant(field[0]) + field[1..]]!).Order().ToList();

    [Fact]
    public async Task A_membership_rule_shows_the_rows_of_the_user_s_memberships_and_watches()
    {
        var (scopes, db) = SetupOwned();   // ana: user 1, employee 11; ben: user 2, employee 12
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            ctx.WorkSpaceMembers.AddRange(new WorkSpaceMember { WorkSpaceMemberId = 1, WorkSpaceId = 1, EmployeeId = 11 }, new WorkSpaceMember { WorkSpaceMemberId = 2, WorkSpaceId = 2, EmployeeId = 11, IsActive = false },
                new WorkSpaceMember { WorkSpaceMemberId = 3, WorkSpaceId = 2, EmployeeId = 12, Role = WorkSpaceMemberRoles.Lead });
            ctx.WorkItemWatchers.Add(new WorkItemWatcher { WorkItemWatcherId = 1, TaskItemId = 3, EmployeeId = 11 });
            ctx.TaskItems.AddRange(new TaskItem { TaskItemId = 1, Title = "in 1", WorkSpaceId = 1 }, new TaskItem { TaskItemId = 2, Title = "in 2", WorkSpaceId = 2 },
                new TaskItem { TaskItemId = 3, Title = "watched", WorkSpaceId = 3 }, new TaskItem { TaskItemId = 4, Title = "no space" });
            ctx.SaveChanges();
        }
        var active = new Dictionary<string, object[]> { ["IsActive"] = [true] };
        EntityCatalog Tasks(IReadOnlyDictionary<string, object[]> where, bool shared = false) => new EntityCatalog().Add<TaskItem>("TaskItemId", e => e.Rows(s => s
            .Member<WorkSpaceMember>("WorkSpaceId", "WorkSpaceId", "EmployeeId", where: where, sharedWhenEmpty: shared).Member<WorkItemWatcher>("TaskItemId", "TaskItemId", "EmployeeId")
            .Bypass("Tasks.ViewAll")).Readable("Title"));
        var members = Tasks(active);
        Assert.Equal(["in 1", "watched"], await Read(scopes, members, "TaskItem", "Title", "ana"));   // the active membership of space 1 and the watched task, not the inactive membership of space 2
        Assert.Equal(["in 2"], await Read(scopes, members, "TaskItem", "Title", "ben"));
        Assert.Empty(await Read(scopes, members, "TaskItem", "Title", "nobody"));                    // no user: no row
        Assert.Equal(4, (await Read(scopes, members, "TaskItem", "Title", "ana", "Manager")).Count);   // the bypass
        var leads = Tasks(new Dictionary<string, object[]> { ["IsActive"] = [true], ["Role"] = [WorkSpaceMemberRoles.Lead] });
        Assert.Equal(["watched"], await Read(scopes, leads, "TaskItem", "Title", "ana"));             // a role filter on the membership
        Assert.Equal(["in 2"], await Read(scopes, leads, "TaskItem", "Title", "ben"));
        Assert.Equal(["in 1", "no space", "watched"], await Read(scopes, Tasks(active, shared: true), "TaskItem", "Title", "ana"));   // a task without a space is shared
    }

    [Fact]
    public async Task An_attribute_rule_matches_the_user_s_employee_and_a_membership_may_be_keyed_by_the_user_id()
    {
        var (scopes, db) = SetupOwned();
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            ctx.Employees.AddRange(new Employee { EmployeeId = 11, FirstName = "Ana", LastName = "A", DepartmentId = 5, DisciplineId = 1 },
                new Employee { EmployeeId = 12, FirstName = "Ben", LastName = "B", DepartmentId = 6, DisciplineId = 2 });
            ctx.WorkSpaces.AddRange(new WorkSpace { WorkSpaceId = 1, Key = "ONE", Name = "Dept 5", OwnerDepartmentId = 5 }, new WorkSpace { WorkSpaceId = 2, Key = "TWO", Name = "Dept 6", OwnerDepartmentId = 6 },
                new WorkSpace { WorkSpaceId = 3, Key = "ALL", Name = "No owner" });
            ctx.Letters.AddRange(new Letter { LetterId = 7, Subject = "seven" }, new Letter { LetterId = 8, Subject = "eight" });
            ctx.LetterApprovalSteps.Add(new LetterApprovalStep { LetterApprovalStepId = 1, LetterId = 8, ApproverUserId = 1, Status = "Approved" });
            ctx.SaveChanges();
        }
        var catalog = new EntityCatalog()
            .Add<WorkSpace>("WorkSpaceId", e => e.Rows(s => s.Attribute("OwnerDepartmentId", "DepartmentId")).Readable("Name"))
            .Add<Letter>("LetterId", e => e.Rows(s => s.Member<LetterApprovalStep>("LetterId", "LetterId", "ApproverUserId", EntityUserKey.UserId)).Readable("Subject"));
        Assert.Equal(["Dept 5"], await Read(scopes, catalog, "WorkSpace", "Name", "ana"));
        Assert.Equal(["Dept 6"], await Read(scopes, catalog, "WorkSpace", "Name", "ben"));
        Assert.Empty(await Read(scopes, catalog, "WorkSpace", "Name", "nobody"));
        Assert.Equal(["eight"], await Read(scopes, catalog, "Letter", "Subject", "ana"));   // ana (user 1) is an approver of letter 8, whatever the step's status
        Assert.Empty(await Read(scopes, catalog, "Letter", "Subject", "ben"));
    }

    [Fact]
    public void The_catalog_refuses_a_membership_rule_that_does_not_fit()
    {
        void Refused(Action<EntityRowScopeBuilder> rows) => Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<TaskItem>("TaskItemId", e => e.Rows(rows).Readable("Title")));
        Refused(s => s.Member<WorkSpaceMember>("Nope", "WorkSpaceId", "EmployeeId"));                     // no such property on the row
        Refused(s => s.Member<WorkSpaceMember>("WorkSpaceId", "Nope", "EmployeeId"));                     // nor on the member
        Refused(s => s.Member<WorkSpaceMember>("WorkSpaceId", "WorkSpaceId", "Role"));                    // the member user is not an id
        Refused(s => s.Member<WorkSpaceMember>("Title", "WorkSpaceId", "EmployeeId"));                    // not the same type
        Refused(s => s.Member<WorkSpaceMember>("WorkSpaceId", "WorkSpaceId", "EmployeeId", where: new Dictionary<string, object[]> { ["Nope"] = [true] }));
        Refused(s => s.Member<WorkItemWatcher>("TaskItemId", "TaskItemId", "EmployeeId", sharedWhenEmpty: true));   // the key is never empty
        Refused(s => s.Attribute("Title", "DepartmentId"));
        Assert.IsType<EntityMemberRule>(new EntityCatalog().Add<TaskItem>("TaskItemId", e => e.Rows(s => s.Attribute("WorkSpaceId", "DepartmentId")).Readable("Title")).Get("TaskItem")!.RowScope!.Rules.Single());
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

    // ---- AND/OR groups, field-value, empty and permission conditions, the role bypass (SCRUM-1182)

    /// <summary>LetterVisibility as row rules: the author, an approver at any status; after sending, Public/Internal or a recipient or referral target; Correspondence.Approve sees all.</summary>
    private static readonly EntityCatalog Letters = new EntityCatalog().Add<Letter>("LetterId", e => e.Rows(s => s
            .Owner("RegisteredById")
            .Member<LetterApprovalStep>("LetterId", "LetterId", "ApproverUserId", EntityUserKey.UserId)
            .All(g => g.Where("""{ "Status": { "notIn": ["Draft", "PendingApproval", "ReturnedForRevision", "Approved", "Rejected"] } }""")
                .Any(a => a.Where("""{ "ConfidentialityLevel": { "in": ["Public", "Internal"] } }""")
                    .Member<LetterReferral>("LetterId", "LetterId", "ReferredToEmployeeId")
                    .Member<LetterRecipient>("LetterId", "LetterId", "EmployeeId")))
            .Bypass("Correspondence.Approve"))
        .Readable("Subject", "Status", "ConfidentialityLevel"));

    [Fact]
    public async Task An_and_group_of_a_field_value_condition_and_memberships_mirrors_the_letter_visibility_case_by_case()
    {
        var (scopes, db) = SetupOwned();   // ana: user 1, employee 11; ben: user 2, employee 12
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            ctx.Users.AddRange(new ApplicationUser { Id = 3, UserName = "cy", FullName = "Cy", EmployeeId = 13 }, new ApplicationUser { Id = 4, UserName = "dee", FullName = "Dee" });
            ctx.Letters.AddRange(
                new Letter { LetterId = 1, Subject = "own draft", Status = "Draft", ConfidentialityLevel = "Confidential", RegisteredById = 1 },
                new Letter { LetterId = 2, Subject = "to approve", Status = "PendingApproval", ConfidentialityLevel = "Internal", RegisteredById = 2 },
                new Letter { LetterId = 3, Subject = "internal sent", Status = "Registered", ConfidentialityLevel = "Internal", RegisteredById = 2 },
                new Letter { LetterId = 4, Subject = "to ana", Status = "Sent", ConfidentialityLevel = "Confidential", RegisteredById = 2 },
                new Letter { LetterId = 5, Subject = "referred to cy", Status = "Sent", ConfidentialityLevel = "Confidential", RegisteredById = 2 },
                new Letter { LetterId = 6, Subject = "draft to cy", Status = "Draft", ConfidentialityLevel = "Confidential", RegisteredById = 2 },
                new Letter { LetterId = 7, Subject = "public", Status = "Sent", ConfidentialityLevel = "Public", RegisteredById = 2 });
            ctx.LetterApprovalSteps.Add(new LetterApprovalStep { LetterApprovalStepId = 1, LetterId = 2, ApproverUserId = 1 });
            ctx.LetterRecipients.AddRange(new LetterRecipient { LetterRecipientId = 1, LetterId = 4, EmployeeId = 11 }, new LetterRecipient { LetterRecipientId = 2, LetterId = 6, EmployeeId = 13 });
            ctx.LetterReferrals.Add(new LetterReferral { LetterReferralId = 1, LetterId = 5, ReferredToEmployeeId = 13 });
            ctx.SaveChanges();
        }
        // ana: her draft (author), the letter she approves while it is pending, the sent Internal and Public ones, the sent Confidential one she receives
        Assert.Equal(["internal sent", "own draft", "public", "to ana", "to approve"], await Read(scopes, Letters, "Letter", "Subject", "ana"));
        // ben is the author of the others, whatever their status and confidentiality
        Assert.Equal(["draft to cy", "internal sent", "public", "referred to cy", "to ana", "to approve"], await Read(scopes, Letters, "Letter", "Subject", "ben"));
        // cy: the sent Confidential letter referred to him, not the draft he is a recipient of (a recipient sees a letter only once it is sent), not the pending Internal one
        Assert.Equal(["internal sent", "public", "referred to cy"], await Read(scopes, Letters, "Letter", "Subject", "cy"));
        // a user without an employee and an unknown user: the sent Public and Internal letters only
        Assert.Equal(["internal sent", "public"], await Read(scopes, Letters, "Letter", "Subject", "dee"));
        Assert.Equal(["internal sent", "public"], await Read(scopes, Letters, "Letter", "Subject", "nobody"));
        // Correspondence.Approve sees every letter
        Assert.Equal(7, (await Read(scopes, Letters, "Letter", "Subject", "cy", "Approver")).Count);
    }

    // ---- SCRUM-1188: a related-row scope (a child row is visible when its parent row is)

    /// <summary>The letters of <see cref="Letters"/>, then their tags and referrals, visible through the letter.</summary>
    private static readonly EntityCatalog LetterChildren = new EntityCatalog()
        .Add<Letter>("LetterId", e => e.Rows(Letters.Get("Letter")!.RowScope!).Readable("Subject", "Status", "ConfidentialityLevel"))
        .Add<LetterTag>("LetterTagId", e => e.Rows(s => s.Through<Letter>("LetterId")).Readable("LetterId", "TagId"))
        .Add<LetterReferral>("LetterReferralId", e => e.Rows(s => s.Through<Letter>("LetterId")).Readable("LetterId", "Instructions"));

    private static async Task<List<int>> LetterIds(IServiceScopeFactory scopes, EntityCatalog catalog, string entity, string? user, string role = "Staff")
        => (await new EntityGridProvider(scopes, catalog).QueryAsync(OwnedGrid(entity, """["LetterId"]""", user, role), CancellationToken.None)).Items
            .Cast<Dictionary<string, object?>>().Select(r => Convert.ToInt32(r["letterId"], CultureInfo.InvariantCulture)).Order().ToList();

    private static void SeedLettersWithChildren(string db)
    {
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        ctx.Users.AddRange(new ApplicationUser { Id = 3, UserName = "cy", FullName = "Cy", EmployeeId = 13 }, new ApplicationUser { Id = 4, UserName = "dee", FullName = "Dee" });
        ctx.Letters.AddRange(
            new Letter { LetterId = 1, Subject = "own draft", Status = "Draft", ConfidentialityLevel = "Confidential", RegisteredById = 1 },
            new Letter { LetterId = 2, Subject = "to approve", Status = "PendingApproval", ConfidentialityLevel = "Internal", RegisteredById = 2 },
            new Letter { LetterId = 3, Subject = "internal sent", Status = "Registered", ConfidentialityLevel = "Internal", RegisteredById = 2 },
            new Letter { LetterId = 4, Subject = "to ana", Status = "Sent", ConfidentialityLevel = "Confidential", RegisteredById = 2 },
            new Letter { LetterId = 5, Subject = "referred to cy", Status = "Sent", ConfidentialityLevel = "Confidential", RegisteredById = 2 },
            new Letter { LetterId = 6, Subject = "draft to cy", Status = "Draft", ConfidentialityLevel = "Confidential", RegisteredById = 2 },
            new Letter { LetterId = 7, Subject = "public", Status = "Sent", ConfidentialityLevel = "Public", RegisteredById = 2 });
        ctx.LetterApprovalSteps.Add(new LetterApprovalStep { LetterApprovalStepId = 1, LetterId = 2, ApproverUserId = 1 });
        ctx.LetterRecipients.AddRange(new LetterRecipient { LetterRecipientId = 1, LetterId = 4, EmployeeId = 11 }, new LetterRecipient { LetterRecipientId = 2, LetterId = 6, EmployeeId = 13 });
        ctx.LetterReferrals.Add(new LetterReferral { LetterReferralId = 1, LetterId = 5, ReferredToEmployeeId = 13, Instructions = "for cy" });
        // a tag and a department referral (no employee: it does not change who sees the letter) on every letter
        for (var id = 1; id <= 7; id++)
        {
            ctx.LetterTags.Add(new LetterTag { LetterTagId = id, LetterId = id, TagId = 1 });
            ctx.LetterReferrals.Add(new LetterReferral { LetterReferralId = 10 + id, LetterId = id, ReferredToDepartmentId = 5, Instructions = "dept " + id });
        }
        ctx.SaveChanges();
    }

    // SCRUM-1158: tags (no scope of their own) aggregated through their letter: the page's filters are on the letter and only the tags of letters the reader may see count
    private static readonly EntityCatalog TagsThroughLetter = new EntityCatalog()
        .Add<Letter>("LetterId", e => e.Rows(Letters.Get("Letter")!.RowScope!).Readable("Subject", "Status", "ConfidentialityLevel"))
        .Add<LetterTag>("LetterTagId", e => e.Readable("LetterId", "TagId"));

    private static async Task<int> TagCount(IServiceScopeFactory scopes, EntityCatalog catalog, string user, string? through, params (string Key, string Value)[] page)
    {
        var parameters = new Dictionary<string, string?> { ["entity"] = "LetterTag", ["measures"] = """[{"name":"tags","fn":"count"}]""" };
        if (through is not null) parameters["through"] = through;
        var request = new GridDataRequest(GridRequest.FromQuery(page.Select(q => new KeyValuePair<string, string?>(q.Key, q.Value))), "en", ["Staff"], user, parameters);
        return (int)((Dictionary<string, object?>)(await new EntityAggregateProvider(scopes, catalog).QueryAsync(request, CancellationToken.None)).Items.Single())["tags"]!;
    }

    [Fact]
    public async Task An_aggregate_through_a_parent_filters_the_parent_and_counts_only_rows_of_parents_the_reader_may_see()
    {
        var (scopes, db) = SetupOwned();
        SeedLettersWithChildren(db);
        Assert.Equal(7, await TagCount(scopes, TagsThroughLetter, "ana", null));                      // without the input: every tag, as before
        Assert.Equal(5, await TagCount(scopes, TagsThroughLetter, "ana", "Letter"));                  // the tags of ana's letters 1, 2, 3, 4 and 7
        Assert.Equal(2, await TagCount(scopes, TagsThroughLetter, "ana", "Letter", ("f.status", "eq:Sent")));   // the page filter is on the letter: 4 and 7
        Assert.Equal(2, await TagCount(scopes, TagsThroughLetter, "cy", "Letter", ("f.status", "eq:Sent")));    // cy sees 3, 5 and 7; sent: 5 and 7
        Assert.Equal(0, await TagCount(scopes, TagsThroughLetter, "ana", "Letter", ("f.subject", "eq:referred to cy")));   // a letter ana may not see counts nothing
        await Assert.ThrowsAsync<GridQueryException>(() => TagCount(scopes, TagsThroughLetter, "ana", "Letter", ("f.nope", "eq:1")));   // a field the letter does not expose is refused
        // the reader needs the parent's full read
        var readGated = new EntityCatalog()
            .Add<Letter>("LetterId", e => e.Read("Correspondence.Approve").Readable("Subject", "Status"))
            .Add<LetterTag>("LetterTagId", e => e.Readable("LetterId", "TagId"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => TagCount(scopes, readGated, "ana", "Letter"));
        Assert.Equal(7, await TagCount(scopes, readGated, "ana", null));

        // checked at load: a reference to a registered entity whose key is readable here
        string[] Codes(EntityCatalog catalog, string through) => new EntityAggregateProvider(null!, catalog).ValidateParameters(JsonNode.Parse($$"""{ "entity": "LetterTag", "through": {{through}}, "measures": [ { "name": "n", "fn": "count" } ] }""")!.AsObject())
            .Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes(TagsThroughLetter, "\"Letter\""));
        Assert.Equal(["/through not-readable"], Codes(TagsThroughLetter, "\"Tag\""));          // Tag is not registered here
        Assert.Equal(["/through not-readable"], Codes(TagsThroughLetter, "\"TagId\""));        // not a reference
        Assert.Equal(["/through not-readable"], Codes(TagsThroughLetter, "\"\""));
        Assert.Equal(["/through not-readable"], Codes(TagsThroughLetter, "5"));
        var keyHidden = new EntityCatalog().Add<Letter>("LetterId", e => e.Readable("Subject")).Add<LetterTag>("LetterTagId", e => e.Readable("TagId"));
        Assert.Equal(["/through not-readable"], Codes(keyHidden, "\"Letter\""));             // LetterId is not readable on the tag
    }

    [Fact]
    public async Task Tags_and_referrals_through_their_letter_mirror_the_letter_visibility_case_by_case()
    {
        var (scopes, db) = SetupOwned();   // ana: user 1, employee 11; ben: user 2, employee 12
        SeedLettersWithChildren(db);
        foreach (var user in new[] { "ana", "ben", "cy", "dee", "nobody" })
        {
            var letters = await LetterIds(scopes, LetterChildren, "Letter", user);
            Assert.Equal(letters, await LetterIds(scopes, LetterChildren, "LetterTag", user));
            Assert.Equal(letters, (await LetterIds(scopes, LetterChildren, "LetterReferral", user)).Distinct().ToList());
        }
        Assert.Equal([1, 2, 3, 4, 7], await LetterIds(scopes, LetterChildren, "LetterTag", "ana"));
        Assert.Equal([3, 5, 7], await LetterIds(scopes, LetterChildren, "LetterTag", "cy"));
        Assert.Equal([3, 7], await LetterIds(scopes, LetterChildren, "LetterTag", "nobody"));             // an unknown user: only what the letter scope shows everyone
        Assert.Equal([3, 5, 5, 7], await LetterIds(scopes, LetterChildren, "LetterReferral", "cy"));       // the referral to cy and the department one of letter 5
        // the letter's bypass (Correspondence.Approve) carries through to its tags and referrals
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], await LetterIds(scopes, LetterChildren, "LetterTag", "cy", "Approver"));
        Assert.Equal(8, (await LetterIds(scopes, LetterChildren, "LetterReferral", "dee", "Approver")).Count);
    }

    [Fact]
    public async Task A_parent_without_a_row_scope_shows_its_children_to_the_readers_of_the_parent_only()
    {
        var (scopes, db) = SetupOwned();
        SeedLettersWithChildren(db);
        var catalog = new EntityCatalog()
            .Add<Letter>("LetterId", e => e.Read("Correspondence.Approve").Readable("Subject"))       // no row scope: every letter for its readers
            .Add<LetterTag>("LetterTagId", e => e.Rows(s => s.Through<Letter>("LetterId")).Readable("LetterId"));
        Assert.Empty(await LetterIds(scopes, catalog, "LetterTag", "ana"));                               // ana may not read letters, so no tag of one
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], await LetterIds(scopes, catalog, "LetterTag", "ana", "Approver"));
    }

    [Fact]
    public void The_catalog_refuses_a_related_row_scope_with_a_wrong_parent_or_key()
    {
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<LetterTag>("LetterTagId", e => e.Rows(s => s.Through<Letter>("LetterId")).Readable("LetterId")));   // Letter not registered first
        var withLetter = () => new EntityCatalog().Add<Letter>("LetterId", e => e.Readable("Subject"));
        Assert.Throws<InvalidOperationException>(() => withLetter().Add<LetterTag>("LetterTagId", e => e.Rows(s => s.Through<Letter>("Nope")).Readable("LetterId")));          // no such property
        Assert.Throws<InvalidOperationException>(() => withLetter().Add<LetterTag>("LetterTagId", e => e.Rows(s => s.Through<Letter>("CreatedDate")).Readable("LetterId")));   // not the key's type
        Assert.Throws<InvalidOperationException>(() => withLetter().Add<Letter>("LetterId", e => e.Rows(s => s.Through<Letter>("ParentLetterId")).Readable("Subject")));       // itself
        Assert.IsType<EntityParentRule>(withLetter().Add<LetterTag>("LetterTagId", e => e.Rows(s => s.Through<Letter>("LetterId")).Readable("LetterId")).Get("LetterTag")!.RowScope!.Rules.Single());
    }

    // ---- SCRUM-1184: a named row scope per action or read purpose, in addition to the entity's own scope

    /// <summary>Tasks: read by the assignee and the reporter; "edit" only by the assignee; "lead" by the Lead of the task's space (Tasks.ViewAll, the Manager role, bypasses "lead").</summary>
    private static readonly EntityCatalog GatedTasks = new EntityCatalog().Add<TaskItem>("TaskItemId", e => e
        .Rows(s => s.Owner("AssignedToEmployeeId", EntityUserKey.EmployeeId).Owner("ReporterEmployeeId", EntityUserKey.EmployeeId))
        .RowsFor("edit", s => s.Owner("AssignedToEmployeeId", EntityUserKey.EmployeeId))
        .RowsFor("lead", s => s.Member<WorkSpaceMember>("WorkSpaceId", "WorkSpaceId", "EmployeeId", where: new Dictionary<string, object[]> { ["Role"] = [WorkSpaceMemberRoles.Lead], ["IsActive"] = [true] })
            .Bypass("Tasks.ViewAll"))
        .Readable("Title", "WorkSpaceId", "AssignedToEmployeeId", "ReporterEmployeeId", "IsActive").Writable("Title", "IsActive"));

    private static (IServiceScopeFactory Scopes, string Db) SetupGatedTasks()
    {
        var (scopes, db) = SetupOwned();   // ana: employee 11; ben: employee 12
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        ctx.TaskItems.AddRange(new TaskItem { TaskItemId = 1, Title = "ana's task", AssignedToEmployeeId = 11, ReporterEmployeeId = 12, WorkSpaceId = 1 },
            new TaskItem { TaskItemId = 2, Title = "ben's task", AssignedToEmployeeId = 12, ReporterEmployeeId = 11, WorkSpaceId = 2 });
        ctx.WorkSpaceMembers.Add(new WorkSpaceMember { WorkSpaceMemberId = 1, WorkSpaceId = 2, EmployeeId = 11, Role = WorkSpaceMemberRoles.Lead });
        ctx.SaveChanges();
        return (scopes, db);
    }

    private static GridDataRequest GatedGrid(string? rows, string user, string role = "Staff")
    {
        var p = new Dictionary<string, string?> { ["entity"] = "TaskItem", ["fields"] = """["Title"]""", ["search"] = "[]" };
        if (rows is not null) p["rows"] = rows;
        return new(GridRequest.FromQuery([]), "en", [role], user, p);
    }

    private static async Task<List<string>> GatedTitles(IServiceScopeFactory scopes, string? rows, string user, string role = "Staff")
        => (await new EntityGridProvider(scopes, GatedTasks).QueryAsync(GatedGrid(rows, user, role), CancellationToken.None)).Items
            .Cast<Dictionary<string, object?>>().Select(r => (string)r["title"]!).Order().ToList();

    [Fact]
    public async Task A_row_the_user_reads_but_may_not_edit_is_refused_by_the_named_edit_scope_and_an_action_without_rows_is_unchanged()
    {
        var (scopes, db) = SetupGatedTasks();
        Assert.Equal(["ana's task", "ben's task"], await GatedTitles(scopes, null, "ana"));   // assignee of one, reporter of the other
        Assert.Equal(["ana's task"], await GatedTitles(scopes, "edit", "ana"));               // a read purpose narrows the grid too

        async Task<bool> Update(string json, string user, string id, string role = "Staff")
            => (await new EntityUpdateAction(scopes, GatedTasks).ExecuteAsync(Act(json, user, [role], ("id", id), ("title", $"{user} was here {id}")), CancellationToken.None)).Ok;
        const string edit = """{"entity":"TaskItem","rows":"edit","map":{"title":"Title"}}""", plain = """{"entity":"TaskItem","map":{"title":"Title"}}""";
        Assert.True(await Update(edit, "ana", "1"));
        Assert.False(await Update(edit, "ana", "2"));     // ana reads ben's task (she reported it) but may not edit it
        Assert.True(await Update(plain, "ana", "2"));     // without rows the action keeps the entity's scope, as before
        Assert.False((await new EntityToggleAction(scopes, GatedTasks).ExecuteAsync(Act("""{"entity":"TaskItem","rows":"edit","property":"IsActive"}""", "ana", ["Staff"], ("id", "2")), CancellationToken.None)).Ok);
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        Assert.Equal(["ana was here 1", "ana was here 2"], await ctx.TaskItems.OrderBy(t => t.TaskItemId).Select(t => t.Title).ToListAsync());
    }

    [Fact]
    public async Task A_lead_only_action_lets_the_space_lead_and_its_bypass_through_and_never_more_than_the_entity_scope()
    {
        var (scopes, _) = SetupGatedTasks();
        async Task<bool> Lead(string user, string id, string role = "Staff")
            => (await new EntityUpdateAction(scopes, GatedTasks).ExecuteAsync(Act("""{"entity":"TaskItem","rows":"lead","map":{"title":"Title"}}""", user, [role], ("id", id), ("title", "by the lead")), CancellationToken.None)).Ok;
        Assert.True(await Lead("ana", "2"));                // ana leads space 2
        Assert.False(await Lead("ana", "1"));               // she is the assignee of task 1, but not the Lead of space 1
        Assert.False(await Lead("ben", "2"));               // ben is the assignee of task 2, not a Lead
        Assert.True(await Lead("ben", "1", "Manager"));     // the bypass of "lead" (Tasks.ViewAll); task 1 is in ben's read scope (reporter)
        Assert.False(await Lead("nobody", "1", "Manager")); // the bypass of "lead" never opens a row outside the entity's own scope
        Assert.Empty(await GatedTitles(scopes, "lead", "nobody"));
    }

    [Fact]
    public void A_rows_name_is_checked_when_the_definition_and_the_catalog_are_loaded()
    {
        Assert.Contains(new EntityUpdateAction(SetupOwned().Scopes, GatedTasks).ValidateParameters(JsonNode.Parse("""{"entity":"TaskItem","rows":"nope","map":{"title":"Title"}}""")!.AsObject()),
            e => e.Pointer == "/rows" && e.Code == "unknown-rows");
        Assert.Empty(new EntityUpdateAction(SetupOwned().Scopes, GatedTasks).ValidateParameters(JsonNode.Parse("""{"entity":"TaskItem","rows":"edit","map":{"title":"Title"}}""")!.AsObject()));
        Assert.Contains(new EntityGridProvider(SetupOwned().Scopes, GatedTasks).ValidateParameters(JsonNode.Parse("""{"entity":"TaskItem","fields":["Title"],"rows":"nope"}""")!.AsObject()), e => e.Code == "unknown-rows");
        Assert.Contains(new EntityOptionsProvider(SetupOwned().Scopes, GatedTasks).ValidateParameters(JsonNode.Parse("""{"entity":"TaskItem","value":"TaskItemId","label":"Title","rows":7}""")!.AsObject()), e => e.Code == "unknown-rows");
        void Refused(Action<EntityBuilder<TaskItem>> configure) => Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<TaskItem>("TaskItemId", e => { configure(e); e.Readable("Title"); }));
        Refused(e => e.RowsFor("1st", s => s.Owner("AssignedToEmployeeId", EntityUserKey.EmployeeId)));                                                    // not a name
        Refused(e => e.RowsFor("edit", s => s.Owner("AssignedToEmployeeId", EntityUserKey.EmployeeId)).RowsFor("edit", s => s.Owner("ReporterEmployeeId", EntityUserKey.EmployeeId)));   // twice
        Refused(e => e.RowsFor("edit", s => s.Owner("Ghost")));                                                                                             // an unknown property
        Refused(e => e.RowsFor("edit", s => s.Bypass("Tasks.ViewAll")));                                                                                    // no rule
    }

    [Fact]
    public async Task A_shared_row_is_written_only_with_the_permission_of_its_group_and_never_another_user_s_own_row()
    {
        var (scopes, db) = SetupOwned();   // groups: 1 ana's, 2 ben's, 3 shared
        var groups = new EntityCatalog().Add<LetterContactGroup>("LetterContactGroupId", e => e.Rows(s => s.Owner("OwnerUserId", stamp: true, sharedWhenEmpty: true)
            .All(g => g.Empty("OwnerUserId").Permission("Correspondence.Approve"))).Readable("Name", "OwnerUserId", "IsActive").Writable("Name", "IsActive"));
        Assert.Equal(["Ana's", "Everyone"], await Read(scopes, groups, "LetterContactGroup", "Name", "ana"));
        Assert.Equal(["Ana's", "Everyone"], await Read(scopes, groups, "LetterContactGroup", "Name", "ana", "Approver"));   // the permission is no bypass: ben's own group stays his
        const string delete = """{"entity":"LetterContactGroup","deactivate":"IsActive"}""";
        async Task<bool> Delete(string user, string role, string id) => (await new EntityDeleteAction(scopes, groups).ExecuteAsync(Act(delete, user, [role], ("id", id)), CancellationToken.None)).Ok;
        Assert.False(await Delete("ana", "Staff", "3"));      // a shared group needs the permission
        Assert.False(await Delete("ana", "Approver", "2"));   // the permission never reaches another user's own group
        Assert.True(await Delete("ana", "Approver", "3"));
        Assert.True(await Delete("ana", "Staff", "1"));
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        Assert.Equal([(1, false), (2, true), (3, false)], (await ctx.LetterContactGroups.OrderBy(g => g.LetterContactGroupId).ToListAsync()).Select(g => (g.LetterContactGroupId, g.IsActive)));
    }

    [Fact]
    public async Task An_entity_with_read_roles_and_a_row_scope_reads_as_a_read_role_or_a_row_rule_and_roles_alone_are_unchanged()
    {
        var (scopes, db) = SetupOwned();   // ana: employee 11; ben: employee 12
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            ctx.Employees.AddRange(new Employee { EmployeeId = 11, FirstName = "Ana", LastName = "A" }, new Employee { EmployeeId = 12, FirstName = "Ben", LastName = "B" });
            ctx.SaveChanges();
        }
        string[] readers = ["SystemAdmin", "EngineeringManager"];
        // roles alone: exactly as before, a user without a read role reads nothing
        var rolesOnly = new EntityCatalog().Add<Employee>("EmployeeId", e => e.Roles(readers, ["SystemAdmin"]).Readable("FirstName"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Read(scopes, rolesOnly, "Employee", "FirstName", "ana"));
        Assert.Equal(["Ana", "Ben"], await Read(scopes, rolesOnly, "Employee", "FirstName", "ana", "EngineeringManager"));
        Assert.Null(rolesOnly.Get("Employee")!.RowScope);
        // my profile: the read roles read every row, every other user reads their own row
        var profile = new EntityCatalog().Add<Employee>("EmployeeId", e => e.Roles(readers, ["SystemAdmin"]).Rows(s => s.Owner("EmployeeId", EntityUserKey.EmployeeId)).Readable("FirstName"));
        Assert.Equal(["Ana"], await Read(scopes, profile, "Employee", "FirstName", "ana"));
        Assert.Equal(["Ben"], await Read(scopes, profile, "Employee", "FirstName", "ben"));
        Assert.Empty(await Read(scopes, profile, "Employee", "FirstName", "nobody"));
        Assert.Equal(["Ana", "Ben"], await Read(scopes, profile, "Employee", "FirstName", "ben", "SystemAdmin"));
        Assert.Equal(["Ana", "Ben"], await Read(scopes, profile, "Employee", "FirstName", "ana", "EngineeringManager"));
        Assert.Equal(readers, profile.Get("Employee")!.RowScope!.BypassRoles);
        // the write roles still decide who writes: the scope opens no write to a reader of their own row
        var rename = await new EntityUpdateAction(scopes, profile).ExecuteAsync(Act("""{"entity":"Employee","map":{"name":"FirstName"}}""", "ana", ["Staff"], ("id", "11"), ("name", "Anna")), CancellationToken.None);
        Assert.False(rename.Ok);
    }

    [Fact]
    public void The_catalog_refuses_a_group_or_condition_that_does_not_fit()
    {
        void Refused(Action<EntityRowScopeBuilder> rows) => Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<Letter>("LetterId", e => e.Rows(rows).Readable("Subject", "Status")));
        Refused(s => s.All(_ => { }));                                                    // an empty group
        Refused(s => s.Any(_ => { }));
        Refused(s => s.All(g => g.Owner("RegisteredById").Bypass("Correspondence.Approve")));   // a bypass belongs to the scope
        Refused(s => s.Where("""{ "Body": "x" }"""));                                     // not readable
        Refused(s => s.Where("""{ "Nope": "x" }"""));                                     // no such property
        Refused(s => s.Where("""{ "Status": { "like": "x" } }"""));                       // no such operator
        Refused(s => s.Where("""{ "Project.Name": "x" }"""));                             // a path to an entity not registered (before this one)
        Refused(s => s.Where("""{ "Status": "$user.name" }"""));                          // a user value (an owner rule's part)
        Refused(s => s.Where("{}"));
        Refused(s => s.Empty("LetterId"));                                                // never empty
        Refused(s => s.Permission("Approve"));                                            // not Module.Action
        Refused(s => s.All(g => g.Where("""{ "Nope": "x" }""").Owner("RegisteredById")));   // a wrong part inside a group
        var ok = new EntityCatalog().Add<Letter>("LetterId", e => e.Rows(s => s.All(g => g.Where("""{ "Status": "Sent" }""").Empty("RegisteredById"))).Readable("Subject", "Status"));
        Assert.IsType<EntityAllRule>(ok.Get("Letter")!.RowScope!.Rules.Single());
    }

    // ---- SCRUM-1177 (3c): the grid's fixed where speaks the shared EntityFilters grammar

    private static readonly EntityCatalog Stocked = new EntityCatalog()
        .Add<MaterialStock>("MaterialStockId", e => e.Read("Stock.View").Readable("OnHandQuantity", "ReservedQuantity", "ReorderPoint", "IsActive").ReadFields("Stock.Count", "OnHandQuantity", "ReservedQuantity"))
        .Add<Crew>("CrewId", e => e.Readable("Code", "IsActive"))
        .Add<CrewMember>("CrewMemberId", e => e.Readable("CrewId", "EmployeeId", "IsActive"));

    private static void SeedStockAndCrews(string db)
    {
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        ctx.MaterialStocks.AddRange(
            new MaterialStock { MaterialStockId = 1, MaterialItemId = 1, WarehouseId = 1, OnHandQuantity = 10m, ReservedQuantity = 2m, ReorderPoint = 5m },    // 8 available: above the reorder point
            new MaterialStock { MaterialStockId = 2, MaterialItemId = 2, WarehouseId = 1, OnHandQuantity = 6m, ReservedQuantity = 3m, ReorderPoint = 5m },     // 3: at or below
            new MaterialStock { MaterialStockId = 3, MaterialItemId = 3, WarehouseId = 1, OnHandQuantity = 4m, ReservedQuantity = 0m, ReorderPoint = null }); // no reorder point
        ctx.Crews.AddRange(new Crew { CrewId = 1, Code = "C1", Name = "One", IsActive = true }, new Crew { CrewId = 2, Code = "C2", Name = "Two", IsActive = false });
        ctx.CrewMembers.AddRange(new CrewMember { CrewMemberId = 1, CrewId = 1, EmployeeId = 7, RoleId = 1 }, new CrewMember { CrewMemberId = 2, CrewId = 2, EmployeeId = 8, RoleId = 1 });
        ctx.SaveChanges();
    }

    private static GridDataRequest WhereGrid(string entity, string fields, string where, string? user = "x")
        => new(GridRequest.FromQuery([]), "en", ["Admin"], user, new Dictionary<string, string?> { ["entity"] = entity, ["fields"] = fields, ["search"] = "[]", ["where"] = where });

    private static async Task<int[]> WhereIds(EntityGridProvider grid, string entity, string key, string where, string? user = "x")
        => (await grid.QueryAsync(WhereGrid(entity, """["IsActive"]""", where, user), CancellationToken.None)).Items
            .Cast<Dictionary<string, object?>>().Select(r => (int)r[key]!).Order().ToArray();

    [Fact]
    public async Task The_grid_where_takes_operators_a_parent_path_the_signed_in_user_and_a_computed_comparison()
    {
        var (scopes, db) = Setup(); SeedStockAndCrews(db);
        var grid = new EntityGridProvider(scopes, Stocked);
        // a computed comparison of two columns of the row (low stock), next to a plain equality and an operator
        Assert.Equal(new[] { 2 }, await WhereIds(grid, "MaterialStock", "materialStockId", """{ "$expr": "OnHandQuantity - ReservedQuantity <= ReorderPoint", "IsActive": true }"""));
        Assert.Equal(new[] { 1, 2 }, await WhereIds(grid, "MaterialStock", "materialStockId", """{ "OnHandQuantity": { "gte": 6 } }"""));
        // a field of the parent row: members of active crews
        Assert.Equal(new[] { 1 }, await WhereIds(grid, "CrewMember", "crewMemberId", """{ "Crew.IsActive": true }"""));
        // the signed-in user's values come from the request on the server; without the value nothing matches
        Assert.Equal(new[] { 2 }, await WhereIds(grid, "Crew", "crewId", """{ "Code": "$user.name" }""", user: "C2"));
        Assert.Empty(await WhereIds(grid, "Crew", "crewId", """{ "Code": "$user.name" }""", user: null));
        Assert.Empty(await WhereIds(grid, "CrewMember", "crewMemberId", """{ "EmployeeId": "$user.employeeId" }"""));   // no employee linked here
    }

    [Fact]
    public async Task Under_a_read_grant_the_grid_where_reads_only_the_granted_fields()
    {
        var (scopes, db) = Setup(permission => permission != "Stock.View");   // Stock.Count, not the stock's own read
        SeedStockAndCrews(db);
        var grid = new EntityGridProvider(scopes, Stocked);
        Assert.Equal(1, (await grid.QueryAsync(WhereGrid("MaterialStock", """["OnHandQuantity"]""", """{ "$expr": "OnHandQuantity - ReservedQuantity > 5" }"""), CancellationToken.None)).Total);
        await Assert.ThrowsAsync<GridQueryException>(() => grid.QueryAsync(WhereGrid("MaterialStock", """["OnHandQuantity"]""", """{ "$expr": "OnHandQuantity <= ReorderPoint" }"""), CancellationToken.None));
    }

    // ---- SCRUM-1054 (E2): a lookup label template and a composed label column on the grid

    private static readonly EntityCatalog Labelled = new EntityCatalog()
        .Add<Crew>("CrewId", e => e.Read("Crews.View").Readable("Code", "Name", "IsActive").ReadFields("Crews.Pick", "Name"))
        .Add<CrewMember>("CrewMemberId", e => e.Readable("CrewId", "EmployeeId", "IsActive"));

    [Fact]
    public async Task A_lookup_label_and_a_label_column_are_composed_from_readable_fields()
    {
        var (scopes, db) = Setup(); SeedStockAndCrews(db);
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            ctx.Crews.Add(new Crew { CrewId = 3, Code = "", Name = "Three", IsActive = true });
            ctx.CrewMembers.Add(new CrewMember { CrewMemberId = 3, CrewId = 3, EmployeeId = 9, RoleId = 1 });
            ctx.SaveChanges();
        }
        var grid = new EntityGridProvider(scopes, Labelled);
        GridDataRequest Members(string lookup) => new(GridRequest.FromQuery([new KeyValuePair<string, string?>("sort", "crewMemberId")]), "en", ["Admin"], "x",
            new Dictionary<string, string?> { ["entity"] = "CrewMember", ["fields"] = """["CrewId"]""", ["search"] = "[]", ["lookups"] = $"[{lookup}]" });
        async Task<string?[]> Crews(string lookup) => (await grid.QueryAsync(Members(lookup), CancellationToken.None)).Items.Cast<Dictionary<string, object?>>().Select(r => (string?)r["crew"]).ToArray();
        Assert.Equal(["C1 - One", "C2 - Two", "Three"], await Crews("""{"name":"crew","entity":"Crew","foreignKey":"CrewId","label":"{Code} - {Name}"}"""));
        Assert.Equal(["C1", "C2", "Three"], await Crews("""{"name":"crew","entity":"Crew","foreignKey":"CrewId","label":"Code","labelFallback":"Name"}"""));
        Assert.Equal(["One", "Two", "Three"], await Crews("""{"name":"crew","entity":"Crew","foreignKey":"CrewId","label":"Name"}"""));   // a plain label, as before

        var crews = await grid.QueryAsync(new GridDataRequest(GridRequest.FromQuery([new KeyValuePair<string, string?>("sort", "code")]), "en", ["Admin"], "x", new Dictionary<string, string?>
            { ["entity"] = "Crew", ["fields"] = """["Code","Name"]""", ["search"] = "[]", ["labels"] = """[{"name":"title","template":"{Code} {Name}"}]""" }), CancellationToken.None);
        Assert.Equal(["Three", "C1 One", "C2 Two"], crews.Items.Cast<Dictionary<string, object?>>().Select(r => (string?)r["title"]));

        // under a read grant (Name only) the code in a template leaves the lookup empty, as a plain label it may not read does
        var (granted, grantedDb) = Setup(permission => permission != "Crews.View");
        SeedStockAndCrews(grantedDb);
        var narrow = new EntityGridProvider(granted, Labelled);
        async Task<string?[]> NarrowCrews(string lookup) => (await narrow.QueryAsync(Members(lookup), CancellationToken.None)).Items.Cast<Dictionary<string, object?>>().Select(r => (string?)r["crew"]).ToArray();
        Assert.Equal(["One", "Two"], await NarrowCrews("""{"name":"crew","entity":"Crew","foreignKey":"CrewId","label":"{Name}"}"""));
        Assert.Equal([null, null], await NarrowCrews("""{"name":"crew","entity":"Crew","foreignKey":"CrewId","label":"{Code} - {Name}"}"""));

        IEnumerable<string> Errors(string json) => grid.ValidateParameters(JsonNode.Parse(json)!.AsObject()).Select(e => e.Pointer + " " + e.Code);
        Assert.Empty(Errors("""{"entity":"Crew","fields":["Code","Name"],"labels":[{"name":"title","template":"{Code} {Name}"}]}"""));
        Assert.Contains("/labels/0/template not-exposed", Errors("""{"entity":"Crew","fields":["Code"],"labels":[{"name":"title","template":"{Code} {Name}"}]}"""));
        Assert.Contains("/labels/0/name required", Errors("""{"entity":"Crew","fields":["Code"],"labels":[{"template":"{Code}"}]}"""));
        Assert.Contains("/lookups/0/label not-readable", Errors("""{"entity":"CrewMember","fields":["CrewId"],"lookups":[{"name":"crew","entity":"Crew","foreignKey":"CrewId","label":"{Code} - {Nope}"}]}"""));
        Assert.Contains("/lookups/0/labelFallback not-readable", Errors("""{"entity":"CrewMember","fields":["CrewId"],"lookups":[{"name":"crew","entity":"Crew","foreignKey":"CrewId","label":"Code","labelFallback":"Nope"}]}"""));
    }

    // ---- SCRUM-1051 (B10): the where of a related count has the grammar of the grid where

    private static readonly EntityCatalog Counted = new EntityCatalog()
        .Add<Crew>("CrewId", e => e.Read("Crews.List").Readable("Code", "Name", "IsActive").ReadFields("Crews.Pick", "Name"))
        .Add<CrewMember>("CrewMemberId", e => e.Read("Crews.View").Readable("CrewId", "EmployeeId", "RoleId", "IsActive").ReadFields("Crews.Pick", "CrewId", "EmployeeId"));

    private static void SeedCountedMembers(string db)
    {
        SeedStockAndCrews(db);   // crew 1 (active): employee 7; crew 2 (not active): employee 8
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        ctx.CrewMembers.AddRange(new CrewMember { CrewMemberId = 3, CrewId = 1, EmployeeId = 9, RoleId = 2 }, new CrewMember { CrewMemberId = 4, CrewId = 1, EmployeeId = 3, RoleId = 1 });
        ctx.SaveChanges();
    }

    private static async Task<int?[]> CrewCounts(EntityGridProvider grid, string where)
    {
        var request = new GridDataRequest(GridRequest.FromQuery([new KeyValuePair<string, string?>("sort", "crewId")]), "en", ["Admin"], "x", new Dictionary<string, string?>
        {
            ["entity"] = "Crew", ["fields"] = """["Name"]""", ["search"] = "[]",
            ["counts"] = $$"""[{"name":"n","entity":"CrewMember","foreignKey":"CrewId","where":{{where}}}]""",
        });
        return (await grid.QueryAsync(request, CancellationToken.None)).Items.Cast<Dictionary<string, object?>>().Select(r => (int?)r["n"]).ToArray();
    }

    [Fact]
    public async Task A_count_where_takes_operators_a_parent_path_and_the_signed_in_user()
    {
        var (scopes, db) = Setup(); SeedCountedMembers(db);   // crew 1: employees 7 (role 1), 9 (role 2), 3 (role 1); crew 2: employee 8 (role 1)
        var grid = new EntityGridProvider(scopes, Counted);
        Assert.Equal([2, 1], await CrewCounts(grid, """{ "RoleId": 1 }"""));                              // a plain value stays equality, as before
        Assert.Equal([2, 1], await CrewCounts(grid, """{ "EmployeeId": { "gt": 5 } }"""));
        Assert.Equal([2, 0], await CrewCounts(grid, """{ "EmployeeId": { "notIn": [7, 8] } }"""));
        Assert.Equal([1, 0], await CrewCounts(grid, """{ "RoleId": 1, "EmployeeId": { "lt": 5 } }"""));  // a plain value and an operator together
        Assert.Equal([3, 0], await CrewCounts(grid, """{ "Crew.IsActive": true }"""));                   // a path to the parent
        Assert.Equal([0, 0], await CrewCounts(grid, """{ "EmployeeId": "$user.employeeId" }"""));        // no employee linked here: nothing counts

        // under a read grant (CrewId and EmployeeId only) a granted field filters; a field outside the grant gives no count
        var (granted, grantedDb) = Setup(permission => permission != "Crews.View");
        SeedCountedMembers(grantedDb);
        var narrow = new EntityGridProvider(granted, Counted);
        Assert.Equal([2, 1], await CrewCounts(narrow, """{ "EmployeeId": { "gt": 5 } }"""));
        Assert.Equal([null, null], await CrewCounts(narrow, """{ "RoleId": 1 }"""));
        // a path under the grant (B9's label rule): its key CrewId is granted and the reader has the full read of Crew
        Assert.Equal([3, 0], await CrewCounts(narrow, """{ "Crew.IsActive": true }"""));
        // a reader with only Crew's own grant (Name): the path to the name counts, the path to IsActive (outside that grant) gives no count
        var (pick, pickDb) = Setup(permission => permission is not ("Crews.View" or "Crews.List"));
        SeedCountedMembers(pickDb);
        var picker = new EntityGridProvider(pick, Counted);
        Assert.Equal([3, 0], await CrewCounts(picker, """{ "Crew.Name": "One" }"""));
        Assert.Equal([null, null], await CrewCounts(picker, """{ "Crew.IsActive": true }"""));

        IEnumerable<string> Errors(string where) => grid.ValidateParameters(JsonNode.Parse($$"""{"entity":"Crew","fields":["Name"],"counts":[{"name":"n","entity":"CrewMember","foreignKey":"CrewId","where":{{where}}}]}""")!.AsObject())
            .Select(e => e.Pointer + " " + e.Code);
        Assert.Empty(Errors("""{ "RoleId": 1, "EmployeeId": { "gt": 5 }, "Crew.IsActive": true }"""));
        Assert.Contains("/counts/0/where/Nope not-readable", Errors("""{ "Nope": 1 }"""));
        Assert.Contains("/counts/0/where/RoleId not-readable", Errors("""{ "RoleId": "one" }"""));
        Assert.Contains("/counts/0/where/EmployeeId/between unknown-operator", Errors("""{ "EmployeeId": { "between": 5 } }"""));
    }

    // SCRUM-1051 (B10): the vendor list's overdue VDR items (open, planned before now, never submitted) as a count, also for a reader with the vendor grants only
    private static readonly EntityCatalog VendorLoad = new EntityCatalog()
        .Add<Vendor>("VendorId", e => e.Readable("Name"))
        .Add<VDRItem>("DocumentId", e => e.Read("VDR.View").Readable("VendorId", "WorkflowStatus", "PlannedFirstIssueDate").ReadFields("Vendors.View", "VendorId", "WorkflowStatus", "PlannedFirstIssueDate"))
        .Add<VDRSubmission>("VDRSubmissionId", e => e.Read("VDR.View").Readable("VDRItemId", "ReviewCategory").ReadFields("Vendors.View", "VDRItemId"));

    private static void SeedVendorLoad(string db)
    {
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        ctx.Vendors.AddRange(new Vendor { VendorId = 1, Name = "V1" }, new Vendor { VendorId = 2, Name = "V2" });
        VDRItem Item(int id, int vendor, string status, DateTime? planned, params VDRSubmission[] submissions)
            => new() { DocumentId = id, VendorId = vendor, WorkflowStatus = status, PlannedFirstIssueDate = planned, Submissions = [.. submissions],
                DocumentNo = $"VDR-{id}", Title = $"Item {id}", ProjectId = 1, DocumentType = "DS", DocumentKind = "Vendor" };
        var past = new DateTime(2026, 1, 1);
        ctx.VDRItems.AddRange(
            Item(1, 1, "Planned", past),                                                                              // overdue
            Item(2, 1, "Planned", past, new VDRSubmission { VDRSubmissionId = 20, VDRItemId = 2, ReviewCategory = "B" }),  // submitted
            Item(3, 1, "Closed", past),                                                                               // closed
            Item(4, 1, "Planned", null),                                                                              // no planned date
            Item(5, 2, "Planned", past),                                                                              // overdue
            Item(6, 2, "Planned", new DateTime(2099, 1, 1)));                                                         // planned later
        ctx.SaveChanges();
    }

    private static async Task<int?[]> VendorCounts(EntityGridProvider grid, string where)
    {
        var request = new GridDataRequest(GridRequest.FromQuery([new KeyValuePair<string, string?>("sort", "vendorId")]), "en", ["Admin"], "x", new Dictionary<string, string?>
        {
            ["entity"] = "Vendor", ["fields"] = """["Name"]""", ["search"] = "[]",
            ["counts"] = $$"""[{"name":"n","entity":"VDRItem","foreignKey":"VendorId","where":{{where}}}]""",
        });
        return (await grid.QueryAsync(request, CancellationToken.None)).Items.Cast<Dictionary<string, object?>>().Select(r => (int?)r["n"]).ToArray();
    }

    [Fact]
    public async Task A_count_with_a_none_test_runs_under_the_related_grants_when_they_cover_it()
    {
        const string overdue = """{ "WorkflowStatus": { "ne": "Closed" }, "PlannedFirstIssueDate": { "lt": "$now" }, "Submissions": { "none": true } }""";
        const string noB = """{ "Submissions": { "none": { "ReviewCategory": "B" } } }""";
        var (scopes, db) = Setup(); SeedVendorLoad(db);
        var full = new EntityGridProvider(scopes, VendorLoad);
        Assert.Equal([1, 1], await VendorCounts(full, overdue));
        Assert.Equal([3, 2], await VendorCounts(full, noB));                  // item 2 has a B submission
        Assert.Equal([4, 2], await VendorCounts(full, "{}"));                  // every item, as the old list counted them

        // a reader with the Vendors.View grants only: the item's grant covers the fields, the submission's grant covers its key back to the item
        var (granted, grantedDb) = Setup(permission => permission != "VDR.View");
        SeedVendorLoad(grantedDb);
        var narrow = new EntityGridProvider(granted, VendorLoad);
        Assert.Equal([1, 1], await VendorCounts(narrow, overdue));
        Assert.Equal([null, null], await VendorCounts(narrow, noB));           // ReviewCategory is outside the submission's grant
        // without a grant on the submissions the "none" test is refused, as before
        var bare = new EntityCatalog()
            .Add<Vendor>("VendorId", e => e.Readable("Name"))
            .Add<VDRItem>("DocumentId", e => e.Read("VDR.View").Readable("VendorId", "WorkflowStatus", "PlannedFirstIssueDate").ReadFields("Vendors.View", "VendorId", "WorkflowStatus", "PlannedFirstIssueDate"))
            .Add<VDRSubmission>("VDRSubmissionId", e => e.Read("VDR.View").Readable("VDRItemId", "ReviewCategory"));
        Assert.Equal([null, null], await VendorCounts(new EntityGridProvider(granted, bare), overdue));
    }

    [Fact]
    public void The_grid_where_is_checked_at_load_with_the_shared_grammar()
    {
        var grid = new EntityGridProvider(null!, Stocked);
        string[] Codes(string entity, string where)
            => grid.ValidateParameters(JsonNode.Parse($$"""{ "entity": "{{entity}}", "fields": ["IsActive"], "where": {{where}} }""")!.AsObject()).Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes("MaterialStock", """{ "$expr": "OnHandQuantity - ReservedQuantity <= ReorderPoint", "IsActive": true, "OnHandQuantity": { "gte": 1 } }"""));
        Assert.Empty(Codes("CrewMember", """{ "Crew.IsActive": true, "EmployeeId": "$user.employeeId" }"""));
        Assert.Equal(["/where/$expr not-translatable"], Codes("MaterialStock", """{ "$expr": "OnHandQuantity % 2 == 0" }"""));
        Assert.Equal(["/where/Nope not-readable"], Codes("MaterialStock", """{ "Nope": 1 }"""));
        Assert.Equal(["/where/Crew.Name not-readable"], Codes("CrewMember", """{ "Crew.Name": "One" }"""));
    }

    // ---- SCRUM-1186 (3d): the membership gaps of the task manager: a path in a row condition, a user attribute as the member side, an active employee

    private static void SeedSpaces(string db)
    {
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        ctx.Employees.AddRange(new Employee { EmployeeId = 11, FirstName = "Ana", LastName = "A", DepartmentId = 5, DisciplineId = 1 },
            new Employee { EmployeeId = 12, FirstName = "Ben", LastName = "B", DepartmentId = 6, DisciplineId = 2, IsActive = false });
        ctx.WorkSpaces.AddRange(new WorkSpace { WorkSpaceId = 1, Key = "ONE", Name = "Dept 5", OwnerDepartmentId = 5 }, new WorkSpace { WorkSpaceId = 2, Key = "TWO", Name = "Dept 6", OwnerDepartmentId = 6 },
            new WorkSpace { WorkSpaceId = 3, Key = "OLD", Name = "Dept 5 closed", OwnerDepartmentId = 5, IsActive = false });
        ctx.WorkSpaceMembers.AddRange(new WorkSpaceMember { WorkSpaceMemberId = 1, WorkSpaceId = 1, EmployeeId = 11 }, new WorkSpaceMember { WorkSpaceMemberId = 2, WorkSpaceId = 3, EmployeeId = 11 },
            new WorkSpaceMember { WorkSpaceMemberId = 3, WorkSpaceId = 2, EmployeeId = 12 });
        ctx.TaskItems.AddRange(new TaskItem { TaskItemId = 1, Title = "in 1", WorkSpaceId = 1 }, new TaskItem { TaskItemId = 2, Title = "in 2", WorkSpaceId = 2 },
            new TaskItem { TaskItemId = 3, Title = "in 3", WorkSpaceId = 3 }, new TaskItem { TaskItemId = 4, Title = "no space" });
        ctx.SaveChanges();
    }

    private static readonly Dictionary<string, object[]> ActiveRow = new() { ["IsActive"] = [true] };

    [Fact]
    public async Task A_row_condition_follows_a_reference_path_so_an_and_group_keeps_the_memberships_of_active_spaces()
    {
        var (scopes, db) = SetupOwned();   // ana: user 1, employee 11; ben: user 2, employee 12
        SeedSpaces(db);
        var catalog = new EntityCatalog()
            .Add<WorkSpace>("WorkSpaceId", e => e.Readable("Name", "IsActive"))
            .Add<TaskItem>("TaskItemId", e => e.Rows(s => s.All(g => g.Member<WorkSpaceMember>("WorkSpaceId", "WorkSpaceId", "EmployeeId", where: ActiveRow).Where("""{ "WorkSpace.IsActive": true }""")))
                .Readable("Title", "WorkSpaceId"));
        Assert.Equal(["in 1"], await Read(scopes, catalog, "TaskItem", "Title", "ana"));   // ana is a member of spaces 1 and 3; space 3 is closed
        Assert.Equal(["in 2"], await Read(scopes, catalog, "TaskItem", "Title", "ben"));
        Assert.Empty(await Read(scopes, catalog, "TaskItem", "Title", "nobody"));
        // the path is checked against the entities registered before this one: the parent registered, its key readable here, the field readable there; no user value
        void Refused(EntityCatalog first, string where, params string[] readable)
            => Assert.Throws<InvalidOperationException>(() => first.Add<TaskItem>("TaskItemId", e => e.Rows(s => s.Where(where)).Readable(readable)));
        EntityCatalog Spaces() => new EntityCatalog().Add<WorkSpace>("WorkSpaceId", e => e.Readable("Name", "IsActive"));
        Refused(new EntityCatalog(), """{ "WorkSpace.IsActive": true }""", "Title", "WorkSpaceId");   // WorkSpace not registered
        Refused(Spaces(), """{ "WorkSpace.IsActive": true }""", "Title");                             // WorkSpaceId not readable on the task
        Refused(Spaces(), """{ "WorkSpace.Key": "ONE" }""", "Title", "WorkSpaceId");                  // Key not readable on the space
        Refused(Spaces(), """{ "WorkSpace.Name": "$user.name" }""", "Title", "WorkSpaceId");          // a user value stays an owner rule's part
        Assert.IsType<EntityWhereRule>(Spaces().Add<TaskItem>("TaskItemId", e => e.Rows(s => s.Where("""{ "WorkSpace.IsActive": true }""")).Readable("Title", "WorkSpaceId"))
            .Get("TaskItem")!.RowScope!.Rules.Single());
    }

    [Fact]
    public async Task A_membership_may_match_an_attribute_of_the_user_s_employee_and_may_need_that_employee_to_be_active()
    {
        var (scopes, db) = SetupOwned();   // ana: employee 11, department 5, active; ben: employee 12, department 6, inactive
        SeedSpaces(db);
        EntityCatalog Tasks(bool activeEmployee) => new EntityCatalog().Add<TaskItem>("TaskItemId", e => e.Rows(s => s
            .Member<WorkSpace>("WorkSpaceId", "WorkSpaceId", "OwnerDepartmentId", where: ActiveRow, userAttribute: "DepartmentId", activeEmployee: activeEmployee)).Readable("Title"));
        // the spaces my department owns, the closed one left out by the member condition
        Assert.Equal(["in 1"], await Read(scopes, Tasks(false), "TaskItem", "Title", "ana"));
        Assert.Equal(["in 2"], await Read(scopes, Tasks(false), "TaskItem", "Title", "ben"));
        Assert.Empty(await Read(scopes, Tasks(false), "TaskItem", "Title", "nobody"));
        // an inactive employee sees none of them
        Assert.Equal(["in 1"], await Read(scopes, Tasks(true), "TaskItem", "Title", "ana"));
        Assert.Empty(await Read(scopes, Tasks(true), "TaskItem", "Title", "ben"));
        // the flag on a membership keyed by the employee id, and on an attribute rule
        var members = new EntityCatalog().Add<TaskItem>("TaskItemId", e => e.Rows(s => s.Member<WorkSpaceMember>("WorkSpaceId", "WorkSpaceId", "EmployeeId", where: ActiveRow, activeEmployee: true)).Readable("Title"));
        Assert.Equal(["in 1", "in 3"], await Read(scopes, members, "TaskItem", "Title", "ana"));
        Assert.Empty(await Read(scopes, members, "TaskItem", "Title", "ben"));
        var owned = new EntityCatalog().Add<WorkSpace>("WorkSpaceId", e => e.Rows(s => s.Attribute("OwnerDepartmentId", "DepartmentId", activeEmployee: true)).Readable("Name"));
        Assert.Equal(["Dept 5", "Dept 5 closed"], await Read(scopes, owned, "WorkSpace", "Name", "ana"));
        Assert.Empty(await Read(scopes, owned, "WorkSpace", "Name", "ben"));
        // the attribute is a property of the employee of the member user's type
        void Refused(Action<EntityRowScopeBuilder> rows) => Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<TaskItem>("TaskItemId", e => e.Rows(rows).Readable("Title")));
        Refused(s => s.Member<WorkSpace>("WorkSpaceId", "WorkSpaceId", "OwnerDepartmentId", userAttribute: "Nope"));
        Refused(s => s.Member<WorkSpace>("WorkSpaceId", "WorkSpaceId", "OwnerDepartmentId", userAttribute: "FirstName"));
        Refused(s => s.Member<WorkSpace>("WorkSpaceId", "WorkSpaceId", "Name", userAttribute: "DepartmentId"));
    }

    // ---- SCRUM-1177 (B9): computed grid columns and a label placeholder of a related row

    private static GridDataRequest StockGrid(string computed, string? sort = null, string fields = """["OnHandQuantity","ReservedQuantity","ReorderPoint"]""", (string, string)[]? query = null)
        => new(GridRequest.FromQuery((query ?? []).Select(q => new KeyValuePair<string, string?>(q.Item1, q.Item2))), "en", ["Admin"], "x",
            new Dictionary<string, string?> { ["entity"] = "MaterialStock", ["fields"] = fields, ["search"] = "[]", ["computed"] = computed, ["sort"] = sort });

    private static List<Dictionary<string, object?>> Rows((IReadOnlyList<object> Items, int Total) page) => page.Items.Cast<Dictionary<string, object?>>().ToList();

    [Fact]
    public async Task A_computed_column_is_worked_out_per_row_and_a_sortable_one_sorts_and_filters_in_the_query()
    {
        var (scopes, db) = Setup(); SeedStockAndCrews(db);
        var grid = new EntityGridProvider(scopes, Stocked);
        const string computed = """
            [{ "name": "available", "expression": "OnHandQuantity - ReservedQuantity", "sortable": true },
             { "name": "state", "expression": "if(onHandQuantity - reservedQuantity <= coalesce(ReorderPoint, 0), 'Low', 'OK')" },
             { "name": "cover", "expression": "OnHandQuantity / ReservedQuantity" }]
            """;
        var rows = Rows(await grid.QueryAsync(StockGrid(computed, query: [("sort", "materialStockId")]), CancellationToken.None));
        Assert.Equal(new object?[] { 8d, 3d, 4d }, rows.Select(r => r["available"]));
        Assert.Equal(new object?[] { "OK", "Low", "OK" }, rows.Select(r => r["state"]));    // any function of the language, names in any case
        Assert.Equal(new object?[] { 5d, 2d, null }, rows.Select(r => r["cover"]));         // a division by zero on one row leaves that cell empty
        // a sortable computed column is a column of the grid: the request sorts and filters it, and the default sort may name it
        Assert.Equal([2, 3, 1], Rows(await grid.QueryAsync(StockGrid(computed, query: [("sort", "available")]), CancellationToken.None)).Select(r => (int)r["materialStockId"]!));
        Assert.Equal([1, 3], Rows(await grid.QueryAsync(StockGrid(computed, query: [("sort", "materialStockId"), ("f.available", "gt:3")]), CancellationToken.None)).Select(r => (int)r["materialStockId"]!));
        Assert.Equal([1, 3, 2], Rows(await grid.QueryAsync(StockGrid(computed, sort: """["-available"]"""), CancellationToken.None)).Select(r => (int)r["materialStockId"]!));
        await Assert.ThrowsAsync<GridQueryException>(() => grid.QueryAsync(StockGrid(computed, query: [("sort", "state")]), CancellationToken.None));   // not sortable

        // under a read grant the grid exposes the granted fields only, and a computed column reads only the fields of the grid
        var (granted, grantedDb) = Setup(permission => permission != "Stock.View");
        SeedStockAndCrews(grantedDb);
        var narrow = new EntityGridProvider(granted, Stocked);
        var narrowRows = Rows(await narrow.QueryAsync(StockGrid("""[{ "name": "available", "expression": "OnHandQuantity - ReservedQuantity", "sortable": true }]""",
            fields: """["OnHandQuantity","ReservedQuantity"]""", query: [("sort", "-available")]), CancellationToken.None));
        Assert.Equal(new object?[] { 8d, 4d, 3d }, narrowRows.Select(r => r["available"]));
    }

    [Fact]
    public void The_computed_columns_are_checked_at_load()
    {
        var grid = new EntityGridProvider(null!, Stocked);
        string[] Codes(string computed, string sort = "[]")
            => grid.ValidateParameters(JsonNode.Parse($$"""{ "entity": "MaterialStock", "fields": ["OnHandQuantity","ReservedQuantity"], "sort": {{sort}}, "computed": {{computed}} }""")!.AsObject())
                .Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes("""[{ "name": "available", "expression": "OnHandQuantity - ReservedQuantity", "sortable": true }]""", """["-available"]"""));
        Assert.Empty(Codes("""[{ "name": "odd", "expression": "OnHandQuantity % 2 == 1" }]"""));   // shown only: the database need not run it
        Assert.Equal(["/computed/0/expression not-translatable"], Codes("""[{ "name": "odd", "expression": "OnHandQuantity % 2 == 1", "sortable": true }]"""));
        Assert.Equal(["/computed/0/expression unknown-variable"], Codes("""[{ "name": "low", "expression": "OnHandQuantity <= ReorderPoint" }]"""));   // not a field of this grid
        Assert.Equal(["/computed/0/name duplicate"], Codes("""[{ "name": "onHandQuantity", "expression": "OnHandQuantity * 2" }]"""));
        Assert.Equal(["/computed/0/name required", "/computed/0/expression required"], Codes("""[{ "sortable": true }]"""));
        Assert.Equal(["/computed wrong-type"], Codes("""{ "name": "x" }"""));
        Assert.Equal(["/sort not-exposed"], Codes("""[{ "name": "twice", "expression": "OnHandQuantity * 2" }]""", """["twice"]"""));
    }

    private static readonly EntityCatalog Related = new EntityCatalog()
        .Add<Crew>("CrewId", e => e.Read("Crews.View").Readable("Code", "Name", "IsActive").ReadFields("Crews.Pick", "Name"))
        .Add<CrewMember>("CrewMemberId", e => e.Read("Members.View").Readable("CrewId", "EmployeeId", "IsActive").ReadFields("Members.Pick", "CrewId", "EmployeeId").ReadFields("Members.Few", "EmployeeId"));

    // SCRUM-1155: a referenced row must exist (and be active), a fallback only when empty, a tree parent check, and a lookup label read under the grid's permission
    private static readonly EntityCatalog Trees = new EntityCatalog()
        .Add<Discipline>("DisciplineId", e => e.Read("Disc").Readable("Code", "Name", "IsActive"))
        .Add<MaintenanceGroup>("MaintenanceGroupId", e => e.Read("Groups").Create("Groups").Edit("Groups")
            .Readable("Code", "Name", "DisciplineId", "ParentMaintenanceGroupId", "Description").Writable("Code", "Name", "DisciplineId", "ParentMaintenanceGroupId", "Description"));

    private const string GroupWrite = """
        { "entity": "MaintenanceGroup", "map": { "code": "Code", "name": "Name", "discipline": "DisciplineId", "parent": "ParentMaintenanceGroupId", "description": "Description" },
          "exists": [{ "field": "DisciplineId", "entity": "Discipline", "active": "IsActive", "message": { "en": "Pick an active discipline.", "fa": "یک رشته‌ی فعال انتخاب کنید." } }],
          "fallbacks": { "Description": "No description" }, "tree": { "parent": "ParentMaintenanceGroupId" } }
        """;

    private static string SeedGroups()
    {
        var db = "groups-" + Guid.NewGuid();
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        ctx.Disciplines.AddRange(new Discipline { DisciplineId = 1, Code = "MECH", Name = "Mechanical", IsActive = true }, new Discipline { DisciplineId = 2, Code = "OLD", Name = "Old", IsActive = false });
        ctx.MaintenanceGroups.AddRange(new MaintenanceGroup { MaintenanceGroupId = 10, Code = "R", Name = "Root", DisciplineId = 1 },
            new MaintenanceGroup { MaintenanceGroupId = 11, Code = "C", Name = "Child", DisciplineId = 1, ParentMaintenanceGroupId = 10 },
            new MaintenanceGroup { MaintenanceGroupId = 12, Code = "G", Name = "Grandchild", DisciplineId = 1, ParentMaintenanceGroupId = 11 });
        ctx.SaveChanges();
        return db;
    }

    [Fact]
    public async Task Entity_writes_check_the_referenced_row_the_tree_and_fill_a_fallback_only_when_empty()
    {
        var db = SeedGroups();
        var scopes = Share(_ => true, db);
        var create = new EntityCreateAction(scopes, Trees);
        var update = new EntityUpdateAction(scopes, Trees);
        Assert.Empty(create.ValidateParameters(JsonNode.Parse(GroupWrite)!.AsObject()));

        var inactive = await create.ExecuteAsync(Act(GroupWrite, "x", ["Admin"], ("code", "N"), ("name", "New"), ("discipline", "2")), CancellationToken.None);
        Assert.Equal("Pick an active discipline.", inactive.FieldErrors!["discipline"].Resolve(new CultureInfo("en")));
        var missing = await create.ExecuteAsync(Act(GroupWrite, "x", ["Admin"], ("code", "N"), ("name", "New"), ("discipline", "9")), CancellationToken.None);
        Assert.True(missing.FieldErrors!.ContainsKey("discipline"));
        var noParent = await create.ExecuteAsync(Act(GroupWrite, "x", ["Admin"], ("code", "N"), ("name", "New"), ("discipline", "1"), ("parent", "99")), CancellationToken.None);
        Assert.True(noParent.FieldErrors!.ContainsKey("parent"));
        var made = await create.ExecuteAsync(Act(GroupWrite, "x", ["Admin"], ("code", "N"), ("name", "New"), ("discipline", "1"), ("parent", "12"), ("description", "")), CancellationToken.None);
        Assert.True(made.Ok);
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            Assert.Equal("No description", ctx.MaintenanceGroups.Single(g => g.Code == "N").Description);   // empty: the fallback
        }
        var kept = await create.ExecuteAsync(Act(GroupWrite, "x", ["Admin"], ("code", "K"), ("name", "Kept"), ("discipline", "1"), ("description", "Mine")), CancellationToken.None);
        Assert.True(kept.Ok);
        using (var ctx = PemsDbContextFactory.CreateInMemory(db)) Assert.Equal("Mine", ctx.MaintenanceGroups.Single(g => g.Code == "K").Description);   // given: kept

        (string, string?)[] Root(string parent) => [("id", "10"), ("code", "R"), ("name", "Root"), ("discipline", "1"), ("parent", parent)];
        Assert.True((await update.ExecuteAsync(Act(GroupWrite, "x", ["Admin"], Root("10")), CancellationToken.None)).FieldErrors!.ContainsKey("parent"));   // its own parent
        Assert.True((await update.ExecuteAsync(Act(GroupWrite, "x", ["Admin"], Root("12")), CancellationToken.None)).FieldErrors!.ContainsKey("parent"));   // under its grandchild
        Assert.True((await update.ExecuteAsync(Act(GroupWrite, "x", ["Admin"], ("id", "12"), ("code", "G"), ("name", "Grandchild"), ("discipline", "1"), ("parent", "10")), CancellationToken.None)).Ok);   // a real move

        string[] Codes(string json) => new EntityCreateAction(null!, Trees).ValidateParameters(JsonNode.Parse(json)!.AsObject()).Select(e => e.Pointer + " " + e.Code).ToArray();
        const string map = "\"map\": { \"code\": \"Code\" }";
        Assert.Equal(["/exists/0/entity unknown-entity"], Codes($$"""{ "entity": "MaintenanceGroup", {{map}}, "exists": [{ "field": "DisciplineId", "entity": "Nope" }] }"""));
        Assert.Equal(["/exists/0/field unknown-field"], Codes($$"""{ "entity": "MaintenanceGroup", {{map}}, "exists": [{ "field": "Code", "entity": "Discipline" }] }"""));
        Assert.Equal(["/exists/0/active unknown-field"], Codes($$"""{ "entity": "MaintenanceGroup", {{map}}, "exists": [{ "field": "DisciplineId", "entity": "Discipline", "active": "Name" }] }"""));
        Assert.Equal(["/fallbacks/IsActive not-writable"], Codes($$"""{ "entity": "MaintenanceGroup", {{map}}, "fallbacks": { "IsActive": true } }"""));
        Assert.Equal(["/tree/parent unknown-field"], Codes($$"""{ "entity": "MaintenanceGroup", {{map}}, "tree": { "parent": "DisciplineId" } }"""));
    }

    [Fact]
    public async Task A_grid_lookup_can_read_its_label_under_the_grid_permission()
    {
        var db = SeedGroups();
        async Task<object?> Discipline(string lookup)
            => ((Dictionary<string, object?>)(await new EntityGridProvider(Share(p => p != "Disc", db), Trees).QueryAsync(new GridDataRequest(GridRequest.FromQuery([]), "en", ["x"], "x",
                new Dictionary<string, string?> { ["entity"] = "MaintenanceGroup", ["fields"] = """["Name","DisciplineId"]""", ["search"] = "[]", ["sort"] = """["Name"]""", ["lookups"] = lookup }), CancellationToken.None)).Items[0])["discipline"];
        Assert.Null(await Discipline("""[{ "name": "discipline", "entity": "Discipline", "foreignKey": "DisciplineId", "label": "Name" }]"""));                          // the reader may not read disciplines
        Assert.Equal("Mechanical", await Discipline("""[{ "name": "discipline", "entity": "Discipline", "foreignKey": "DisciplineId", "label": "Name", "labelAccess": "grid" }]"""));
        Assert.Equal(["/lookups/0/labelAccess wrong-type"], new EntityGridProvider(null!, Trees).ValidateParameters(JsonNode.Parse(
            """{ "entity": "MaintenanceGroup", "fields": ["Name","DisciplineId"], "lookups": [{ "name": "d", "entity": "Discipline", "foreignKey": "DisciplineId", "label": "Name", "labelAccess": "all" }] }""")!.AsObject())
            .Select(e => e.Pointer + " " + e.Code));
    }

    // SCRUM-1153: a column that joins the related child rows of each row into one text (the active members of each crew with their names)
    private static readonly EntityCatalog JoinCatalog = new EntityCatalog()
        .Add<Crew>("CrewId", e => e.Read("Crews.View").Readable("Code", "Name", "IsActive"))
        .Add<CrewMember>("CrewMemberId", e => e.Read("Members.View").Readable("CrewId", "EmployeeId", "IsActive").ReadFields("Members.Few", "EmployeeId"))
        .Add<Employee>("EmployeeId", e => e.Read("People.View").Readable("FirstName", "LastName"));

    private const string MembersJoin = """
        [{ "name": "members", "entity": "CrewMember", "foreignKey": "CrewId", "where": { "IsActive": true }, "sort": "-EmployeeId", "text": "{employee} #{EmployeeId}",
           "lookups": [{ "name": "employee", "entity": "Employee", "foreignKey": "EmployeeId", "label": "{FirstName} {LastName}" }] }]
        """;

    [Fact]
    public async Task A_grid_join_lists_the_child_rows_of_each_row_in_one_text()
    {
        var (scopes, db) = Setup();
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            ctx.Crews.AddRange(new Crew { CrewId = 1, Code = "C1", Name = "One", IsActive = true }, new Crew { CrewId = 2, Code = "C2", Name = "Two", IsActive = true });
            ctx.CrewMembers.AddRange(new CrewMember { CrewMemberId = 1, CrewId = 1, EmployeeId = 7, RoleId = 1 }, new CrewMember { CrewMemberId = 3, CrewId = 1, EmployeeId = 9, RoleId = 1 },
                new CrewMember { CrewMemberId = 4, CrewId = 1, EmployeeId = 8, RoleId = 1, IsActive = false });
            ctx.Employees.AddRange(new Employee { EmployeeId = 7, FirstName = "Ana", LastName = "Rossi", IsActive = true }, new Employee { EmployeeId = 8, FirstName = "Bo", LastName = "Lee", IsActive = true },
                new Employee { EmployeeId = 9, FirstName = "Cy", LastName = "Doe", IsActive = true });
            ctx.SaveChanges();
        }
        async Task<object?[]> Members(Func<string?, bool> allow, string joins)
            => (await new EntityGridProvider(Share(allow, db), JoinCatalog).QueryAsync(new GridDataRequest(GridRequest.FromQuery([]), "en", ["x"], "x",
                new Dictionary<string, string?> { ["entity"] = "Crew", ["fields"] = """["Name"]""", ["search"] = "[]", ["sort"] = """["Name"]""", ["joins"] = joins }), CancellationToken.None)).Items
                .Cast<Dictionary<string, object?>>().Select(r => r["members"]).ToArray();

        Assert.Equal(["Cy Doe #9, Ana Rossi #7", null], await Members(_ => true, MembersJoin));                     // the where drops the inactive member; a crew with no member is empty
        Assert.Equal(["Cy Doe #9"], (await Members(_ => true, MembersJoin.Replace("\"sort\"", "\"limit\": 1, \"separator\": \" / \", \"sort\""))).Take(1));
        Assert.Equal(["Ana Rossi #7 / Cy Doe #9"], (await Members(_ => true, MembersJoin.Replace("\"sort\": \"-EmployeeId\", ", "\"separator\": \" / \", "))).Take(1));   // no sort: the child key
        Assert.Equal([null, null], await Members(p => p != "Members.View", MembersJoin));    // only a narrow grant on the child (no CrewId): the column is empty
        Assert.Equal([null, null], await Members(p => p != "People.View", MembersJoin));     // a looked-up entity the reader may not read: the column is empty

        string[] Codes(string joins) => new EntityGridProvider(null!, JoinCatalog).ValidateParameters(JsonNode.Parse($$"""{ "entity": "Crew", "fields": ["Name"], "joins": {{joins}} }""")!.AsObject())
            .Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes(MembersJoin));
        Assert.Equal(["/joins/0/entity unknown-entity"], Codes("""[{ "name": "m", "entity": "Nope", "foreignKey": "CrewId", "text": "EmployeeId" }]"""));
        Assert.Equal(["/joins/0/foreignKey not-readable"], Codes("""[{ "name": "m", "entity": "CrewMember", "foreignKey": "RoleId", "text": "EmployeeId" }]"""));
        Assert.Equal(["/joins/0/text not-readable"], Codes("""[{ "name": "m", "entity": "CrewMember", "foreignKey": "CrewId", "text": "{RoleId} {who}" }]"""));
        Assert.Equal(["/joins/0/lookups/0/label not-readable"], Codes(MembersJoin.Replace("{FirstName} {LastName}", "{Salary}")));
        Assert.Equal(["/joins/0/limit out-of-range"], Codes(MembersJoin.Replace("\"sort\"", "\"limit\": 0, \"sort\"")));
    }

    // SCRUM-1190: a default sort through a reference (crew members by crew name)
    [Fact]
    public async Task A_grid_sorts_by_a_field_of_a_referenced_row_and_refuses_it_under_a_grant()
    {
        var (scopes, db) = Setup();
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            ctx.Crews.AddRange(new Crew { CrewId = 1, Code = "Z", Name = "Zulu", IsActive = true }, new Crew { CrewId = 2, Code = "A", Name = "Alpha", IsActive = true });
            ctx.CrewMembers.AddRange(new CrewMember { CrewMemberId = 1, CrewId = 1, EmployeeId = 7, RoleId = 1 }, new CrewMember { CrewMemberId = 2, CrewId = 2, EmployeeId = 8, RoleId = 1 },
                new CrewMember { CrewMemberId = 3, CrewId = 1, EmployeeId = 9, RoleId = 1 });
            ctx.SaveChanges();
        }
        GridDataRequest Request(string sort) => new(GridRequest.FromQuery([]), "en", ["x"], "x",
            new Dictionary<string, string?> { ["entity"] = "CrewMember", ["fields"] = """["CrewId","EmployeeId"]""", ["search"] = "[]", ["sort"] = sort });
        async Task<int[]> Ids(IServiceScopeFactory s, string sort) => (await new EntityGridProvider(s, Related).QueryAsync(Request(sort), CancellationToken.None)).Items
            .Cast<Dictionary<string, object?>>().Select(r => Convert.ToInt32(r["crewMemberId"], CultureInfo.InvariantCulture)).ToArray();

        Assert.Equal(new[] { 2, 1, 3 }, await Ids(scopes, """["Crew.Name"]"""));      // Alpha first, then the key
        Assert.Equal(new[] { 1, 3, 2 }, await Ids(scopes, """["-Crew.Name"]"""));
        // a read grant (Members.Pick, not Members.View): the path is refused; a crew the user may not read: unauthorized
        await Assert.ThrowsAsync<GridQueryException>(() => new EntityGridProvider(Share(p => p is "Members.Pick" or "Crews.View", db), Related).QueryAsync(Request("""["Crew.Name"]"""), CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new EntityGridProvider(Share(p => p != "Crews.View" && p != "Crews.Pick", db), Related).QueryAsync(Request("""["Crew.Name"]"""), CancellationToken.None));

        // SCRUM-1301: the gate refuses both, as the query does
        Assert.False(await new EntityGridProvider(Share(p => p is "Members.Pick" or "Crews.View", db), Related).MayAsync(Request("""["Crew.Name"]"""), CancellationToken.None));
        Assert.True(await new EntityGridProvider(Share(p => p is "Members.Pick" or "Crews.View", db), Related).MayAsync(Request("""["CrewId"]"""), CancellationToken.None));
        Assert.False(await new EntityGridProvider(Share(p => p != "Crews.View" && p != "Crews.Pick", db), Related).MayAsync(Request("""["Crew.Name"]"""), CancellationToken.None));
        Assert.True(await new EntityGridProvider(scopes, Related).MayAsync(Request("""["Crew.Name"]"""), CancellationToken.None));

        string[] Codes(string sort) => new EntityGridProvider(null!, Related).ValidateParameters(JsonNode.Parse($$"""{ "entity": "CrewMember", "fields": ["CrewId"], "sort": {{sort}} }""")!.AsObject())
            .Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes("""["-Crew.Name"]"""));
        Assert.Equal(["/sort not-exposed"], Codes("""["Crew.Missing"]"""));
        Assert.Equal(["/sort not-exposed"], Codes("""["Nope.Name"]"""));
        Assert.Equal(["/sort not-exposed"], Codes("""["Crew.Name.More"]"""));
    }

    /// <summary>A scope factory over an existing in-memory database with another access rule.</summary>
    private static IServiceScopeFactory Share(Func<string?, bool> allow, string db)
        => new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new Access(allow)).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();

    private static async Task<string[]> MemberLabels(IServiceScopeFactory scopes, EntityCatalog catalog, string label)
        => (await new EntityOptionsProvider(scopes, catalog).LoadAsync(new DataSourceRequest("en", ["x"], "x",
            new Dictionary<string, string?> { ["entity"] = "CrewMember", ["value"] = "CrewMemberId", ["label"] = label }), CancellationToken.None)).Select(o => o.Label.Resolve(new CultureInfo("en"))).ToArray();

    [Fact]
    public async Task An_options_label_may_name_a_property_of_a_related_row_under_the_related_entity_s_own_rights()
    {
        Assert.Equal(["Name", "Crew.Name"], EntityLabel.Fields("{Name} ({Crew.Name})"));
        Assert.True(EntityLabel.IsWellFormed("{Name} ({Crew.Name})"));
        Assert.False(EntityLabel.IsWellFormed("{Crew.Name.Code}"));   // one reference only
        Assert.True(EntityLabel.IsRelated("Crew.Name"));

        const string label = "{EmployeeId} ({Crew.Name})";
        var (scopes, db) = Setup(); SeedStockAndCrews(db);
        Assert.Equal(["7 (One)", "8 (Two)"], await MemberLabels(scopes, Related, label));
        // read grants on both sides: the reference's key in the member grant and the name in the crew grant
        var (grants, grantsDb) = Setup(permission => permission is not ("Members.View" or "Crews.View")); SeedStockAndCrews(grantsDb);
        Assert.Equal(["7 (One)", "8 (Two)"], await MemberLabels(grants, Related, label));
        // the crew may not be read: its part drops with the text that joins it
        var (noCrew, noCrewDb) = Setup(permission => permission is not ("Members.View" or "Crews.View" or "Crews.Pick")); SeedStockAndCrews(noCrewDb);
        Assert.Equal(["7", "8"], await MemberLabels(noCrew, Related, label));
        // the reference's key is not in the reader's grant: no options, as for any field the reader may not read
        var (noKey, noKeyDb) = Setup(permission => permission == "Members.Few"); SeedStockAndCrews(noKeyDb);
        Assert.Empty(await MemberLabels(noKey, Related, label));
        Assert.Equal(["7", "8"], await MemberLabels(noKey, Related, "{EmployeeId}"));

        IEnumerable<string> Errors(EntityCatalog catalog, string l) => new EntityOptionsProvider(null!, catalog)
            .ValidateParameters(new JsonObject { ["entity"] = "CrewMember", ["value"] = "CrewMemberId", ["label"] = l }).Select(e => e.Pointer + " " + e.Code);
        Assert.Empty(Errors(Related, label));
        Assert.Contains("/label not-readable", Errors(Related, "{Crew.Nope}"));
        Assert.Contains("/label not-readable", Errors(Related, "{Role.Name}"));        // not a registered entity
        Assert.Contains("/label not-readable", Errors(Related, "{Crew.Name.Code}"));
        // a related entity with a row scope is refused: a label never shows a related row its reader may not see
        var scoped = new EntityCatalog()
            .Add<Employee>("EmployeeId", e => e.Rows(s => s.Owner("EmployeeId", EntityUserKey.EmployeeId)).Readable("FirstName"))
            .Add<Crew>("CrewId", e => e.Readable("Name"))
            .Add<CrewMember>("CrewMemberId", e => e.Readable("CrewId", "EmployeeId"));
        Assert.Empty(Errors(scoped, "{Crew.Name}"));
        Assert.Contains("/label not-readable", Errors(scoped, "{Crew.Name} {Employee.FirstName}"));
        // the grid's lookups and label columns keep reading the row's own properties
        var grid = new EntityGridProvider(null!, Related);
        Assert.Contains("/labels/0/template not-exposed", grid.ValidateParameters(JsonNode.Parse("""{"entity":"CrewMember","fields":["CrewId"],"labels":[{"name":"crew","template":"{Crew.Name}"}]}""")!.AsObject())
            .Select(e => e.Pointer + " " + e.Code));
    }

    // ---- SCRUM-1191 (E1): a page or form parameter in the fixed where of an entity grid and an options list

    private static async Task<int[]> ParamIds(EntityGridProvider grid, string where, params (string, string)[] query)
        => (await grid.QueryAsync(new GridDataRequest(GridRequest.FromQuery(query.Select(q => new KeyValuePair<string, string?>(q.Item1, q.Item2))), "en", ["Admin"], "x",
            new Dictionary<string, string?> { ["entity"] = "CrewMember", ["fields"] = """["IsActive"]""", ["search"] = "[]", ["where"] = where }), CancellationToken.None)).Items
            .Cast<Dictionary<string, object?>>().Select(r => (int)r["crewMemberId"]!).Order().ToArray();

    [Fact]
    public async Task A_grid_where_takes_a_parameter_from_the_url_filter_of_its_name_and_reads_nothing_without_it()
    {
        var (scopes, db) = Setup(); SeedStockAndCrews(db);
        var grid = new EntityGridProvider(scopes, Stocked);
        Assert.Equal(new[] { 1 }, await ParamIds(grid, """{ "CrewId": "param:crewId" }""", ("f.crewId", "eq:1")));
        Assert.Equal(new[] { 2 }, await ParamIds(grid, """{ "CrewId": "param:crewId" }""", ("f.CREWID", "eq:2")));          // the name in any case; the filter is consumed, not a column of the grid
        Assert.Equal(new[] { 2 }, await ParamIds(grid, """{ "Crew.Code": "param:code" }""", ("f.code", "eq:C2")));            // on a path
        Assert.Equal(new[] { 1, 2 }, await ParamIds(grid, """{ "EmployeeId": { "in": ["param:a", "8"] } }""", ("f.a", "eq:7")));   // in a list
        Assert.Equal(new[] { 2 }, await ParamIds(grid, """{ "EmployeeId": { "gt": "param:a" } }""", ("f.a", "eq:7")));         // as an operator's value
        Assert.Empty(await ParamIds(grid, """{ "CrewId": "param:crewId" }"""));                                       // missing: no row (fail closed)
        Assert.Empty(await ParamIds(grid, """{ "CrewId": "param:crewId" }""", ("f.crewId", "eq: ")));                 // blank
        Assert.Empty(await ParamIds(grid, """{ "CrewId": "param:crewId" }""", ("f.crewId", "ne:1")));                 // only an equality names the parameter
        Assert.Equal(new[] { 2 }, await ParamIds(grid, """{ "CrewId": "param:crewId" }""", ("f.crewId", "2")));               // a filter without an operator is an equality
        Assert.Equal(new[] { 2 }, await ParamIds(grid, """{ "CrewId": { "gte": 2 } }"""));                                    // a where without parameters is as before
    }

    [Fact]
    public async Task An_options_where_takes_a_parameter_from_the_request_query_and_gives_nothing_without_it()
    {
        var (scopes, db) = Setup(); SeedStockAndCrews(db);
        async Task<string[]> Labels(string where, Dictionary<string, string?>? query)
            => (await new EntityOptionsProvider(scopes, Related).LoadAsync(new DataSourceRequest("en", ["x"], "x",
                new Dictionary<string, string?> { ["entity"] = "CrewMember", ["value"] = "CrewMemberId", ["label"] = "{EmployeeId}", ["where"] = where }, query), CancellationToken.None))
                .Select(o => o.Label.Resolve(new CultureInfo("en"))).ToArray();
        Assert.Equal(["8"], await Labels("""{ "CrewId": "param:crewId" }""", new() { ["crewId"] = "2" }));
        Assert.Equal(["7"], await Labels("""{ "Crew.Name": "param:crew" }""", new() { ["crew"] = "One" }));
        Assert.Equal(["7", "8"], await Labels("""{ "EmployeeId": { "notIn": ["param:x"] } }""", new() { ["x"] = "9" }));
        Assert.Empty(await Labels("""{ "CrewId": "param:crewId" }""", null));
        Assert.Empty(await Labels("""{ "CrewId": "param:crewId" }""", new() { ["crewId"] = "" }));
        Assert.Empty(await Labels("""{ "CrewId": "param:crewId" }""", new() { ["crewId"] = "x" }));   // not a number: nothing, as any filter that does not fit
    }

    [Fact]
    public async Task A_where_value_read_through_another_entity_follows_that_entity_s_rights_and_reads_nothing_without_a_row()   // SCRUM-1194
    {
        const string crewOfMember = """{ "CrewId": { "eq": { "entity": "CrewMember", "key": "param:member", "property": "CrewId" } } }""";
        async Task<string[]> Crews(IServiceScopeFactory scopes, string where, Dictionary<string, string?>? query)
            => (await new EntityOptionsProvider(scopes, Related).LoadAsync(new DataSourceRequest("en", ["x"], "x",
                new Dictionary<string, string?> { ["entity"] = "Crew", ["value"] = "CrewId", ["label"] = "Name", ["where"] = where }, query), CancellationToken.None))
                .Select(o => o.Label.Resolve(new CultureInfo("en"))).ToArray();
        var (scopes, db) = Setup(); SeedStockAndCrews(db);
        Assert.Equal(["Two"], await Crews(scopes, crewOfMember, new() { ["member"] = "2" }));
        Assert.Equal(["One"], await Crews(scopes, crewOfMember, new() { ["member"] = "1" }));
        Assert.Equal(["Two"], await Crews(scopes, crewOfMember.Replace("\"eq\"", "\"ne\""), new() { ["member"] = "1" }));
        Assert.Empty(await Crews(scopes, crewOfMember, new() { ["member"] = "99" }));   // no such row
        Assert.Empty(await Crews(scopes, crewOfMember, null));                         // no key
        // the member is read with its own rights: a read grant that covers its crew is enough; one that does not, or none, reads nothing
        var (pick, pickDb) = Setup(permission => permission is not "Members.View"); SeedStockAndCrews(pickDb);
        Assert.Equal(["Two"], await Crews(pick, crewOfMember, new() { ["member"] = "2" }));
        var (few, fewDb) = Setup(permission => permission is not ("Members.View" or "Members.Pick")); SeedStockAndCrews(fewDb);
        Assert.Empty(await Crews(few, crewOfMember, new() { ["member"] = "2" }));
        var (none, noneDb) = Setup(permission => permission is not ("Members.View" or "Members.Pick" or "Members.Few")); SeedStockAndCrews(noneDb);
        Assert.Empty(await Crews(none, crewOfMember, new() { ["member"] = "2" }));
        // a grid takes the key from the url filter of its name, as any parameter; an OR group joins its branches
        var grid = new EntityGridProvider(scopes, Stocked);
        const string sameEmployee = """{ "EmployeeId": { "eq": { "entity": "CrewMember", "key": "param:m", "property": "EmployeeId" } } }""";
        Assert.Equal(new[] { 2 }, await ParamIds(grid, sameEmployee, ("f.m", "eq:2")));
        Assert.Empty(await ParamIds(grid, sameEmployee, ("f.m", "eq:99")));
        Assert.Equal(new[] { 1, 2 }, await ParamIds(grid, """{ "$or": [ { "CrewId": "param:c" }, { "EmployeeId": 8 } ] }""", ("f.c", "eq:1")));
        Assert.Equal(new[] { 1 }, await ParamIds(grid, """{ "$or": [ { "CrewId": "param:c" }, { "EmployeeId": 9 } ] }""", ("f.c", "eq:1")));
    }

    // SCRUM-1152: entity.createMany, one new row per matching row of several sources
    private static readonly EntityCatalog Many = new EntityCatalog()
        .Add<LetterTemplate>("LetterTemplateId", e => e.Read("Templates").Create("Templates").Readable("Name", "LetterType", "Subject", "Priority").Writable("Name", "LetterType", "Subject", "Priority"))
        .Add<MaterialUOM>("MaterialUOMId", e => e.Read("Units").Readable("MaterialUOMId", "Code", "Name", "IsActive"))
        .Add<QCDiscipline>("QCDisciplineId", e => e.Read("Disciplines").Readable("QCDisciplineId", "Code", "Name", "IsActive"));

    private const string CollectOpen = """
        { "entity": "LetterTemplate", "defaults": { "Priority": "High" }, "sources": [
          { "entity": "MaterialUOM", "where": { "IsActive": true }, "sort": "-Code",
            "map": { "Name": { "template": "{Code} - {Name}" }, "LetterType": { "value": "Unit" }, "Subject": { "input": "subject" } } },
          { "entity": "QCDiscipline", "where": { "IsActive": true },
            "map": { "Name": { "from": "Name" }, "LetterType": { "value": "Discipline" }, "Subject": { "input": "subject" } } } ] }
        """;

    [Fact]
    public async Task Create_many_inserts_one_row_per_matching_row_of_each_source_in_one_save()
    {
        var (scopes, db) = Setup();
        SeedUnits(db);   // KG and M active, OLD inactive
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            ctx.QCDisciplines.AddRange(new QCDiscipline { Code = "CIV", Name = "Civil", IsActive = true }, new QCDiscipline { Code = "OLD", Name = "Retired", IsActive = false });
            ctx.SaveChanges();
        }
        var action = new EntityCreateManyAction(scopes, Many);
        Assert.Empty(action.ValidateParameters(JsonNode.Parse(CollectOpen)!.AsObject()));

        var done = await action.ExecuteAsync(Act(CollectOpen, "x", ["Staff"], ("subject", "Handover 12")), CancellationToken.None);
        Assert.True(done.Ok);
        Assert.Equal("3", done.Returned!["count"]);
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            var rows = ctx.LetterTemplates.OrderBy(t => t.LetterTemplateId).Select(t => new { t.Name, t.LetterType, t.Subject, t.Priority }).ToList();
            Assert.Equal(["M - Metre|Unit", "KG - Kilogram|Unit", "Civil|Discipline"], rows.Select(r => r.Name + "|" + r.LetterType));   // in the source order, -Code; the inactive rows are not copied
            Assert.All(rows, r => Assert.Equal(("Handover 12", "High"), (r.Subject, r.Priority)));   // input and defaults
        }

        // an empty source adds nothing and is no error
        const string none = """{ "entity": "LetterTemplate", "sources": [ { "entity": "QCDiscipline", "where": { "Code": "NONE" }, "map": { "Name": { "from": "Name" }, "Subject": { "value": "x" } } } ] }""";
        var empty = await action.ExecuteAsync(Act(none, "x", ["Staff"]), CancellationToken.None);
        Assert.True(empty.Ok);
        Assert.Equal("0", empty.Returned!["count"]);

        // more rows than the limit refuse the whole step
        var capped = await action.ExecuteAsync(Act(CollectOpen.Replace("\"defaults\"", "\"limit\": 2, \"defaults\""), "x", ["Staff"], ("subject", "s")), CancellationToken.None);
        Assert.False(capped.Ok);
        using (var ctx = PemsDbContextFactory.CreateInMemory(db)) Assert.Equal(3, ctx.LetterTemplates.Count());
    }

    [Fact]
    public async Task Create_many_needs_the_read_of_every_source_and_writes_nothing_without_it()
    {
        var (scopes, db) = Setup(p => p != "Disciplines");
        SeedUnits(db);
        var denied = await new EntityCreateManyAction(scopes, Many).ExecuteAsync(Act(CollectOpen, "x", ["Staff"], ("subject", "s")), CancellationToken.None);
        Assert.False(denied.Ok);
        using (var ctx = PemsDbContextFactory.CreateInMemory(db)) Assert.Equal(0, ctx.LetterTemplates.Count());   // the first source's rows were not saved either
        var (noCreate, _) = Setup(p => p != "Templates");
        Assert.False((await new EntityCreateManyAction(noCreate, Many).ExecuteAsync(Act(CollectOpen, "x", ["Staff"], ("subject", "s")), CancellationToken.None)).Ok);
    }

    [Fact]
    public void Create_many_checks_its_sources_and_map_at_load()
    {
        string[] Codes(string json) => new EntityCreateManyAction(null!, Many).ValidateParameters(JsonNode.Parse(json)!.AsObject()).Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Equal(["/sources required"], Codes("""{ "entity": "LetterTemplate" }"""));
        Assert.Equal(["/map unknown-property"], Codes("""{ "entity": "LetterTemplate", "map": { "a": "Name" }, "sources": [ { "entity": "MaterialUOM", "map": { "Name": { "from": "Code" } } } ] }"""));
        Assert.Equal(["/sources/0/entity unknown-entity"], Codes("""{ "entity": "LetterTemplate", "sources": [ { "entity": "Nope", "map": { "Name": { "from": "Code" } } } ] }"""));
        Assert.Equal(["/sources/0/map/Body not-writable"], Codes("""{ "entity": "LetterTemplate", "sources": [ { "entity": "MaterialUOM", "map": { "Body": { "value": "x" } } } ] }"""));
        Assert.Equal(["/sources/0/map/Name/from not-readable"], Codes("""{ "entity": "LetterTemplate", "sources": [ { "entity": "MaterialUOM", "map": { "Name": { "from": "Description" } } } ] }"""));
        Assert.Equal(["/sources/0/map/Name/template not-readable"], Codes("""{ "entity": "LetterTemplate", "sources": [ { "entity": "MaterialUOM", "map": { "Name": { "template": "{Code} {Description}" } } } ] }"""));
        Assert.Equal(["/sources/0/map/Name wrong-type"], Codes("""{ "entity": "LetterTemplate", "sources": [ { "entity": "MaterialUOM", "map": { "Name": { "from": "Code", "value": "x" } } } ] }"""));
        Assert.Equal(["/sources/0/sort not-readable"], Codes("""{ "entity": "LetterTemplate", "sources": [ { "entity": "MaterialUOM", "sort": "-Description", "map": { "Name": { "from": "Code" } } } ] }"""));
        Assert.Equal(["/limit out-of-range"], Codes("""{ "entity": "LetterTemplate", "limit": 5000, "sources": [ { "entity": "MaterialUOM", "map": { "Name": { "from": "Code" } } } ] }"""));
    }

    // SCRUM-1146: a template preview: the {{tokens}} of text fields filled from the definition's values
    private static readonly EntityCatalog Templates = new EntityCatalog().Add<LetterTemplate>("LetterTemplateId", e => e.Readable("Name", "LetterType", "Subject", "Body", "Priority"));
    private const string TemplateValues = """{ "fields": ["Subject", "Body"], "html": ["Body"], "values": { "ParentSubject": "A & B", "UserName": { "en": "Sample <User>", "fa": "کاربر نمونه" }, "Date": "$today", "LetterType": { "field": "LetterType", "default": "Outgoing" } } }""";

    [Fact]
    public async Task A_grid_template_fills_the_tokens_of_text_fields_from_the_definition_values()
    {
        var (scopes, db) = Setup();
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            ctx.LetterTemplates.AddRange(
                new LetterTemplate { LetterTemplateId = 1, Name = "Reply", LetterType = "Incoming", Subject = "Re {{ParentSubject}} ({{ lettertype }})", Body = "<p>{{UserName}} {{Unknown}}</p>" },
                new LetterTemplate { LetterTemplateId = 2, Name = "Plain", LetterType = null, Subject = "{{LetterType}} on {{Date}} by {{UserName}}", Body = null });
            ctx.SaveChanges();
        }
        async Task<List<Dictionary<string, object?>>> Rows(string culture, string? template = TemplateValues)
        {
            var parameters = new Dictionary<string, string?> { ["entity"] = "LetterTemplate", ["fields"] = """["Name","LetterType","Subject","Body"]""" };
            if (template is not null) parameters["template"] = template;
            return (await new EntityGridProvider(scopes, Templates).QueryAsync(new GridDataRequest(GridRequest.FromQuery([]), culture, ["x"], "x", parameters), CancellationToken.None)).Items
                .Cast<Dictionary<string, object?>>().OrderBy(r => Convert.ToInt32(r["letterTemplateId"], CultureInfo.InvariantCulture)).ToList();
        }
        var today = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var en = await Rows("en");
        Assert.Equal("Re A & B (Incoming)", en[0]["subject"]);                                // a plain text field: the value as it is; a token in any case; another field of the row
        Assert.Equal("<p>Sample &lt;User&gt; {{Unknown}}</p>", en[0]["body"]);               // an html field: the value encoded; a token without a value stays
        Assert.Equal($"Outgoing on {today} by Sample <User>", en[1]["subject"]);            // an empty field gives its default; "$today"
        Assert.Null(en[1]["body"]);
        Assert.Equal($"Outgoing on {today} by کاربر نمونه", (await Rows("fa"))[1]["subject"]);   // a fa/en value in the request's language
        Assert.Equal("Re {{ParentSubject}} ({{ lettertype }})", (await Rows("en", null))[0]["subject"]);   // without the input: the text as stored

        string[] Codes(string template) => new EntityGridProvider(null!, Templates).ValidateParameters(JsonNode.Parse($$"""{ "entity": "LetterTemplate", "fields": ["Name","LetterType","Subject","Body"], "template": {{template}} }""")!.AsObject())
            .Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes(TemplateValues));
        Assert.Equal(["/template wrong-type"], Codes("\"Subject\""));
        Assert.Equal(["/template wrong-type"], Codes("""{ "fields": [], "values": { } }"""));
        Assert.Equal(["/template/fields not-exposed"], Codes("""{ "fields": ["Priority"], "values": { } }"""));          // not a field of this data source
        Assert.Equal(["/template/html not-exposed"], Codes("""{ "fields": ["Subject"], "html": ["Body"], "values": { } }"""));
        Assert.Equal(["/template/values/Bad1 wrong-type"], Codes("""{ "fields": ["Subject"], "values": { "Bad1": "x" } }"""));
        Assert.Equal(["/template/values/A wrong-type"], Codes("""{ "fields": ["Subject"], "values": { "A": 5 } }"""));
        Assert.Equal(["/template/values/A/field not-exposed"], Codes("""{ "fields": ["Subject"], "values": { "A": { "field": "Priority" } } }"""));
    }

    [Fact]
    public void A_parameter_is_accepted_in_a_grid_or_options_where_only()
    {
        var crewMember = Stocked.Get("CrewMember")!;
        string[] Codes(string where, bool allowParams) => EntityFilters.Validate(crewMember, JsonNode.Parse(where)!.AsObject(), "/where", Stocked, allowParams).Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes("""{ "CrewId": "param:crewId", "Crew.Code": "param:c", "EmployeeId": { "in": ["param:a", 8], "lte": "param:b" } }""", allowParams: true));
        Assert.Equal(["/where/CrewId not-readable"], Codes("""{ "CrewId": "param:crewId" }""", allowParams: false));   // elsewhere it is an ordinary value
        Assert.Empty(new EntityGridProvider(null!, Stocked).ValidateParameters(JsonNode.Parse("""{ "entity": "CrewMember", "fields": ["IsActive"], "where": { "CrewId": "param:crewId" } }""")!.AsObject()));
        Assert.Empty(new EntityOptionsProvider(null!, Related).ValidateParameters(JsonNode.Parse("""{ "entity": "CrewMember", "value": "CrewMemberId", "label": "EmployeeId", "where": { "CrewId": "param:crewId" } }""")!.AsObject()));
        // a row rule has no page: it refuses a parameter
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<Letter>("LetterId", e => e.Rows(s => s.Where("""{ "Subject": "param:s" }""")).Readable("Subject", "Status")));
        // binding: the same object without a parameter, a copy with the values, null when one is missing
        var plain = JsonNode.Parse("""{ "IsActive": true }""")!.AsObject();
        Assert.Same(plain, EntityFilters.BindParams(plain, _ => null));
        Assert.Equal("""{"CrewId":{"eq":"3"},"EmployeeId":{"in":["4","8"]}}""", EntityFilters.BindParams(JsonNode.Parse("""{ "CrewId": "param:a", "EmployeeId": { "in": ["param:b", "8"] } }""")!.AsObject(), n => n == "a" ? " 3 " : "4")!.ToJsonString());
        Assert.Null(EntityFilters.BindParams(JsonNode.Parse("""{ "CrewId": "param:a", "EmployeeId": "param:b" }""")!.AsObject(), n => n == "a" ? "3" : null));
    }

    [Fact]
    public void An_optional_parameter_binds_when_given_and_drops_only_its_condition_when_missing()
    {
        // SCRUM-1105 (B5): "param:<name>?" binds like a parameter when the request gives it; missing or blank, only the condition that holds it is left out
        var where = JsonNode.Parse("""{ "CrewId": "param:crewId", "EmployeeId": "param:employeeId?", "IsActive": true }""")!.AsObject();
        Assert.Equal("""{"CrewId":{"eq":"3"},"EmployeeId":{"eq":"8"},"IsActive":true}""", EntityFilters.BindParams(where, n => n == "crewId" ? "3" : "8")!.ToJsonString());   // given
        Assert.Equal("""{"CrewId":{"eq":"3"},"IsActive":true}""", EntityFilters.BindParams(where, n => n == "crewId" ? "3" : null)!.ToJsonString());   // missing: dropped
        Assert.Equal("""{"CrewId":{"eq":"3"},"IsActive":true}""", EntityFilters.BindParams(where, n => n == "crewId" ? "3" : "  ")!.ToJsonString());   // blank: dropped
        Assert.Null(EntityFilters.BindParams(where, n => n == "crewId" ? null : "8"));   // the required parameter next to it still fails closed
        // the smallest condition: one operator of an operator object, the whole in-list, and an object left empty
        Assert.Equal("""{"EmployeeId":{"lte":"9"}}""", EntityFilters.BindParams(JsonNode.Parse("""{ "EmployeeId": { "gte": "param:from?", "lte": "9" } }""")!.AsObject(), _ => null)!.ToJsonString());
        Assert.Equal("""{"IsActive":true}""", EntityFilters.BindParams(JsonNode.Parse("""{ "EmployeeId": { "in": ["param:a?", "8"] }, "IsActive": true }""")!.AsObject(), _ => null)!.ToJsonString());
        Assert.Equal("{}", EntityFilters.BindParams(JsonNode.Parse("""{ "EmployeeId": { "gte": "param:from?" } }""")!.AsObject(), _ => null)!.ToJsonString());
        // the name is the text between the prefix and the "?"; "param:?" names nothing
        Assert.Equal(("employeeId", true), EntityFilters.ParamOf(JsonValue.Create("param:employeeId?"))!.Value);
        Assert.Equal(("crewId", false), EntityFilters.ParamOf(JsonValue.Create("param:crewId"))!.Value);
        Assert.False(EntityFilters.IsParamValue(JsonValue.Create("param:?")));
        // allowed where a parameter is (a grid or options where), refused by a row rule
        var crewMember = Stocked.Get("CrewMember")!;
        Assert.Empty(EntityFilters.Validate(crewMember, JsonNode.Parse("""{ "CrewId": "param:crewId", "EmployeeId": "param:employeeId?" }""")!.AsObject(), "/where", Stocked, allowParams: true));
        Assert.Empty(new EntityGridProvider(null!, Stocked).ValidateParameters(JsonNode.Parse("""{ "entity": "CrewMember", "fields": ["IsActive"], "where": { "CrewId": "param:crewId", "EmployeeId": "param:employeeId?" }, "limit": 50 }""")!.AsObject()));
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<Letter>("LetterId", e => e.Rows(s => s.Where("""{ "Subject": "param:s?" }""")).Readable("Subject", "Status")));
    }

    [Fact]
    public void Shipped_equipment_class_filter_and_mrs_import_rows_validate_against_default_catalog()
    {
        var catalog = EntityCatalog.Default();
        var provider = new EntityGridProvider(null!, catalog);

        var equipmentClass = catalog.Get("EquipmentClass")!;
        var criticalityGrant = Assert.Single(equipmentClass.ReadGrants!, g => g.Permission == "CriticalityAssessment.View");
        Assert.Contains("Name", criticalityGrant.Fields);
        Assert.Contains("IsActive", criticalityGrant.Fields);

        foreach (var key in new[] { "equipment-class-filter", "mrs-import-rows" })
        {
            var parameters = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("data-source", key)["parameters"]!.AsObject();   // SCRUM-1313: its own file or its container
            Assert.Empty(provider.ValidateParameters(parameters));
        }
    }
}
