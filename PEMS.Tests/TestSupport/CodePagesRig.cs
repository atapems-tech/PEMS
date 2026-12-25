using System.Globalization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using PEMS.Application.Definitions;
using PEMS.UI;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>SCRUM-1370: the pages that ship inside the program, drawn while the definition store of the database is broken: every read of it throws.</summary>
internal static class CodePagesRig
{
    public const string RequestToken = "request-token";

    private sealed class BrokenStore : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => throw new InvalidOperationException("The definition store is not available.");
    }

    private sealed class Tokens : IAntiforgery
    {
        public AntiforgeryTokenSet GetAndStoreTokens(HttpContext httpContext) => new(RequestToken, "cookie-token", "__RequestVerificationToken", "X-CSRF");
        public AntiforgeryTokenSet GetTokens(HttpContext httpContext) => GetAndStoreTokens(httpContext);
        public Task<bool> IsRequestValidAsync(HttpContext httpContext) => Task.FromResult(true);
        public Task ValidateRequestAsync(HttpContext httpContext) => Task.CompletedTask;
        public void SetCookieTokenAndHeader(HttpContext httpContext) { }
    }

    public static CodePages Pages() => new ServiceCollection().AddPemsUi()
        .AddSingleton<IDefinitionStore, BrokenStore>().AddSingleton<IAntiforgery, Tokens>().AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = new DefaultHttpContext() }).AddScoped<CodePages>()
        .BuildServiceProvider().CreateScope().ServiceProvider.GetRequiredService<CodePages>();

    public static IFormCollection Post(params (string Name, string Value)[] fields) => new FormCollection(fields.ToDictionary(f => f.Name, f => new StringValues(f.Value)));

    /// <summary>The markup of an answer drawn from the code definitions, as a reader of the page sees it (entities resolved).</summary>
    public static string Html(IActionResult answer) => System.Net.WebUtility.HtmlDecode(Markup(answer));

    /// <summary>The markup as the browser gets it.</summary>
    public static string Markup(IActionResult answer)
    {
        var view = Assert.IsType<ViewResult>(answer);
        Assert.Equal("~/Views/PageHost/Index.cshtml", view.ViewName);
        var page = Assert.IsType<RenderedPage>(view.Model);
        Assert.Empty(page.Problems);
        return page.Html;
    }

    public static async Task<T> In<T>(string culture, Func<Task<T>> run)
    {
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        try { return await run(); }
        finally { CultureInfo.CurrentUICulture = before; }
    }
}
