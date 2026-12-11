using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Services;
using PEMS.Tests.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Surface;

/// <summary>
/// SCRUM-1283 (E1 step 0): the product's runtime, built without SQL Server and without a web host, over the shipped definitions. Every piece is the product's own class, composed as
/// Program.cs composes it: the file store of the shipped package (the database owner serves the same rows, DefinitionCutoverTests), the routed store, the module switch, the derived
/// data sources, the derived model store with the text resources; the permission and role tables of an in-memory database filled by the product's appliers (ModelPermissions, then
/// PermissionSetApplier, as ModuleDataAppliers runs them); the sidebar filled by SidebarMenuSync; the pipeline, the page renderer, the action and data executors and the form options
/// hydrator with the product's access service. <paramref name="patch"/> replaces or removes shipped definitions before anything reads them (the proof that the parity test catches a loss).
/// What is not real here: the handlers and providers do not run (no rows are read or written; the decision before them is the executor's own), and the component markup is rendered but not read.
/// </summary>
internal sealed class SurfaceWorld : IDisposable
{
    public const string AppKey = "core";
    public const string Culture = "fa";
    public const string Probe = "surface";

    private readonly FileDefinitionStore _files;
    private readonly IServiceProvider _ui;
    public IDefinitionStore Store { get; }
    public ModuleSwitch Modules { get; }
    public PEMSDbContext Db { get; }
    public IServiceProvider Services { get; }
    public IDefinitionAccess Access { get; }
    public IDefinitionAccess Open { get; } = new AllowAll();
    public IReadOnlyDictionary<string, IActionHandler> Handlers { get; }
    public IReadOnlyList<IDataSourceProvider> OptionsProviders { get; }
    public IReadOnlyList<IGridDataProvider> GridProviders { get; }
    public IReadOnlyList<string> Problems { get; private set; } = [];
    /// <summary>The modules the package ships switched off (<see cref="ModuleSwitch.DisabledOf"/>); the world reads them switched on.</summary>
    public IReadOnlyList<string> ShippedOff { get; private set; } = [];

    private static PublishedDefinition SwitchedOn(PublishedDefinition d)
    {
        if (d.Kind != ModuleSwitch.Kind || System.Text.Json.Nodes.JsonNode.Parse(d.PayloadJson) is not System.Text.Json.Nodes.JsonObject payload) return d;
        payload["enabled"] = true;
        return d with { PayloadJson = payload.ToJsonString() };
    }

    private SurfaceWorld(Func<PublishedDefinition, PublishedDefinition?>? patch)
    {
        _ui = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider;
        var kinds = ShippedKinds.Build(_ui.GetRequiredService<IPemsComponentRegistry>(), _ui.GetRequiredService<ComponentManifestCatalog>());
        var ownership = FilesOwnership.For(kinds);
        _files = new FileDefinitionStore(kinds, new DefinitionLimits(), new DefinitionFileOptions { Folder = Path.Combine(AppContext.BaseDirectory, PEMS.Persistence.Seed.SystemDefinitionSeeder.FolderName), Watch = false }, ownership);
        // a module switched off by the package (supply) is read switched on, as publishing enabled: true does; the surface says whether the package ships it on (ShippedOff)
        IDefinitionStore source = new PatchedStore(_files, d => (patch is null ? d : patch(d)) is { } p ? SwitchedOn(p) : null);
        Modules = new ModuleSwitch();
        var localizer = new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions { ResourcesPath = "" }), NullLoggerFactory.Instance).Create(typeof(PEMS.Web.Resources.SharedResource));
        Store = new DerivedModelStore(new DerivedDataSourceStore(new ModuleSwitchDefinitionStore(new RoutedDefinitionStore(ownership, new Dictionary<DefinitionOwner, IDefinitionStore> { [DefinitionOwner.Files] = source }), Modules)),
            ModelTexts.FromLocalizer(localizer), new DerivedModelStore.OfferCache());

        Db = PemsDbContextFactory.CreateInMemory("surface-" + Guid.NewGuid());
        var accessControl = new AccessControlService(Db);
        Services = new ServiceCollection()
            .AddSingleton(Store).AddSingleton(Db).AddSingleton(Modules)
            .AddSingleton<PEMS.Application.Interfaces.IAccessControlService>(accessControl)
            .AddSingleton<PEMS.Application.Interfaces.IPermissionService>(new PermissionService(Db, accessControl))
            .AddSingleton<PEMS.Application.Interfaces.IRoleModuleActionService>(new RoleModuleActionService(Db, accessControl))
            .AddSingleton<PEMS.Application.Interfaces.INavigationMenuService>(new NavigationMenuService(Db, new MemoryCache(new MemoryCacheOptions())))
            .BuildServiceProvider();
        Access = new PermissionDefinitionAccess(Services.GetRequiredService<PEMS.Application.Interfaces.IPermissionService>());

        var entities = EntityCatalog.Default();
        var handlers = ShippedKinds.ActionHandlers(entities).ToList();
        var handlerServices = new ServiceCollection();
        foreach (var h in handlers) handlerServices.AddSingleton(typeof(IActionHandler), h);
        handlers.Add(new StepsAction(handlerServices.BuildServiceProvider(), null!));
        Handlers = handlers.ToDictionary(h => h.Key, StringComparer.Ordinal);
        OptionsProviders = ShippedKinds.OptionsProviders(entities);
        GridProviders = ShippedKinds.GridProviders(entities);
    }

    /// <summary>The world over the shipped package, its permission tables and sidebar filled as at start.</summary>
    public static async Task<SurfaceWorld> CreateAsync(Func<PublishedDefinition, PublishedDefinition?>? patch = null)
    {
        var world = new SurfaceWorld(patch);
        world.ShippedOff = ModuleSwitch.DisabledOf(await world._files.ListPublishedAsync(ModuleSwitch.Kind, AppKey));
        var s = world.Services;
        // Program.cs, in its order: the system roles (IdentitySeeder writes them through the role manager, which needs the Identity stores; the rows are the same), the module data appliers
        // that write permissions and grants, the legacy permission seeds, the role catalogue and the copy of the legacy grants into the access model
        foreach (var role in PEMS.Persistence.Identity.SystemRoles.All)
            world.Db.Roles.Add(new PEMS.Persistence.Identity.ApplicationRole(role) { NormalizedName = role.ToUpperInvariant(), DisplayName = PEMS.Persistence.Identity.SystemRoles.DisplayNames.GetValueOrDefault(role, role) });
        await world.Db.SaveChangesAsync();
        await ModelPermissions.ApplyAsync(s);
        await PermissionSetApplier.ApplyAsync(s);
        await s.GetRequiredService<PEMS.Application.Interfaces.IPermissionService>().SeedDefaultsAsync();
        await s.GetRequiredService<PEMS.Application.Interfaces.IRoleModuleActionService>().SeedDefaultsAsync();
        await PEMS.Persistence.Seed.RoleCatalogSeeder.SeedAsync(world.Db);
        await PEMS.Persistence.Seed.AccessControlSeeder.SeedFromLegacyAsync(s);
        // the steady state is the second start: the module grants of the roles the catalogue created on the first one
        var problems = new List<string>();
        problems.AddRange(await ModelPermissions.ApplyAsync(s));
        problems.AddRange(await PermissionSetApplier.ApplyAsync(s));
        await PEMS.Web.Navigation.SidebarMenuSync.ApplyAsync(s);
        world.Problems = problems;
        return world;
    }

    /// <summary>The module keys shipped (the definitions of kind module), sorted.</summary>
    public static IReadOnlyList<string> ShippedModules()
        => Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, PEMS.Persistence.Seed.SystemDefinitionSeeder.FolderName, ModuleSwitch.Kind, AppKey), "*.json")
            .Select(Path.GetFileNameWithoutExtension).OfType<string>().Order(StringComparer.Ordinal).ToList();

    public DefinitionPipeline Pipeline(bool open = false) => new(Store, open ? Open : Access, []);

    public PageRenderer Renderer(bool open = false)
        => new(_ui.GetRequiredService<IPemsComponentRenderer>(), _ui.GetRequiredService<ComponentManifestCatalog>(), Store, data: null, access: open ? Open : Access);

    /// <summary>The action executor with the product's access and the registered handlers' keys and roles; the handler itself is not run (see <see cref="Decided"/>).</summary>
    public ActionExecutor Actions() => new(Store, Access, Handlers.Values.Select(h => (IActionHandler)new Decided(h)));

    public DataSourceExecutor Data() => new(Store, Access, GridProviders.Select(p => (IGridDataProvider)new DecidedGrid(p)));

    public FormOptionsHydrator OptionsHydrator() => new(Store, Access, OptionsProviders.Select(p => (IDataSourceProvider)new DecidedOptions(p)));

    public RouteTable Routes() => new(Store);

    public void Dispose()
    {
        _files.Dispose();
        Db.Dispose();
    }

    private sealed class AllowAll : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    /// <summary>A registered handler as the executor sees it before the run (its key and roles); the run itself, which writes rows, is not done here.</summary>
    private sealed class Decided(IActionHandler inner) : IActionHandler
    {
        public string Key => inner.Key;
        public IReadOnlyCollection<string>? AllowedRoles => inner.AllowedRoles;
        public Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct) => Task.FromResult(ActionOutcome.Done());
    }

    private sealed class DecidedGrid(IGridDataProvider inner) : IGridDataProvider
    {
        public string Key => inner.Key;
        public IReadOnlyCollection<string>? AllowedRoles => inner.AllowedRoles;
        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct) => Task.FromResult<(IReadOnlyList<object>, int)>(([], 0));
    }

    private sealed class DecidedOptions(IDataSourceProvider inner) : IDataSourceProvider
    {
        public string Key => inner.Key;
        public IReadOnlyCollection<string>? AllowedRoles => inner.AllowedRoles;
        public Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct) => Task.FromResult<IReadOnlyList<FieldOption>>([]);
    }

    /// <summary>The shipped package with some definitions replaced or removed (a new content hash for a changed one, so the caches that key on it rebuild).</summary>
    private sealed class PatchedStore(IDefinitionStore inner, Func<PublishedDefinition, PublishedDefinition?> patch) : IDefinitionStore
    {
        private PublishedDefinition? Apply(PublishedDefinition? d)
        {
            if (d is null) return null;
            var changed = patch(d);
            if (changed is null || ReferenceEquals(changed, d) || changed.PayloadJson == d.PayloadJson) return changed;
            return changed with { ContentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(changed.PayloadJson))).ToLowerInvariant() };
        }

        public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Apply(await inner.GetPublishedAsync(kind, key, appKey, ct));

        public async Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => (await inner.ListPublishedAsync(kind, appKey, ct)).Select(Apply).OfType<PublishedDefinition>().ToList();
    }
}
