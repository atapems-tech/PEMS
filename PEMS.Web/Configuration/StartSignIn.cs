using Microsoft.AspNetCore.Identity;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Web.Security;

namespace PEMS.Web.Configuration;

/// <summary>Accounts, passwords, the sign-in cookie, security keys and who the current user is. Every value comes from the settings.</summary>
public static class StartSignIn
{
    public static void AddPemsSignIn(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var configuration = builder.Configuration;

        services.AddPemsIdentity(configuration);

        // The roles are in the cookie; this is how soon a change of roles reaches a user who is signed in
        var validationMinutes = configuration.RequiredDouble("Authentication:SecurityStampValidationMinutes");
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(validationMinutes));

        services.AddPemsCookie(configuration, builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always);

        services.AddFido2(options =>
        {
            options.ServerDomain = configuration.Required("Fido2:ServerDomain");
            options.ServerName = configuration.Required("Fido2:ServerName");
            options.Origins = (configuration.GetSection("Fido2:Origins").Get<string[]>()
                ?? throw new InvalidOperationException("Missing required setting 'Fido2:Origins' (Fido2__Origins__0 in env/<name>.env).")).ToHashSet();
            options.TimestampDriftTolerance = configuration.RequiredInt("Fido2:TimestampDriftToleranceMs");
        });

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<IUserClaimsPrincipalFactory<ApplicationUser>, ApplicationUserClaimsPrincipalFactory>();
    }

    private static void AddPemsIdentity(this IServiceCollection services, IConfiguration configuration)
    {
        var maxFailedAccessAttempts = configuration.RequiredInt("Authentication:Lockout:MaxFailedAccessAttempts");
        var lockoutMinutes = configuration.RequiredInt("Authentication:Lockout:DefaultLockoutMinutes");
        var requiredLength = configuration.RequiredInt("Authentication:Password:RequiredLength");
        var requireDigit = configuration.RequiredBool("Authentication:Password:RequireDigit");
        var requireUppercase = configuration.RequiredBool("Authentication:Password:RequireUppercase");
        var requireNonAlphanumeric = configuration.RequiredBool("Authentication:Password:RequireNonAlphanumeric");
        var historyCount = configuration.RequiredInt("Authentication:Password:HistoryCount");

        services.Configure<PasswordHistoryOptions>(o => o.Count = historyCount);
        services
            .AddIdentity<ApplicationUser, ApplicationRole>(options =>
            {
                options.Password.RequiredLength = requiredLength;
                options.Password.RequireDigit = requireDigit;
                options.Password.RequireUppercase = requireUppercase;
                options.Password.RequireNonAlphanumeric = requireNonAlphanumeric;

                options.User.RequireUniqueEmail = true;

                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = maxFailedAccessAttempts;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(lockoutMinutes);
            })
            .AddEntityFrameworkStores<PEMSDbContext>()
            .AddDefaultTokenProviders()
            .AddPasswordValidator<PasswordHistoryValidator>()   // a new password differs from the last ones
            .AddUserManager<PemsUserManager>()
            .AddSignInManager<PemsSignInManager>()   // an account that is switched off does not stay signed in
            .AddErrorDescriber<LocalizedIdentityErrorDescriber>();   // its messages follow the language of the page
    }

    private static void AddPemsCookie(this IServiceCollection services, IConfiguration configuration, CookieSecurePolicy securePolicy)
    {
        var name = configuration.Required("Authentication:Cookie:Name");
        var expireHours = configuration.RequiredDouble("Authentication:Cookie:ExpireHours");
        var sliding = configuration.RequiredBool("Authentication:Cookie:SlidingExpiration");
        var hstsDays = configuration.RequiredDouble("Hosting:HstsMaxAgeDays");

        services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(hstsDays));
        services.ConfigureApplicationCookie(options =>
        {
            options.LoginPath = "/Account/Login";
            options.LogoutPath = "/Account/Logout";
            options.AccessDeniedPath = "/Account/AccessDenied";

            options.ExpireTimeSpan = TimeSpan.FromHours(expireHours);
            options.SlidingExpiration = sliding;

            options.Cookie.Name = name;
            options.Cookie.HttpOnly = true;
            options.Cookie.IsEssential = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = securePolicy;
        });
    }
}
