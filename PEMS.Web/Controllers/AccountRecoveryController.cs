using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;
using PEMS.Web.Resources;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>
/// SCRUM-355 / ۳۵۳.۲: بازیابی حساب مدیر با کد یکبارمصرف، بدون ورود. نرخ درخواست برای هر IP محدود است و کد نادرست
/// شمارنده‌ی قفل حساب را بالا می‌برد؛ پیام خطا عمومی است تا وجود حساب یا درستی کد لو نرود.
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(RecoveryRateLimiting.PolicyName)]
public class AccountRecoveryController : Controller
{
    private readonly IAdminRecoveryCodeService _codes;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly CodePages _pages;   // SCRUM-1370: AcceptedPages/account-recovery.json

    public AccountRecoveryController(IAdminRecoveryCodeService codes, IStringLocalizer<SharedResource> localizer, CodePages pages)
    {
        _pages = pages;
        _codes = codes;
        _localizer = localizer;
    }

    [HttpGet]
    public async Task<IActionResult> Index() => await Page(null);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(IFormCollection form, CancellationToken ct)
    {
        var posted = await _pages.ReadAsync("account-recovery", form, ModelState);
        if (!ModelState.IsValid) return await Page(posted["UserName"]);

        var result = await _codes.RedeemAsync(new RecoveryCodeRedeemRequest(
            posted["UserName"]!, posted["Code"]!, posted["NewPassword"]!, HttpContext.Connection.RemoteIpAddress?.ToString()), ct);

        switch (result.Status)
        {
            case RecoveryCodeRedeemStatus.Success:
                Response.Headers.CacheControl = "no-store";
                return await _pages.ShowAsync(this, "account-recovered", new CodePageData
                {
                    Values = new Dictionary<string, string?> { ["left"] = result.RemainingCodes.ToString(CultureInfo.InvariantCulture),
                        ["few"] = result.RemainingCodes <= 3 ? "yes" : "no" }
                });
            case RecoveryCodeRedeemStatus.PasswordRejected:
                foreach (var error in result.PasswordErrors) ModelState.AddModelError("NewPassword", error);
                break;
            case RecoveryCodeRedeemStatus.LockedOut:
                ModelState.AddModelError(string.Empty, _localizer["Too many failed attempts. The account is locked for a while; try again later."]);
                break;
            default:
                ModelState.AddModelError(string.Empty, _localizer["The user name or recovery code is not valid."]);
                break;
        }
        return await Page(posted["UserName"]);
    }

    // کد و رمز هرگز به فرم برنمی‌گردند
    private Task<ViewResult> Page(string? userName) => _pages.ShowAsync(this, "account-recovery",
        new CodePageData { Fields = new Dictionary<string, string?> { ["UserName"] = userName } });
}
