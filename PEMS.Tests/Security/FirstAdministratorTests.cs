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
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Tests.Web;
using PEMS.Web.Configuration;
using PEMS.Web.Security;

namespace PEMS.Tests.Security;

/// <summary>SCRUM-411: the first administrator is made with the setup code of the server, once, and never where there is a user.</summary>
public sealed class FirstAdministratorTests : IDisposable
{
    private const string Password = "Chosen@pass67890";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pems-setup-" + Guid.NewGuid().ToString("N"));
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
        _code = new SetupCode(new DataFolders(_folder), new Env(_folder), NullLogger<SetupCode>.Instance);
        var services = new ServiceCollection();
        services.AddSingleton(PemsDbContextFactory.CreateInMemory("setup_" + Guid.NewGuid().ToString("N")));
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddLogging();
        services.AddDataProtection();
        services.AddIdentityCore<ApplicationUser>(o => o.Password.RequiredLength = 8)
            .AddRoles<ApplicationRole>().AddEntityFrameworkStores<PEMSDbContext>().AddDefaultTokenProviders();
        services.AddSingleton(_code);
        services.AddSingleton<FirstAdministrator>();
        _services = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _services.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private string Written => File.ReadAllText(_code.FilePath).Trim();

    private Task<FirstAdministratorResult?> CreateAsync(string? code, string password = Password)
        => _services.GetRequiredService<FirstAdministrator>().CreateAsync(code, new AdminSeedSettings("chief", "chief@example.com", password), "127.0.0.1", default);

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
        Assert.Equal(CodeAnswer.Wrong, (await CreateAsync("WRONG-CODE"))!.Code);
        var weak = await CreateAsync(Written, "short");
        Assert.Contains(weak!.Errors, e => e.Code.Contains("Password", StringComparison.Ordinal));
        Assert.True(_code.IsOpen);

        var db = _services.GetRequiredService<PEMSDbContext>();
        Assert.False(await db.Users.AnyAsync());
        var events = await db.SecurityEvents.OrderBy(e => e.SecurityEventId).ToListAsync();
        Assert.Equal([RecoveryFailureReasons.InvalidCode, RecoveryFailureReasons.PasswordRejected], events.Select(e => e.FailureReason));
        Assert.All(events, e => Assert.Equal((RecoveryEventTypes.FirstAdministrator, RecoveryMethods.SetupCode, null), (e.EventType, e.Method, e.TargetUserName)));
    }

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
