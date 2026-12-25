using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Identity;

namespace PEMS.Web.Security;

/// <summary>
/// The first administrator, at every start and only while there is no user at all. The account comes from settings (Seed:Admin:UserName / Email in env/&lt;name&gt;.env, Seed:Admin:Password in
/// env/&lt;name&gt;.secrets.env); nothing is hard-coded, and the password must be changed at the first sign-in. SCRUM-1151: the roles are definitions (the set platform-roles), installed before this; only the
/// role of the administrator is made here when it is missing, because the platform itself stands on it.
/// </summary>
public static class IdentitySeeder
{
    public static async Task SeedAsync(IServiceProvider services)
    {
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        if (await userManager.Users.AnyAsync()) return;
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("IdentitySeeder");

        var seedAdmin = AdminSeedSettings.From(services.GetRequiredService<IConfiguration>());
        if (seedAdmin is null)
        {
            logger.LogWarning("No administrator was seeded: define Seed:Admin:UserName, Seed:Admin:Email and Seed:Admin:Password " +
                              "(Seed__Admin__* in env/<name>.env and env/<name>.secrets.env).");
            return;
        }

        var adminUser = new ApplicationUser
        {
            UserName = seedAdmin.UserName,
            Email = seedAdmin.Email,
            EmailConfirmed = true,
            FullName = "System Administrator",
            IsActive = true,
            // طبق ممیزی بند ۲۶: رمز پیش‌فرض مستندشده باید اجبار به تغییر داشته باشه - دقیقاً
            // همون الگویی که برای کاربران ساخته‌شده از Employee داریم
            MustChangePassword = true,
            CreatedDate = DateTime.Now
        };

        var createResult = await userManager.CreateAsync(
            adminUser,
            seedAdmin.Password);

        if (!createResult.Succeeded)
        {
            logger.LogError(
                "خطا در ساخت کاربر ادمین پیش‌فرض: {Errors}",
                string.Join(", ", createResult.Errors.Select(e => e.Description)));

            return;
        }

        var roles = services.GetRequiredService<RoleManager<ApplicationRole>>();
        if (!await roles.RoleExistsAsync(SystemRoles.SystemAdmin)) await roles.CreateAsync(new ApplicationRole(SystemRoles.SystemAdmin));
        await userManager.AddToRoleAsync(adminUser, SystemRoles.SystemAdmin);
        if (services.GetService<IUserRoleAssignmentSynchronizer>() is { } assignments) await assignments.SyncAsync(adminUser.Id);   // SCRUM-1397: the role as the assignment the access decision reads (before: the access part of the next step)

        logger.LogWarning(
            "کاربر System Admin پیش‌فرض ساخته شد. Username: {UserName} — لطفاً بلافاصله بعد از اولین ورود رمز عبور پیش‌فرض را تغییر دهید.",
            seedAdmin.UserName);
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
