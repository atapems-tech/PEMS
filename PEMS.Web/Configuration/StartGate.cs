using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using PEMS.Application.Common;
using PEMS.Domain.Common;
using PEMS.Shared.Configuration;
using PEMS.UI;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.Web.Definitions;

namespace PEMS.Web.Configuration;

/// <summary>Until the program is open, every address gets the page of the start (the screen <c>admin.start</c>, read from the files of the program) with the
/// status 503; a caller that is no browser gets the status and when to ask again. What everybody reads here names no detail: that stands in the log, and in
/// <c>/health/ready</c> for this server alone.</summary>
public static class StartGate
{
    public const string Health = "/health", ReadyAddress = Health + "/ready";

    private sealed class Host : Controller { }

    /// <summary>After the static files and the language of the request, before everything that reads the database.</summary>
    public static void UseStartGate(this WebApplication app)
    {
        var start = app.Services.GetRequiredService<ProgramStart>();
        app.Use((http, next) => PassAsync(http, next, start));
    }

    /// <summary>The state is answered here and not further on: a new database has no table yet, and one that is away answers nobody.</summary>
    public static Task PassAsync(HttpContext http, RequestDelegate next, ProgramStart start)
        => http.Request.Path == ReadyAddress ? Ready(http, start).ExecuteAsync(http)
            : start.IsReady || http.Request.Path.StartsWithSegments(Health) ? next(http) : AnswerAsync(http, start.Now);

    public static async Task AnswerAsync(HttpContext http, ProgramStart.Step now)
    {
        var seconds = (now.State is StartState.Stopped or StartState.Restoring ? 30 : 5).ToString(CultureInfo.InvariantCulture);
        http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        http.Response.Headers.RetryAfter = seconds;
        http.Response.Headers.CacheControl = "no-store";
        if (!http.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase))
        {
            await Results.Problem(DefaultTexts.In(now.Told, "en"), statusCode: StatusCodes.Status503ServiceUnavailable).ExecuteAsync(http);
            return;
        }
        http.Response.Headers["Refresh"] = seconds;   // the browser asks again by itself, without a script
        var host = new Host { ControllerContext = new ControllerContext(new ActionContext(http, new RouteData(), new ControllerActionDescriptor())) };
        var page = await http.RequestServices.GetRequiredService<CodePages>().ShowAsync(host, "start-page", new CodePageData { Parts = Parts(now) });
        await page.ExecuteResultAsync(host.ControllerContext);
    }

    /// <summary>The state for the program that starts or updates this one: only for a caller on this server, straight, not through a proxy.</summary>
    private static IResult Ready(HttpContext http, ProgramStart start)
    {
        var through = http.Request.Headers.Keys.Any(h => h.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase) || h.Equals("Forwarded", StringComparison.OrdinalIgnoreCase));
        if (through || !BreakGlassRules.IsAddressAllowed(http.Connection.RemoteIpAddress, [], [])) return Results.NotFound();
        var now = start.Now;
        return Results.Json(new { state = now.State.ToString(), version = ProductBuild.Of(typeof(StartGate).Assembly).Version.ToString(), reason = now.Detail },
            statusCode: now.State == StartState.Ready ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
    }

    private static Dictionary<string, object> Parts(ProgramStart.Step now) => new()
    {
        ["told"] = new { text = now.Told },
        ["next"] = new { text = DefaultTexts.Text(now.State switch
        {
            StartState.Stopped => "start.next.stopped", StartState.Restoring => "start.next.restoring", _ => "start.next"
        }) },
        ["steps"] = new { steps = Steps(now) },
    };

    /// <summary>The sign of life of a step that is going on; the page that shows it comes again by itself.</summary>
    public static TranslatableText SoFar(DateTime sinceUtc) => DefaultTexts.Format("start.soFar", PemsDates.Length(Clock.UtcNow - sinceUtc));

    private static List<Step> Steps(ProgramStart.Step now)
    {
        if (now.State is StartState.Stopped or StartState.Restoring) return [];
        var at = now.State switch { StartState.Updating => 1, StartState.Updated => 2, _ => 0 };
        return new[] { "database", "update", "open" }.Select((name, place) => new Step
        {
            Label = DefaultTexts.Text("start.step." + name),
            Detail = place == at ? SoFar(now.SinceUtc) : null,
            State = place < at ? StepState.Done : place == at ? StepState.Current : StepState.Upcoming,
        }).ToList();
    }
}
