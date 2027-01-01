using PEMS.UI.Abstractions;
using PEMS.Web.Configuration;

namespace PEMS.Web.Security;

/// <summary>While there is no administrator every page leads to the setup page; a program that asks is told to come back.</summary>
public static class SetupGate
{
    public const string Address = "/setup";

    private static readonly PathString[] Open = [Address, StartGate.Health, "/Culture"];

    public static void UseSetupGate(this WebApplication app)
    {
        var code = app.Services.GetRequiredService<SetupCode>();
        app.Use((http, next) => code.IsOpen && !Open.Any(o => http.Request.Path.StartsWithSegments(o)) ? LeadAsync(http) : next(http));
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
