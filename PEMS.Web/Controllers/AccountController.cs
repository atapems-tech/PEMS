using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Identity;
using Microsoft.Extensions.Localization;
using PEMS.UI;
using PEMS.Web.Definitions;
using PEMS.Web.Resources;

namespace PEMS.Web.Controllers;

// طبق CMMS Production Baseline v1 بند P0-03: قبلاً [AllowAnonymous] روی کل کلاس بود، که طبق
// ASP0026 باعث می‌شد [Authorize] روی ChangePassword عملاً بی‌اثر باشه (AllowAnonymous در سطح
// کلاس همیشه برنده‌ی Authorize در سطح Action است، نه برعکس). حالا [AllowAnonymous] فقط روی
// اکشن‌هایی است که واقعاً باید بدون ورود در دسترس باشند.
public class AccountController : Controller
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<AccountController> _logger;
    private readonly IWebAuthnService _webAuthnService;
    private readonly IStringLocalizer<SharedResource> _t;
    private readonly TimeProvider _clock;
    private readonly CodePages _pages;   // SCRUM-1370: the pages are definitions that ship with the program (AcceptedPages/account.json)

    public AccountController(
        SignInManager<ApplicationUser> signInManager,
        UserManager<ApplicationUser> userManager,
        ILogger<AccountController> logger,
        IWebAuthnService webAuthnService,
        IStringLocalizer<SharedResource> localizer,
        CodePages pages,
        TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _t = localizer;
        _pages = pages;
        _signInManager = signInManager;
        _userManager = userManager;
        _logger = logger;
        _webAuthnService = webAuthnService;
    }

    // طبق سند PEMS-SEC-PERMIT-AUTH-001 بند ۲: صفحه‌ی ثبت/مدیریت Passkey - پیش‌نیاز Step-up
    // Authentication روی اقدامات حساس Permit.
    [HttpGet]
    [Authorize]
    public async Task<IActionResult> ManagePasskeys()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction(nameof(Login));

        var credentials = await _webAuthnService.GetCredentialsAsync(user.Id);
        var rows = credentials.Select(c => new Dictionary<string, string?>
        {
            ["name"] = c.Nickname ?? "-",
            ["registered"] = PemsDates.DateTime(c.CreatedDate),
            ["used"] = PemsDates.DateTime(c.LastUsedDate) ?? _t["Never"]
        });
        return await _pages.ShowAsync(this, "passkeys", new CodePageData { Parts = new Dictionary<string, object> { ["keys"] = new { rows } } });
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
    private Task<ViewResult> SignInPage(IReadOnlyDictionary<string, string?> posted) => _pages.ShowAsync(this, "sign-in", new CodePageData
    {
        Fields = posted,
        Values = new Dictionary<string, string?> { ["here"] = Url.Action(nameof(Login), new { returnUrl = posted.GetValueOrDefault("ReturnUrl") }) }
    });

    // one text for every reason, so nobody learns whether the name, the password or the account was the wrong part
    private Task<ViewResult> InvalidSignIn(IReadOnlyDictionary<string, string?> posted)
    {
        ModelState.AddModelError(string.Empty, _t["Login_Err_Invalid"]);
        return SignInPage(posted);
    }



    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(IFormCollection form)
    {
        var posted = await _pages.ReadAsync("sign-in", form, ModelState);
        if (!ModelState.IsValid)
            return await SignInPage(posted);

        var normalizedUserName = posted["UserName"]?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedUserName))
        {
            _logger.LogWarning("Failed login attempt with empty username.");
            return await InvalidSignIn(posted);
        }

        var user = await _userManager.FindByNameAsync(normalizedUserName)
            ?? await _userManager.FindByEmailAsync(normalizedUserName);

        if (user == null || !user.IsActive)
        {
            _logger.LogWarning(
                "Failed login attempt for unknown or inactive user name {UserName}",
                normalizedUserName);

            return await InvalidSignIn(posted);
        }

        // SCRUM-354: رمز موقتِ ریست حساب مدیر ۲۴ ساعت اعتبار دارد. بعد از آن ورود با همان پیام عمومی رد می‌شود
        // (تفاوتی بین «رمز غلط» و «رمز موقت منقضی» به بیرون نشان داده نمی‌شود) و مدیر دیگری باید دوباره ریست کند.
        if (AdminAccountRules.IsTemporaryPasswordExpired(user.MustChangePassword, user.TemporaryPasswordExpiresAt, _clock.GetUtcNow().UtcDateTime))
        {
            _logger.LogWarning("Login refused for {UserName}: temporary password expired.", user.UserName);

            return await InvalidSignIn(posted);
        }

        var result = await _signInManager.PasswordSignInAsync(
            user.UserName!,
            posted["Password"]!,
            posted["RememberMe"] == "true",
            lockoutOnFailure: true);

        if (result.IsLockedOut)
        {
            var lockoutEnd = await _userManager.GetLockoutEndDateAsync(user);
            var minutesRemaining = lockoutEnd.HasValue
                ? Math.Max(1, (int)Math.Ceiling((lockoutEnd.Value - _clock.GetUtcNow()).TotalMinutes))
                : 0;

            _logger.LogWarning(
                "Locked-out account {UserName} attempted login. Lockout ends at {LockoutEndUtc}.",
                user.UserName,
                lockoutEnd);

            ModelState.AddModelError(
                string.Empty,
                minutesRemaining > 0
                    ? _t["Login_Err_LockedMinutes", minutesRemaining]
                    : _t["Login_Err_Locked"]);

            return await SignInPage(posted);
        }

        if (!result.Succeeded)
        {
            var failedCount = await _userManager.GetAccessFailedCountAsync(user);
            _logger.LogWarning(
                "Failed login attempt for {UserName}. Failed count: {FailedCount}.",
                user.UserName,
                failedCount);

            return await InvalidSignIn(posted);
        }

        user.LastLoginDate = _clock.GetLocalNow().LocalDateTime;

        await _userManager.UpdateAsync(user);

        _logger.LogInformation("کاربر {UserName} وارد سیستم شد", user.UserName);


        // طبق درخواست: کاربرانی که با رمز پیش‌فرض ساخته شدن (مثلاً هنگام ساخت خودکار از
        // روی Employee) باید همین اولین بار مجبور به تغییر رمز بشن، قبل از هر صفحه‌ی دیگه
        if (user.MustChangePassword)
            return RedirectToAction(nameof(ChangePassword));


        if (posted["ReturnUrl"] is { } returnUrl && Url.IsLocalUrl(returnUrl))
            return Redirect(returnUrl);


        return RedirectToAction("Index", "Home");
    }



    [HttpGet]
    [Authorize]
    public async Task<IActionResult> ChangePassword()
    {
        return await ChangePasswordPage();
    }

    private Task<ViewResult> ChangePasswordPage()
        => _pages.ShowAsync(this, "change-password", new CodePageData { Values = new Dictionary<string, string?> { ["message"] = TempData["Message"]?.ToString() } });


    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(IFormCollection form)
    {
        var posted = await _pages.ReadAsync("change-password", form, ModelState);
        if (!ModelState.IsValid) return await ChangePasswordPage();

        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction(nameof(Login));

        // اگه مجبور به تغییر رمز هست (رمز پیش‌فرض)، رمز فعلی رو نمی‌دونه لازم باشه بپرسیم؟
        // چرا، هنوز باید رمز فعلی (همون پیش‌فرض) رو وارد کنه - امنیتی درسته حتی برای رمز پیش‌فرض
        var result = await _userManager.ChangePasswordAsync(user, posted["CurrentPassword"]!, posted["NewPassword"]!);

        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
                ModelState.AddModelError(string.Empty, error.Description);

            return await ChangePasswordPage();
        }

        user.MustChangePassword = false;
        user.TemporaryPasswordExpiresAt = null;
        await _userManager.UpdateAsync(user);

        await _signInManager.RefreshSignInAsync(user);

        TempData["Message"] = _t["Password changed successfully."].Value;
        return RedirectToAction("Index", "Home");
    }



    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await _signInManager.SignOutAsync();

        return RedirectToAction(nameof(Login));
    }



    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> AccessDenied()
    {
        return await _pages.ShowAsync(this, "access-denied", new CodePageData { Values = new Dictionary<string, string?> { ["reason"] = TempData["Error"]?.ToString() } });
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> ForgotPassword()
    {
        return await ForgotPasswordPage(sent: false);
    }

    private Task<ViewResult> ForgotPasswordPage(bool sent)
        => _pages.ShowAsync(this, "forgot-password", new CodePageData { Values = new Dictionary<string, string?> { ["sent"] = sent ? "yes" : "no" } });



    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(PEMS.Web.Security.RecoveryRateLimiting.PolicyName)]
    public async Task<IActionResult> ForgotPassword(IFormCollection form, [FromServices] IRecoveryEventService recovery)
    {
        // SCRUM-1417: the administrators are told after the answer is sent: neither its text nor its time says whether the account exists
        string? email = form["Email"], ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        var culture = System.Globalization.CultureInfo.CurrentUICulture;   // not known any more when the answer is sent
        Response.OnCompleted(async () =>
        {
            System.Globalization.CultureInfo.CurrentUICulture = culture;
            try { await recovery.RequestPasswordHelpAsync(email, ip); }
            catch (Exception ex) { _logger.LogError(ex, "The administrators could not be told about a forgotten password."); }
        });
        return await ForgotPasswordPage(sent: true);
    }
}
