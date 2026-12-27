using Microsoft.AspNetCore.Identity;
using PEMS.Persistence.Identity;

namespace PEMS.Web.Security;

/// <summary>Gives access back to the admin user of a shared development database, where IdentitySeeder no longer runs and the normal reset needs an
/// administrator who is already signed in. It changes no authorization: the user still signs in with a password. All of these must hold:
/// 1) only in Development; 2) only with PEMS_DEV_RESET_ADMIN_PASSWORD=true, so an ordinary run changes nothing; 3) the password is the seed password that
/// is documented already, no new one;
/// 4) MustChangePassword is set; 5) every run is logged as a warning.</summary>
public static class DevAdminPasswordReset
{
    public const string EnableEnvironmentVariable = "PEMS_DEV_RESET_ADMIN_PASSWORD";

    public static async Task ResetIfRequestedAsync(IServiceProvider services, IHostEnvironment env, ILogger logger)
    {
        if (!env.IsDevelopment())
            return;

        if (Environment.GetEnvironmentVariable(EnableEnvironmentVariable) != "true")
            return;

        var seed = AdminSeedSettings.From(services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>());
        if (seed is null)
        {
            logger.LogWarning("{EnvVar}=true but Seed:Admin:* is not configured - nothing done.", EnableEnvironmentVariable);
            return;
        }

        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = await userManager.FindByNameAsync(seed.UserName);

        if (admin == null)
        {
            logger.LogWarning(
                "{EnvVar}=true بود ولی کاربر '{User}' در این پایگاه‌داده وجود ندارد - هیچ کاری انجام نشد.",
                EnableEnvironmentVariable, seed.UserName);
            return;
        }

        // its job is to put the documented seed password back; the password-history rule (SCRUM-412) must not stop it
        var token = await userManager.GeneratePasswordResetTokenAsync(admin);
        IdentityResult result;
        using (PasswordHistoryBypass.Begin())
            result = await userManager.ResetPasswordAsync(admin, token, seed.Password);

        if (!result.Succeeded)
        {
            logger.LogError(
                "بازنشانی رمز Development-only کاربر '{User}' شکست خورد: {Errors}",
                seed.UserName, string.Join(", ", result.Errors.Select(e => e.Description)));
            return;
        }

        // اگر قفل شده باشد (سیاست Lockout)، این‌جا هم باز می‌شود - وگرنه رمز درست هم وارد نمی‌شود
        await userManager.SetLockoutEndDateAsync(admin, null);
        admin.MustChangePassword = true;
        await userManager.UpdateAsync(admin);

        logger.LogWarning(
            "توسعه/تست: رمز کاربر '{User}' به مقدار پیش‌فرض مستندشده بازنشانی شد چون {EnvVar}=true بود. " +
            "این مکانیزم هرگز خارج از Development اجرا نمی‌شود و باید بلافاصله بعد از استفاده، رمز عوض شود.",
            seed.UserName, EnableEnvironmentVariable);
    }
}
