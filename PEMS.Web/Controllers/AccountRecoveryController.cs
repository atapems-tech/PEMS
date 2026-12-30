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

/// <summary>Recovers an administrator account with a one-time code, without signing in. Requests are limited per IP and a wrong code counts towards the lock
/// of the account; the error is general, so it tells neither whether the account exists nor whether the code is right.</summary>
[AllowAnonymous]
[EnableRateLimiting(RecoveryRateLimiting.PolicyName)]
public class AccountRecoveryController : Controller
{
    private readonly IAdminRecoveryCodeService _codes;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly CodePages _pages;   // AcceptedPages/account-recovery.json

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

    // the code and the password never go back to the form
    private Task<ViewResult> Page(string? userName) => _pages.ShowAsync(this, "account-recovery",
        new CodePageData { Fields = new Dictionary<string, string?> { ["UserName"] = userName } });
}
