using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;
using Xunit.Abstractions;

namespace PEMS.Tests.Surface;

/// <summary>The world over the shipped package, built once for the parity tests of every group (about the cost of one shipped-package load).</summary>
public sealed class SurfaceFixture : IAsyncLifetime
{
    internal SurfaceWorld World { get; private set; } = null!;
    internal SurfaceExtractor Extractor { get; private set; } = null!;
    private readonly Dictionary<string, JsonObject> _surfaces = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task InitializeAsync()
    {
        World = await SurfaceWorld.CreateAsync();
        Extractor = new SurfaceExtractor(World);
    }

    public Task DisposeAsync()
    {
        World.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>The surface of a group, extracted once per run.</summary>
    internal async Task<JsonObject> SurfaceAsync(string group)
    {
        await _gate.WaitAsync();
        try
        {
            if (!_surfaces.TryGetValue(group, out var surface)) _surfaces[group] = surface = await Extractor.ExtractAsync(group);
            return surface;
        }
        finally { _gate.Release(); }
    }
}

/// <summary>SCRUM-1283: the parity and proof tests share one world and the surfaces read from it.</summary>
[CollectionDefinition(Name)]
public sealed class SurfaceCollection : ICollectionFixture<SurfaceFixture>
{
    public const string Name = "surface";
}

/// <summary>
/// SCRUM-1283 (E1 step 0, "nothing lost" as a test): for every group of the shipped package (each module, and <c>platform/&lt;segment&gt;</c> for the definitions no module owns), the surface the
/// real engine resolves today equals its golden with the accepted changes applied (<c>Surface/Goldens/&lt;group&gt;.json</c>, <c>Surface/Accepted/&lt;group&gt;.json</c>). A golden is written only
/// on purpose: <c>PEMS_GOLDEN_RECORD=1</c> (optionally with <c>PEMS_SURFACE_MODULES=survey,platform/pc</c> to name the groups) records it, clears the group's accepted changes and fails the run, so
/// a recording never passes as a check. See docs/testing/SURFACE_PARITY.md.
/// </summary>
[Collection(SurfaceCollection.Name)]
public sealed class SurfaceParityTests(SurfaceFixture fixture, ITestOutputHelper output)
{
    internal const string Recorded = "goldens re-recorded; run again without PEMS_GOLDEN_RECORD";
    internal static readonly string Folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Surface"));
    private static readonly string Repository = Path.GetFullPath(Path.Combine(Folder, "..", ".."));

    public static TheoryData<string> Groups() => new(SurfaceExtractor.Groups().Where(g => Batch.TakesGroup(g, SurfaceExtractor.GroupOf)));

    internal static string GoldenOf(string group) => Path.Combine(Folder, "Goldens", group.Replace('/', Path.DirectorySeparatorChar) + ".json");

    internal static string AcceptedOf(string group) => Path.Combine(Folder, "Accepted", group.Replace('/', Path.DirectorySeparatorChar) + ".json");

    private static bool Recording(string group)
    {
        if (Environment.GetEnvironmentVariable("PEMS_GOLDEN_RECORD") != "1") return false;
        var only = Environment.GetEnvironmentVariable("PEMS_SURFACE_MODULES");
        return string.IsNullOrWhiteSpace(only) || only.Split(',', ';', ' ').Any(m => m.Trim() == group);
    }

    [Theory]
    [MemberData(nameof(Groups))]
    public async Task The_surface_of_the_group_is_its_golden_with_the_accepted_changes(string group)
    {
        var now = await fixture.SurfaceAsync(group);
        var golden = GoldenOf(group);
        var accepted = AcceptedOf(group);
        if (Recording(group))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(golden)!);
            Directory.CreateDirectory(Path.GetDirectoryName(accepted)!);
            File.WriteAllText(golden, SurfaceDiff.Write(now));
            File.WriteAllText(accepted, "[]\n");   // the accepted changes of the group are part of the new golden
            Assert.Fail(Recorded);
        }
        Assert.True(File.Exists(golden), $"The golden of {group} is missing: {golden} (record it with PEMS_GOLDEN_RECORD=1, see docs/testing/SURFACE_PARITY.md)");
        Assert.True(File.Exists(accepted), $"The accepted changes of {group} are missing: {accepted} (an empty list is [])");

        var expected = SurfaceDiff.Apply(JsonNode.Parse(File.ReadAllText(golden))!, SurfaceDiff.ReadAccepted(File.ReadAllText(accepted)), out var stale, out var applied);
        foreach (var line in applied) output.WriteLine(group + ": accepted " + line);   // every applied removal and widening, also when the check passes
        var differences = SurfaceDiff.Compare(expected, now);
        Assert.True(differences.Count == 0 && stale.Count == 0, SurfaceDiff.Report(group, differences, stale));
    }

    [Fact]
    public void Every_golden_and_accepted_file_belongs_to_a_group()
    {
        var groups = SurfaceExtractor.Groups().ToHashSet(StringComparer.Ordinal);
        foreach (var folder in new[] { "Goldens", "Accepted" })
        {
            var root = Path.Combine(Folder, folder);
            foreach (var file in Directory.Exists(root) ? Directory.GetFiles(root, "*.json", SearchOption.AllDirectories) : [])
            {
                var group = Path.GetRelativePath(root, file)[..^".json".Length].Replace(Path.DirectorySeparatorChar, '/');
                Assert.True(groups.Contains(group), $"{folder}/{group}.json names no group of the shipped package: delete it with the definitions");
            }
        }
    }

    [Fact]
    public void Every_shipped_definition_and_every_address_is_in_exactly_one_golden()
    {
        if (Environment.GetEnvironmentVariable("PEMS_GOLDEN_RECORD") == "1") return;   // the goldens are being written
        var definitions = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var addresses = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var group in SurfaceExtractor.Groups())
        {
            Assert.True(File.Exists(GoldenOf(group)), $"The golden of {group} is missing");
            var golden = JsonNode.Parse(File.ReadAllText(GoldenOf(group)))!.AsObject();
            foreach (var (kind, keys) in golden["definitions"]?.AsObject() ?? [])
                foreach (var key in keys!.AsArray()) { var id = kind + "/" + (string?)key; if (!definitions.TryGetValue(id, out var l)) definitions[id] = l = []; l.Add(group); }
            foreach (var (address, _) in golden["addresses"]?.AsObject() ?? [])
            { if (!addresses.TryGetValue(address, out var l)) addresses[address] = l = []; l.Add(group); }
        }
        var shipped = SurfaceWorld.ShippedDefinitions().Select(d => d.Kind + "/" + d.Key).ToList();
        Assert.Empty(shipped.Where(d => !definitions.ContainsKey(d)));
        Assert.Empty(definitions.Where(d => d.Value.Count > 1).Select(d => d.Key + " in " + string.Join(", ", d.Value)));
        Assert.Empty(definitions.Keys.Except(shipped));
        Assert.Empty(addresses.Where(a => a.Value.Count > 1).Select(a => a.Key + " in " + string.Join(", ", a.Value)));
        // every page, form, action and data source of the package is an address of its group's golden
        var missing = new List<string>();
        foreach (var (kind, key) in SurfaceWorld.ShippedDefinitions().Where(d => d.Kind is "page" or "form" or "action" or "data-source"))
        {
            var address = (kind switch { "page" => "/p/", "form" => "/f/", "action" => "/a/", _ => "/d/" }) + key;
            if (!addresses.TryGetValue(address, out var where) || where.Single() != SurfaceExtractor.GroupOf(key)) missing.Add(address);
        }
        Assert.True(missing.Count == 0, "Not an address of its group's golden: " + string.Join(", ", missing.Take(40)));
    }

    [Fact]
    public async Task The_group_of_a_module_definition_is_the_module_switch_rule()
    {
        var keys = new List<string>();
        foreach (var kind in SurfaceWorld.ShippedDefinitions().Select(d => d.Kind).Distinct()) keys.AddRange((await fixture.World.Store.ListPublishedAsync(kind)).Select(d => d.Key));
        foreach (var module in SurfaceWorld.ShippedModules().Where(m => m != Slug.AdminModule))
        {
            var rule = new ModuleSwitch(module);
            foreach (var key in keys) Assert.True(rule.IsDisabled(key) == (SurfaceExtractor.GroupOf(key) == module), $"{module} / {key}");
            foreach (var path in new[] { "/p/" + module + "-x", "/f/" + module + ".x/7", "/a/x-" + module, "/" + module + "/x/new", "/api/" + module + "/x", "/" + module, "/other/" + module })
                Assert.True(rule.IsDisabledPath(path) == (SurfaceExtractor.GroupOfPath(path) == module), $"{module} / {path}");
        }
    }

    [Fact]
    public void Every_api_method_of_the_model_controller_runs_what_the_controller_names()
    {
        var routes = SurfaceExtractor.ApiRoutes();
        Assert.NotEmpty(routes);
        Assert.All(routes, r => Assert.True(ModelApiController.Runners.ContainsKey(r.Method), $"ModelApiController.{r.Method} ({r.Verb} {r.Template}) has no runner in ModelApiController.Runners"));
        Assert.Equal("/a/survey.question.save", ModelApiController.Runs(nameof(ModelApiController.Create), "survey.question"));
    }

    [Fact]
    public async Task The_surface_is_the_same_each_time_it_is_read()
    {
        var again = new SurfaceExtractor(fixture.World);
        foreach (var module in new[] { "tasks", "survey" })   // one reading of a module says it; the goldens say it for the others in every run
        {
            var first = SurfaceDiff.Write(await fixture.SurfaceAsync(module));
            Assert.Equal(first, SurfaceDiff.Write(await again.ExtractAsync(module)));
            Assert.DoesNotContain("\"contentHash\"", first, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task The_world_knows_every_role_the_system_knows_after_seeding()
    {
        var known = await fixture.Extractor.KnownRolesAsync();
        Assert.Equal(known.Count, known.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains(PEMS.Persistence.Identity.SystemRoles.SystemAdmin, known);
        Assert.Contains(SurfaceExtractor.Nothing, known);
        foreach (var role in fixture.World.Db.Roles.Select(r => r.Name!).ToList()) Assert.Contains(known, k => string.Equals(k, role, StringComparison.OrdinalIgnoreCase));
        foreach (var handler in fixture.World.Handlers.Values)
            foreach (var role in handler.AllowedRoles ?? []) Assert.Contains(known, k => string.Equals(k, role, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(fixture.World.Db.Permissions, p => p.Name == "survey.question.read");   // a permission a model derives (ModelPermissions)
        output.WriteLine($"{known.Count} roles: {string.Join(", ", known)}");
    }

    /// <summary>
    /// SQL Server compares role and permission names without case; the world's in-memory database compares them exactly. The two answer alike while every name has one spelling, so a
    /// second spelling of a name (a seeder writing <c>viewer</c> beside <c>Viewer</c>) fails here instead of giving the world another answer than the product.
    /// </summary>
    [Fact]
    public async Task Every_role_and_permission_name_has_one_spelling_so_the_world_answers_as_sql_server()
    {
        var db = fixture.World.Db;
        static List<string> Twice(IEnumerable<string?> names) => names.OfType<string>().Select(n => n.Trim()).Distinct(StringComparer.Ordinal)
            .GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => string.Join(" / ", g.Order(StringComparer.Ordinal))).ToList();
        var roles = Twice(await fixture.Extractor.RoleSpellingsAsync());
        Assert.True(roles.Count == 0, "Role names spelled two ways: " + string.Join("; ", roles));
        // a right is compared with a right and a resource with a resource, never one with the other: Supply.Tender is a right, supply.tender a resource
        var permissions = Twice(db.Permissions.Select(p => p.ResourceName + "." + p.ActionName).ToList().Concat(db.Permissions.Select(p => p.Name).ToList()))
            .Concat(Twice(db.Permissions.Select(p => p.ResourceName).ToList())).ToList();
        Assert.True(permissions.Count == 0, "Permission names spelled two ways: " + string.Join("; ", permissions));
        // and the extractor's own comparisons are without case: a role is known once whatever its spelling
        var known = await fixture.Extractor.KnownRolesAsync();
        Assert.Equal(known.Count, known.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void The_world_runs_the_start_up_of_program_that_needs_no_sql_server()
    {
        // what cannot run here is named with its reason (docs/testing/SURFACE_PARITY.md); a step that fails in memory is a new entry and fails this test
        var expected = SurfaceWorld.Startup.Where(s => s.NotRun is not null).Select(s => s.Name + ": " + s.NotRun).ToList();
        foreach (var line in fixture.World.Skipped) output.WriteLine("not run: " + line);
        Assert.Equal(expected, fixture.World.Skipped);
        // every seeder of the install that writes roles, permissions or grants is a step of the world
        var install = File.ReadAllText(Path.Combine(Repository, "PEMS.Web", "Definitions", "InstallParts.cs"));
        var named = SurfaceWorld.Startup.Select(s => s.Name.Split('.')[0]).ToHashSet(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(install, @"\b(\w+Seeder)\.\w+Async"))
        {
            var seeder = m.Groups[1].Value;
            var source = Directory.GetFiles(Path.Combine(Repository, "PEMS.Persistence"), seeder + ".cs", SearchOption.AllDirectories).FirstOrDefault();
            if (source is null) continue;
            if (!Regex.IsMatch(File.ReadAllText(source), @"\b(Roles|Permissions|RolePermissionGrants|RoleAssignments|DefinitionGrants)\.Add")) continue;
            Assert.True(named.Contains(seeder), $"the install runs {seeder}, which writes roles or grants, and the surface world does not: add it to SurfaceWorld.Startup");
        }
    }

    /// <summary>
    /// The handlers and providers that decide access in their run and whose decision is not a gate the surface asks: each depends on the row or instance it is asked about, which a surface
    /// without rows cannot know (listed in the PR and in docs/testing/SURFACE_PARITY.md).
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> RowDependent = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ChangeSetAction"] = "the owner of the change set or Definitions.Approve",
        ["ChangeSetsGridProvider"] = "Definitions.Approve only marks the rows the user may act on",
        ["RecordBulkAction"] = "each row runs the chosen action with that action's own gate; the read here only labels the failed rows",
        ["UserRowProvider"] = "reports the reader's own permissions as columns; it decides no access",
        ["DefinitionSodGridProvider"] = "reports the grants of each role; it decides no access",
        ["RoleOptionsProvider"] = "keeps the role names that hold a permission as options; it decides nothing about the caller",
    };

    [Fact]
    public void Every_handler_and_provider_that_decides_access_in_its_run_has_an_access_gate()
    {
        var declaration = new Regex(@"^(?:public |internal )?(?:sealed |abstract )*(?:partial )?class (\w+)(?:<[^>]*>)?(?:\([^)]*\))?\s*:\s*([^{;]+)", RegexOptions.Multiline);   // the bases may run over lines
        var decides = new Regex(@"RecordAccess\.|UnauthorizedAccessException|CanWriteAsync|CanReadAsync|CanOpenAsync|HasPermissionAsync");
        var classes = new Dictionary<string, (string Bases, string Body)>(StringComparer.Ordinal);
        var obj = Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar;
        foreach (var file in Directory.GetFiles(Path.Combine(Repository, "PEMS.Web"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(obj, StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);
            var found = declaration.Matches(text);
            for (var i = 0; i < found.Count; i++)
                classes[found[i].Groups[1].Value] = (found[i].Groups[2].Value, text[found[i].Index..(i + 1 < found.Count ? found[i + 1].Index : text.Length)]);
        }
        IEnumerable<string> Bases(string name) => classes.TryGetValue(name, out var c) ? c.Bases.Split(',').Select(b => b.Trim().Split('(', '<')[0].Trim()) : [];
        bool Has(string name, Regex what, int depth = 0) => depth < 8 && classes.TryGetValue(name, out var c) && (what.IsMatch(c.Bases) || Bases(name).Any(b => Has(b, what, depth + 1)));
        var runs = new Regex(@"\b(IActionHandler|IGridDataProvider|IDataSourceProvider)\b");
        var gate = new Regex(@"\bIAccessGate<");
        var missing = classes.Where(c => Has(c.Key, runs) && decides.IsMatch(c.Value.Body) && !Has(c.Key, gate) && !RowDependent.ContainsKey(c.Key)).Select(c => c.Key).Order().ToList();
        Assert.True(missing.Count == 0, "These decide access in their run and have no IAccessGate the surface can ask (move the decision into one gate method the run calls): " + string.Join(", ", missing));
    }

    /// <summary>A known role that may read <paramref name="read"/> and not <paramref name="write"/>, by the product's access.</summary>
    private async Task<string?> RoleThatReadsOnlyAsync(string read, string write)
    {
        foreach (var role in (await fixture.Extractor.KnownRolesAsync()).Where(r => r != SurfaceExtractor.Nothing))
            if (await fixture.World.Access.CanOpenAsync(read, [role]) && !await fixture.World.Access.CanOpenAsync(write, [role])) return role;
        return null;
    }

    [Fact]
    public async Task The_run_and_the_surface_ask_the_same_gate_of_a_record_action_and_a_record_grid()
    {
        const string Create = "corp-strategy-action-cost-create", Grid = "corp-strategy-action-cost-grid";
        var reader = await RoleThatReadsOnlyAsync("CorpStrategy.View", "CorpStrategy.UnitEdit");
        Assert.NotNull(reader);
        var actions = fixture.World.Actions();
        var invocation = new ActionInvocation(new Dictionary<string, string?>(StringComparer.Ordinal) { ["action"] = "1", ["cost-type"] = "1", ["amount"] = "1" }, "en", [reader!], SurfaceWorld.Probe);
        // the run refuses in the handler's gate (before any row is written) and the surface's question gets the same answer from the same method
        var run = await actions.RunAsync(Create, invocation);
        Assert.Equal(ActionStatus.Refused, run.Status);
        Assert.Equal("You may not do this.", run.Outcome?.FormError?.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
        Assert.Equal(ActionAccess.Denied, await actions.AccessAsync(Create, invocation));
        Assert.Equal(ActionAccess.Allowed, await actions.AccessAsync(Create, invocation with { Roles = [PEMS.Persistence.Identity.SystemRoles.SystemAdmin] }));
        // the grid: a role without the read permission is refused by the run and by the surface's question
        var data = fixture.World.Data();
        Assert.Equal(DataStatus.Forbidden, (await data.QueryAsync(Grid, [], "en", [], SurfaceWorld.Probe)).Status);
        Assert.Equal(DataStatus.Forbidden, await data.AccessAsync(Grid, "en", [], SurfaceWorld.Probe));
        Assert.Equal(DataStatus.Ok, await data.AccessAsync(Grid, "en", [reader!], SurfaceWorld.Probe));
    }

    /// <summary>A snapshot also freezes a list that is refused to everybody, so this is asked apart. Only what nobody holds on purpose may stand here.</summary>
    [Fact]
    public void Every_address_of_the_system_opens_for_somebody()
    {
        string[] onPurpose = ["/a/execution-gate-emergency-override", "/d/permit-gate-override"];   // no installation grants the emergency override
        var there = new HashSet<string>(StringComparer.Ordinal); var opens = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Folder, "Goldens"), "*.json", SearchOption.AllDirectories))
        {
            var golden = JsonNode.Parse(File.ReadAllText(file))!;
            there.UnionWith((golden["addresses"] as JsonObject ?? []).Where(a => a.Value?["found"] is null && (string?)a.Value?["kind"] is "page" or "form" or "action" or "data-source")
                .Select(a => a.Key));
            opens.UnionWith((golden["roles"] as JsonObject ?? []).SelectMany(r => r.Value?["may"] as JsonObject ?? []).Select(m => m.Key));
        }
        Assert.NotEmpty(opens);
        Assert.Equal(onPurpose, there.Except(opens).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Corp_strategy_action_cost_reads_with_view_writes_with_unit_edit_and_deletes_with_edit()
    {
        var surface = await fixture.SurfaceAsync("corp-strategy");
        var roles = surface["roles"]!.AsObject();
        bool May(string role, string address) => roles[role]?["may"]?[address] is not null;
        foreach (var (role, _) in roles)
        {
            if (role == SurfaceExtractor.Nothing) continue;
            var view = await fixture.World.Access.CanOpenAsync("CorpStrategy.View", [role]);
            var unitEdit = await fixture.World.Access.CanOpenAsync("CorpStrategy.UnitEdit", [role]);
            var edit = await fixture.World.Access.CanOpenAsync("CorpStrategy.Edit", [role]);
            Assert.True(May(role, "/d/corp-strategy-action-cost-grid") == view, $"{role}: read is CorpStrategy.View");
            Assert.True(May(role, "/a/corp-strategy-action-cost-create") == (view && unitEdit), $"{role}: create is CorpStrategy.UnitEdit");
            Assert.True(May(role, "/a/corp-strategy-action-cost-update") == (view && unitEdit), $"{role}: edit is CorpStrategy.UnitEdit");
            if (surface["addresses"]!["/a/corp-strategy-action-cost-delete"] is not null)
                Assert.True(May(role, "/a/corp-strategy-action-cost-delete") == (view && edit), $"{role}: delete is CorpStrategy.Edit");
        }
        // the roles differ: some read only, some also write
        Assert.Contains(roles, r => May(r.Key, "/d/corp-strategy-action-cost-grid") && !May(r.Key, "/a/corp-strategy-action-cost-create"));
        Assert.Contains(roles, r => May(r.Key, "/a/corp-strategy-action-cost-create"));
        Assert.DoesNotContain(roles, r => r.Key == SurfaceExtractor.Nothing && May(r.Key, "/d/corp-strategy-action-cost-grid"));
    }
}
