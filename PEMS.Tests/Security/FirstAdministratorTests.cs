using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Common;
using PEMS.Domain.Common;
using PEMS.Licensing.Evaluation;
using PEMS.Licensing.Formats;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.Licensing;
using PEMS.Tests.TestSupport;
using PEMS.Tests.Web;
using PEMS.Web.Configuration;
using PEMS.Web.Licensing;
using PEMS.Web.Security;

namespace PEMS.Tests.Security;

/// <summary>SCRUM-411, SCRUM-1595: the first administrator is made with the licence file of the installation, or with the setup code where no licence is checked;
/// once, and never where there is a user.</summary>
public sealed class FirstAdministratorTests : IDisposable
{
    private const string Password = "Chosen@pass67890";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pems-setup-" + Guid.NewGuid().ToString("N"));
    private readonly VendorSide _vendor = new();
    private readonly CustomerInstall _install;
    private readonly SetupCode _code;
    private readonly ServiceProvider _services;

    private sealed class Env(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "PEMS.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class Later(TimeSpan by) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + by;
    }

    public FirstAdministratorTests()
    {
        _install = new CustomerInstall(_vendor.Trusted);
        (_code, _services) = Started(byLicence: false, PemsDbContextFactory.CreateInMemory("setup_" + Guid.NewGuid().ToString("N")));
    }

    private (SetupCode Setup, ServiceProvider Services) Started(bool byLicence, PEMSDbContext db)
    {
        var setup = new SetupCode(new DataFolders(_folder), new Env(_folder), _install.Settings with { Enforce = byLicence }, NullLogger<SetupCode>.Instance);
        var services = new ServiceCollection();
        services.AddSingleton(db);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddLogging();
        services.AddDataProtection();
        services.AddIdentityCore<ApplicationUser>(o => o.Password.RequiredLength = 8)
            .AddRoles<ApplicationRole>().AddEntityFrameworkStores<PEMSDbContext>().AddDefaultTokenProviders();
        services.AddSingleton(setup);
        services.AddSingleton(new LicenceChecker(_install.Manager, new LicenseStateHolder()));
        services.AddSingleton<FirstAdministrator>();
        return (setup, services.BuildServiceProvider());
    }

    public void Dispose()
    {
        _services.Dispose();
        _install.Dispose();
        _vendor.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private string Written => File.ReadAllText(_code.FilePath).Trim();

    private Task<FirstAdministratorResult?> CreateAsync(string? code, string password = Password) => CreateAsync(_services, code, null, password);

    private static Task<FirstAdministratorResult?> CreateAsync(IServiceProvider services, string? code, byte[]? file, string password = Password)
        => services.GetRequiredService<FirstAdministrator>().CreateAsync(code, file, new AdminSeedSettings("chief", "chief@example.com", password), "127.0.0.1", default);

    [Fact]
    public async Task The_code_of_the_file_makes_the_administrator_once()
    {
        Assert.True(await IdentitySeeder.SeedAsync(_services));
        _code.Opens();
        var written = Written;

        var made = await CreateAsync(written.ToLowerInvariant().Replace('-', ' '));

        var users = _services.GetRequiredService<UserManager<ApplicationUser>>();
        var chief = Assert.IsType<ApplicationUser>(made!.User);
        Assert.False(chief.MustChangePassword);
        Assert.True(await users.CheckPasswordAsync(chief, Password));
        Assert.True(await users.IsInRoleAsync(chief, SystemRoles.SystemAdmin));
        Assert.False(_code.IsOpen);
        Assert.False(File.Exists(_code.FilePath));
        Assert.Null(await CreateAsync(written));
    }

    [Fact]
    public async Task A_refused_attempt_makes_no_account_and_is_a_security_event_without_the_code()
    {
        _code.Opens();
        Assert.Equal(CodeAnswer.Wrong, (await CreateAsync("WRONG-CODE"))!.Answer);
        var weak = await CreateAsync(Written, "short");
        Assert.Contains(weak!.Errors, e => e.Code.Contains("Password", StringComparison.Ordinal));
        Assert.True(_code.IsOpen);

        var db = _services.GetRequiredService<PEMSDbContext>();
        Assert.False(await db.Users.AnyAsync());
        var events = await db.SecurityEvents.OrderBy(e => e.SecurityEventId).ToListAsync();
        Assert.Equal([RecoveryFailureReasons.InvalidCode, RecoveryFailureReasons.PasswordRejected], events.Select(e => e.FailureReason));
        Assert.All(events, e => Assert.Equal((RecoveryEventTypes.FirstAdministrator, RecoveryMethods.SetupCode, null), (e.EventType, e.Method, e.TargetUserName)));
    }

    /// <summary>On SQL Server, because the in-memory provider takes nothing back.</summary>
    [Fact]
    public async Task The_licence_file_makes_the_administrator_and_a_refused_one_leaves_neither_account_nor_licence()
    {
        await using var database = await DisposableSqlDatabase.CreateAsync();
        var (setup, services) = Started(byLicence: true, database.NewContext());
        await using var owned = services;
        using var elsewhere = new CustomerInstall(_vendor.Trusted);
        elsewhere.Signals = FakeSignals.OtherMachine();
        var key = (await _install.Manager.CurrentRequestAsync()).Key;
        setup.Opens(key);
        Assert.Equal(key, (await File.ReadAllTextAsync(setup.FilePath)).Trim());   // for the last page of the installer

        byte[] FileFor(string request) => System.Text.Encoding.UTF8.GetBytes(_vendor.Issue(request, _vendor.Options() with { CustomerRef = "CUST-0001" }));
        var file = FileFor(key);
        var changed = (byte[])file.Clone();
        changed[file.Length / 2] ^= 1;
        async Task NothingIsMadeAsync(byte[]? refused, string password = Password)
        {
            var made = await CreateAsync(services, null, refused, password);
            Assert.Null(made!.User);
            Assert.Equal(password == Password, made.Refused != LicenseFailure.None);
            await using var db = database.NewContext();
            Assert.False(await db.Users.AnyAsync());
            Assert.Equal(LicenseState.ActivationRequired, (await _install.Manager.InspectAsync()).State);
        }
        await NothingIsMadeAsync(null);
        await NothingIsMadeAsync(changed);
        await NothingIsMadeAsync(FileFor((await elsewhere.Manager.CurrentRequestAsync()).Key));
        await NothingIsMadeAsync(file, "short");

        var chief = (await CreateAsync(services, null, file))!.User!;
        Assert.Equal(LicenseState.Active, (await _install.Manager.InspectAsync()).State);
        Assert.False(File.Exists(setup.FilePath));
        Assert.Null(await CreateAsync(services, null, file));
        await using var after = database.NewContext();
        Assert.Equal(chief.Id, Assert.Single(await after.Users.Select(u => u.Id).ToListAsync()));
        var events = await after.SecurityEvents.Where(e => e.EventType == RecoveryEventTypes.FirstAdministrator).OrderBy(e => e.SecurityEventId).ToListAsync();
        Assert.All(events, e => Assert.Equal(RecoveryMethods.Licence, e.Method));
        Assert.Equal([.. Enumerable.Repeat(RecoveryFailureReasons.LicenceRefused, 3), RecoveryFailureReasons.PasswordRejected, null], events.Select(e => e.FailureReason));
    }

    [Theory]
    [InlineData("en", true, "pems-key.pemsreq", "setup-code.txt")]
    [InlineData("fa", true, "فایل مجوز", "کد راه‌اندازی")]
    [InlineData("en", false, "setup-code.txt", "pems-key.pemsreq")]
    public async Task The_page_asks_for_the_licence_file_or_for_the_code_never_for_both(string culture, bool byLicence, string shown, string notShown)
    {
        var html = CodePagesRig.Html(await CodePagesRig.In(culture, () => CodePagesRig.Pages().ShowAsync(Controller(), "setup", new PEMS.Web.Definitions.CodePageData
        {
            Values = new Dictionary<string, string?> { ["licence"] = byLicence ? "yes" : "no" },
            Without = [byLicence ? "Code" : "Licence"],
            Parts = new Dictionary<string, object> { ["key"] = new { items = byLicence ? new[] { new { value = "the.key" } } : [] } }
        })));
        Assert.Contains(shown, html);
        Assert.DoesNotContain(notShown, html);
        Assert.Equal((byLicence, byLicence, !byLicence), (html.Contains("the.key"), html.Contains("name=\"Licence\""), html.Contains("name=\"Code\"")));
    }

    private sealed class AnyController : Microsoft.AspNetCore.Mvc.Controller;

    private static AnyController Controller() => new() { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };

    [Fact]
    public void After_too_many_wrong_codes_the_right_one_waits_too()
    {
        _code.Opens();
        for (var i = 0; i < SetupCode.Attempts; i++) Assert.Equal(CodeAnswer.Wrong, _code.Check("WRONG"));
        Assert.Equal(CodeAnswer.Wait, _code.Check(Written));
        using (Clock.At(new Later(SetupCode.Pause + TimeSpan.FromSeconds(1)))) Assert.Equal(CodeAnswer.Right, _code.Check(Written));
    }

    [Fact]
    public async Task An_installation_with_a_user_never_opens_the_setup()
    {
        var users = _services.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.True((await users.CreateAsync(new ApplicationUser { UserName = "someone", Email = "someone@example.com", FullName = "Someone" }, Password)).Succeeded);

        Assert.False(await IdentitySeeder.SeedAsync(_services));
        _code.Opens();   // another server beside this one made the user in the meantime
        Assert.False(await _services.GetRequiredService<FirstAdministrator>().IsMissingAsync(default));
        Assert.False(_code.IsOpen);
    }

    [Theory]
    [InlineData("text/html", 302)]
    [InlineData("application/json", 503)]
    public async Task Every_page_leads_to_the_setup_and_a_program_is_told_why(string accept, int status)
    {
        var (response, body) = await StatusPageTests.AnswerAsync("en", http => http.Request.Headers.Accept = accept, SetupGate.LeadAsync);
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(status == 302 ? "/setup" : "", response.Headers.Location.ToString());
        Assert.Equal(status == 503, body.Contains("no administrator yet"));
    }
}
