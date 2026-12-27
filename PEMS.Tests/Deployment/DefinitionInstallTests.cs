using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Deployment;

/// <summary>
/// SCRUM-1397: the install of a version is recorded with the hash of its content: the same content runs nothing, a run that stopped or told a problem is taken up by the next one, and two instances run
/// the parts once. With parts that only count; what the real parts write is compared with the way before by <c>SurfaceParityTests</c> (roles, permissions and grants of a new database).
/// </summary>
public sealed class DefinitionInstallTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pems-install-").FullName;
    private readonly string _name = "install-" + Guid.NewGuid().ToString("N");
    private readonly InMemoryDatabaseRoot _root = new();   // one store for every context, whatever services it was made with
    private readonly List<string> _ran = [];

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Ship(string file, string text) => File.WriteAllText(Path.Combine(_folder, file), text);

    private InstallContent Content(string? setting = null, params Assembly[] programs) => new(_folder, programs, [new("Features", setting)]);

    private InstallPart Part(string name, Func<InstallPartResult>? result = null)
        => new(name, (_, _) => { lock (_ran) _ran.Add(name); return Task.FromResult(result?.Invoke() ?? InstallPartResult.Done(name + " applied")); });

    private DefinitionInstall Install(Action<DbContextOptionsBuilder> database, params InstallPart[] parts)
    {
        var services = new ServiceCollection().AddDbContext<PEMSDbContext>(database).BuildServiceProvider();
        return new DefinitionInstall(services.GetRequiredService<IServiceScopeFactory>(), parts, Content(), StartLockOptions.Default, NullLogger<DefinitionInstall>.Instance);
    }

    private DefinitionInstall Install(params InstallPart[] parts) => Install(InMemory, parts);

    private void InMemory(DbContextOptionsBuilder options) => options.UseInMemoryDatabase(_name, _root);

    private PEMSDbContext Db()
    {
        var options = new DbContextOptionsBuilder<PEMSDbContext>();
        InMemory(options);
        return new PEMSDbContext(options.Options);
    }

    private async Task<List<AppliedPackage>> RecordsAsync()
    {
        await using var db = Db();
        return await db.AppliedPackages.AsNoTracking().OrderBy(p => p.AppliedPackageId).ToListAsync();
    }

    [Fact]
    public async Task The_same_content_runs_once_and_another_content_runs_again()
    {
        Ship("a.json", "{}");
        Assert.Contains("one applied", await Install(Part("one"), Part("two")).RunAsync("tester"));
        Assert.Equal(["one", "two"], _ran);
        var record = Assert.Single(await RecordsAsync());
        Assert.Equal((InstallRecord.Kind, Content().Hash, true, "tester"), (record.Kind, record.PackageHash, record.Succeeded, record.AppliedBy));

        Assert.Equal(DefinitionInstall.Unchanged, await Install(Part("one"), Part("two")).RunAsync(null));   // the second start
        Assert.Equal(2, _ran.Count);
        Assert.Single(await RecordsAsync());

        Ship("a.json", "{ }");
        await Install(Part("one")).RunAsync(null);
        Ship("a.json", "{}");
        await Install(Part("one")).RunAsync(null);   // back to the version before: only the newest record counts
        Assert.Equal(4, _ran.Count);
        Assert.Equal(3, (await RecordsAsync()).Count);
    }

    [Fact]
    public async Task A_run_that_stopped_is_taken_up_by_the_next_one()
    {
        var broken = true;
        InstallPart Two() => Part("two", () => broken ? throw new InvalidOperationException("no space left") : InstallPartResult.Done());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Install(Part("one"), Two(), Part("three")).RunAsync(null));
        var stopped = Assert.Single(await RecordsAsync());
        Assert.False(stopped.Succeeded);
        Assert.Contains("no space left", stopped.Summary);
        Assert.Equal(["one", "two"], _ran);

        broken = false;
        _ran.Clear();
        await Install(Part("one"), Two(), Part("three")).RunAsync(null);
        Assert.Equal(["one", "two", "three"], _ran);   // every part is idempotent, so all of them run again
        Assert.True(Assert.Single(await RecordsAsync()).Succeeded);
    }

    [Fact]
    public async Task A_first_install_stops_at_a_problem_and_an_update_goes_on()
    {
        List<string> told = ["the table x could not be made.", InstallNote.Kept("row 7 was changed by the customer.")];
        InstallPart One() => Part("one", () => new(null, told));
        var stopped = await Assert.ThrowsAsync<InvalidOperationException>(() => Install(One(), Part("two")).RunAsync(null));
        Assert.Contains("the table x could not be made.", stopped.Message);
        Assert.Equal(["one", "two"], _ran);   // the other parts ran, so the message names everything there is to repair
        Assert.False(Assert.Single(await RecordsAsync()).Succeeded);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Install(One()).RunAsync(null));   // the next start is still the first install

        told.RemoveAt(0);
        await Install(One()).RunAsync(null);   // a kept change is no problem
        Assert.True(Assert.Single(await RecordsAsync()).Succeeded);
    }

    /// <summary>An installation in use: it has an account.</summary>
    private async Task InUseAsync()
    {
        await using var db = Db();
        db.Users.Add(new PEMS.Persistence.Identity.ApplicationUser { UserName = "sara", FullName = "Sara Test" });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_problem_is_tried_again_at_every_start_and_a_kept_change_of_the_customer_is_not()
    {
        await InUseAsync();
        List<string> told = ["the table x could not be made.", InstallNote.Kept("row 7 was changed by the customer.")];
        InstallPart One() => Part("one", () => new(null, told));
        Assert.Contains("the table x could not be made.", await Install(One()).RunAsync(null));
        Assert.False(Assert.Single(await RecordsAsync()).Succeeded);

        told.RemoveAt(0);
        Assert.Contains("1 thing(s) of the customer kept", await Install(One()).RunAsync(null));
        Assert.True(Assert.Single(await RecordsAsync()).Succeeded);
        Assert.Equal(DefinitionInstall.Unchanged, await Install(One()).RunAsync(null));
        Assert.Equal(2, _ran.Count);
    }

    [Fact]
    public async Task What_did_not_follow_a_publish_opens_the_record_for_the_next_start()
    {
        await using (var db = Db())
        {
            await InstallRecord.ReopenAsync(db, "nothing is installed yet");
            Assert.False(await db.AppliedPackages.AnyAsync());
        }
        await Install(Part("one")).RunAsync(null);
        await using (var db = Db()) await InstallRecord.ReopenAsync(db, "a list was published and its rows were not written");
        Assert.Contains("a list was published", Assert.Single(await RecordsAsync()).Summary);
        await Install(Part("one")).RunAsync(null);
        Assert.Equal(["one", "one"], _ran);
        Assert.True(Assert.Single(await RecordsAsync()).Succeeded);
    }

    [Fact]
    public void The_hash_changes_with_a_file_its_place_a_program_or_a_setting()
    {
        Ship("a.json", "{}");
        var first = Content().Hash;
        Assert.Equal(first, Content().Hash);
        Assert.NotEqual(first, Content("on").Hash);
        Assert.NotEqual(first, Content(null, typeof(DefinitionInstallTests).Assembly).Hash);
        File.Move(Path.Combine(_folder, "a.json"), Path.Combine(_folder, "b.json"));
        Assert.NotEqual(first, Content().Hash);
        Assert.Contains(InstallContent.ProgramsOf(typeof(PEMS.Web.Definitions.InstallParts).Assembly), p => p == typeof(PEMSDbContext).Assembly);   // the programs the parts come from
    }

    [Fact]
    public async Task Two_instances_at_once_run_the_parts_once()
    {
        var master = ThrowawaySqlServer.ServerConnection();
        var name = ThrowawaySqlServer.NewName("PEMS_Install_");
        var connection = ThrowawaySqlServer.DatabaseConnection(master, name);
        try
        {
            await DatabaseInitializer.EnsureDatabaseExistsAsync(connection, new DatabaseInitializationOptions(), NullLogger.Instance);
            await using (var db = ThrowawaySqlServer.NewContext(connection))   // only the tables the record needs, in place of the whole chain of migrations
            {
                foreach (var table in new[] { "AppliedPackages", "AuditLogs" }) await db.Database.ExecuteSqlRawAsync(CreateOf(db, table));
                await db.Database.ExecuteSqlRawAsync("CREATE TABLE [AspNetUsers] ([Id] int NOT NULL)");   // a first install asks only whether there is an account
            }
            var slow = new InstallPart("slow", async (_, ct) => { lock (_ran) _ran.Add("slow"); await Task.Delay(300, ct); return InstallPartResult.Done(); });
            var told = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => Install(o => o.UseSqlServer(connection), slow).RunAsync(null))));
            Assert.Single(_ran);
            Assert.Single(told, DefinitionInstall.Unchanged);
        }
        finally { await ThrowawaySqlServer.DropAsync(master, name); }
    }

    /// <summary>The statement that makes <paramref name="table"/>, from the script of the model.</summary>
    private static string CreateOf(PEMSDbContext db, string table)
        => Regex.Split(db.Database.GenerateCreateScript(), @"^GO\s*$", RegexOptions.Multiline).Select(s => s.Trim()).Single(s => s.StartsWith($"CREATE TABLE [{table}] (", StringComparison.Ordinal));
}
