using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Identity;

namespace PEMS.Web.Security;

/// <summary>The first administrator, at every start and only while there is no user at all. The account comes from settings (Seed:Admin:UserName / Email in
/// env/&lt;name&gt;.env, Seed:Admin:Password in env/&lt;name&gt;.secrets.env); nothing is hard-coded, and the password must be changed at the first sign-in.
/// Without a password in the settings the setup page makes the account (<see cref="SetupCode"/>).
/// The roles are definitions (the set platform-roles), installed before this; only the role of the administrator is made here when it is missing, because the
/// platform itself stands on it.</summary>
public static class IdentitySeeder
{
    /// <summary>True when there is no user and the settings name none: the setup page is needed.</summary>
    public static async Task<bool> SeedAsync(IServiceProvider services)
    {
        if (await services.GetRequiredService<UserManager<ApplicationUser>>().Users.AnyAsync()) return false;
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("IdentitySeeder");

        var seedAdmin = AdminSeedSettings.From(services.GetRequiredService<IConfiguration>());
        if (seedAdmin is null) return true;

        // a password of the settings must be changed, as for users made from an employee
        var (result, _) = await CreateAsync(services, seedAdmin, "System Administrator", mustChangePassword: true);
        if (!result.Succeeded)
        {
            logger.LogError("The default administrator could not be created: {Errors}", string.Join(", ", result.Errors.Select(e => e.Description)));
            return false;
        }
        logger.LogWarning(
            "The default System Admin was created. Username: {UserName} - change the password right after the first sign-in.",
            seedAdmin.UserName);
        return false;
    }

    /// <summary>An account with the role of the administrator, by the rules of names and passwords.</summary>
    public static async Task<(IdentityResult Result, ApplicationUser User)> CreateAsync(IServiceProvider services, AdminSeedSettings account, string fullName,
        bool mustChangePassword)
    {
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var adminUser = new ApplicationUser
        {
            UserName = account.UserName,
            Email = account.Email,
            EmailConfirmed = true,
            FullName = fullName,
            IsActive = true,
            MustChangePassword = mustChangePassword
        };
        var result = await userManager.CreateAsync(adminUser, account.Password);
        if (!result.Succeeded) return (result, adminUser);

        var roles = services.GetRequiredService<RoleManager<ApplicationRole>>();
        if (!await roles.RoleExistsAsync(SystemRoles.SystemAdmin)) await roles.CreateAsync(new ApplicationRole(SystemRoles.SystemAdmin));
        await userManager.AddToRoleAsync(adminUser, SystemRoles.SystemAdmin);
        // The role as the assignment the access decision reads (before: the access part of the next step)
        if (services.GetService<IUserRoleAssignmentSynchronizer>() is { } assignments) await assignments.SyncAsync(adminUser.Id);
        return (result, adminUser);
    }
}

/// <summary>Administrator account to seed on an empty database; null when any of the three settings is missing.</summary>
public sealed record AdminSeedSettings(string UserName, string Email, string Password)
{
    public static AdminSeedSettings? From(IConfiguration configuration)
    {
        var userName = configuration["Seed:Admin:UserName"];
        var email = configuration["Seed:Admin:Email"];
        var password = configuration["Seed:Admin:Password"];
        return string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password)
            ? null
            : new AdminSeedSettings(userName, email, password);
    }
}
