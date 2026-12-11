using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Surface;

/// <summary>The world over the shipped package, built once for the parity tests of every module (about the cost of one shipped-package load).</summary>
public sealed class SurfaceFixture : IAsyncLifetime
{
    internal SurfaceWorld World { get; private set; } = null!;
    private readonly Dictionary<string, JsonObject> _surfaces = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task InitializeAsync() => World = await SurfaceWorld.CreateAsync();

    public Task DisposeAsync()
    {
        World.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>The surface of a module, extracted once per run.</summary>
    internal async Task<JsonObject> SurfaceAsync(string module)
    {
        await _gate.WaitAsync();
        try
        {
            if (!_surfaces.TryGetValue(module, out var surface)) _surfaces[module] = surface = await new SurfaceExtractor(World).ExtractAsync(module);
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
/// SCRUM-1283 (E1 step 0, "nothing lost" as a test): for every module shipped, the surface the real engine resolves today equals its golden with the accepted changes applied
/// (<c>Surface/Goldens/&lt;module&gt;.json</c>, <c>Surface/Accepted/&lt;module&gt;.json</c>). A golden is written only on purpose: <c>PEMS_GOLDEN_RECORD=1</c> (optionally with
/// <c>PEMS_SURFACE_MODULES=survey,km</c> to name the modules) records it and clears the module's accepted changes. See docs/testing/SURFACE_PARITY.md.
/// </summary>
[Collection(SurfaceCollection.Name)]
public sealed class SurfaceParityTests(SurfaceFixture fixture)
{
    internal static readonly string Folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Surface"));

    public static TheoryData<string> Modules() => new(SurfaceWorld.ShippedModules());

    private static bool Recording(string module)
    {
        if (Environment.GetEnvironmentVariable("PEMS_GOLDEN_RECORD") != "1") return false;
        var only = Environment.GetEnvironmentVariable("PEMS_SURFACE_MODULES");
        return string.IsNullOrWhiteSpace(only) || only.Split(',', ';', ' ').Any(m => m.Trim() == module);
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public async Task The_surface_of_the_module_is_its_golden_with_the_accepted_changes(string module)
    {
        var now = await fixture.SurfaceAsync(module);
        var golden = Path.Combine(Folder, "Goldens", module + ".json");
        var accepted = Path.Combine(Folder, "Accepted", module + ".json");
        if (Recording(module))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(golden)!);
            Directory.CreateDirectory(Path.GetDirectoryName(accepted)!);
            File.WriteAllText(golden, SurfaceDiff.Write(now));
            File.WriteAllText(accepted, "[]\n");   // the accepted changes of the module are part of the new golden
        }
        Assert.True(File.Exists(golden), $"The golden of {module} is missing: {golden} (record it with PEMS_GOLDEN_RECORD=1, see docs/testing/SURFACE_PARITY.md)");
        Assert.True(File.Exists(accepted), $"The accepted changes of {module} are missing: {accepted} (an empty list is [])");

        var expected = SurfaceDiff.Apply(JsonNode.Parse(File.ReadAllText(golden))!, SurfaceDiff.ReadAccepted(File.ReadAllText(accepted)), out var stale);
        var differences = SurfaceDiff.Compare(expected, now);
        Assert.True(differences.Count == 0 && stale.Count == 0, SurfaceDiff.Report(module, differences, stale));
    }

    [Fact]
    public void Every_golden_and_accepted_file_belongs_to_a_shipped_module()
    {
        var modules = SurfaceWorld.ShippedModules().ToHashSet(StringComparer.Ordinal);
        foreach (var folder in new[] { "Goldens", "Accepted" })
            foreach (var file in Directory.Exists(Path.Combine(Folder, folder)) ? Directory.GetFiles(Path.Combine(Folder, folder), "*.json") : [])
                Assert.True(modules.Contains(Path.GetFileNameWithoutExtension(file)), $"{folder}/{Path.GetFileName(file)} names no shipped module: delete it with the module");
    }

    [Fact]
    public async Task The_module_rule_of_the_extractor_is_the_module_switch_rule_for_every_shipped_key()
    {
        var kinds = new[] { "page", "form", "action", "data-source", "menu", "workflow", "model", "screen", "permission-set", "record-type", "reference-data", "help-article" };
        var keys = new List<string>();
        foreach (var kind in kinds) keys.AddRange((await fixture.World.Store.ListPublishedAsync(kind)).Select(d => d.Key));
        foreach (var module in SurfaceWorld.ShippedModules().Where(m => m != Slug.AdminModule))
        {
            var rule = new ModuleSwitch(module);
            foreach (var key in keys) Assert.True(rule.IsDisabled(key) == SurfaceExtractor.Member(key, module), $"{module} / {key}");
            foreach (var path in new[] { "/p/" + module + "-x", "/f/" + module + ".x/7", "/a/x-" + module, "/" + module + "/x/new", "/api/" + module + "/x", "/" + module, "/other/" + module })
                Assert.True(rule.IsDisabledPath(path) == SurfaceExtractor.MemberPath(path, module), $"{module} / {path}");
        }
    }

    [Fact]
    public void Every_api_method_of_the_model_controller_has_its_runner()
    {
        var routes = SurfaceExtractor.ApiRoutes();
        Assert.NotEmpty(routes);
        Assert.All(routes, r => Assert.True(SurfaceExtractor.ApiRunners.ContainsKey(r.Method), $"ModelApiController.{r.Method} ({r.Verb} {r.Template}) has no runner in SurfaceExtractor.ApiRunners"));
    }

    [Fact]
    public async Task The_surface_is_the_same_each_time_it_is_read()
    {
        var module = SurfaceWorld.ShippedModules().First(m => m == "survey");
        var first = SurfaceDiff.Write(await fixture.SurfaceAsync(module));
        var again = SurfaceDiff.Write(await new SurfaceExtractor(fixture.World).ExtractAsync(module));
        Assert.Equal(first, again);
        Assert.DoesNotContain("\"contentHash\"", first, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_world_holds_the_roles_and_permissions_the_appliers_write()
    {
        var extractor = new SurfaceExtractor(fixture.World);
        foreach (var module in SurfaceWorld.ShippedModules())
            foreach (var role in (await extractor.RolesOfAsync(module)).Where(r => r != SurfaceExtractor.Nothing))
                Assert.True(fixture.World.Db.Roles.Any(r => r.Name == role)
                    || fixture.World.Problems.Any(p => p.Contains("'" + role + "' does not exist", StringComparison.Ordinal)), $"{module}: the role {role} is neither written nor reported");
        Assert.Contains(fixture.World.Db.Permissions, p => p.Name == "survey.question.read");   // a permission a model derives (ModelPermissions)
    }
}
