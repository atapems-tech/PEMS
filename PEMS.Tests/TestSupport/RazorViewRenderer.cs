using System.Diagnostics;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// Draws a real compiled view of PEMS.Web without host, HTTP or database, to check which controls are there. Layout and ViewStart do not run and
/// asp-action gives no address, so a form is found by the names of its fields.
/// </summary>
public static class RazorViewRenderer
{
    public static async Task<string> RenderAsync(Controller controller, ViewResult result, string appRelativeViewPath)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IWebHostEnvironment>(new TestEnv());
        services.AddSingleton<IHostEnvironment>(sp => sp.GetRequiredService<IWebHostEnvironment>());
        var listener = new DiagnosticListener("PEMS.Tests.Razor");
        services.AddSingleton(listener);
        services.AddSingleton<DiagnosticSource>(listener);
        services.AddLogging();
        services.AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());   // the real host has one; the component renderer needs it
        services.AddLocalization();
        PEMS.UI.ServiceCollectionExtensions.AddPemsUi(services);   // IPemsLocale etc., registered in Program.cs of the real app
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddControllersWithViews()
            .AddApplicationPart(controller.GetType().Assembly)
            .AddApplicationPart(typeof(PEMS.UI.ServiceCollectionExtensions).Assembly);   // shared partials live in PEMS.UI (found automatically in the real app)

        await using var provider = services.BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = provider };
        // with an endpoint IUrlHelperFactory takes the LinkGenerator; no route is registered, so the addresses are null
        http.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "test"));
        var routeData = new RouteData();
        routeData.Values["controller"] = controller.GetType().Name.Replace("Controller", "");
        routeData.Values["action"] = "Details";
        // the partials beside an area view are found only with the value area
        var area = controller.GetType().GetCustomAttributes(typeof(AreaAttribute), inherit: true).OfType<AreaAttribute>().FirstOrDefault();
        if (area != null) routeData.Values["area"] = area.RouteValue;
        var actionContext = new ActionContext(http, routeData, new ActionDescriptor());

        var engine = provider.GetRequiredService<IRazorViewEngine>();
        var found = engine.GetView(null, appRelativeViewPath, isMainPage: false);
        if (!found.Success) throw new InvalidOperationException("View not found: " + appRelativeViewPath + " searched: " + string.Join(", ", found.SearchedLocations ?? Array.Empty<string>()));

        var viewData = new ViewDataDictionary(controller.ViewData) { Model = result.Model };
        var tempData = new TempDataDictionary(http, new NullTempDataProvider());
        await using var writer = new StringWriter();
        var viewContext = new ViewContext(actionContext, found.View, viewData, tempData, writer, new HtmlHelperOptions());
        await found.View.RenderAsync(viewContext);
        return writer.ToString();
    }

    private sealed class NullTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class TestEnv : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "PEMS.Web";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
