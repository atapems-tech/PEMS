using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc.Testing;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Security;

/// <summary>
/// What only a real HTTP pipeline can show, because the global filter RequireAuthenticatedUser and the block of /uploads are part of it: an anonymous
/// request, and the old static address.
/// </summary>
public class FileSecurityHttpTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public FileSecurityHttpTests(WebApplicationFactory<Program> factory)
    {
        // The real application pipeline must also run against the isolated regression database, never PEMSDB.
        PEMS.Tests.TestSupport.PemsDbContextFactory.EnsureRegressionDatabase();
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("https_port", "5443");
            builder.UseSetting("Seed:Admin:Password", $"Test@{Guid.NewGuid():N}A");   // without an administrator every address leads to the setup page
            builder.UseSetting("ConnectionStrings:PEMSConnection", PEMS.Tests.TestSupport.PemsDbContextFactory.ConnectionString);
        }).Opened();
    }

    // ==================== 1. Anonymous download → denied ====================
    [Fact]
    public async Task AnonymousRequest_ToFilesDownload_IsDeniedNotServedDirectly()
    {
        // the BaseAddress is https; otherwise UseHttpsRedirection answers 307 and the test never reaches the part it checks
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });

        var response = await client.GetAsync("/Files/Download/1");

        // an anonymous user never gets the bytes: 302 to the sign-in, 401 or 403, never 200
        Assert.NotEqual(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.True(
            response.StatusCode == System.Net.HttpStatusCode.Redirect ||
            response.StatusCode == System.Net.HttpStatusCode.Found ||
            response.StatusCode == System.Net.HttpStatusCode.Unauthorized ||
            response.StatusCode == System.Net.HttpStatusCode.Forbidden,
            $"Expected a denial status for anonymous access, got {response.StatusCode}");
    }

    // ==================== 9. Direct /uploads URL → unavailable ====================
    [Theory]
    [InlineData("/uploads/documents/anything.pdf")]
    [InlineData("/uploads/engineering-comments/comments/anything.pdf")]
    [InlineData("/uploads/vdr/comments/anything.pdf")]
    [InlineData("/uploads/moc/anything.pdf")]
    [InlineData("/uploads/technical-queries/anything.pdf")]
    [InlineData("/uploads/letters/anything.pdf")]
    [InlineData("/uploads/mrs-import/anything.xlsx")]
    [InlineData("/uploads/intake/anything.pdf")]
    [InlineData("/uploads/any-other-folder/anything.pdf")]
    public async Task DirectUploadsUrl_ForMigratedBusinessFolders_ReturnsNotFound_EvenAnonymously(string path)
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });

        var response = await client.GetAsync(path);

        // Not found, also when a real file still lies there
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }
    // ==================== SCRUM-202: upload guard in the real pipeline ====================
    [Fact]
    public void TheUploadGuardFilter_IsAGlobalMvcFilter_OfTheRealHost()
    {
        var mvc = _factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Mvc.MvcOptions>>().Value;
        Assert.Contains(mvc.Filters, f => f is Microsoft.AspNetCore.Mvc.TypeFilterAttribute t && t.ImplementationType == typeof(PEMS.Web.Security.Uploads.UploadGuardFilter));
    }

    [Theory]
    [InlineData("/uploads/profile-photos/emp1_x.jpg")]
    [InlineData("/uploads/signatures/emp1_x.png")]
    [InlineData("/uploads/letters/inline/x.png")]
    [InlineData("/Files/Image/profile-photos/x.jpg")]
    public async Task ImagesFromUploads_NeedALogin(string path)
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });

        var response = await client.GetAsync(path);

        // before SCRUM-202 profile photos and signatures were static files anyone could fetch
        Assert.NotEqual(System.Net.HttpStatusCode.OK, response.StatusCode);
    }
}
