using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Uploads;
using PEMS.Web.Definitions;
using PEMS.Web.Security;
using PEMS.Web.Security.Uploads;

namespace PEMS.Web.Controllers;

/// <summary>
/// SCRUM-1296 (E2 IB4, ruling 1): <c>GET /rf/{action}?key=...</c> (and <c>&amp;id=</c>) shows a stored file in the page, for an <c>&lt;iframe src&gt;</c> or an <c>&lt;img src&gt;</c>, which need a GET
/// address (<c>/a/{key}</c> is POST only, with antiforgery). <c>/f/</c> stays the form host's.
/// <list type="bullet">
/// <item>Only an action whose handler is <c>file.download</c> and that declares <c>inline: true</c> runs here; any other key answers 404 before anything runs, so a GET can never run a writing action.</item>
/// <item>It runs through <see cref="ActionExecutor"/> with the user's roles, as <c>/a/{key}</c> does: the action's permission, its <c>prefix</c> and its <c>authorizeBy</c> (the owning row, with the
/// user's row rules) decide. A refused download is 404, the same answer for "not found" and "not yours", so nothing is revealed.</item>
/// <item>The answer has the headers of <c>/Files/Preview</c> (<see cref="SafeFileHeaders"/>): PDF, raster images and text inline (<see cref="UploadPolicy.IsInlineSafe"/>), every other type a download.
/// The served name comes from the definition or the stored key, never from the address, so the address cannot change the type the file is served as.</item>
/// </list>
/// A new controller, found by MVC routing: no shared file is edited. The global auth filter keeps it signed-in only.
/// </summary>
[Route("rf/{actionKey}")]
public sealed class RecordFilesController(ActionExecutor actions, ICurrentUserService currentUser) : Controller
{
    private static readonly Regex KeyShape = new("^[a-z0-9][a-z0-9._-]{0,80}$", RegexOptions.Compiled);

    /// <summary>Whether an action (as it runs: <see cref="ActionExecutor.ResolveAsync"/>) may run on this GET route: a <c>file.download</c> with <c>inline: true</c>.</summary>
    public static bool Servable(JsonObject? action)
        => action is not null && DataSourceDefinitionKind.Str(action["handler"]) == FileDownloadAction.HandlerKey && FileDownloadAction.IsInline(action["parameters"] as JsonObject);

    [HttpGet("")]
    public async Task<IActionResult> Get(string actionKey, CancellationToken ct)
    {
        if (!KeyShape.IsMatch(actionKey) || !Servable(await actions.ResolveAsync(actionKey, "core", ct))) return NotFound();

        // the values of the download: the address's, except a name (the name decides the type served, so only the definition or the stored key gives it)
        var values = Request.Query.Where(q => q.Key != "fileName").ToDictionary(q => q.Key, q => (string?)q.Value.ToString(), StringComparer.Ordinal);
        var roles = User.Claims.Where(c => c.Type == ClaimTypes.Role).Select(c => c.Value).ToList();
        var result = await actions.RunAsync(actionKey, new ActionInvocation(values, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, roles, currentUser.UserName, null,
            HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString()), "core", ct);

        switch (result.Status)
        {
            case ActionStatus.Forbidden:
            case ActionStatus.StepUpRequired:      // a GET cannot run the security-key ceremony
                return Forbid();
            case ActionStatus.Ok when result.Outcome?.File is { Inline: true } file:
                SafeFileHeaders.Apply(Response, file.ContentType, file.FileName, inline: RecordFiles.ShownInline(file.FileName));
                return File(file.Bytes, file.ContentType);
            default:                                 // not found, refused (outside the folder, no readable row, not stored, too large), or a definition changed meanwhile
                return NotFound();
        }
    }
}
