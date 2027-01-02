using Hangfire;
using PEMS.Persistence.Context;
using PEMS.Web.Api;
using PEMS.Web.Definitions;
using PEMS.Web.Diagnostics;
using PEMS.Web.Hubs;
using PEMS.Web.Licensing;
using PEMS.Web.Security;
using PEMS.Web.Updates;

namespace PEMS.Web.Configuration;

/// <summary>What a request passes, in this order, and the addresses that answer it.</summary>
public static class StartPipeline
{
    private const string Uploads = "/uploads";
    private const string Jobs = "/hangfire";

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
        app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments(StartGate.Health), branch => branch.UseHttpsRedirection());   // a monitor of this server asks over http
        // An uploaded file is never a static file, also not one that lies under wwwroot
        app.UseStaticFiles(new StaticFileOptions { FileProvider = new PublicFiles(app.Environment.WebRootFileProvider, app.Environment.WebRootPath) });

        app.UsePemsLanguages();
        app.UseStatusPage();   // ends here, before anything that reads the database
        app.UseStartGate();
        app.UseSetupGate();   // without an administrator every page leads to the setup page
        app.UseAntiforgeryHeaderAlias();
        app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments(StartGate.Health), branch => branch.UseModelAddresses());   // reads the definitions
        app.UseRouting();
        app.UseOnlyRoutedUploads();
        app.UseRateLimiter();   // only the addresses marked [EnableRateLimiting]

        app.UseAuthentication();
        app.UseAuthorization();
        app.UseFirstRun();
        app.UsePemsLicensing();
        app.UseAuditUser();
        app.UseJobPages();
    }

    public static void MapPemsAddresses(this WebApplication app)
    {
        app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");
        app.MapHub<NotificationHub>("/hubs/notifications");
        app.MapOpenApi("/api/v1/openapi.json").RequireAuthorization();
        app.MapPemsHealth();
    }

    /// <summary>Under /uploads only the routes of the protected picture action answer (they need a sign-in); everything else there is not found.</summary>
    private static void UseOnlyRoutedUploads(this WebApplication app) => app.Use((context, next) =>
    {
        if (context.GetEndpoint() is not null || !context.Request.Path.StartsWithSegments(Uploads, StringComparison.OrdinalIgnoreCase))
            return next(context);
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return Task.CompletedTask;
    });

    /// <summary>The pages of the job queue, made at their first request: they connect to the database when they are made.</summary>
    private static void UseJobPages(this WebApplication app) => app.Use(next =>
    {
        var pages = new Lazy<RequestDelegate>(() =>
        {
            var branch = ((IApplicationBuilder)app).New();
            branch.UseHangfireDashboard(Jobs, new DashboardOptions { Authorization = [new HangfireDashboardAuthFilter()] });
            branch.Run(next);
            return branch.Build();
        });
        return http => http.Request.Path.StartsWithSegments(Jobs) ? pages.Value(http) : next(http);
    });

    private static void UseAuditUser(this WebApplication app) => app.Use(async (context, next) =>
    {
        var db = context.RequestServices.GetRequiredService<PEMSDbContext>();
        var user = context.RequestServices.GetRequiredService<ICurrentUserService>();
        db.CurrentUserId = user.UserId;
        db.CurrentUserName = user.UserName;
        context.RequestServices.GetRequiredService<PeopleAtWork>().Sees(context.Request, user.UserName);
        await next();
    });
}
