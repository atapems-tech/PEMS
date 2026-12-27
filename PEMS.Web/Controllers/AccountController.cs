using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;
using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Identity;
using PEMS.UI;
using PEMS.Web.Definitions;
using PEMS.Web.Resources;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

// طبق CMMS Production Baseline v1 بند P0-03: قبلاً [AllowAnonymous] روی کل کلاس بود، که طبق
// ASP0026 باعث می‌شد [Authorize] روی ChangePassword عملاً بی‌اثر باشه (AllowAnonymous در سطح
// کلاس همیشه برنده‌ی Authorize در سطح Action است، نه برعکس). حالا [AllowAnonymous] فقط روی
// اکشن‌هایی است که واقعاً باید بدون ورود در دسترس باشند.
public class AccountController(
    SignInManager<ApplicationUser> signInManager,
    UserManager<ApplicationUser> userManager,
    ILogger<AccountController> logger,
    IWebAuthnService webAuthnService,
    IStringLocalizer<SharedResource> localizer,
    CodePages pages,   // the pages are definitions that ship with the program (AcceptedPages/account.json)
    TimeProvider? clock = null) : Controller
{
    private readonly IStringLocalizer<SharedResource> _t = localizer;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    // طبق سند PEMS-SEC-PERMIT-AUTH-001 بند ۲: صفحه‌ی ثبت/مدیریت Passkey - پیش‌نیاز Step-up
    // Authentication روی اقدامات حساس Permit.
    [HttpGet]
    [Authorize]
    public async Task<IActionResult> ManagePasskeys()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction(nameof(Login));

        var credentials = await webAuthnService.GetCredentialsAsync(user.Id);
        var rows = credentials.Select(c => new Dictionary<string, string?>
        {
            ["name"] = c.Nickname ?? "-",
            ["registered"] = PemsDates.DateTime(c.CreatedDate),
            ["used"] = PemsDates.DateTime(c.LastUsedDate) ?? _t["Never"]
        });
        return await pages.ShowAsync(this, "passkeys", new CodePageData { Parts = new Dictionary<string, object> { ["keys"] = new { rows } } });
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToAction("Index", "Home");

        return await SignInPage(new Dictionary<string, string?> { ["ReturnUrl"] = returnUrl });
    }

    // the name, the remembered choice and the return address come back after a refusal; the password never does (CodePages)
    private Task<ViewResult> SignInPage(IReadOnlyDictionary<string, string?> posted) => pages.ShowAsync(this, "sign-in", new CodePageData
    {
        Fields = posted,
        Values = new Dictionary<string, string?>
        {
            ["here"] = Url.Action(nameof(Login), new { returnUrl = posted.GetValueOrDefault("ReturnUrl") }),
            ["secure"] = Request.IsHttps ? "yes" : "no"   // the page says "secure connection" only on one
        }
    });

    // one text for every reason, so nobody learns whether the name, the password or the account was the wrong part
    private Task<ViewResult> InvalidSignIn(IReadOnlyDictionary<string, string?> posted)
    {
        ModelState.AddModelError(string.Empty, _t["Login_Err_Invalid"]);
        return SignInPage(posted);
    }

    /// <summary>The account of a user name or e-mail address that may try a password; null (the reason is only in the log) when there is none.</summary>
    private async Task<ApplicationUser?> SignInNameAsync(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            logger.LogWarning("Failed login attempt with empty username.");
            return null;
        }
        var user = await userManager.FindByNameAsync(name) ?? await userManager.FindByEmailAsync(name);
        if (user is not { IsActive: true })
        {
            logger.LogWarning("Failed login attempt for unknown or inactive user name {UserName}", name);
            return null;
        }
        // the temporary password of an administrator reset ends by itself; the page does not say so, and another administrator resets it again
        if (!AdminAccountRules.IsTemporaryPasswordExpired(user.MustChangePassword, user.TemporaryPasswordExpiresAt, _clock.GetUtcNow().UtcDateTime))
            return user;
        logger.LogWarning("Login refused for {UserName}: temporary password expired.", user.UserName);
        return null;
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(IFormCollection form)
    {
        var posted = await pages.ReadAsync("sign-in", form, ModelState);
        if (!ModelState.IsValid)
            return await SignInPage(posted);

        if (await SignInNameAsync(posted["UserName"]?.Trim()) is not { } user) return await InvalidSignIn(posted);
        var result = await signInManager.PasswordSignInAsync(user.UserName!, posted["Password"]!, posted["RememberMe"] == "true", lockoutOnFailure: true);
        if (!result.Succeeded) return await RefusedSignIn(result, user, posted);

        user.LastLoginDate = _clock.GetLocalNow().LocalDateTime;
        await userManager.UpdateAsync(user);
        logger.LogInformation("کاربر {UserName} وارد سیستم شد", user.UserName);

        // an account made with a given password changes it before it sees any other page
        if (user.MustChangePassword) return RedirectToAction(nameof(ChangePassword));
        return posted["ReturnUrl"] is { } returnUrl && Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : RedirectToAction("Index", "Home");
    }

    private async Task<ViewResult> RefusedSignIn(Microsoft.AspNetCore.Identity.SignInResult result, ApplicationUser user,
        IReadOnlyDictionary<string, string?> posted)
    {
        if (!result.IsLockedOut)
        {
            logger.LogWarning("Failed login attempt for {UserName}. Failed count: {FailedCount}.", user.UserName,
                await userManager.GetAccessFailedCountAsync(user));
            return await InvalidSignIn(posted);
        }
        var lockoutEnd = await userManager.GetLockoutEndDateAsync(user);
        logger.LogWarning("Locked-out account {UserName} attempted login. Lockout ends at {LockoutEndUtc}.", user.UserName, lockoutEnd);
        ModelState.AddModelError(string.Empty, lockoutEnd is { } end
            ? _t["Login_Err_LockedMinutes", Math.Max(1, (int)Math.Ceiling((end - _clock.GetUtcNow()).TotalMinutes))]
            : _t["Login_Err_Locked"]);
        return await SignInPage(posted);
    }

    [HttpGet]
    [Authorize]
    public async Task<IActionResult> ChangePassword()
    {
        return await ChangePasswordPage();
    }

    private Task<ViewResult> ChangePasswordPage()
        => pages.ShowAsync(this, "change-password",
            new CodePageData { Values = new Dictionary<string, string?> { ["message"] = TempData["Message"]?.ToString() } });

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(IFormCollection form)
    {
        var posted = await pages.ReadAsync("change-password", form, ModelState);
        if (!ModelState.IsValid) return await ChangePasswordPage();

        var user = await userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction(nameof(Login));

        // اگه مجبور به تغییر رمز هست (رمز پیش‌فرض)، رمز فعلی رو نمی‌دونه لازم باشه بپرسیم؟
        // چرا، هنوز باید رمز فعلی (همون پیش‌فرض) رو وارد کنه - امنیتی درسته حتی برای رمز پیش‌فرض
        var result = await userManager.ChangePasswordAsync(user, posted["CurrentPassword"]!, posted["NewPassword"]!);

        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
                ModelState.AddModelError(string.Empty, error.Description);

            return await ChangePasswordPage();
        }

        user.MustChangePassword = false;
        user.TemporaryPasswordExpiresAt = null;
        await userManager.UpdateAsync(user);

        await signInManager.RefreshSignInAsync(user);

        TempData["Message"] = _t["Password changed successfully."].Value;
        return RedirectToAction("Index", "Home");
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();

        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> AccessDenied()
    {
        return await pages.ShowAsync(this, "access-denied",
            new CodePageData { Values = new Dictionary<string, string?> { ["reason"] = TempData["Error"]?.ToString() } });
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> ForgotPassword()
    {
        return await ForgotPasswordPage(sent: false);
    }

    private Task<ViewResult> ForgotPasswordPage(bool sent)
        => pages.ShowAsync(this, "forgot-password", new CodePageData { Values = new Dictionary<string, string?> { ["sent"] = sent ? "yes" : "no" } });

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(RecoveryRateLimiting.PolicyName)]
    public async Task<IActionResult> ForgotPassword(IFormCollection form, [FromServices] IRecoveryEventService recovery)
    {
        // SCRUM-1417: the administrators are told after the answer is sent: neither its text nor its time says whether the account exists
        string? email = form["Email"], ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        var culture = CultureInfo.CurrentUICulture;   // not known any more when the answer is sent
        Response.OnCompleted(async () =>
        {
            CultureInfo.CurrentUICulture = culture;
            try { await recovery.RequestPasswordHelpAsync(email, ip); }
            catch (Exception ex) { logger.LogError(ex, "The administrators could not be told about a forgotten password."); }
        });
        return await ForgotPasswordPage(sent: true);
    }
}
