using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace PEMS.Web.Api;

/// <summary>Gives every read an ETag and answers 304 without a body when the caller already has it (chapter 08, rule 6). The ETag holds the version the
/// action gave, which If-Match compares, and a hash of the answer: the actions and names in it change without the version.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ConditionalReadsAttribute : ResultFilterAttribute
{
    public override void OnResultExecuting(ResultExecutingContext context)
    {
        var http = context.HttpContext;
        if (!HttpMethods.IsGet(http.Request.Method) || context.Result is not ObjectResult { StatusCode: null or 200, Value: { } value }) return;
        var etag = ApiETag.OfRead(http.Response.Headers.ETag.ToString(), ApiJson.Of(http, value));
        http.Response.Headers.ETag = etag;
        if (ApiETag.IsKnown(http.Request, etag)) context.Result = new StatusCodeResult(StatusCodes.Status304NotModified);
    }
}
