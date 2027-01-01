using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PEMS.Persistence.Identity;
using PEMS.UI.Abstractions;
using PEMS.Web.Configuration;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>The address people type and the mail server: a step of the first run, and a page of its own afterwards. What is saved counts from the next start
/// on.</summary>
[Authorize(Roles = SystemRoles.SystemAdmin)]
[Route("server-settings")]
public class ServerSettingsController(OwnSettings own, FirstRun run, CodePages pages, ILogger<ServerSettingsController> log) : Controller
{
    private const string PageKey = "server-settings";   // of the screen admin.server-settings

    private static readonly Dictionary<string, string> Mail = new()
    {
        ["MailHost"] = "Email:Host", ["MailPort"] = "Email:Port", ["MailSecurity"] = "Email:Security", ["MailFrom"] = "Email:FromAddress",
        ["MailFromName"] = "Email:FromName",
    };

    private bool IsStep => run.Now == FirstRunStep.Settings;

    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        if (!own.MayKeep) return await Page(new Dictionary<string, string?>());
        var fields = Mail.ToDictionary(m => m.Key, m => own[m.Value]);
        fields["Address"] = own["Fido2:Origins:0"];
        fields["MailUser"] = own["Email:UserName"];
        return await Page(fields);
    }

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(IFormCollection form)
    {
        if (!own.MayKeep) return NotFound();
        var posted = await pages.ReadAsync(PageKey, form, ModelState);
        if (posted.Values.Any(v => v?.Any(char.IsControl) == true)) return BadRequest();
        var address = AddressOf(posted["Address"]);
        if (address is null) ModelState.AddModelError("Address", DefaultTexts.Text("setup.address.wrong").Resolve(CultureInfo.CurrentUICulture));
        if (!ModelState.IsValid) return await Page(posted);

        var settings = Mail.ToDictionary(m => m.Value, m => posted[m.Key] ?? "");
        (settings["Fido2:Origins:0"], settings["Fido2:ServerDomain"]) = (address!.GetLeftPart(UriPartial.Authority), address.IdnHost);
        settings["Email:Enabled"] = string.IsNullOrWhiteSpace(posted["MailHost"]) ? "false" : "true";
        var secrets = new Dictionary<string, string> { ["Email:UserName"] = posted["MailUser"] ?? "" };
        if (posted["MailUser"] is null || posted["MailPassword"] is not null) secrets["Email:Password"] = posted["MailPassword"] ?? "";   // empty beside an account: unchanged
        own.Keep(settings, secrets);
        log.LogInformation("{User} changed the settings of the server.", User.Identity?.Name);

        run.GoesOn(FirstRunStep.Settings);
        return Redirect(run.Now is null ? "/" + PageKey : SetupGate.Steps);
    }

    /// <summary>The address as a browser writes it: http or https, a name, a port; no path. Null when it is none.</summary>
    public static Uri? AddressOf(string? typed)
        => Uri.TryCreate(typed?.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            && uri is { PathAndQuery: "/", Fragment: "", UserInfo: "" } ? uri : null;

    private Task<ViewResult> Page(IReadOnlyDictionary<string, string?> fields)
    {
        Response.Headers.CacheControl = "no-store";
        return pages.ShowAsync(this, PageKey, new CodePageData
        {
            Fields = fields,
            Values = new Dictionary<string, string?>
            {
                ["step"] = IsStep ? "yes" : "no", ["kept"] = own.MayKeep ? "yes" : "no", ["waits"] = own.Waits ? "yes" : "no", ["zone"] = TimeZoneInfo.Local.DisplayName
            },
            Parts = IsStep ? new Dictionary<string, object> { ["steps"] = new { steps = run.Shown(FirstRunStep.Settings) } } : new Dictionary<string, object>()
        });
    }
}
