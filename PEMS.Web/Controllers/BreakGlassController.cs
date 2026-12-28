using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI;
using PEMS.Web.Definitions;
using PEMS.Web.Resources;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>
/// SCRUM-356 / ۳۵۳.۳: بازیابی break-glass روی سرور. صفحه فقط وقتی پاسخ می‌دهد که فایل درخواست (کمتر از ۱۵ دقیقه) در پوشه‌ی
/// تعریف‌شده باشد - یا مسیر توکن فروشنده صریحاً روشن باشد - و درخواست از localhost یا شبکه‌ی مدیریتی بیاید؛ در غیر این صورت 404.
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(RecoveryRateLimiting.PolicyName)]
[Route("break-glass")]
public class BreakGlassController : Controller
{
    private readonly IBreakGlassService _breakGlass;
    private readonly BreakGlassOptions _options;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly CodePages _pages;   // SCRUM-1370: AcceptedPages/account-reset.json

    public BreakGlassController(IBreakGlassService breakGlass, BreakGlassOptions options, IStringLocalizer<SharedResource> localizer, CodePages pages)
    {
        _pages = pages;
        _breakGlass = breakGlass;
        _options = options;
        _localizer = localizer;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (!BreakGlassAccess.IsAllowed(HttpContext, _options)) return NotFound();
        var window = _breakGlass.GetWindow();
        if (!window.IsReachable) return NotFound();

        return await Page(window, null, null, ct);
    }

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(IFormCollection form, CancellationToken ct)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        if (!BreakGlassAccess.IsAllowed(HttpContext, _options))
        {
            await _breakGlass.RecordBlockedNetworkAsync(ip, ct);
            return NotFound();
        }
        var window = _breakGlass.GetWindow();
        if (!window.IsReachable) return NotFound();
        // the service decides about the token, this action about the account
        var posted = await _pages.ReadAsync("account-reset", form, new ModelStateDictionary());
        if (!int.TryParse(posted["TargetUserId"], NumberStyles.None, CultureInfo.InvariantCulture, out var targetId))
            return await Page(window, _localizer["Choose the administrator account to reset."], null, ct);

        var result = await _breakGlass.ResetAsync(targetId, window.IsOpen ? null : posted["VendorToken"], ip, ct);
        if (result.Succeeded)
        {
            Response.Headers.CacheControl = "no-store";
            Response.Headers.Pragma = "no-cache";
            SecretRevealItem[] items = [new() { Value = result.TemporaryPassword! }];
            var shown = new Dictionary<string, string?> { ["user"] = result.TargetUserName, ["until"] = PemsDates.DateTime(result.ExpiresAtUtc) + " UTC" };
            return await _pages.ShowAsync(this, "account-reset-done",
                new CodePageData { Values = shown, Parts = new Dictionary<string, object> { ["password"] = new { items } } });
        }

        // پنجره ممکن است با همین درخواست بسته شده باشد (مصرف یا انقضا)
        window = _breakGlass.GetWindow();
        if (!window.IsReachable) return NotFound();
        return await Page(window, ErrorText(result.Status), posted["TargetUserId"], ct);
    }

    private async Task<ViewResult> Page(BreakGlassWindow window, string? error, string? chosen, CancellationToken ct)
    {
        var accounts = (await _breakGlass.GetAdminsAsync(ct)).Select(a => new FieldOption
        {
            Value = a.UserId.ToString(CultureInfo.InvariantCulture),
            Label = TranslatableText.Literal(string.IsNullOrWhiteSpace(a.FullName) ? a.UserName : $"{a.UserName} ({a.FullName})")
        }).ToList();
        return await _pages.ShowAsync(this, "account-reset", new CodePageData
        {
            Values = new Dictionary<string, string?>
            {
                ["until"] = window.IsOpen ? PemsDates.Time(window.ExpiresAtUtc) + " UTC" : "",
                ["error"] = error,
                ["accounts"] = accounts.Count.ToString(CultureInfo.InvariantCulture)
            },
            Fields = new Dictionary<string, string?> { ["TargetUserId"] = chosen },
            Options = new Dictionary<string, IReadOnlyList<FieldOption>> { ["TargetUserId"] = accounts },
            Without = window.IsOpen ? ["VendorToken"] : []
        });
    }

    private string ErrorText(BreakGlassResetStatus status) => status switch
    {
        BreakGlassResetStatus.TokenInvalid => _localizer["The vendor recovery token is not valid for this server, has expired or was already used."],
        BreakGlassResetStatus.TargetNotFound or BreakGlassResetStatus.TargetNotAdmin => _localizer["Only an active administrator account can be reset here."],
        BreakGlassResetStatus.AuditFailed
            => _localizer[
                "The password was changed but recording or session revocation failed. No temporary password is shown; "
                + "place a new request file and run the reset again."],
        BreakGlassResetStatus.WindowClosed => _localizer["The recovery window is closed. Place a new request file on the server."],
        _ => _localizer["The reset failed. Nothing was shown; try again."]
    };
}
