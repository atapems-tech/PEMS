using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace PEMS.Web.Api;

/// <summary>A create that answers a repeated <c>Idempotency-Key</c> of the same user with its first answer (chapter 08, rule 7). An answer that is not a
/// success is not kept: the caller may correct the request and use the key again.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ReplaysFirstResponseAttribute : Attribute, IResourceFilter, IAsyncActionFilter
{
    public const string Header = "Idempotency-Key";
    public const int MaxLength = 200;

    /// <summary>A caller that hangs up asks again with its key, so the create is finished without it; the body is read twice, here and by the action.</summary>
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        if (KeyOf(context.HttpContext.Request).Length == 0) return;
        context.HttpContext.Request.EnableBuffering();
        context.HttpContext.RequestAborted = CancellationToken.None;
    }

    public void OnResourceExecuted(ResourceExecutedContext context) { }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var (http, key) = (context.HttpContext, KeyOf(context.HttpContext.Request));
        if (key.Length == 0) { await next(); return; }
        if (key.Length > MaxLength)
        {
            context.Result = Refused("idempotency-key-length", "Api_Err_IdempotencyLength", $"An {Header} has at most {MaxLength} characters.");
            return;
        }
        var (requests, user) = (http.RequestServices.GetRequiredService<IIdempotentRequests>(), http.User.Identity?.Name ?? "");
        var fingerprint = await FingerprintAsync(http.Request);
        if (await requests.TakeAsync(user, key, fingerprint) is { } known)
        {
            context.Result = known.Fingerprint != fingerprint
                ? Refused("idempotency-key-reuse", "Api_Err_IdempotencyReuse", $"This {Header} was already used with a different request.")
                : known.Answer is { } first ? Replay(http.Response, first)
                    : ApiProblem.Conflict("idempotency-key-running", $"The first request with this {Header} has no answer yet.");
            return;
        }
        if (AnswerOf(await next()) is { } answer) await requests.KeepAsync(user, key, answer);
        else await requests.ReleaseAsync(user, key);
    }

    private static string KeyOf(HttpRequest request) => request.Headers[Header].ToString();

    private static ObjectResult Refused(string code, string messageKey, string message)
        => ApiProblem.Validation([new ApiFieldError("", code, messageKey, message)]);

    private static async Task<string> FingerprintAsync(HttpRequest request)
    {
        request.Body.Position = 0;
        var body = await SHA256.HashDataAsync(request.Body);
        return Convert.ToHexString(SHA256.HashData([.. Encoding.UTF8.GetBytes(request.Path.ToString()), .. body]));
    }

    private static KeptAnswer? AnswerOf(ActionExecutedContext done)
    {
        if (done.Exception is not null || (done.Result as IStatusCodeActionResult)?.StatusCode is not { } status || status is < 200 or > 299) return null;
        var etag = done.HttpContext.Response.Headers.ETag.ToString();
        var body = (done.Result as ObjectResult)?.Value is { } value ? Encoding.UTF8.GetString(ApiJson.Of(done.HttpContext, value)) : null;
        return new(status, (done.Result as CreatedResult)?.Location, etag.Length > 0 ? etag : null, body);
    }

    private static IActionResult Replay(HttpResponse response, KeptAnswer first)
    {
        if (first.Location is { } location) response.Headers.Location = location;
        if (first.ETag is { } etag) response.Headers.ETag = etag;
        return new ContentResult { StatusCode = first.Status, Content = first.Body, ContentType = first.Body is null ? null : ApiJson.ContentType };
    }
}
