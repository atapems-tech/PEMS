using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Surface;

/// <summary>SCRUM-1469: whichever module is switched off, every shipped page and source of the other modules is answered as before, without a problem and without a way into it.</summary>
public sealed partial class SwitchedOffModulesTests
{
    [GeneratedRegex("/[pfad]/[a-z0-9][a-z0-9._-]*")]
    private static partial Regex Address();

    private sealed class Shipped(string? off) : IDefinitionStore
    {
        private PublishedDefinition? Of(PublishedDefinition? d)
        {
            if (d is not { Kind: ModuleSwitch.Kind }) return d;
            var payload = (JsonObject)JsonNode.Parse(d.PayloadJson)!;
            payload.Remove("enabledFrom");
            payload["enabled"] = d.Key != off;
            return d with { PayloadJson = payload.ToJsonString() };
        }

        public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Of(await ShippedFiles.Store.GetPublishedAsync(kind, key, appKey, ct));

        private IReadOnlyList<PublishedDefinition>? _modules;   // asked again and again

        public async Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => kind != ModuleSwitch.Kind ? await ShippedFiles.Store.ListPublishedAsync(kind, appKey, ct)
                : _modules ??= (await ShippedFiles.Store.ListPublishedAsync(kind, appKey, ct)).Select(Of).OfType<PublishedDefinition>().ToList();
    }

    private sealed class Everyone : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    /// <summary>Stands for a provider that reads the database.</summary>
    private sealed class NoRows(string key) : IGridDataProvider
    {
        public string Key => key;
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct) => Task.FromResult<(IReadOnlyList<object>, int)>(([], 0));
    }

    private sealed class NoChoices(string key) : IDataSourceProvider
    {
        public string Key => key;
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct) => Task.FromResult<IReadOnlyList<FieldOption>>([]);
    }

    private static readonly Lazy<IServiceProvider> Ui = new(() => PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider);

    private sealed class World : IDisposable
    {
        private readonly ServiceProvider _services;
        public ModuleSwitch Modules { get; } = new();
        private IDefinitionStore Store { get; }

        public World(string? off, IEnumerable<string> providers)
        {
            Store = new DerivedModelStore(new ModuleSwitchDefinitionStore(new PageDetailsStore(new Shipped(off)), Modules));
            var services = new ServiceCollection().AddSingleton(Store).AddSingleton<IDefinitionAccess>(new Everyone()).AddSingleton<RecordModelRegistry>()
                .AddSingleton(_ => PemsDbContextFactory.CreateInMemory("switched-" + Guid.NewGuid()))   // a setting nobody saved
                .AddScoped<ParameterSettings>().AddScoped<DataSourceExecutor>().AddScoped<FormOptionsHydrator>()
                .AddSingleton<IGridDataProvider>(sp => new RowsPipelineProvider(sp.GetRequiredService<IServiceScopeFactory>()));
            foreach (var key in providers.Where(p => p != RowsPipelineProvider.ProviderKey))
                services.AddSingleton<IGridDataProvider>(new NoRows(key)).AddSingleton<IDataSourceProvider>(new NoChoices(key));
            _services = services.BuildServiceProvider();
        }

        public async Task<DataStatus> SourceAsync(string key) => await _services.GetRequiredService<DataSourceExecutor>().AccessAsync(key, "en", ["R"], "sara");

        public async Task<RenderedPage> PageAsync(PublishedDefinition page)
        {
            var renderer = new PageRenderer(Ui.Value.GetRequiredService<IPemsComponentRenderer>(), Ui.Value.GetRequiredService<ComponentManifestCatalog>(), Store,
                _services.GetRequiredService<DataSourceExecutor>(), access: new Everyone(), optionLists: _services.GetRequiredService<FormOptionsHydrator>(), choices: _services.GetRequiredService<ParameterSettings>());
            var request = new PipelineRequest("page", page.Key, "core", "en", ["R"], "sara", new Dictionary<string, string> { ["id"] = "1" });
            return await renderer.RenderAsync(new ResolvedDefinition(page, JsonNode.Parse(page.PayloadJson)!), request, CultureInfo.GetCultureInfo("en"));
        }

        public void Dispose() => _services.Dispose();
    }

    private static IEnumerable<string> Texts(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Texts(p.Value)),
        JsonArray a => a.SelectMany(Texts),
        _ => SurfaceExtractor.Str(node) is { } text ? [text] : [],
    };

    /// <summary>The other modules whose definitions a page or a source names, by address or by key.</summary>
    private static HashSet<string> Named(PublishedDefinition d, IReadOnlyDictionary<string, string> homes)
        => Texts(JsonNode.Parse(d.PayloadJson)).Select(t => t.Split('?')[0]).Select(t => t.StartsWith('/') ? string.Join('/', t.Split('/').Take(3)) : t)
            .Select(t => homes.GetValueOrDefault(t)).OfType<string>().Where(m => m != d.Module && m != Slug.AdminModule).ToHashSet(StringComparer.Ordinal);

    [Fact]
    public async Task The_pages_and_sources_of_the_other_modules_are_answered_when_a_module_is_switched_off()
    {
        var homes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (kind, prefix) in new[] { ("page", "/p/"), ("form", "/f/"), ("action", "/a/"), ("data-source", "/d/"), ("data-source", ""), ("model", "") })
            foreach (var d in await ShippedFiles.Store.ListPublishedAsync(kind))
                if (d.Module is { } module) homes[prefix + d.Key] = module;
        var pages = (await ShippedFiles.Store.ListPublishedAsync("page")).Select(d => (Definition: d, Names: Named(d, homes))).ToList();
        var stored = await ShippedFiles.Store.ListPublishedAsync("data-source");
        var sources = stored.Select(d => (Definition: d, Names: Named(d, homes))).ToList();
        var providers = stored.Select(d => SurfaceExtractor.Str(JsonNode.Parse(d.PayloadJson)!["provider"])).OfType<string>().Distinct().ToList();

        var faults = new List<string>();
        var asked = 0;
        var before = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        using var whole = new World(null, providers);
        foreach (var off in SurfaceWorld.ShippedModules().Where(m => m != Slug.AdminModule))
        {
            using var world = new World(off, providers);
            foreach (var (source, _) in sources.Where(s => s.Names.Contains(off) && s.Definition.Module != off))
            {
                asked++;
                if (await whole.SourceAsync(source.Key) == DataStatus.Ok && await world.SourceAsync(source.Key) is not DataStatus.Ok and var status)
                    faults.Add($"{off} off: the source {source.Key} is {status}");
            }
            foreach (var (page, _) in pages.Where(p => p.Names.Contains(off) && p.Definition.Module != off))
            {
                asked++;
                if (!before.TryGetValue(page.Key, out var known)) before[page.Key] = known = (await whole.PageAsync(page)).Problems;
                var now = await world.PageAsync(page);
                faults.AddRange(now.Problems.Except(known).Select(p => $"{off} off: the page {page.Key}: {p}"));
                faults.AddRange(Address().Matches(WebUtility.HtmlDecode(now.Html)).Select(m => m.Value).Distinct().Where(world.Modules.IsDisabledPath)
                    .Select(a => $"{off} off: the page {page.Key} still leads to {a}"));
            }
        }
        Assert.True(asked > 100, $"{asked} definitions name another module");
        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }
}
