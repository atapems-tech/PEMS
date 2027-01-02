using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Data.SqlClient;
using PEMS.Shared.Configuration;
using PEMS.Web.Installing;

namespace PEMS.Tests.Installing;

/// <summary>SCRUM-186: what the installer does on a server, with a server that only notes what it is told.</summary>
public sealed class InstallationTests : IDisposable
{
    private const string Secret = "S3cret;of=the database";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pems-install-" + Guid.NewGuid().ToString("N"));
    private readonly Machine _machine = new();
    private readonly StringWriter _screen = new();

    private string Source => Path.Combine(_root, "source");
    private string Programs => Path.Combine(_root, "program");
    private string Data => Path.Combine(_root, "data");
    private string Installed => Path.Combine(Programs, "versions", "1.2.3", "PEMS.Web.exe");

    public InstallationTests()
    {
        Directory.CreateDirectory(Path.Combine(Source, "env"));
        File.WriteAllText(Path.Combine(Source, "PEMS.Web.exe"), "new");
        File.WriteAllText(Path.Combine(Source, "PEMS.Updater.exe"), "new");
        File.WriteAllText(Path.Combine(Source, "env", "production.env"), "A=1");
        Directory.CreateDirectory(Path.Combine(Source, "wwwroot", "agreement"));
        File.WriteAllText(Path.Combine(Source, "wwwroot", "agreement", "agreement.en.txt"), "PEMS\r\n\r\nVersion 1.0, 2 January 2027\r\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class Machine : IMachine
    {
        public Dictionary<string, IReadOnlyDictionary<string, string>> Services { get; } = new();
        public List<string> Ports { get; } = [];
        public List<string> Databases { get; } = [];
        public Dictionary<string, IReadOnlyList<string>> Rights { get; } = new();
        public (string, string?)? State { get; set; } = ("Ready", null);

        public List<InstallAnswers> Others { get; } = [];
        public Dictionary<string, Uri> Menu { get; } = new();

        public IReadOnlyList<InstallAnswers> Installed() => Others;
        public void PutInMenu(string name, Uri address) => Menu[name] = address;
        public void TakeFromMenu(string name) => Menu.Remove(name);
        public bool HasService(string name) => Services.ContainsKey(name);
        public Task MakeServiceAsync(string name, string program, IReadOnlyDictionary<string, string> environment, CancellationToken ct, bool ofWindows = false)
        {
            Assert.True(File.Exists(program));
            Assert.Equal(name.EndsWith("-Updater", StringComparison.Ordinal), ofWindows);
            Services.Add(name, environment);
            return Task.CompletedTask;
        }
        public Task DeleteServiceAsync(string name) { Services.Remove(name); return Task.CompletedTask; }
        public Task StopServiceAsync(string name) => Task.CompletedTask;
        public void StartService(string name) => Assert.True(HasService(name));
        public bool IsStopped(string name) => false;
        public void Protect(string folder, IReadOnlyList<string> accounts, bool readers = false) => Rights[folder] = accounts;
        public bool Allow(string folder, string account) => true;
        public Dictionary<string, string> Keys { get; } = new();
        public void LetUseLicenceKey(string instance, string account) => Keys[instance] = account;
        public Task OpenDatabaseAsync(string connectionString, string account, CancellationToken ct) { Databases.Add(account); return Task.CompletedTask; }
        public Task OpenPortAsync(string rule, int port, CancellationToken ct) { Ports.Add(rule); return Task.CompletedTask; }
        public Task ClosePortAsync(string rule) { Ports.Remove(rule); return Task.CompletedTask; }
        public Task<(string State, string? Reason)?> StateAsync(int port, CancellationToken ct) => Task.FromResult(State);
    }

    private InstallAnswers Answers(params (string Name, string Value)[] more) => new(new Dictionary<string, string>
    {
        ["Install:ProgramFolder"] = Programs, ["Data:Directory"] = Data, ["Install:Address"] = "https://pems.example.com", ["Install:Firewall"] = "yes",
    }.Concat(more.Select(m => KeyValuePair.Create(m.Name, m.Value))).ToDictionary());

    private Installation Of(InstallAnswers answers) => new(answers, _machine, new InstallLog(_screen, answers.Secrets), Source, new Version(1, 2, 3)) { Look = TimeSpan.FromMilliseconds(1) };

    private Dictionary<string, string> Kept() => EnvFiles.LoadFolders(Path.Combine(Data, "settings"), Path.Combine(Data, "secrets"))!.Values.ToDictionary();

    [Fact]
    public async Task An_installation_makes_the_service_the_rights_the_certificate_and_the_settings()
    {
        var answers = Answers(("Install:DatabaseServer", @"db\one"), ("Install:DatabaseUser", "pems"), ("Install:DatabasePassword", Secret));
        Assert.Empty(answers.Wrong());

        await Of(answers).InstallAsync(default);

        Assert.True(File.Exists(Installed));
        Assert.Equal(("production", Data, "PEMS"), (_machine.Services["PEMS"]["PEMS_ENV"], _machine.Services["PEMS"]["Data__Directory"], _machine.Services["PEMS"]["PEMS_INSTANCE"]));
        Assert.Equal(["PEMS", "PEMS-Updater"], _machine.Services.Keys.Order());
        Assert.Equal([@"NT SERVICE\PEMS"], _machine.Rights[Data]);
        Assert.Equal(@"NT SERVICE\PEMS", _machine.Keys["PEMS"]);   // the service may make no machine key itself
        Assert.Empty(_machine.Databases);   // an account of SQL Server was given
        var kept = Kept();
        Assert.Equal(Secret, new SqlConnectionStringBuilder(kept["ConnectionStrings:PEMSConnection"]).Password);
        using var certificate = X509CertificateLoader.LoadPkcs12FromFile(kept["Kestrel:Certificates:Default:Path"], kept["Kestrel:Certificates:Default:Password"]);
        Assert.True(certificate.MatchesHostname("pems.example.com"));
        Assert.DoesNotContain(Secret, _screen.ToString() + File.ReadAllText(Path.Combine(Programs, "installation.env")) + File.ReadAllText(Path.Combine(Data, "settings", "installation.env")));
    }

    [Fact]   // SCRUM-404
    public async Task A_first_installation_needs_the_agreement_and_keeps_which_one_was_accepted_and_when()
    {
        Assert.Contains("Install__Agreement", Assert.Single(Answers().Wrong(first: true)));
        Assert.Contains("Install__Agreement", Assert.Single(Answers(("Install:Agreement", "yes")).Wrong(first: true)));
        var answers = Answers(("Install:Agreement", "accepted"));
        Assert.Empty(answers.Wrong(first: true));

        await Of(answers).InstallAsync(default);

        var kept = new Microsoft.Extensions.Configuration.ConfigurationManager();
        foreach (var (key, value) in Kept()) kept[key] = value;
        Assert.Matches(@"^(Version|نسخه‌ی) 1\.0, ", Agreement.Line(kept));
        Assert.Null(Agreement.Line(new Microsoft.Extensions.Configuration.ConfigurationManager()));
    }

    [Theory]
    [InlineData("en", "Version ")]
    [InlineData("fa", "نسخه‌ی ")]
    public void Both_shipped_texts_of_the_agreement_have_the_same_version(string language, string version)   // the note of an installation takes it from the English one
    {
        var text = File.ReadAllText(Path.Combine(PEMS.Tests.TestSupport.SupportedReleases.RepoRoot(), "PEMS.Web", "wwwroot", "agreement", $"agreement.{language}.txt"));
        Assert.Contains(version + (language == "fa" ? "۱٫۰" : "1.0"), text);
    }

    [Fact]
    public async Task A_start_that_fails_takes_every_step_back_and_leaves_the_data_folder()
    {
        _machine.State = ("Stopped", "the disk is full");
        var failed = await Assert.ThrowsAsync<InstallStop>(() => Of(Answers()).InstallAsync(default));

        Assert.Equal("the disk is full", failed.Message);
        Assert.Empty(_machine.Services);
        Assert.Empty(_machine.Ports);
        Assert.False(File.Exists(Installed));
        Assert.True(Directory.Exists(Data));
        Assert.Empty(Directory.GetFiles(Data, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_repair_brings_the_files_back_and_a_removal_leaves_data_and_says_where_it_is()
    {
        await Of(Answers()).InstallAsync(default);
        Assert.Equal([@"NT SERVICE\PEMS"], _machine.Databases);
        var record = InstallAnswers.Read(Path.Combine(Programs, "installation.env"));
        Assert.Empty(record.Wrong());
        File.WriteAllText(Installed, "broken");

        await Of(record).RepairAsync(default);
        Assert.Equal("new", File.ReadAllText(Installed));
        Assert.Single(Directory.GetDirectories(Path.Combine(Programs, "versions")));

        File.WriteAllText(Installed, "works");
        _machine.State = ("Stopped", "no");
        await Assert.ThrowsAsync<InstallStop>(() => Of(record).RepairAsync(default));
        Assert.Equal("works", File.ReadAllText(Installed));   // the files before the repair are back

        await Of(record).RemoveAsync();
        Assert.Empty(_machine.Services);
        Assert.Empty(_machine.Ports);
        Assert.NotEmpty(Kept());
        Assert.Contains(Data, _screen.ToString());
        Assert.Contains("PEMSDB", _screen.ToString());
    }

    [Theory]   // SCRUM-1591
    [InlineData("en", "Step 1 of 8: ", "The reason: the disk is full")]
    [InlineData("fa", "\u202Bمرحلهٔ 1 از 8: ", "دلیل: the disk is full")]
    public async Task Each_step_is_told_at_once_and_the_last_page_gets_a_report(string language, string first, string why)
    {
        var (page, logs) = (Path.Combine(_root, "page.txt"), Path.Combine(Data, "logs"));
        var answers = Answers(("Install:DatabaseUser", "pems"), ("Install:DatabasePassword", Secret));
        await new Installation(answers, _machine, new InstallLog(_screen, answers.Secrets), Source, PEMS.Shared.Configuration.ProductBuild.Of(typeof(Installation).Assembly).Version)
            { Look = TimeSpan.FromMilliseconds(1) }.InstallAsync(default);
        async Task<(int Ended, string[] Page, string Screen)> Repair()
        {
            var screen = new StringWriter();
            var ended = await InstallCommand.RunAsync("repair", answers, _machine, new InstallLog(screen, answers.Secrets, logs, language), page, default, Source);
            return (ended, File.ReadAllLines(page, System.Text.Encoding.Unicode), screen.ToString());
        }

        var good = await Repair();
        Assert.Equal((0, "https://pems.example.com"), (good.Ended, good.Page[0]));
        Assert.Contains(good.Page, line => line.Contains(Data, StringComparison.Ordinal));

        _machine.State = ("Stopped", "the disk is full");
        var bad = await Repair();
        Assert.Equal((1, ""), (bad.Ended, bad.Page[0]));
        Assert.Contains(why, bad.Page);
        Assert.Contains(bad.Page, line => line.Contains(Path.Combine(logs, "install.log"), StringComparison.Ordinal));
        Assert.Contains(good.Screen.Split(Environment.NewLine), line => line.StartsWith(first, StringComparison.Ordinal));
        Assert.Contains(" The reason: the disk is full", File.ReadAllText(Path.Combine(logs, "install.log")));   // the log is for the supplier
    }

    [Fact]
    public async Task A_test_beside_the_real_one_has_its_own_parts_and_says_that_it_is_a_test()   // SCRUM-1582
    {
        var first = new InstallAnswers(new Dictionary<string, string> { ["Install:Address"] = "https://pems.example.com" });
        Assert.Equal((443, "PEMSDB", "PEMS"), (first.Port, first.DatabaseName, first.MenuName));
        _machine.Others.Add(first);
        var test = Answers(("Install:Instance", "PEMS-Test"), ("Install:Test", "yes"));
        Assert.Equal(("PEMSDB_Test", "PEMS-Test"), (test.DatabaseName, test.ForChecks()["PEMS_INSTANCE"]));
        Assert.True(test.Port >= 8443);

        await Of(test).InstallAsync(default);

        Assert.All(new[] { "PEMS-Test", "PEMS-Test-Updater" }, name => Assert.Equal(("PEMS-Test", "yes"), (_machine.Services[name]["PEMS_INSTANCE"], _machine.Services[name]["PEMS_TEST"])));
        Assert.Equal(["PEMS (PEMS-Test) - test"], _machine.Menu.Keys);
        var record = InstallAnswers.Read(Path.Combine(Programs, "installation.env"));
        Assert.Equal((true, test.Port), (record.IsTest, record.Port));
        await Of(record).RemoveAsync();
        Assert.Empty(_machine.Menu);
    }

    [Theory]
    [InlineData("Install:Port", "443")]
    [InlineData("Install:DatabaseName", "PEMSDB")]
    public async Task What_another_installation_has_is_not_taken(string name, string value)
    {
        _machine.Others.Add(new InstallAnswers(new Dictionary<string, string>()));
        await Assert.ThrowsAsync<InstallStop>(() => Of(Answers(("Install:Instance", "PEMS-Test"), (name, value))).InstallAsync(default));
        Assert.Empty(_machine.Services);
        Assert.False(Directory.Exists(Programs));
    }

    [Theory]
    [InlineData("Install:Port", "0")]
    [InlineData("Install:Address", "http://pems.example.com")]
    [InlineData("Install:Instance", "two words")]
    [InlineData("Install:Certificate", "own")]
    [InlineData("Data:Directory", "data")]
    [InlineData("Seed:Admin:Password", "x")]
    public void An_answer_that_cannot_be_used_is_named(string name, string value)
        => Assert.NotEmpty(new InstallAnswers(new Dictionary<string, string> { [name] = value }).Wrong());

    [Fact]
    public void The_data_folder_does_not_lie_in_the_program_folder()
        => Assert.NotEmpty(new InstallAnswers(new Dictionary<string, string> { ["Install:ProgramFolder"] = Programs, ["Data:Directory"] = Path.Combine(Programs, "data") }).Wrong());

    [Fact]
    public void A_certificate_file_without_its_key_or_password_is_refused()
    {
        var (file, open) = ServerCertificate.Make("pems.example.com", "right");
        var (pfx, cer) = (Path.Combine(_root, "own.pfx"), Path.Combine(_root, "own.cer"));
        File.WriteAllBytes(pfx, file);
        File.WriteAllBytes(cer, open);
        Assert.Equal(file, ServerCertificate.Read(pfx, "right"));
        Assert.ThrowsAny<CryptographicException>(() => ServerCertificate.Read(pfx, "wrong"));
        Assert.ThrowsAny<CryptographicException>(() => ServerCertificate.Read(cer, null));
    }

    [Theory]
    [InlineData(".", @"NT SERVICE\MSSQLSERVER")]
    [InlineData(@"localhost\SQLEXPRESS", @"NT SERVICE\MSSQL$SQLEXPRESS")]
    [InlineData("db-01,1433", null)]
    public void The_account_of_a_database_server_here_may_write_the_backups(string server, string? account) => Assert.Equal(account, Installation.DatabaseAccount(server));
}
