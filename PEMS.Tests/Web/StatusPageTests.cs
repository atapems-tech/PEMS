using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using PEMS.Application.Definitions;
using PEMS.UI;
using PEMS.Web.Definitions;
using PEMS.Web.Diagnostics;

namespace PEMS.Tests.Web;

/// <summary>SCRUM-1417: the page of a failure is drawn with its frame while there is no database (no context is registered and every read of the definition store throws). Before, it was a stored page in the main layout.</summary>
public sealed class StatusPageTests
{
    private sealed class BrokenStore : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default) => throw new InvalidOperationException("no database");
    }

    private sealed class Env : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "PEMS.Web";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public string EnvironmentName { get; set; } = "Production";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    internal static async Task<(HttpResponse Response, string Html)> AnswerAsync(string culture, Action<HttpContext> given, Func<HttpContext, Task>? write = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IWebHostEnvironment>(new Env());
        services.AddSingleton<IHostEnvironment>(sp => sp.GetRequiredService<IWebHostEnvironment>());
        var listener = new DiagnosticListener("PEMS.Tests.StatusPage");
        services.AddSingleton(listener);
        services.AddSingleton<DiagnosticSource>(listener);
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddLocalization();
        services.AddHttpContextAccessor();
        services.AddPemsUi();
        services.AddSingleton<IDefinitionStore, BrokenStore>();
        services.AddScoped<CodePages>();
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddControllersWithViews().AddApplicationPart(typeof(StatusPage).Assembly).AddApplicationPart(typeof(PEMS.UI.ServiceCollectionExtensions).Assembly);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Response.Body = new MemoryStream();
        given(http);
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = http;
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        try { await (write ?? StatusPage.WriteAsync)(http); }
        finally { CultureInfo.CurrentUICulture = before; }
        return (http.Response, WebUtility.HtmlDecode(Encoding.UTF8.GetString(((MemoryStream)http.Response.Body).ToArray())));
    }

    [Theory]
    [InlineData("en", 404, "Page not found", "dir=\"ltr\"")]
    [InlineData("fa", 403, "دسترسی مجاز نیست", "dir=\"rtl\"")]
    [InlineData("en", 418, "Something went wrong", "dir=\"ltr\"")]
    public async Task An_answer_without_a_body_gets_the_text_of_its_status_and_keeps_it(string culture, int status, string title, string direction)
    {
        var (response, html) = await AnswerAsync(culture, http => (http.Response.StatusCode, http.Request.QueryString) = (status, new QueryString("?code=" + status)));
        Assert.Equal(status, response.StatusCode);
        Assert.Contains(title, html);
        Assert.Contains(direction, html);
        Assert.Contains("auth-card", html);   // the frame that reads nothing from the database
    }

    [Fact]
    public async Task A_database_that_does_not_answer_gives_the_page_of_a_service_away_for_a_while()
    {
        var (response, html) = await AnswerAsync("en", http => http.Features.Set<IExceptionHandlerFeature>(new ExceptionHandlerFeature { Error = new TimeoutException("server db-01 is away") }));
        Assert.Equal(503, response.StatusCode);
        Assert.Equal("5", response.Headers.RetryAfter.ToString());
        Assert.Contains("Temporarily unavailable", html);
        Assert.DoesNotContain("db-01", html);
    }

    [Fact]
    public void The_page_ends_the_request_before_the_sign_in_and_the_routes()
    {
        var program = File.ReadAllText(Path.Combine(RepositoryRoot(), "PEMS.Web", "Configuration", "StartPipeline.cs"));
        Assert.Contains("UseExceptionHandler(StatusPage.Address)", program);
        var page = program.IndexOf("app.UseStatusPage()", StringComparison.Ordinal);
        Assert.InRange(page, program.IndexOf("app.UsePemsLanguages()", StringComparison.Ordinal), program.IndexOf("app.UseRouting()", StringComparison.Ordinal));
        Assert.True(page < program.IndexOf("app.UseAuthentication()", StringComparison.Ordinal));
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "PEMS.Web"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("The repository was not found.");
    }
}
