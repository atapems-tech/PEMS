using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using PEMS.Licensing;
using PEMS.Licensing.Evaluation;
using PEMS.Web.Configuration;
using PEMS.Web.Licensing;
using PEMS.Web.Security;

namespace PEMS.Tests.Licensing;

public class SurfaceAndPackageTests
{
    [Theory]
    [InlineData("/Account/Login", true)] [InlineData("/account/logout", true)] [InlineData("/Admin/License", false)] [InlineData("/p/license", true)] [InlineData("/f/license-upload", true)] [InlineData("/f/license-requests", false)]
    [InlineData("/p/quick-setup", false)] [InlineData("/setup", true)] [InlineData("/first-run/next/Licence", false)] [InlineData("/p/help", true)] [InlineData("/p/help-admin", false)] [InlineData("/AccountRecovery", true)] [InlineData("/break-glass", true)] [InlineData("/health/database", true)] [InlineData("/Culture/Set", true)]
    [InlineData("/", false)] [InlineData("/Equipment", false)] [InlineData("/Admin/Users", false)] [InlineData("/p/licenses", false)]
    [InlineData("/Accounting", false)] [InlineData("/api/work-orders", false)] [InlineData(null, false)]
    public void Only_allowlisted_surfaces_are_free(string? path, bool free)
        => Assert.Equal(free, LicenceFreeSurfaces.IsFree(path));

    [Theory]
    [InlineData("/first-run", true)] [InlineData("/server-settings", true)] [InlineData("/Equipment", false)]
    public void The_steps_of_a_new_installation_are_free_until_it_is_finished(string path, bool free)
        => Assert.Equal((free, false), (LicenceFreeSurfaces.IsFree(path, firstRun: true), LicenceFreeSurfaces.IsFree(path)));

    private static LicenseStatus Status(LicenseState state) =>
        new(state, new[] { "x" }, null, null, null, null, null, null, null, null);

    internal static FirstRun NoFirstRun() => new(new DataFolders(null), new Microsoft.Extensions.Hosting.Internal.HostingEnvironment { ContentRootPath = Path.GetTempPath() },
        new LicensingSettings(true, "auto", 6, 24, 5, 30, 72, "", "1.0.0", "2026-10-31"), Microsoft.Extensions.Logging.Abstractions.NullLogger<FirstRun>.Instance);

    private static async Task<DefaultHttpContext> Run(LicenseState state, string method, string path, string accept = "text/html", string? role = null)
    {
        var holder = new LicenseStateHolder();
        holder.Set(Status(state));
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Request.Headers.Accept = accept;
        context.Response.Body = new MemoryStream();
        if (role is not null) context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "test"));
        var reached = false;
        var middleware = new LicenseGateMiddleware(_ => { reached = true; return Task.CompletedTask; });
        await middleware.InvokeAsync(context, holder, NoFirstRun());
        context.Items["reached"] = reached;
        return context;
    }

    [Theory]
    [InlineData(LicenseState.NotEnforced)] [InlineData(LicenseState.Active)] [InlineData(LicenseState.ActiveWarning)]
    public async Task Licensed_states_pass_everything(LicenseState state)
        => Assert.True((bool)(await Run(state, "POST", "/Equipment/Create")).Items["reached"]!);

    [Fact]
    public async Task Restricted_is_read_only_and_the_licence_page_stays_open()
    {
        Assert.True((bool)(await Run(LicenseState.Restricted, "GET", "/Equipment")).Items["reached"]!);
        var write = await Run(LicenseState.Restricted, "POST", "/Equipment/Create", accept: "application/json");
        Assert.False((bool)write.Items["reached"]!);
        Assert.Equal(403, write.Response.StatusCode);
        Assert.True((bool)(await Run(LicenseState.Restricted, "POST", "/a/license-upload")).Items["reached"]!);
        Assert.True((bool)(await Run(LicenseState.Restricted, "POST", "/Account/Login")).Items["reached"]!);
    }

    [Fact]
    public async Task Activation_required_sends_browsers_to_the_licence_page_and_refuses_api_calls()
    {
        var page = await Run(LicenseState.ActivationRequired, "GET", "/Equipment");
        Assert.False((bool)page.Items["reached"]!);
        Assert.Equal(302, page.Response.StatusCode);
        Assert.Equal("/p/license", page.Response.Headers.Location.ToString());

        var api = await Run(LicenseState.ActivationRequired, "GET", "/api/x", accept: "application/json");
        Assert.Equal(403, api.Response.StatusCode);
        api.Response.Body.Position = 0;
        var problem = (await JsonDocument.ParseAsync(api.Response.Body)).RootElement;
        Assert.Equal("urn:pems:problem:licence", problem.GetProperty("type").GetString());
        Assert.Equal("ActivationRequired", problem.GetProperty("detail").GetString());

        // who may not open the licence page is told whom to ask
        Assert.Equal(402, (await Run(LicenseState.ActivationRequired, "GET", "/Equipment", role: "Viewer")).Response.StatusCode);
        Assert.Equal(302, (await Run(LicenseState.ActivationRequired, "GET", "/Equipment", role: "SystemAdmin")).Response.StatusCode);
    }

    // ---- package scan (plan rows #110, #119 as far as they are testable without the release workflow)

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PEMS.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Fact]
    public void The_customer_product_does_not_reference_the_vendor_tool()
    {
        var web = File.ReadAllText(Path.Combine(Root(), "PEMS.Web", "PEMS.Web.csproj"));
        Assert.DoesNotContain("PemsVendorTool", web);
        var names = typeof(LicenceFreeSurfaces).Assembly.GetReferencedAssemblies().Select(a => a.Name);
        Assert.DoesNotContain("PemsVendorTool", names);
        foreach (var project in new[] { "PEMS.Licensing", "PEMS.Persistence", "PEMS.Application", "PEMS.Domain" })
            Assert.DoesNotContain("PemsVendorTool", File.ReadAllText(Path.Combine(Root(), project, project + ".csproj")));
    }

    [Fact]
    public void The_product_contains_no_signing_code_path()
    {
        var licensing = typeof(PEMS.Licensing.Crypto.Ed25519);
        Assert.Empty(licensing.GetMethods().Where(m => m.Name is "Sign" or "GenerateKeyPair"));
    }

    /// <summary>The source files below a folder; build output and packages are not entered.</summary>
    private static IEnumerable<string> Sources(string folder, params string[] endings)
        => Directory.EnumerateFiles(folder).Where(f => endings.Any(e => f.EndsWith(e, StringComparison.Ordinal)))
            .Concat(Directory.EnumerateDirectories(folder).Where(d => Path.GetFileName(d) is not ("obj" or "bin" or ".git" or "node_modules" or "graphify-out" or "legacy-trash" or "vendor-data")).SelectMany(d => Sources(d, endings)));

    [Fact]
    public void No_bypass_flag_exists_in_product_sources()
    {
        string[] flags = ["LICENSE_BYPASS", "LICENCE_BYPASS", "SkipLicense"];
        var found = new[] { "PEMS.Web", "PEMS.Licensing", "PEMS.Persistence", "PEMS.Application" }.SelectMany(p => Sources(Path.Combine(Root(), p), ".cs", ".cshtml", ".json"))
            .Where(f => File.ReadAllText(f) is var text && flags.Any(flag => text.Contains(flag, StringComparison.OrdinalIgnoreCase)));
        Assert.Empty(found);
    }

    [Fact]
    public void No_private_key_material_is_committed_in_the_repository_sources()
    {
        var tests = $"{Path.DirectorySeparatorChar}PEMS.Tests{Path.DirectorySeparatorChar}";
        var found = Sources(Root(), ".cs", ".json", ".env", ".md", ".pem", ".key").Where(f => Path.GetFileName(f) is var name && (name.EndsWith(".pem") || name.StartsWith("vendor-key-") || name.StartsWith("update-key-") || name == "install.key")
            || !f.Contains(tests) && File.ReadAllText(f) is var text && (text.Contains("BEGIN PRIVATE KEY", StringComparison.Ordinal) || text.Contains("BEGIN EC PRIVATE KEY", StringComparison.Ordinal)));
        Assert.Empty(found);
    }

    [Fact]
    public void Enforcement_is_off_in_every_environment_file_and_all_licensing_keys_exist()
    {
        var required = new[] { "Enforce", "SealDirectory", "PeriodicCheckHours", "HeartbeatHours", "ClockToleranceMinutes", "WarningDays", "RestoreGraceHours", "HostMachineIdPath" };
        var envs = Directory.GetFiles(Path.Combine(Root(), "env"), "*.env").Where(f => !f.EndsWith(".secrets.env")).ToList();
        Assert.Equal(6, envs.Count);
        foreach (var file in envs)
        {
            var lines = File.ReadAllLines(file);
            foreach (var key in required)
                Assert.Contains(lines, l => l.StartsWith($"Licensing__{key}="));
            Assert.Contains("Licensing__Enforce=false", lines);
        }
    }

    [Fact]
    public void The_embedded_trusted_key_set_is_empty_until_the_signing_key_exists()
        => Assert.Empty(PEMS.Licensing.Crypto.TrustedKeySet.LoadEmbedded().Keys);
}
