namespace PEMS.Web.Security;

/// <summary>
/// SCRUM-845: the site validates the antiforgery token from the <c>X-CSRF-TOKEN</c> header (the REST API standard, chapter 08), while the shared
/// scripts of the pages (data grid row and bulk actions, cartable, matrix, signature, chat, annotations, views) send the ASP.NET default header
/// <c>RequestVerificationToken</c>. Without this alias every such POST is refused with 400. The token value is copied unchanged to the header the
/// antiforgery service reads, so it is still validated against the cookie exactly as before; a request that already carries
/// <c>X-CSRF-TOKEN</c> is left as it is.
/// </summary>
public static class AntiforgeryHeaderAlias
{
    public const string ScriptHeader = "RequestVerificationToken";

    public static void Apply(HttpRequest request)
    {
        if (!request.Headers.ContainsKey(Api.ApiControllerBase.AntiforgeryHeader)
            && request.Headers.TryGetValue(ScriptHeader, out var token) && !string.IsNullOrEmpty(token))
            request.Headers[Api.ApiControllerBase.AntiforgeryHeader] = token;
    }

    public static IApplicationBuilder UseAntiforgeryHeaderAlias(this IApplicationBuilder app)
        => app.Use((context, next) => { Apply(context.Request); return next(context); });
}
