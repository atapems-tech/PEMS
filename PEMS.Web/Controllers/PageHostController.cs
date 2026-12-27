using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>The one generic host of the page engine (SCRUM-438, ADR-0011 point 8, ADR-0014): <c>/p/{key}</c> runs the pipeline for a page definition
/// (resolve, authorize, hydrate) and renders it. The reserved prefix never shadows a code route; the page is whatever its definition says.</summary>
[Route("p/{key}")]
public sealed class PageHostController(DefinitionPipeline pipeline, PageRenderer renderer, ICurrentUserService currentUser, ILogger<PageHostController> log,
    PEMS.Application.Definitions.PipelineBudgets? budgets = null) : Controller
{
    [AcceptVerbs("GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", Route = "")]
    // SCRUM-841: only a page that says "public" opens without signing in; every other page challenges below
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public async Task<IActionResult> Index([FromRoute] string key, CancellationToken ct)
    {
        if (!HostRequests.IsKey(key)) return NotFound();
        if (!string.IsNullOrEmpty(Request.Method) && !HttpMethods.IsGet(Request.Method) && !HttpMethods.IsHead(Request.Method))
            return StatusCode(StatusCodes.Status405MethodNotAllowed);
        var signedIn = User.Identity?.IsAuthenticated == true;
        var culture = CultureInfo.CurrentUICulture;
        var roles = User.Roles();
        // the values a route or the query string gives the page (an id, a filter); a page reads them as params.id in its expressions (SCRUM-768)
        var parameters = Request.Query.Where(q => q.Key.Length <= 64).ToDictionary(q => q.Key, q => q.Value.ToString(), StringComparer.Ordinal);
        var request = new PipelineRequest("page", key, "core", culture.TwoLetterISOLanguageName, roles, currentUser.UserName, parameters);

        var result = await pipeline.RunAsync(request, ct);
        // not public: the sign-in page, as the global rule did
        if (!signedIn && (result.Resolved is null || result.Resolved.Payload["public"]?.GetValueKind() != System.Text.Json.JsonValueKind.True))
            return Challenge();
        // SCRUM-1270: an old page address the route table moved
        if (result.Status == PipelineStatus.NotFound) return await RouteTableExtensions.MovedAsync(this, ct) ?? NotFound();
        if (result.Status == PipelineStatus.Forbidden) return Forbid();

        var (page, renderTime) = await HostDiagnostics.TimeAsync(() => renderer.RenderAsync(result.Resolved!, request, culture, ct));
        // SCRUM-577
        HostDiagnostics.Report(log, HttpContext.TraceIdentifier, "page", key,
            new Dictionary<string, TimeSpan>(result.Timings) { ["render"] = renderTime }, result.Counts, budgets);
        foreach (var problem in page.Problems) log.LogWarning("Page definition {Key}: {Problem}", key, problem);
        ViewData["Title"] = page.Title ?? key;
        // SCRUM-1250: the key the topbar context button asks the context drawer for
        if (result.Resolved?.Payload["context"] is System.Text.Json.Nodes.JsonValue contextKey && contextKey.TryGetValue<string>(out var context)
            && !string.IsNullOrWhiteSpace(context)) ViewData["ContextKey"] = context;
        ViewData["Frame"] = (string?)result.Resolved?.Payload["frame"];   // SCRUM-1370
        return View("Index", page);
    }
}
