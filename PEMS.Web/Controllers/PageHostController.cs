using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>The one generic host of the page engine (SCRUM-438, ADR-0011 point 8, ADR-0014): <c>/p/{key}</c> runs the pipeline for a page definition (resolve, authorize, hydrate) and renders it. The reserved prefix never shadows a code route; the page is whatever its definition says.</summary>
[Route("p/{key}")]
public sealed class PageHostController(DefinitionPipeline pipeline, PageRenderer renderer, ICurrentUserService currentUser, ILogger<PageHostController> log, PEMS.Application.Definitions.PipelineBudgets? budgets = null) : Controller
{
    private static readonly Regex KeyShape = new("^[a-z0-9][a-z0-9._-]{0,80}$", RegexOptions.Compiled);

    [AcceptVerbs("GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", Route = "")]
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]   // SCRUM-841: only a page that says "public" opens without signing in (the status page); every other page challenges below
    public async Task<IActionResult> Index([FromRoute] string key, CancellationToken ct)
    {
        if (!KeyShape.IsMatch(key)) return NotFound();
        var isErrorReExecute = HttpContext.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>() is not null
            || HttpContext.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodeReExecuteFeature>() is not null;
        if (!string.IsNullOrEmpty(Request.Method) && !HttpMethods.IsGet(Request.Method) && !HttpMethods.IsHead(Request.Method) && !isErrorReExecute)
            return StatusCode(StatusCodes.Status405MethodNotAllowed);
        var signedIn = User.Identity?.IsAuthenticated == true;
        var culture = CultureInfo.CurrentUICulture;
        var roles = User.Claims.Where(c => c.Type == System.Security.Claims.ClaimTypes.Role).Select(c => c.Value).ToList();
        // the values a route or the query string gives the page (an id, a filter); a page reads them as params.id in its expressions (SCRUM-768)
        var parameters = Request.Query.Where(q => q.Key.Length <= 64).ToDictionary(q => q.Key, q => q.Value.ToString(), StringComparer.Ordinal);
        // SCRUM-841: a page opened by the exception handler (the status page) answers with the status of the failure, as the old error action did; the failure is never shown
        if (HttpContext.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error is { } failure)
        {
            var info = PEMS.Web.Diagnostics.PemsErrorMapper.Describe(failure);
            Response.StatusCode = info.Status;
            if (info.RetryAfterSeconds is { } seconds) Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
            parameters["code"] = info.Status.ToString(CultureInfo.InvariantCulture);
        }
        var request = new PipelineRequest("page", key, "core", culture.TwoLetterISOLanguageName, roles, currentUser.UserName, parameters);

        try
        {
            var result = await pipeline.RunAsync(request, ct);
            if (!signedIn && (result.Resolved is null || result.Resolved.Payload["public"]?.GetValueKind() != System.Text.Json.JsonValueKind.True)) return Challenge();   // not public: the sign-in page, as the global rule did
            if (result.Status == PipelineStatus.NotFound) return await RouteTableExtensions.MovedAsync(this, ct) ?? NotFound();   // SCRUM-1270: an old page address the route table moved
            if (result.Status == PipelineStatus.Forbidden) return Forbid();

            var (page, renderTime) = await HostDiagnostics.TimeAsync(() => renderer.RenderAsync(result.Resolved!, request, culture, ct));
            HostDiagnostics.Report(log, HttpContext.TraceIdentifier, "page", key, new Dictionary<string, TimeSpan>(result.Timings) { ["render"] = renderTime }, result.Counts, budgets);   // SCRUM-577
            foreach (var problem in page.Problems) log.LogWarning("Page definition {Key}: {Problem}", key, problem);
            ViewData["Title"] = page.Title ?? key;
            if (result.Resolved?.Payload["context"] is System.Text.Json.Nodes.JsonValue contextKey && contextKey.TryGetValue<string>(out var context) && !string.IsNullOrWhiteSpace(context)) ViewData["ContextKey"] = context;   // SCRUM-1250: the key the topbar context button asks the context drawer for
            ViewData["Frame"] = (string?)result.Resolved?.Payload["frame"];   // SCRUM-1370
            return View("Index", page);
        }
        catch (Exception ex) when (isErrorReExecute || string.Equals(key, "status-page", StringComparison.OrdinalIgnoreCase))
        {
            log.LogError(ex, "Friendly status page fallback triggered for {Key} (trace {TraceId})", key, HttpContext.TraceIdentifier);
            var status = Response.StatusCode >= 400 ? Response.StatusCode : StatusCodes.Status500InternalServerError;
            Response.StatusCode = status;
            var isFa = culture.TwoLetterISOLanguageName.Equals("fa", StringComparison.OrdinalIgnoreCase);
            var title = isFa ? "خطای موقت سامانه" : "Temporary system error";
            var msg = isFa ? "در حال حاضر امکان بارگذاری این صفحه وجود ندارد. لطفاً کمی بعد دوباره تلاش کنید." : "This page is temporarily unavailable. Please try again shortly.";
            var trace = System.Net.WebUtility.HtmlEncode(HttpContext.TraceIdentifier);
            var html = $"<!DOCTYPE html><html lang=\"{(isFa ? "fa" : "en")}\" dir=\"{(isFa ? "rtl" : "ltr")}\"><head><meta charset=\"utf-8\"><title>{title}</title></head><body style=\"font-family:system-ui,sans-serif;padding:2rem;max-width:36rem;margin:3rem auto\"><h1>{title} ({status})</h1><p>{msg}</p><p style=\"color:#64748b;font-size:.875rem\">Trace ID: {trace}</p></body></html>";
            return Content(html, "text/html; charset=utf-8");
        }
    }
}
