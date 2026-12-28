using Hangfire;
using PEMS.Persistence.Context;
using PEMS.Web.Api;
using PEMS.Web.Definitions;
using PEMS.Web.Diagnostics;
using PEMS.Web.Hubs;
using PEMS.Web.Licensing;
using PEMS.Web.Security;

namespace PEMS.Web.Configuration;

/// <summary>What a request passes, in this order, and the addresses that answer it.</summary>
public static class StartPipeline
{
    private const string Uploads = "/uploads";

    public static void UsePemsPipeline(this WebApplication app)
    {
        app.UseForwardedScheme();
        app.UsePemsTraceId();   // before the exception handler, so an error page carries the trace id too
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler(StatusPage.Address);
            app.UseHsts();
        }
        // The page of an error without a body; the errors of the API have a body of their own
        app.UseWhen(ctx => !ApiServiceCollectionExtensions.IsApiRequest(ctx.Request.Path),
            branch => branch.UseStatusCodePagesWithReExecute(StatusPage.Address, "?code={0}"));
        app.UseHttpsRedirection();
        // An uploaded file is never a static file, also not one that lies under wwwroot
        app.UseStaticFiles(new StaticFileOptions { FileProvider = new PublicFiles(app.Environment.WebRootFileProvider, app.Environment.WebRootPath) });

        app.UsePemsLanguages();
        app.UseStatusPage();   // ends here, before anything that reads the database
        // PageRewriting:Off is only for the comparison of the pages with and without this step (SCRUM-1473); both go together
        if (!app.Configuration.GetValue<bool>("PageRewriting:Off")) app.UseMiddleware<PEMS.Web.Localization.LegacyHtmlLocalizationMiddleware>();
        app.UseAntiforgeryHeaderAlias();
        app.UseModelAddresses();
        app.UseRouting();
        app.UseOnlyRoutedUploads();
        app.UseRateLimiter();   // only the addresses marked [EnableRateLimiting]

        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRouteTable();
        app.UsePemsLicensing();
        app.UseAuditUser();
        app.UseHangfireDashboard("/hangfire", new DashboardOptions { Authorization = [new HangfireDashboardAuthFilter()] });
    }

    public static void MapPemsAddresses(this WebApplication app)
    {
        app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");
        app.MapHub<NotificationHub>("/hubs/notifications");
        app.MapOpenApi("/api/v1/openapi.json").RequireAuthorization();
        app.MapPemsHealth();
    }

    /// <summary>
    /// Behind a proxy that ends HTTPS the application sees HTTP. Without this step it would redirect for ever and refuse its own secure cookie.
    /// Written by hand, because the middleware of the framework does not compile with the packages of this project.
    /// </summary>
    private static void UseForwardedScheme(this WebApplication app) => app.Use(async (context, next) =>
    {
        if (context.Request.Headers.TryGetValue("X-Forwarded-Proto", out var proto) && proto.Count > 0)
            context.Request.Scheme = proto[0]!;
        await next();
    });

    /// <summary>Under /uploads only the routes of the protected picture action answer (they need a sign-in); everything else there is not found.</summary>
    private static void UseOnlyRoutedUploads(this WebApplication app) => app.Use((context, next) =>
    {
        if (context.GetEndpoint() is not null || !context.Request.Path.StartsWithSegments(Uploads, StringComparison.OrdinalIgnoreCase))
            return next(context);
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return Task.CompletedTask;
    });

    /// <summary>Who saves, for the audit log: the context writes it on every row it changes.</summary>
    private static void UseAuditUser(this WebApplication app) => app.Use(async (context, next) =>
    {
        var db = context.RequestServices.GetRequiredService<PEMSDbContext>();
        var user = context.RequestServices.GetRequiredService<ICurrentUserService>();
        db.CurrentUserId = user.UserId;
        db.CurrentUserName = user.UserName;
        await next();
    });
}
