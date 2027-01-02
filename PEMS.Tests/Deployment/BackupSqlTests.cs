using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Checks;
using PEMS.Persistence.Recovery;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Deployment;

/// <summary>SCRUM-190: the whole way on a database made for it: make, restore both parts, and the trial database that is empty again.</summary>
public sealed class BackupSqlTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pems-backup-").FullName;

    public BackupSqlTests()
    {
        if (!OperatingSystem.IsWindows()) return;
        // the service of SQL Server writes into this folder, which goes at the end
        var (folder, everyone) = (new DirectoryInfo(_root), new SecurityIdentifier(WellKnownSidType.WorldSid, null));
        var rights = folder.GetAccessControl();
        rights.AddAccessRule(new FileSystemAccessRule(everyone, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        folder.SetAccessControl(rights);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private BackupStore Store(DisposableSqlDatabase sql, string uploads, long? freeMb = null, BackupPassword? password = null)
        => new(new BackupPlaces(Path.Combine(_root, "backups"), new Dictionary<string, string> { ["uploads"] = uploads }, null, _ => freeMb, File.Create, () => password,
                new EphemeralDataProtectionProvider().CreateProtector("test")),
            new DatabaseBackup(sql.ConnectionString, 10), NullLogger<BackupStore>.Instance);

    [Fact]
    public async Task A_backup_brings_back_the_rows_and_the_files_and_fills_the_trial_database()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        var uploads = Directory.CreateDirectory(Path.Combine(_root, "uploads")).FullName;
        var file = Path.Combine(uploads, "one.txt");
        await File.WriteAllTextAsync(file, "then");
        await sql.ScalarIntAsync("CREATE TABLE dbo.BackupProbe (Id int); INSERT dbo.BackupProbe VALUES (1); SELECT COUNT(*) FROM dbo.BackupProbe");
        var store = Store(sql, uploads);

        var made = await store.MakeAsync(BackupKind.Asked, "tester", default);
        Assert.Equal(BackupState.Good, made.State);
        Assert.Equal(made, Assert.Single(store.List()));

        Assert.Equal(1, await store.OnTrialAsync(made, _ => sql.ScalarIntAsync($"SELECT COUNT(*) FROM [{store.Trial}].dbo.BackupProbe"), default));
        Assert.Equal(0, await sql.ScalarIntAsync($"SELECT COUNT(*) FROM [{store.Trial}].sys.tables"));

        await sql.ScalarIntAsync("INSERT dbo.BackupProbe VALUES (2); SELECT COUNT(*) FROM dbo.BackupProbe");
        await File.WriteAllTextAsync(file, "now");
        var full = Store(sql, uploads, freeMb: 0);
        Assert.Contains("not enough space", (await full.RefusalAsync(made, [made.Migration!], default))!.Texts["en"]);
        Assert.Null(await store.RefusalAsync(made, [made.Migration!], default));

        var ended = await store.RestoreAsync(made.Id, "tester");
        Assert.Equal(RestoreState.Done, ended.State);
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM dbo.BackupProbe"));
        Assert.Equal("then", await File.ReadAllTextAsync(file));
        Assert.Equal(BackupKind.BeforeRestore, store.Find(ended.Fresh)!.Kind);
    }

    [Fact]
    public async Task An_encrypted_backup_comes_back_only_by_its_password_and_the_one_before_it_by_itself()   // SCRUM-1588
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        var uploads = Directory.CreateDirectory(Path.Combine(_root, "uploads")).FullName;
        await File.WriteAllTextAsync(Path.Combine(uploads, "one.txt"), "then");
        await sql.ScalarIntAsync("CREATE TABLE dbo.LockProbe (Id int); INSERT dbo.LockProbe VALUES (1); SELECT 1");
        var store = Store(sql, uploads, password: BackupPassword.Of("one long password"));
        string[] Open() => Directory.EnumerateFiles(Path.Combine(_root, "backups"), "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".bak") || f.EndsWith(".zip")).ToArray();

        var made = await store.MakeAsync(BackupKind.Asked, "tester", default);
        Assert.Equal((BackupState.Good, 0), (made.State, Open().Length));
        Assert.Null(await store.RefusalAsync(made, [made.Migration!], default));
        Assert.Null(store.KeyOf(made, null));
        Assert.Null(store.KeyOf(made, "another password"));
        await sql.ScalarIntAsync("INSERT dbo.LockProbe VALUES (2); SELECT 1");
        var refused = await store.RestoreAsync(made.Id, "tester");
        Assert.Equal((RestoreState.NotStarted, 2), (refused.State, await sql.ScalarIntAsync("SELECT COUNT(*) FROM dbo.LockProbe")));

        var ended = await store.RestoreAsync(made.Id, "tester", store.KeyOf(made, "one long password"));
        Assert.Equal((RestoreState.Done, 1, 0), (ended.State, await sql.ScalarIntAsync("SELECT COUNT(*) FROM dbo.LockProbe"), Open().Length));
        Assert.NotNull(store.KeyOf(store.Find(ended.Fresh)!, null));
        Assert.Equal(RestoreState.Done, (await store.RestoreAsync(ended.Fresh!, null)).State);
        Assert.Equal(2, await sql.ScalarIntAsync("SELECT COUNT(*) FROM dbo.LockProbe"));
    }

    [Fact]
    public async Task An_update_is_tried_on_a_copy_that_goes_again_and_one_that_loses_rows_is_refused()   // SCRUM-1584
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await sql.ScalarIntAsync("CREATE TABLE dbo.TrialProbe (Id int PRIMARY KEY, Name nvarchar(20)); INSERT dbo.TrialProbe VALUES (1, N'a'), (2, N'b'); SELECT COUNT(*) FROM dbo.TrialProbe");
        var trial = new UpdateTrial(Store(sql, Directory.CreateDirectory(Path.Combine(_root, "uploads")).FullName, password: BackupPassword.Of("one long password")), 10, NullLogger<UpdateTrial>.Instance);
        TrialSteps Steps(string statement, string? problem = null, Func<CancellationToken, Task<(string, string?)>>? before = null) => new(async (copy, ct) =>
        {
            await using var connection = new Microsoft.Data.SqlClient.SqlConnection(copy);
            await connection.OpenAsync(ct);
            await using var command = new Microsoft.Data.SqlClient.SqlCommand(statement, connection);
            await command.ExecuteNonQueryAsync(ct);
            return [statement];
        }, _ => Task.FromResult<IReadOnlyList<ServerCheck>>([problem is null ? UpdateCheck.Good(UpdateTrial.Definitions) : UpdateCheck.Stop(UpdateTrial.Definitions, problem)]), before);

        // what a cut leaves: a trial database whose restore never ended
        var cut = PEMS.Persistence.Initialization.DatabaseFacts.TrialOf(sql.Name);
        await sql.ScalarIntAsync($"CREATE DATABASE [{cut}]; SELECT 1");
        await sql.ScalarIntAsync($"ALTER DATABASE [{cut}] SET RECOVERY FULL; BACKUP DATABASE [{cut}] TO DISK = N'NUL'; BACKUP LOG [{cut}] TO DISK = N'NUL' WITH NORECOVERY; SELECT 1");

        var good = await trial.RunAsync(Steps("UPDATE dbo.TrialProbe SET Name = N'c'"), "tester", default);
        Assert.Equal((TrialState.Passed, true), (good.State, good.Rows >= 2));
        var lost = await trial.RunAsync(Steps("WITH one AS (SELECT TOP (1) * FROM dbo.TrialProbe) DELETE one"), "tester", default);
        Assert.Equal(TrialState.Refused, lost.State);
        Assert.Contains("dbo.TrialProbe: 2 rows before, 1 now", PEMS.UI.Abstractions.DefaultTexts.In(Assert.Single(lost.Checks, c => c.State == CheckState.Stop).Found, "en"));
        Assert.Equal(TrialState.Refused, (await trial.RunAsync(Steps("SELECT 1", "a problem"), "tester", default)).State);
        var stopped = await trial.RunAsync(Steps("SELECT 1 FROM dbo.Nothing", before: _ => Task.FromResult(("1", (string?)null))), "tester", default);
        Assert.Equal((TrialState.Refused, 3), (stopped.State, stopped.Checks.Count(c => c.State == CheckState.Open)));   // the rest says why it was not looked at
        // SCRUM-1592: the version before opens the copy, or says why not; that alone stops no update
        var back = await trial.RunAsync(Steps("SELECT 1", before: _ => Task.FromResult(("1", (string?)"no"))), "tester", default);
        Assert.Equal((TrialState.Passed, CheckState.Note), (back.State, back.Checks.Single(c => c.Key == UpdateTrial.WayBackKey).State));

        Assert.Equal(2, await sql.ScalarIntAsync("SELECT COUNT(*) FROM dbo.TrialProbe WHERE Name IN (N'a', N'b')"));
        Assert.Equal(0, await sql.ScalarIntAsync($"SELECT COUNT(*) FROM [{cut}].sys.tables"));
    }
}
