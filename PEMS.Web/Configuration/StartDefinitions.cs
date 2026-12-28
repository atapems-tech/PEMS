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

/// <summary>The definition platform: the store, what reads and writes it, and the services behind it. The order of the lines counts
/// for the contracts with several services (for example <see cref="IDefinitionPublished"/>): they run in it.</summary>
public static class StartDefinitions
{
    public static void AddPemsDefinitions(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddDefinitionStore(builder.Configuration, builder.Environment.IsDevelopment());
        services.AddDefinitionPipeline();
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
        var files = configuration.GetSection("Definitions:Files").Get<DefinitionFileOptions>() ?? new DefinitionFileOptions();
        if (files.Serve && !development)
        {
            var (en, fa) = InBoth("definition.filesOnlyInDevelopment");
            throw new InvalidOperationException($"{en} | {fa}");
        }
        services.AddSingleton(files);
        services.AddSingleton<FileDefinitionStore>();
        // A module that is switched off in this installation is hidden from the runtime, with its definitions
        services.AddSingleton(new ModuleSwitch { Setting = name => configuration[name] });
        services.AddScoped<IDefinitionStore>(StoreOf);
    }

    /// <summary>The definitions of the database (in development of the files, for the hot reload), without the modules that are switched off. What is not
    /// stored is derived: the list, detail, form, sources and actions of a model. A stored definition always wins.</summary>
    private static IDefinitionStore StoreOf(IServiceProvider sp)
    {
        IDefinitionStore stored = sp.GetRequiredService<DefinitionFileOptions>().Serve ? sp.GetRequiredService<FileDefinitionStore>()
            : sp.GetRequiredService<DefinitionStore>();
        var switched = new ModuleSwitchDefinitionStore(new PageDetailsStore(stored), sp.GetRequiredService<ModuleSwitch>());
        return new DerivedModelStore(
            switched, ModelTexts.FromLocalizer(sp.GetRequiredService<IStringLocalizer<SharedResource>>()));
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
        services.AddSingleton<IActionTransaction, EfActionTransaction>();
        services.AddSingleton<IStepUpVerifier, WebAuthnStepUpVerifier>();
        // What a definition may list and create, with the permissions that guard it: a definition cannot widen access
        services.AddSingleton(EntityCatalog.Default());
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
        services.AddScoped<IPackageBuilder, PackageBuilder>();
    }

    private static void AddFormsAndOperations(this IServiceCollection services)
    {
        services.AddSingleton<FormLoader>();
        services.AddModelEngines();
        // The interface methods marked [PemsOperation] can be run from action definitions, all through one handler
        services.AddSingleton(OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly));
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
        services.AddScoped<DataSourceExecutor>();
        services.AddScoped<ParameterSettings>();
        services.AddScoped<IDefinedReads, DefinedReads>();
    }

    private static void AddDefinitionPublishing(this IServiceCollection services)
    {
        services.AddScoped<IDefinitionService, DefinitionService>();
        services.AddScoped<IDefinitionPublished, ModelSchemaOnPublish>();
        services.AddScoped<IDefinitionsChanged, ModuleDataOnPublish>();
        services.AddScoped<IDefinitionDrafted, ChangeSetTracker>();
        services.AddScoped<IDefinitionPublished, ChangeSetTracker>();
        services.AddSingleton<DraftSteps>();
        services.AddSingleton<IDefinitionDrafted>(sp => sp.GetRequiredService<DraftSteps>());
        services.AddScoped<IDefinitionShipper>(sp => (DefinitionService)sp.GetRequiredService<IDefinitionService>());
    }
}
