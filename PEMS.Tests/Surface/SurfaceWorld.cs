using System.Collections.Concurrent;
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
/// data sources, the derived model store with the text resources; an in-memory database filled by the product's start-up seeders and appliers in Program.cs order (<see cref="Startup"/>);
/// <see cref="PermissionDefinitionAccess"/> over the permission service and the definition grants of that database (<see cref="EfDefinitionGrantStore"/>); the sidebar filled by SidebarMenuSync;
/// the pipeline (with the render plan cache), the page renderer, the action and data executors and the form options hydrator, with every registered handler and provider built over a scope of
/// this world, so their own access gates (<see cref="IAccessGate{TRequest}"/>) answer as they do at run time. <paramref name="patch"/> replaces or removes shipped definitions before anything
/// reads them (the proof that the parity test catches a loss).
/// What is not real here: no handler or provider runs past its gate (no rows are read or written), and the component markup is rendered but not read.
/// </summary>
internal sealed class SurfaceWorld : IDisposable
{
    public const string AppKey = "core";
    public const string Culture = "fa";
    public const string Probe = "surface";

    private readonly FileDefinitionStore _files;
    private readonly IServiceProvider _ui;
    private readonly ServiceProvider _scope;
    public IDefinitionStore Store { get; }
    public ModuleSwitch Modules { get; }
    public PEMSDbContext Db { get; }
    public IServiceProvider Services => _scope;
    public IDefinitionAccess Access { get; }
    public IDefinitionAccess Open { get; } = new AllowAll();
    public EntityCatalog Entities { get; } = EntityCatalog.Default();
    public RenderPlanCache Plans { get; } = new();
    public IReadOnlyDictionary<string, IActionHandler> Handlers { get; }
    public IReadOnlyList<IDataSourceProvider> OptionsProviders { get; }
    public IReadOnlyList<IGridDataProvider> GridProviders { get; }
    public IReadOnlyList<string> Problems { get; private set; } = [];
    /// <summary>The start-up steps of Program.cs that could not run here, with the reason (written into the world's surface and listed in docs/testing/SURFACE_PARITY.md).</summary>
    public IReadOnlyList<string> Skipped { get; private set; } = [];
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
        var permissions = new PermissionService(Db, accessControl);
        // Program.cs: PermissionDefinitionAccess over the permission service and the grants of the definitions (EfDefinitionGrantStore). The answers are kept for the run: the tables do not
        // change once the world is built, so that saves time and changes no answer
        var access = new Remembered(new PermissionDefinitionAccess(permissions, new EfDefinitionGrantStore(Db)));
        Access = access;
        var services = new ServiceCollection()
            .AddSingleton(Store).AddSingleton(Db).AddSingleton(Modules).AddSingleton(Entities)
            .AddSingleton<IDefinitionAccess>(access)
            .AddSingleton(OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly))
            .AddSingleton<IDefinitionGrantStore>(new EfDefinitionGrantStore(Db))
            .AddSingleton(sp => new RecordTypeRegistry(sp.GetRequiredService<IDefinitionStore>()))
            .AddSingleton<PEMS.Application.Interfaces.IAccessControlService>(accessControl)
            .AddSingleton<PEMS.Application.Interfaces.IPermissionService>(permissions)
            .AddSingleton<PEMS.Application.Interfaces.IRoleModuleActionService>(new RoleModuleActionService(Db, accessControl))
            .AddSingleton<PEMS.Application.Interfaces.INavigationMenuService>(new NavigationMenuService(Db, new MemoryCache(new MemoryCacheOptions())))
            .AddSingleton(_ => new DataSourceExecutor(Store, Access, GridProviders!));
        foreach (var rowGrant in ShippedKinds.RowGrantSources()) services.AddSingleton(rowGrant);   // SCRUM-1310: the row grants of the app (staged import batches and rows)
        foreach (var function in ShippedKinds.ModuleFunctions()) services.AddSingleton(function);   // train 7: the named functions of the home, so function.call decides with their permission as Program.cs does
        _scope = services.BuildServiceProvider();
        var scopes = _scope.GetRequiredService<IServiceScopeFactory>();

        var handlers = ShippedKinds.ActionHandlers(Entities, scopes).ToList();
        var stepServices = new ServiceCollection();
        foreach (var h in handlers) stepServices.AddSingleton(typeof(IActionHandler), h);
        handlers.Add(new StepsAction(stepServices.BuildServiceProvider(), null!));
        Handlers = handlers.ToDictionary(h => h.Key, StringComparer.Ordinal);
        OptionsProviders = ShippedKinds.OptionsProviders(Entities, scopes);
        GridProviders = ShippedKinds.GridProviders(Entities, scopes);
    }

    /// <summary>
    /// The start-up of Program.cs that fills the access tables, in its order: each step runs in the world, or is named with the reason it cannot (a step that throws here is added to
    /// <see cref="Skipped"/> with its error). IdentitySeeder does not run (SCRUM-1301): it writes the system roles through the Identity role manager, which the world does not compose; the world
    /// writes the same role rows (<c>SystemRoles.All</c>, normalized name and display name) itself.
    /// <c>SurfaceParityTests</c> checks that every seeder of Program.cs that writes roles, permissions or grants is named here.
    /// </summary>
    internal static readonly IReadOnlyList<(string Name, string? NotRun)> Startup =
    [
        ("IdentitySeeder", "needs the Identity role manager; the world writes the same SystemRoles.All rows directly"),
        ("SystemDefinitionSeeder", "the world reads the shipped files directly; the database owner serves the same rows (DefinitionCutoverTests)"),
        ("RecordSchemaApplier", "creates record tables: needs SQL Server"),
        ("AdminDefinitionSync", "writes the [admin] tables: needs SQL Server"),
        ("ModelSchemaApplier", "creates model tables: needs SQL Server"),
        ("ModelLegacyViews", "moves saved grid views between record tables: needs SQL Server"),
        ("RecordRollups", "updates model rows: needs SQL Server"),
        ("ModelPermissions", null),
        ("PermissionSetApplier", null),
        ("RecordReferenceDataApplier", "writes rows into record tables: needs SQL Server"),
        ("WorkflowDefinitionApplier", null),
        ("HelpArticleApplier", null),
        ("PermissionService.SeedDefaultsAsync", null),
        ("RoleModuleActionService.SeedDefaultsAsync", null),
        ("RoleCatalogSeeder", null),
        ("ProcurementReadViewSeeder", null),
        ("AccessControlSeeder", null),
        ("PartCatalogueWorkflowSeeder", null),
        ("WorkRequestWorkflowSeeder", null),
        ("WorkOrderGovernanceSeeder", null),
        ("WorkOrderLifecycleWorkflowV2Seeder", null),
        ("WorkOrderReopenPermissionSeeder", null),
        ("SidebarMenuSync", null),
    ];

    /// <summary>The world over the shipped package, its access tables and sidebar filled as at start (the second start: the steady state).</summary>
    public static async Task<SurfaceWorld> CreateAsync(Func<PublishedDefinition, PublishedDefinition?>? patch = null)
    {
        var world = new SurfaceWorld(patch);
        world.ShippedOff = ModuleSwitch.DisabledOf(await world._files.ListPublishedAsync(ModuleSwitch.Kind, AppKey));
        var s = world.Services;
        var skipped = Startup.Where(x => x.NotRun is not null).Select(x => x.Name + ": " + x.NotRun).ToList();
        async Task Step(string name, Func<Task> run)
        {
            try { await run(); }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ArgumentException or NullReferenceException or Microsoft.EntityFrameworkCore.DbUpdateException)
            {
                var reason = name + ": cannot run in memory (" + ex.GetType().Name + ": " + ex.Message.Split('\n')[0].Trim() + ")";
                if (!skipped.Contains(reason)) skipped.Add(reason);
            }
        }
        var problems = new List<string>();
        // in place of IdentitySeeder (not run, see Startup): the system roles it creates, as the rows it writes
        foreach (var role in PEMS.Persistence.Identity.SystemRoles.All)
            world.Db.Roles.Add(new PEMS.Persistence.Identity.ApplicationRole(role) { NormalizedName = role.ToUpperInvariant(), DisplayName = PEMS.Persistence.Identity.SystemRoles.DisplayNames.GetValueOrDefault(role, role) });
        await world.Db.SaveChangesAsync();
        for (var start = 0; start < 2; start++)   // the steady state is the second start: the module grants of the roles the catalogue created on the first one
        {
            problems.Clear();
            await Step("ModelPermissions", async () => problems.AddRange(await ModelPermissions.ApplyAsync(s)));
            await Step("PermissionSetApplier", async () => problems.AddRange(await PermissionSetApplier.ApplyAsync(s)));
            await Step("WorkflowDefinitionApplier", async () => problems.AddRange(await PEMS.Persistence.Workflow.WorkflowDefinitionApplier.ApplyAsync(s)));
            await Step("HelpArticleApplier", async () => problems.AddRange(await HelpArticleApplier.ApplyAsync(s)));
            await Step("PermissionService.SeedDefaultsAsync", () => s.GetRequiredService<PEMS.Application.Interfaces.IPermissionService>().SeedDefaultsAsync());
            await Step("RoleModuleActionService.SeedDefaultsAsync", () => s.GetRequiredService<PEMS.Application.Interfaces.IRoleModuleActionService>().SeedDefaultsAsync());
            await Step("RoleCatalogSeeder", () => PEMS.Persistence.Seed.RoleCatalogSeeder.SeedAsync(world.Db));
            await Step("ProcurementReadViewSeeder", () => PEMS.Persistence.Seed.ProcurementReadViewSeeder.SeedAsync(s));
            await Step("AccessControlSeeder", () => PEMS.Persistence.Seed.AccessControlSeeder.SeedFromLegacyAsync(s));
            await Step("PartCatalogueWorkflowSeeder", () => PEMS.Persistence.Seed.PartCatalogueWorkflowSeeder.SeedAsync(s));
            await Step("WorkRequestWorkflowSeeder", () => PEMS.Persistence.Seed.WorkRequestWorkflowSeeder.SeedAsync(s));
            await Step("WorkOrderGovernanceSeeder", () => PEMS.Persistence.Seed.WorkOrderGovernanceSeeder.SeedAsync(s));
            await Step("WorkOrderLifecycleWorkflowV2Seeder", () => PEMS.Persistence.Seed.WorkOrderLifecycleWorkflowV2Seeder.SeedAsync(s));
            await Step("WorkOrderReopenPermissionSeeder", () => PEMS.Persistence.Seed.WorkOrderReopenPermissionSeeder.SeedAsync(s));
        }
        await Step("SidebarMenuSync", () => PEMS.Web.Navigation.SidebarMenuSync.ApplyAsync(s));
        world.Problems = problems.Distinct().ToList();
        world.Skipped = skipped;
        return world;
    }

    /// <summary>The module keys shipped (the definitions of kind module), sorted.</summary>
    public static IReadOnlyList<string> ShippedModules()
        => PEMS.Tests.TestSupport.ShippedDefinitions.All(ModuleSwitch.Kind, PEMS.Tests.TestSupport.ShippedDefinitions.Copy).Select(d => d.Key).Order(StringComparer.Ordinal).ToList();   // SCRUM-1313: its own file or its container

    private static readonly Lazy<IReadOnlyList<(string Kind, string Key)>> Shipped = new(() =>
    {
        // SCRUM-1313: every definition by its served kind and key, its own file or held in a container
        var root = PEMS.Tests.TestSupport.ShippedDefinitions.Copy;
        return PEMS.Tests.TestSupport.ShippedDefinitions.Kinds(root).SelectMany(kind => PEMS.Tests.TestSupport.ShippedDefinitions.All(kind, root).Select(d => (kind, d.Key)))
            .OrderBy(d => d.kind, StringComparer.Ordinal).ThenBy(d => d.Key, StringComparer.Ordinal).ToList();
    });

    /// <summary>Every definition the package ships (its kind and key, from the files), sorted: the list every golden together must cover once.</summary>
    public static IReadOnlyList<(string Kind, string Key)> ShippedDefinitions() => Shipped.Value;

    /// <summary>The pipeline of the world: with the product's access and its open gates (SCRUM-1312: a page that names a row grant), or open (every definition, to read its parts).</summary>
    public DefinitionPipeline Pipeline(bool open = false)
        => new(Store, open ? Open : Access, [], Plans, open ? null : new IDefinitionOpenGate[] { new RowGrantOpenGate(_scope.GetRequiredService<IServiceScopeFactory>()) });

    public PageRenderer Renderer(bool open = false)
        => new(_ui.GetRequiredService<IPemsComponentRenderer>(), _ui.GetRequiredService<ComponentManifestCatalog>(), Store, data: null, access: open ? Open : Access);

    /// <summary>The action executor with the product's access and every registered handler (their gates answer in <see cref="ActionExecutor.AccessAsync"/>, which runs nothing).</summary>
    public ActionExecutor Actions() => new(Store, Access, Handlers.Values);

    public DataSourceExecutor Data() => _scope.GetRequiredService<DataSourceExecutor>();

    public FormOptionsHydrator OptionsHydrator() => new(Store, Access, OptionsProviders);

    public RouteTable Routes() => new(Store);

    public void Dispose()
    {
        _files.Dispose();
        _scope.Dispose();
        Db.Dispose();
    }

    private sealed class AllowAll : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    /// <summary>One question the product's access was asked (without the roles) and its answer.</summary>
    internal sealed record Asked(string? Kind, string? Key, string? Permission, bool Answer);

    private static readonly AsyncLocal<List<Asked>?> Trace = new();

    /// <summary>Notes every question the product's access is asked in this async flow into <paramref name="into"/> until the result is disposed.</summary>
    public static IDisposable Tracing(List<Asked> into)
    {
        var previous = Trace.Value;
        Trace.Value = into;
        return new Restore(() => Trace.Value = previous);
    }

    /// <summary>Whether these roles get the same answers to the questions noted.</summary>
    public async Task<bool> SameAnswersAsync(IReadOnlyList<Asked> asked, IReadOnlyCollection<string> roles)
    {
        foreach (var a in asked)
        {
            var answer = a.Kind is null ? await Access.CanOpenAsync(a.Permission, roles) : await Access.CanOpenAsync(a.Kind, a.Key!, a.Permission, roles);
            if (answer != a.Answer) return false;
        }
        return true;
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    /// <summary>The product's access with its answers kept: the world's tables are fixed once it is built, so the same question gets the same answer; only the time is saved.</summary>
    private sealed class Remembered(IDefinitionAccess inner) : IDefinitionAccess
    {
        private readonly ConcurrentDictionary<string, bool> _answers = new(StringComparer.Ordinal);

        private static bool Note(string? kind, string? key, string? permission, bool answer)
        {
            Trace.Value?.Add(new Asked(kind, key, permission, answer));
            return answer;
        }

        private static string Roles(IReadOnlyCollection<string> roles) => string.Join('\u0001', roles.Order(StringComparer.Ordinal));

        public async Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
        {
            var key = "p\u0002" + permission + "\u0002" + Roles(roles);
            if (!_answers.TryGetValue(key, out var answer)) _answers[key] = answer = await inner.CanOpenAsync(permission, roles, ct);
            return Note(null, null, permission, answer);
        }

        public async Task<bool> CanOpenAsync(string kind, string key, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
        {
            var k = "d\u0002" + kind + "\u0002" + key + "\u0002" + permission + "\u0002" + Roles(roles);
            if (!_answers.TryGetValue(k, out var answer)) _answers[k] = answer = await inner.CanOpenAsync(kind, key, permission, roles, ct);
            return Note(kind, key, permission, answer);
        }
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
