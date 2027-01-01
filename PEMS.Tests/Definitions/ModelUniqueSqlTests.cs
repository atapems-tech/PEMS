using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1284 (E1-A1 of SCRUM-1250), heavy: a model's unique field and unique rules refuse a duplicate through the record engine's write path (record.create, record.update, record.createFrom) on
/// SQL Server. Each test makes its own throwaway module schema. Run after R17 (the runner leaves SQL classes out of the light tiers).
/// </summary>
public sealed class ModelUniqueSqlTests
{
    private const string Ticket = """
        { "titleField": "code",
          "fields": [
            { "slug": "category", "type": "choice", "title": { "fa": "دسته", "en": "Category" },
              "choices": [ { "slug": "hardware", "title": { "fa": "سخت‌افزار", "en": "Hardware" } }, { "slug": "software", "title": { "fa": "نرم‌افزار", "en": "Software" } } ] },
            { "slug": "code", "type": "text", "maxLength": 30, "unique": true, "title": { "fa": "کد", "en": "Code" } },
            { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } } ],
          "unique": [ { "fields": [ "category", "name" ], "ignoreEmpty": true,
                        "message": { "fa": "این نام در این دسته هست.", "en": "This name already exists in this category." } } ] }
        """;

    private const string Template = """
        { "fields": [
            { "slug": "code", "type": "text", "maxLength": 30, "title": { "fa": "کد", "en": "Code" } },
            { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } } ] }
        """;

    private static readonly JsonObject Map = new() { ["category"] = "category", ["code"] = "code", ["name"] = "name" };

    private static Dictionary<string, string?> Values(string? category, string? code, string? name) => new(StringComparer.Ordinal) { ["category"] = category, ["code"] = code, ["name"] = name };

    [Fact]
    public async Task A_second_row_with_the_same_code_is_refused_on_its_form_field()
    {
        await using var h = await ModelSqlHarness.StartAsync(("ticket", Ticket));
        Assert.True((await h.CreateAsync("ticket", Map, Values("hardware", "AB ", "Printer"))).Ok);
        var second = await h.CreateAsync("ticket", Map, Values("software", "ab", "Mail"));
        Assert.False(second.Ok);
        var error = Assert.Single(second.FieldErrors!);
        Assert.Equal("code", error.Key);
        Assert.Equal(("This already exists.", "این مورد از قبل وجود دارد."), (error.Value.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")), error.Value.Resolve(System.Globalization.CultureInfo.GetCultureInfo("fa"))));
        Assert.Single(await h.ColumnAsync("ticket", "code"));
    }

    [Fact]
    public async Task Of_many_who_save_the_same_code_at_once_one_succeeds()
    {
        await using var h = await ModelSqlHarness.StartAsync(("ticket", Ticket));
        var all = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() => h.CreateAsync("ticket", Map, Values("hardware", i % 2 == 0 ? "A1" : " a1", "Printer " + i)))));
        Assert.Single(all, o => o.Ok);
        Assert.Single(await h.ColumnAsync("ticket", "code"));
    }

    [Fact]
    public async Task The_same_name_under_another_category_is_allowed()
    {
        await using var h = await ModelSqlHarness.StartAsync(("ticket", Ticket));
        Assert.True((await h.CreateAsync("ticket", Map, Values("hardware", "A1", "Printer"))).Ok);
        Assert.True((await h.CreateAsync("ticket", Map, Values("software", "A2", "Printer"))).Ok);
        var same = await h.CreateAsync("ticket", Map, Values("hardware", "A3", " printer"));
        Assert.False(same.Ok);
        Assert.Equal("This name already exists in this category.", Assert.Single(same.FieldErrors!).Value.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public async Task Saving_a_row_again_keeps_its_own_code()
    {
        await using var h = await ModelSqlHarness.StartAsync(("ticket", Ticket));
        var created = await h.CreateAsync("ticket", Map, Values("hardware", "A1", "Printer"));
        var id = created.Returned!["id"];
        var again = await h.UpdateAsync("ticket", Map, new Dictionary<string, string?>(Values("hardware", "a1", "Printer"), StringComparer.Ordinal) { ["id"] = id });
        Assert.True(again.Ok);
        Assert.True((await h.CreateAsync("ticket", Map, Values("software", "B1", "Mail"))).Ok);
        var clash = await h.UpdateAsync("ticket", Map, new Dictionary<string, string?>(Values("hardware", "b1", "Printer"), StringComparer.Ordinal) { ["id"] = id });
        Assert.False(clash.Ok);
    }

    [Fact]
    public async Task A_code_another_row_has_in_its_list_is_refused_and_a_value_with_the_separator_is_compared_as_a_whole()
    {
        await using var h = await ModelSqlHarness.StartAsync(("ticket", """
            { "fields": [
                { "slug": "code", "type": "text", "maxLength": 30, "title": { "fa": "کد", "en": "Code" } },
                { "slug": "name", "type": "text", "maxLength": 200, "normalize": [ { "list": "," } ], "title": { "fa": "نام‌های دیگر", "en": "Other names" } } ],
              "unique": [ { "fields": [ "code" ], "separator": ",", "against": [ "code", "name" ], "whenChanged": true } ] }
            """));
        var map = new JsonObject { ["code"] = "code", ["name"] = "name" };
        Dictionary<string, string?> Of(string code, string? name) => new(StringComparer.Ordinal) { ["code"] = code, ["name"] = name };
        Assert.True((await h.CreateAsync("ticket", map, Of("ME", "Mech, Pipe work"))).Ok);
        Assert.False((await h.CreateAsync("ticket", map, Of("mech", null))).Ok);
        Assert.False((await h.CreateAsync("ticket", map, Of(" me ", null))).Ok);
        Assert.True((await h.CreateAsync("ticket", map, Of("Pipe", null))).Ok);          // a part of an entry is not the entry
        Assert.True((await h.CreateAsync("ticket", map, Of("Mech, Civil", null))).Ok);   // a code is no list, whatever stands in it
    }

    [Fact]
    public async Task Empty_values_are_not_compared()
    {
        await using var h = await ModelSqlHarness.StartAsync(("ticket", Ticket));
        Assert.True((await h.CreateAsync("ticket", Map, Values("hardware", null, null))).Ok);
        Assert.True((await h.CreateAsync("ticket", Map, Values("hardware", null, null))).Ok);   // an empty code and an empty name are never a duplicate
        Assert.Equal(2, (await h.ColumnAsync("ticket", "id")).Count);
    }

    [Fact]
    public async Task A_rule_that_counts_when_changed_lets_an_old_duplicate_be_saved_and_refuses_a_new_one()
    {
        await using var h = await ModelSqlHarness.StartAsync(("ticket", Ticket.Replace("\"ignoreEmpty\": true,", "\"ignoreEmpty\": true, \"whenChanged\": true,",
            StringComparison.Ordinal)));
        var first = await h.CreateAsync("ticket", Map, Values("hardware", "A1", "Printer"));
        Assert.True((await h.CreateAsync("ticket", Map, Values("hardware", "A2", "Scanner"))).Ok);
        Assert.True((await h.CreateAsync("ticket", Map, Values("hardware", "A3", "Plotter"))).Ok);
        using (var scope = h.Scopes.CreateScope())   // the second row became a duplicate before the rule was there
            await scope.ServiceProvider.GetRequiredService<PEMSDbContext>().Database.ExecuteSqlRawAsync(
                $"UPDATE {ModelSql.Table(h.Module, "ticket")} SET {ModelSql.Name("name")} = N'Printer' WHERE {ModelSql.Name("code")} = N'A2';");
        Dictionary<string, string?> Of(string code, string name) => new(Values("hardware", code, name), StringComparer.Ordinal) { ["id"] = first.Returned!["id"] };
        Assert.True((await h.UpdateAsync("ticket", Map, Of("A9", "Printer"))).Ok);    // its name is as before
        Assert.False((await h.UpdateAsync("ticket", Map, Of("A9", "Plotter"))).Ok);   // a changed name may not repeat another
        Assert.False((await h.CreateAsync("ticket", Map, Values("hardware", "A4", "Printer"))).Ok);
    }

    [Fact]
    public async Task A_rule_of_its_own_rows_lets_a_row_beside_them_repeat_the_values()
    {
        await using var h = await ModelSqlHarness.StartAsync(("ticket", """
            { "fields": [
                { "slug": "category", "type": "text", "maxLength": 30, "title": { "fa": "دسته", "en": "Category" } },
                { "slug": "code", "type": "text", "maxLength": 30, "title": { "fa": "کد", "en": "Code" } },
                { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } } ],
              "unique": [ { "fields": [ "category" ], "where": { "is-active": true, "name": { "in": ["main", "first"] } }, "own": true, "whenChanged": true } ] }
            """));
        Assert.True((await h.CreateAsync("ticket", Map, Values("a", "1", "main"))).Ok);
        var side = await h.CreateAsync("ticket", Map, Values("a", "2", "side"));
        Assert.True(side.Ok);   // it is no main one
        Assert.False((await h.CreateAsync("ticket", Map, Values("a", "3", "first"))).Ok);
        Dictionary<string, string?> Of(string name) => new(Values("a", "2", name), StringComparer.Ordinal) { ["id"] = side.Returned!["id"] };
        Assert.True((await h.UpdateAsync("ticket", Map, Of("aside"))).Ok);
        Assert.False((await h.UpdateAsync("ticket", Map, Of("main"))).Ok);   // it becomes one, though its category stays
    }

    [Theory]
    [InlineData("""{ "name": "a", "code": { "in": ["1"] }, "category": { "not": null } }""", true)]
    [InlineData("""{ "code": { "gt": 1 } }""", false)]
    [InlineData("{ }", false)]
    public void A_rule_of_its_own_rows_has_a_where_a_row_answers_itself(string where, bool ok)
        => Assert.Equal(ok, !new ModelDefinitionKind().Validate(Ticket.Replace("\"ignoreEmpty\": true,", $"\"own\": true, \"where\": {where},", StringComparison.Ordinal), new DefinitionLimits())
            .Any(e => e.Pointer == "/unique/0/own"));

    [Fact]
    public async Task A_row_is_not_switched_on_again_beside_an_active_one_of_the_same_name()
    {
        await using var h = await ModelSqlHarness.StartAsync(("ticket", Ticket.Replace("\"ignoreEmpty\": true,", "\"where\": { \"is-active\": true }, \"set\": \"form\",", StringComparison.Ordinal)));
        async Task<ActionOutcome> Switch(string? id) => await h.RunAsync(new RecordToggleAction(h.Scopes), new JsonObject { ["model"] = h.Key("ticket"), ["rules"] = "form" },
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["id"] = id });
        var first = (await h.CreateAsync("ticket", Map, Values("hardware", "A1", "Printer"))).Returned!["id"];
        Assert.True((await Switch(first)).Ok);
        var second = (await h.CreateAsync("ticket", Map, Values("hardware", "A2", "Printer"))).Returned!["id"];
        Assert.False((await Switch(first)).Ok);
        Assert.True((await Switch(second)).Ok);
        Assert.True((await Switch(first)).Ok);
    }

    [Fact]
    public async Task CreateFrom_checks_unique_per_row()
    {
        await using var h = await ModelSqlHarness.StartAsync(("ticket", Ticket), ("template", Template));
        Assert.True((await h.CreateAsync("template", new JsonObject { ["code"] = "code", ["name"] = "name" }, new Dictionary<string, string?>(StringComparer.Ordinal) { ["code"] = "T1", ["name"] = "One" })).Ok);
        Assert.True((await h.CreateAsync("template", new JsonObject { ["code"] = "code", ["name"] = "name" }, new Dictionary<string, string?>(StringComparer.Ordinal) { ["code"] = "t1 ", ["name"] = "Two" })).Ok);
        var copy = await h.RunAsync(new RecordCreateFromAction(h.Scopes), new JsonObject
        {
            ["model"] = h.Key("ticket"), ["map"] = new JsonObject { ["code"] = "code", ["name"] = "name" },
            ["source"] = new JsonObject { ["model"] = h.Key("template") },
        }, new Dictionary<string, string?>(StringComparer.Ordinal));
        Assert.False(copy.Ok);   // the second template row has the first one's code
        Assert.Empty(await h.ColumnAsync("ticket", "id"));   // nothing of the copy is kept
    }
}

/// <summary>
/// SCRUM-1284: a throwaway module on the regression database for the heavy model tests: its schema and model tables, a definition store that publishes the models (and workflows) given, and every
/// definition open to the test user.
/// </summary>
internal sealed class ModelSqlHarness : IAsyncDisposable
{
    private readonly List<PublishedDefinition> _definitions = [];
    private readonly List<string> _tables = [];
    private readonly ServiceProvider _provider;

    public string Module { get; } = "qa" + Guid.NewGuid().ToString("N")[..12];
    public IServiceScopeFactory Scopes => _provider.GetRequiredService<IServiceScopeFactory>();

    private sealed class Store(List<PublishedDefinition> definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }

    private sealed class Access : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    /// <summary>What the definitions of a test told its users.</summary>
    public LetterTestNotifications Told { get; } = new();

    private ModelSqlHarness(Func<PEMSDbContext> context)
        => _provider = new ServiceCollection()
            .AddScoped(_ => context())
            .AddSingleton<IDefinitionStore>(new Store(_definitions))
            .AddSingleton<IDefinitionAccess>(new Access())
            .AddScoped<RecordModelRegistry>()
            .AddSingleton<PEMS.Application.Interfaces.INumberingService>(new PEMS.Tests.TestSupport.FakeNumberingService())   // the platform counters of {counter:..} patterns
            .AddScoped<PEMS.Application.Interfaces.IRichTextSanitizerService, PEMS.Persistence.Services.RichTextSanitizerService>()   // SCRUM-1302 (A13): rich-text fields
            .AddSingleton<PEMS.Application.Interfaces.INotificationService>(Told)
            .AddScoped(sp => new DataSourceExecutor(sp.GetRequiredService<IDefinitionStore>(), sp.GetRequiredService<IDefinitionAccess>(), [new RecordGridProvider(sp.GetRequiredService<IServiceScopeFactory>())]))
            .BuildServiceProvider();

    public string Key(string model) => Slug.Address(Module, model);

    public static Task<ModelSqlHarness> StartAsync(params (string Slug, string Payload)[] models) => StartAsync(PemsDbContextFactory.CreateSqlServerOrThrow, models);

    /// <summary>The same on a database of the test's own, for a test that needs more of it than the tables of its models.</summary>
    public static async Task<ModelSqlHarness> StartAsync(Func<PEMSDbContext> context, params (string Slug, string Payload)[] models)
    {
        var h = new ModelSqlHarness(context);
        using var scope = h.Scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        await db.Database.ExecuteSqlRawAsync(ModelSql.EnsureSchema(h.Module));
        foreach (var (slug, template) in models)
        {
            var payload = h.Own(template);
            h._definitions.Add(new PublishedDefinition(SlugKinds.Model, h.Key(slug), "core", 1, payload, "h-" + slug, """{ "fa": "آزمون", "en": "Test" }"""));
            await db.Database.ExecuteSqlRawAsync(ModelSql.CreateTable(ModelTable.Parse(h.Module, slug, JsonNode.Parse(payload)!.AsObject())));
            h._tables.Add(ModelSql.Table(h.Module, slug));
        }
        return h;
    }

    /// <summary>A payload with <c>@module</c> (a lookup target, an effect's model) made the throwaway module.</summary>
    public string Own(string payload) => payload.Replace("@module", Module, StringComparison.Ordinal);

    /// <summary>Publishes the redesign workflow of a model (key <c>m.x</c>).</summary>
    public void Workflow(string model, string payload) => _definitions.Add(new PublishedDefinition(SlugKinds.Flow, Key(model), "core", 1, Own(payload), "w-" + model));

    /// <summary>Publishes a model over a table of the platform.</summary>
    public void Adopted(string model, string payload)
    {
        using var scope = Scopes.CreateScope();
        Assert.Empty(ModelAdoptions.Register(ModelRecords.Parse(Module, model, payload), scope.ServiceProvider.GetRequiredService<PEMSDbContext>().Model));
        _definitions.Add(new PublishedDefinition(SlugKinds.Model, Key(model), "core", 1, payload, "h-" + model, """{ "fa": "آزمون", "en": "Test" }"""));
    }

    /// <summary>Publishes a value list whose rows are those of a model.</summary>
    public void List(string key, string model) => _definitions.Add(new PublishedDefinition("reference-data", key, "core", 1,
        new JsonObject { ["list"] = key, ["model"] = Key(model), ["keyField"] = "code", ["rows"] = new JsonArray() }.ToJsonString(), "r-" + key));

    /// <summary>Publishes the grid of a model (key <c>m.x</c>) with these fields.</summary>
    public void Grid(string model, params string[] fields) => _definitions.Add(new PublishedDefinition("data-source", Key(model), "core", 1,
        new JsonObject { ["provider"] = "record", ["parameters"] = new JsonObject { ["model"] = Key(model), ["fields"] = new JsonArray([.. fields.Select(f => (JsonNode)f)]) } }.ToJsonString(), "g-" + model));

    /// <summary>Publishes a data source under a key of its own.</summary>
    public void Source(string key, string payload) => _definitions.Add(new PublishedDefinition("data-source", key, "core", 1, Own(payload), "s-" + key));

    /// <summary>A user of this test, gone with it.</summary>
    public async Task<ApplicationUser> UserAsync(string name, bool active = true)
    {
        using var scope = Scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var user = new ApplicationUser { UserName = Module + name, NormalizedUserName = (Module + name).ToUpperInvariant(), FullName = name, IsActive = active };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    public Task<ActionOutcome> RunAsync(IActionHandler handler, JsonObject parameters, IReadOnlyDictionary<string, string?> values, string userName = "tester")
        => handler.ExecuteAsync(new ActionInvocation(values, "en", ["Tester"], userName, parameters), CancellationToken.None);

    /// <summary>A new row with these values, and its id.</summary>
    public async Task<string> AddAsync(string model, params (string Field, string? Value)[] values)
    {
        var made = await CreateAsync(model, new JsonObject(values.Select(v => KeyValuePair.Create(v.Field, (JsonNode?)v.Field))), values.ToDictionary(v => v.Field, v => v.Value));
        Assert.True(made.Ok);
        return made.Returned!["id"]!;
    }

    public Task<ActionOutcome> CreateAsync(string model, JsonObject map, IReadOnlyDictionary<string, string?> values)
        => RunAsync(new RecordCreateAction(Scopes), new JsonObject { ["model"] = Key(model), ["map"] = map.DeepClone() }, values);

    public Task<ActionOutcome> UpdateAsync(string model, JsonObject map, IReadOnlyDictionary<string, string?> values)
        => RunAsync(new RecordUpdateAction(Scopes), new JsonObject { ["model"] = Key(model), ["map"] = map.DeepClone() }, values);

    /// <summary>The values of one column of a model table, in the order of the rows.</summary>
    public async Task<IReadOnlyList<string?>> ColumnAsync(string model, string field)
    {
        using var scope = Scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        await db.Database.OpenConnectionAsync();
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"SELECT CAST({ModelSql.Name(field)} AS nvarchar(400)) FROM {ModelSql.Table(Module, model)} ORDER BY [id];";
        var values = new List<string?>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) values.Add(reader.IsDBNull(0) ? null : reader.GetString(0));
        return values;
    }

    public async ValueTask DisposeAsync()
    {
        using (var scope = Scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
            await db.Users.Where(u => u.UserName!.StartsWith(Module)).ExecuteDeleteAsync();
            foreach (var table in _tables) await db.Database.ExecuteSqlRawAsync($"DROP TABLE IF EXISTS {table};");
            await db.Database.ExecuteSqlRawAsync($"IF SCHEMA_ID(N'{Module}') IS NOT NULL EXEC(N'DROP SCHEMA {ModelSql.Name(Module)}');");
        }
        await _provider.DisposeAsync();
    }
}
