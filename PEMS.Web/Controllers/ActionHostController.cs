using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;
using PEMS.Web.Security;
using PEMS.Web.Security.Uploads;

namespace PEMS.Web.Controllers;

/// <summary>A stored action on its own (SCRUM-437): <c>POST /a/{key}</c> with the values of the action as form fields runs the action definition, for a
/// button on a page that is not a form. Same rights, same handler.</summary>
[Route("a/{key}")]
public sealed class ActionHostController(ActionExecutor actions, ICurrentUserService currentUser) : Controller
{
    /// <summary>
    /// The values of an HTML form post: every posted field as text. SCRUM-1270: a field the form lists in <c>__fields</c>
    /// (<see cref="PEMS.UI.Components.PemsField.CarriedFields"/>) and the browser did not post (an unchecked box, no box of a list checked) is posted
    /// empty, so a change of a model row clears it; a field the form does not carry is kept (RecordWriteAction.Apply).
    /// </summary>
    public static Dictionary<string, string?> FormValues(IFormCollection form)
    {
        const string carried = PEMS.UI.Components.PemsField.CarriedFields;
        var values = form.Where(p => p.Key is not ("__RequestVerificationToken" or "returnUrl" or carried))
            .ToDictionary(p => p.Key, p => (string?)p.Value.ToString(), StringComparer.Ordinal);
        if (form.TryGetValue(carried, out var names))
            foreach (var name in names.SelectMany(n => (n ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)))
                values.TryAdd(name, null);
        return values;
    }

    /// <summary>
    /// SCRUM-1294 (E2 IB4, owner ruling "more generic is better"): the stored actions a GET may run: only an inline <c>file.download</c> (<c>"inline":
    /// true</c>), whose produced file is shown in the page (an <c>&lt;iframe src&gt;</c> or <c>&lt;img src&gt;</c> needs a GET). Every other action stays
    /// POST only, with its antiforgery token.
    /// </summary>
    public static bool Servable(JsonObject? action)
        => action is not null && Str(action["handler"]) == FileDownloadAction.HandlerKey && FileDownloadAction.IsInline(action["parameters"] as JsonObject);

    /// <summary>
    /// SCRUM-1250 (use train 1): a <c>file.export</c> that declares <c>"get": true</c>, a read only export a link downloads (saved under its name, as a
    /// function download is). SCRUM-1250 (wave 2 wire): the two read only file handlers of the staged import (<c>record.import.template</c>,
    /// <c>record.import.errors</c>) take the same <c>get</c>, so the review page links to them.
    /// </summary>
    public static bool ExportByGet(JsonObject? action)
        => action is not null && Str(action["handler"]) is FileExportAction.HandlerKey or StagedImportTemplateAction.HandlerKey
            or StagedImportErrorsAction.HandlerKey
            && FileExportAction.IsGet(action["parameters"] as JsonObject);

    /// <summary>
    /// SCRUM-1294 (E2 IB4): <c>GET /a/{key}?key=...&amp;id=...</c> shows a stored file of an inline <c>file.download</c> action in the page, under the rule
    /// of <c>/Files/Preview</c> (PDF, images and text inline, every other type as an attachment); signed-in only (the global filter), the action's
    /// permission and row check as on POST. Anything else is not found, and a refusal (outside the folder, no readable row, not stored) is not found too,
    /// so a GET never tells why.
    /// </summary>
    [HttpGet("")]
    public async Task<IActionResult> Show([FromRoute] string key, CancellationToken ct)
    {
        if (!HostRequests.IsKey(key)) return NotFound();
        var action = await actions.ResolveAsync(key, "core", ct);
        var download = ExportByGet(action);   // SCRUM-1250: an export a link downloads
        if (!download && !Servable(action)) return NotFound();
        // the values of the download: the address's, except a name (the name decides the type served, so only the definition or the stored key gives it)
        var values = Request.Query.Where(q => q.Key != "fileName").ToDictionary(q => q.Key, q => (string?)q.Value.ToString(), StringComparer.Ordinal);
        var roles = User.Roles();
        var result = await actions.RunAsync(key, Invocation(Request, values, roles, currentUser.UserName), "core", ct);
        switch (result.Status)
        {
            case ActionStatus.Forbidden:
            case ActionStatus.StepUpRequired:      // a GET cannot run the security-key ceremony
                return Forbid();
            case ActionStatus.Ok when result.Outcome?.File is { Inline: true } file:
                SafeFileHeaders.Apply(Response, file.ContentType, file.FileName, inline: RecordFiles.ShownInline(file.FileName));
                return File(file.Content, file.ContentType);
            // SCRUM-1324 (G-DL): saved under its name, or shown when the action says so
            case ActionStatus.Ok when download && result.Outcome?.File is { } produced:
                Response.Headers.CacheControl = "no-store";
                if (!produced.Inline) return File(produced.Content, produced.ContentType, produced.FileName);
                SafeFileHeaders.Apply(Response, produced.ContentType, produced.FileName, inline: RecordFiles.ShownInline(produced.FileName));
                return File(produced.Content, produced.ContentType);
            default:
                return NotFound();
        }
    }

    internal static ActionInvocation Invocation(HttpRequest request,
        IReadOnlyDictionary<string, string?> values, IReadOnlyCollection<string> roles, string? userName)
        => new(values, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, roles, userName, null, request.HttpContext.Connection.RemoteIpAddress?.ToString(),
            request.Headers.UserAgent.ToString(),
            HostFiles.From(request));

    [HttpPost("")]
    [DefinitionUploadPolicy]   // SCRUM-596: files of an action are checked by file.upload with the profile the definition names
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Run([FromRoute] string key, string? returnUrl, CancellationToken ct)
    {
        if (!HostRequests.IsKey(key)) return NotFound();
        // the values of the action: form fields, or a JSON object (a kanban card move or a calendar drag posts { "id": ..., "to": ... }); only scalars,
        // every value as text (SCRUM-620/772)
        var values = Request.HasJsonContentType()
            ? ActionValues.FromJson(await ReadJsonAsync(ct))
            : FormValues(Request.Form);
        var roles = User.Roles();
        var result = await actions.RunAsync(key, Invocation(Request, values, roles, currentUser.UserName), "core", ct);
        // SCRUM-615: an export or a download
        if (result.Status == ActionStatus.Ok && result.Outcome?.File is { } produced) return File(produced.Content, produced.ContentType, produced.FileName);
        if (Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase))
        {
            // A grid row action asks for JSON. Preserve the action contract: the client follows a declared
            // local redirect (refreshing sibling panels), and otherwise refreshes only its own grid.
            var text = (result.Status == ActionStatus.Ok ? result.Message : result.Outcome?.Reason)?.Resolve(CultureInfo.CurrentUICulture);
            return result.Status switch
            {
                ActionStatus.Ok => Json(new { ok = true, message = text, result = result.Outcome?.Returned?.GetValueOrDefault("result"),
                    redirect = result.Redirect }),
                // SCRUM-380: the same field-error shape as the API (error stays for the scripts that read it)
                ActionStatus.Refused
                    => BadRequest(new { ok = false, error = text, errors = ErrorShape.FromOutcome(result.Outcome!,
                    CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) }),
                // SCRUM-595: run the security-key ceremony with these options, then post again with the answer
                ActionStatus.StepUpRequired => StatusCode(428, new { ok = false, stepUp = true, options = result.StepUpOptionsJson, error = text }),
                ActionStatus.Forbidden => StatusCode(403, new { ok = false, error = text }),
                _ => NotFound(new { ok = false, error = (string?)null })
            };
        }
        switch (result.Status)
        {
            case ActionStatus.NotFound: return NotFound();
            case ActionStatus.Forbidden:
                // SCRUM-1383: the page that says "no access" shows which right is missing
                TempData["Error"] = result.Outcome?.Reason?.Resolve(CultureInfo.CurrentUICulture);
                return Forbid();
            case ActionStatus.StepUpRequired:
            case ActionStatus.Refused:
                TempData["Error"] = result.Outcome!.Reason?.Resolve(CultureInfo.CurrentUICulture);
                break;
            default:
                if (result.Message is { IsEmpty: false } m) TempData["Message"] = m.Resolve(CultureInfo.CurrentUICulture);
                break;
        }
        // redirectBack: the page the form came from (a local returnUrl) wins over the fixed redirect, which is then the fallback; the error path goes there too
        var target = result.RedirectBack && !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : result.Redirect ?? returnUrl;
        return !string.IsNullOrEmpty(target) && Url.IsLocalUrl(target) ? LocalRedirect(target) : Redirect("~/");
    }

    private async Task<JsonElement?> ReadJsonAsync(CancellationToken ct)
    {
        try
        {
            using var limited = new MemoryStream();
            await Request.Body.CopyToAsync(limited, ct);
            if (limited.Length is 0 or > 65536) return null;
            limited.Position = 0;
            return (await JsonDocument.ParseAsync(limited, cancellationToken: ct)).RootElement.Clone();
        }
        catch (JsonException) { return null; }
    }
}
