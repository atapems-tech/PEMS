using PEMS.Persistence.Identity;
using PEMS.UI.Abstractions;
using PEMS.Web.Configuration;

namespace PEMS.Web.Security;

/// <summary>While there is no administrator every page leads to the setup page; a program that asks is told to come back. Afterwards the home page leads an
/// administrator to the steps that are left.</summary>
public static class SetupGate
{
    public const string Address = "/setup";
    public const string Steps = "/first-run";

    private static readonly PathString[] Open = [Address, StartGate.Health, "/Culture"];

    public static void UseSetupGate(this WebApplication app)
    {
        var code = app.Services.GetRequiredService<SetupCode>();
        app.Use((http, next) => code.IsOpen && !Open.Any(o => http.Request.Path.StartsWithSegments(o)) ? LeadAsync(http) : next(http));
    }

    /// <summary>After the sign-in and before the licence, which is one of the steps.</summary>
    public static void UseFirstRun(this WebApplication app)
    {
        var run = app.Services.GetRequiredService<FirstRun>();
        app.Use((http, next) =>
        {
            if (run.Now is null || http.Request.Path != "/" || !HttpMethods.IsGet(http.Request.Method) || !http.User.IsInRole(SystemRoles.SystemAdmin))
                return next(http);
            http.Response.Redirect(http.Request.PathBase + Steps);
            return Task.CompletedTask;
        });
    }

    public static Task LeadAsync(HttpContext http)
    {
        if (!http.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase))
            return Results.Problem(DefaultTexts.In(DefaultTexts.Text("setup.noAdministrator"), "en"), statusCode: StatusCodes.Status503ServiceUnavailable)
                .ExecuteAsync(http);
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Redirect(http.Request.PathBase + Address);
        return Task.CompletedTask;
    }
}
