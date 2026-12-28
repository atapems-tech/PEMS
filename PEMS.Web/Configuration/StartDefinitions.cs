using Microsoft.Extensions.Localization;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Migration;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Services;
using PEMS.Web.Definitions;
using PEMS.Web.Resources;
using PEMS.Web.Services;

namespace PEMS.Web.Configuration;

/// <summary>
/// The definition platform: the store, what reads and writes it, and the providers and handlers a definition may name.
/// The order of the lines counts for the contracts with several services (for example <see cref="IDefinitionPublished"/>): they run in it.
/// </summary>
public static class StartDefinitions
{
    public static void AddPemsDefinitions(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddDefinitionStore(builder.Configuration, builder.Environment.IsDevelopment());
        services.AddDefinitionPipeline();
        services.AddActionHandlers();
        services.AddGridProviders();
        services.AddDefinitionEditing(builder.Configuration);
        services.AddFormsAndOperations();
        services.AddPageServices();
        services.AddDefinitionReads();
        services.AddDefinitionPublishing();
    }

    private static void AddDefinitionStore(this IServiceCollection services, IConfiguration configuration, bool development)
    {
        services.AddSingleton(configuration.GetSection("Definitions").Get<DefinitionLimits>() ?? new DefinitionLimits());
        services.AddSingleton(configuration.GetSection("Definitions:Budgets").Get<PipelineBudgets>() ?? new PipelineBudgets());
        services.AddSingleton<RenderPlanCache>();
        services.AddSingleton<HydrationCache>();
        services.AddPemsDefinitionKinds();
        services.AddScoped<DefinitionStore>();
        services.AddSingleton(configuration.GetSection("Definitions:Files").Get<DefinitionFileOptions>() ?? new DefinitionFileOptions());
        services.AddSingleton<FileDefinitionStore>();
        services.AddSingleton<IDefinitionFiles>(sp => sp.GetRequiredService<FileDefinitionStore>());

        var ownership = new DefinitionOwnership(configuration.GetSection("Definitions:Ownership").Get<Dictionary<string, string>>());
        ownership.EnsureAllowedIn(development);   // reading the definitions from files (hot reload) is for development only
        services.AddSingleton(ownership);
        // A module that is switched off in this installation is hidden from the runtime, with its definitions
        services.AddSingleton(new ModuleSwitch { Setting = name => configuration[name] });
        services.AddScoped<IDefinitionStore>(StoreOf);
    }

    /// <summary>
    /// Each kind comes from its one owner (files or database), without the modules that are switched off. What is not stored is derived:
    /// the options of a record type, and the list, detail, form, sources and actions of a model. A stored definition always wins.
    /// </summary>
    private static IDefinitionStore StoreOf(IServiceProvider sp)
    {
        var routed = new RoutedDefinitionStore(
            sp.GetRequiredService<DefinitionOwnership>(),
            new Dictionary<DefinitionOwner, IDefinitionStore>
            {
                [DefinitionOwner.Files] = sp.GetRequiredService<FileDefinitionStore>(),
                [DefinitionOwner.Database] = sp.GetRequiredService<DefinitionStore>()
            });
        var switched = new ModuleSwitchDefinitionStore(routed, sp.GetRequiredService<ModuleSwitch>());
        return new DerivedModelStore(
            new DerivedDataSourceStore(switched), ModelTexts.FromLocalizer(sp.GetRequiredService<IStringLocalizer<SharedResource>>()));
    }

    private static void AddDefinitionPipeline(this IServiceCollection services)
    {
        services.AddScoped<IDefinitionGrantStore, EfDefinitionGrantStore>();
        services.AddScoped<IDefinitionAccess, PermissionDefinitionAccess>();
        services.AddScoped<DefinitionPipeline>();
        services.AddScoped<PageRenderer>();
        services.AddScoped<CodePages>();
        services.AddScoped<FormOptionsHydrator>();
        services.AddScoped<IDefinitionHydrator>(sp => sp.GetRequiredService<FormOptionsHydrator>());
        services.AddScoped<ActionExecutor>();
    }

    private static void AddActionHandlers(this IServiceCollection services)
    {
        services.AddSingleton<IActionHandler, StepsAction>();
        services.AddSingleton<IActionHandler, FileUploadAction>();
        services.AddSingleton<IActionHandler, ImageSaveAction>();
        services.AddSingleton<IActionHandler, FtpUploadAction>();
        services.AddSingleton<IActionHandler, FileDownloadAction>();
        services.AddSingleton<IActionHandler, FileExportAction>();
        services.AddSingleton<IActionHandler, DefinitionExportAction>();
        services.AddSingleton<IActionHandler, DefinitionImportAction>();
        string[] changeSetKeys =
            [ChangeSetAction.Ready, ChangeSetAction.SendBack, ChangeSetAction.Publish, ChangeSetAction.Undo, ChangeSetAction.Rename];
        foreach (var key in changeSetKeys)
            services.AddSingleton<IActionHandler>(sp => new ChangeSetAction(sp.GetRequiredService<IServiceScopeFactory>(), key));
        services.AddSingleton<IActionHandler, ChangeSetExportAction>();
        services.AddSingleton<IActionHandler, GridViewSaveAction>();
        services.AddSingleton<IActionHandler, GridViewDeleteAction>();
        services.AddSingleton<IActionTransaction, EfActionTransaction>();
        services.AddSingleton<IStepUpVerifier, WebAuthnStepUpVerifier>();
    }

    private static void AddGridProviders(this IServiceCollection services)
    {
        // What a definition may list and create, with the permissions that guard it: a definition cannot widen access
        services.AddSingleton(EntityCatalog.Default());
        services.AddSingleton<IGridDataProvider, EntityGridProvider>();
        services.AddSingleton<IGridDataProvider, ComponentCatalogGridProvider>();
        services.AddSingleton<IGridDataProvider, DefinitionsGridProvider>();
        services.AddSingleton<IGridDataProvider, ChangeSetsGridProvider>();
        services.AddSingleton<IGridDataProvider, ChangeSetItemsGridProvider>();
        services.AddSingleton<IGridDataProvider, ChangeSetCheckGridProvider>();
        services.AddSingleton<IGridDataProvider, DefinitionKindsGridProvider>();
        services.AddSingleton<IGridDataProvider, DefinitionUsagesGridProvider>();
        services.AddSingleton<IGridDataProvider, DefinitionLargestGridProvider>();
        services.AddSingleton<IGridDataProvider, DefinitionGrowthGridProvider>();
        services.AddSingleton<IGridDataProvider, DefinitionVersionsGridProvider>();
        services.AddSingleton<IGridDataProvider, GridViewsProvider>();
        services.AddSingleton<IGridDataProvider, OperationArgumentsGridProvider>();
        services.AddSingleton<IGridDataProvider, MenuTreeGridProvider>();
        services.AddSingleton<IGridDataProvider, DefinitionSodGridProvider>();
        services.AddSingleton<IGridDataProvider, DefinitionDiffGridProvider>();
        services.AddSingleton<IGridDataProvider, DefinitionHealthGridProvider>();
        services.AddSingleton<IGridDataProvider, DefinitionTranslationsGridProvider>();
        services.AddSingleton<IGridDataProvider, DefinitionTextsGridProvider>();
        services.AddSingleton<IGridDataProvider, SlugAvailableProvider>();
        services.AddSingleton<IGridDataProvider>(sp => new OperationCatalogGridProvider(sp.GetRequiredService<OperationCatalog>()));
    }

    private static void AddDefinitionEditing(this IServiceCollection services, IConfiguration configuration)
    {
        // Retired versions are kept forever. Any other setting would promise a policy that does not exist, so it stops the start
        if (configuration["Definitions:RetainRetiredVersions"] is { Length: > 0 } retain
            && !string.Equals(retain, "forever", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"Definitions:RetainRetiredVersions must be 'forever' (got '{retain}'): retired definition versions are never deleted.");

        services.AddScoped<IDefinitionImpact, DefinitionImpactService>();
        services.AddScoped<IDerivedDefinitions, DerivedDefinitions>();
        services.AddScoped<ChangeSetService>();
        services.AddScoped<IDefinitionSetPublisher>(sp => sp.GetRequiredService<ChangeSetService>());
        services.AddScoped<DefinitionPublishGuard>();
        services.AddScoped<IDefinitionWorkbench, DefinitionWorkbench>();
        services.AddScoped<IDefinitionDesigner, DefinitionDesigner>();
        services.AddScoped<IDefinitionStudio, DefinitionStudio>();
        services.AddScoped<IKindDesigner, KindDesigner>();
        services.AddScoped<IDefinitionKeyedCheck, ScreenFieldsCheck>();
        services.AddScoped<IMigratorCenter, MigratorCenter>();
        services.AddScoped<IDefinitionPackages, DefinitionPackages>();
        services.AddSingleton<PackageFeedApplier>();
        services.AddSingleton<IGridDataProvider, MigratorHistoryGridProvider>();
        services.AddScoped<IPackageBuilder, PackageBuilder>();
    }

    private static void AddFormsAndOperations(this IServiceCollection services)
    {
        services.AddSingleton<IDataSourceProvider, EntityOptionsProvider>();
        services.AddSingleton<IActionHandler, EntityCreateAction>();
        services.AddSingleton<IActionHandler, EntityDeleteAction>();
        services.AddSingleton<FormLoader>();
        services.AddModelEngines();
        // The interface methods marked [PemsOperation] can be run from action definitions, all through one handler
        services.AddSingleton(OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly));
        services.AddSingleton<IActionHandler, OperationInvokeAction>();
    }

    private static void AddPageServices(this IServiceCollection services)
    {
        services.AddScoped<IBuildEntitlementService, BuildEntitlementService>();
        services.AddScoped<INumberingPageService, NumberingPageService>();
        services.AddScoped<INavigationMenuPageService, NavigationMenuPageService>();
        services.AddScoped<ILicencePageService, LicencePageService>();
        services.AddScoped<INavigationVisibilityPageService, NavigationVisibilityPageService>();
        services.AddScoped<IPermissionMatrixPageService, PermissionMatrixPageService>();
        services.AddScoped<IUserAdminPageService, UserAdminPageService>();
        services.AddScoped<IAuthorizationReportService, AuthorizationReportService>();
    }

    private static void AddDefinitionReads(this IServiceCollection services)
    {
        services.AddSingleton<OperationReader>();
        services.AddSingleton<IGridDataProvider, OperationGridProvider>();
        services.AddSingleton<IDataSourceProvider, OperationOptionsProvider>();
        services.AddSingleton<IDataSourceProvider, PdfLayoutProvider>();
        services.AddScoped<DataSourceExecutor>();
        services.AddScoped<ParameterSettings>();
        services.AddScoped<IDefinedReads, DefinedReads>();
    }

    /// <summary>What a saved draft and a publish set in motion, in this order: the definition is stored first, then its table follows it.</summary>
    private static void AddDefinitionPublishing(this IServiceCollection services)
    {
        services.AddScoped<IDefinitionService, DefinitionService>();
        services.AddScoped<IDefinitionPublished, AdminDefinitionWriter>();
        services.AddScoped<IDefinitionPublished, ModelSchemaOnPublish>();
        services.AddScoped<IDefinitionsChanged, ModuleDataOnPublish>();
        services.AddScoped<IDefinitionDrafted, ChangeSetDraftTracker>();
        services.AddSingleton<DraftSteps>();
        services.AddSingleton<IDefinitionDrafted>(sp => sp.GetRequiredService<DraftSteps>());
        services.AddScoped<IDefinitionShipper>(sp => (DefinitionService)sp.GetRequiredService<IDefinitionService>());
    }
}
