using System.Globalization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Web.Diagnostics;

/// <summary>
/// SCRUM-1417: the page of a 4xx or 5xx answer. It is an accepted page (<c>AcceptedPages/status.json</c>, in the frame of the sign-in page) and the request
/// ends here, before the sign-in, the licence and the routes, so it reads nothing from the database and shows also when the database is the failure.
/// </summary>
public static class StatusPage
{
    public const string Address = "/status-page";
    private const string OldAddress = "/Home/Error";

    private sealed class Host : Controller { }

    /// <summary>Before the sign-in and the routing, after the language of the request is known.</summary>
    public static IApplicationBuilder UseStatusPage(this IApplicationBuilder app)
        => app.MapWhen(http => http.Request.Path == Address || http.Request.Path == OldAddress, page => page.Run(WriteAsync));

    /// <summary>The answer keeps the status of the failure and never shows the failure itself.</summary>
    public static async Task WriteAsync(HttpContext http)
    {
        if (http.Features.Get<IExceptionHandlerFeature>()?.Error is { } failure)
        {
            var info = PemsErrorMapper.Describe(failure);
            http.Response.StatusCode = info.Status;
            if (info.RetryAfterSeconds is { } seconds) http.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        }
        var host = new Host { ControllerContext = new ControllerContext(new ActionContext(http, new RouteData(), new ControllerActionDescriptor())) };
        var page = await http.RequestServices.GetRequiredService<CodePages>().ShowAsync(host, "status-page");
        await page.ExecuteResultAsync(host.ControllerContext);
    }
}
