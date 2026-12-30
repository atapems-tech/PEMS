using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Localization;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Identity;
using PEMS.UI.Components;
using PEMS.UI;
using PEMS.Web.Definitions;
using PEMS.Web.Resources;

namespace PEMS.Web.Controllers;

/// <summary>The one-time recovery codes in the profile of an administrator: how many are left, and a new set (with the current password). The codes are shown
/// only in the answer of that POST (no-store) and never again.</summary>
[Authorize(Roles = SystemRoles.SystemAdmin)]
public class RecoveryCodesController : Controller
{
    private readonly IAdminRecoveryCodeService _codes;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly CodePages _pages;   // AcceptedPages/account-recovery.json

    public RecoveryCodesController(IAdminRecoveryCodeService codes,
        UserManager<ApplicationUser> userManager, IStringLocalizer<SharedResource> localizer, CodePages pages)
    {
        _pages = pages;
        _codes = codes;
        _userManager = userManager;
        _localizer = localizer;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (!int.TryParse(_userManager.GetUserId(User), out var userId)) return Forbid();
        return await Page(userId, ct);
    }

    private async Task<ViewResult> Page(int userId, CancellationToken ct)
    {
        var left = await _codes.GetRemainingCountAsync(userId, ct);
        return await _pages.ShowAsync(this, "recovery-codes",
            new CodePageData { Values = new Dictionary<string, string?> { ["left"] = left.ToString(CultureInfo.InvariantCulture) } });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Generate(IFormCollection form, CancellationToken ct)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Forbid();
        var posted = await _pages.ReadAsync("recovery-codes", form, new ModelStateDictionary());   // empty or wrong: the one answer below

        // a new set makes the old codes invalid, so a session left open must not be enough
        if (posted["CurrentPassword"] is not { } currentPassword || !await _userManager.CheckPasswordAsync(user, currentPassword))
        {
            ModelState.AddModelError("CurrentPassword", _localizer["The current password is not correct."]);
            return await Page(user.Id, ct);
        }

        var result = await _codes.GenerateAsync(user.Id, ct);
        if (!result.Succeeded) return Forbid();

        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";
        SecretRevealItem[] items = [new() { Value = string.Join("\n", result.Codes) }];
        var shown = new Dictionary<string, string?> { ["user"] = result.UserName, ["at"] = PemsDates.DateTime(result.GeneratedAtUtc) + " UTC" };
        var codes = new { items, download = $"pems-recovery-codes-{result.UserName}.txt" };
        return await _pages.ShowAsync(this, "new-recovery-codes",
            new CodePageData { Values = shown, Parts = new Dictionary<string, object> { ["codes"] = codes } });
    }
}
