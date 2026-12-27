using PEMS.Application.ActorResolution;
using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Application.Organization;
using PEMS.Infrastructure.Email;
using PEMS.Persistence.Services;
using PEMS.Web.Definitions;
using PEMS.Web.Navigation;
using PEMS.Web.Security;

namespace PEMS.Web.Configuration;

/// <summary>The services of the platform beside the engines: rights, menu, search, numbering, messages and the recovery of an account.</summary>
public static class StartServices
{
    public static void AddPemsServices(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddAccessServices();
        services.AddSearchServices();
        services.AddScoped<IFtpUploadService, FtpUploadService>();
        services.AddScoped<INumberingService, NumberingService>();
        services.AddScoped<INumberingSchemeService, NumberingSchemeService>();
        services.Configure<EmailOptions>(builder.Configuration.GetSection("Email"));
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddMenuServices();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddRecoveryServices(builder.Configuration, builder.Environment.ContentRootPath);
        services.AddModelEngineJobs(builder.Configuration);
        services.AddScoped<IOrganizationSubordinateResolver, OrganizationSubordinateResolver>();
        services.AddScoped<IRichTextSanitizerService, RichTextSanitizerService>();
    }

    private static void AddAccessServices(this IServiceCollection services)
    {
        services.AddScoped<IEnterpriseActorResolver, EnterpriseActorResolver>();
        services.AddScoped<IAccessControlService, AccessControlService>();
        services.AddScoped<IUserRoleAssignmentSynchronizer, UserRoleAssignmentSynchronizer>();
        services.AddScoped<IDisciplineMasterService, DisciplineMasterService>();
        services.AddScoped<INavigationVisibilityOverrideService, NavigationVisibilityOverrideService>();
        services.AddScoped<IUserAuthorizationSummaryService, UserAuthorizationSummaryService>();
        services.AddScoped<IRoleModuleActionService, RoleModuleActionService>();
        services.AddScoped<IWebAuthnService, WebAuthnService>();
    }

    private static void AddSearchServices(this IServiceCollection services)
    {
        services.AddScoped<IGlobalSearchService, GlobalSearchService>();
        services.AddScoped<CommandPaletteService>();
        services.AddScoped<ICurrentUserContext, CurrentUserContext>();
        services.AddModelEngineSearch();
    }

    private static void AddMenuServices(this IServiceCollection services)
    {
        services.AddScoped<INavigationMenuService, NavigationMenuService>();
        services.AddScoped<MenuVisibility>();
        services.AddScoped<DynamicSidebarBuilder>();
        services.AddScoped<NavigationBadgeService>();
    }

    /// <summary>The ways back into an administrator account: another administrator, one-time codes, and the request file on the server.</summary>
    private static void AddRecoveryServices(this IServiceCollection services, IConfiguration configuration, string contentRoot)
    {
        services.AddScoped<IRecoveryEventService, RecoveryEventService>();
        services.AddScoped<IAdminAccountService, AdminAccountService>();
        services.AddScoped<IAdminRecoveryCodeService, AdminRecoveryCodeService>();

        services.AddSingleton(new BreakGlassOptions
        {
            RequestFolder = Path.GetFullPath(Path.Combine(contentRoot, configuration.Required("Security:BreakGlass:RequestFolder"))),
            WindowMinutes = configuration.RequiredInt("Security:BreakGlass:WindowMinutes"),
            ManagementNetworks = BreakGlassRules.ParseNetworks(configuration["Security:BreakGlass:ManagementNetworks"]),   // empty: this server only
            VendorRecoveryEnabled = configuration.RequiredBool("Security:BreakGlass:VendorRecovery:Enabled"),
            VendorPublicKey = configuration["Security:BreakGlass:VendorRecovery:PublicKey"],
            MachineFingerprint = configuration["Security:BreakGlass:VendorRecovery:MachineFingerprint"]
        });
        services.AddScoped<IBreakGlassService, BreakGlassService>();

        // The recovery pages are open without a sign-in, so each address may send only so many answers in a while
        var permitLimit = configuration.RequiredInt("Security:Recovery:RateLimit:PermitLimit");
        var window = TimeSpan.FromMinutes(configuration.RequiredDouble("Security:Recovery:RateLimit:WindowMinutes"));
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(RecoveryRateLimiting.PolicyName, context => RecoveryRateLimiting.Partition(context, permitLimit, window));
        });
    }
}
