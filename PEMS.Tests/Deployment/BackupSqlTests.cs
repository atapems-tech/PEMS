using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Persistence.Recovery;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Deployment;

/// <summary>SCRUM-190: the whole way on a database made for it: make, restore both parts, and a copy beside it that goes again.</summary>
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

    private BackupStore Store(DisposableSqlDatabase sql, string uploads, long? freeMb = null)
        => new(new BackupPlaces(Path.Combine(_root, "backups"), new Dictionary<string, string> { ["uploads"] = uploads }, null, _ => freeMb, File.Create),
            new DatabaseBackup(sql.ConnectionString, 10), NullLogger<BackupStore>.Instance);

    [Fact]
    public async Task A_backup_brings_back_the_rows_and_the_files_and_can_stand_beside_as_a_copy()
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

        var copy = await store.RestoreCopyAsync(made, default);
        try { Assert.Equal(1, await sql.ScalarIntAsync($"SELECT COUNT(*) FROM [{copy}].dbo.BackupProbe")); }
        finally { await store.DropCopyAsync(copy, default); }
        Assert.Equal(0, await sql.ScalarIntAsync("SELECT COUNT(*) FROM sys.databases WHERE name = @name", ("@name", copy)));
        await Assert.ThrowsAsync<ArgumentException>(() => store.DropCopyAsync(sql.Name, default));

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
    public async Task An_update_is_tried_on_a_copy_that_goes_again_and_one_that_loses_rows_is_refused()   // SCRUM-1584
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await sql.ScalarIntAsync("CREATE TABLE dbo.TrialProbe (Id int PRIMARY KEY, Name nvarchar(20)); INSERT dbo.TrialProbe VALUES (1, N'a'), (2, N'b'); SELECT COUNT(*) FROM dbo.TrialProbe");
        var trial = new UpdateTrial(Store(sql, Directory.CreateDirectory(Path.Combine(_root, "uploads")).FullName), sql.ConnectionString, 10, NullLogger<UpdateTrial>.Instance);
        TrialSteps Steps(string statement, string? problem = null) => new(async (copy, ct) =>
        {
            await using var connection = new Microsoft.Data.SqlClient.SqlConnection(copy);
            await connection.OpenAsync(ct);
            await using var command = new Microsoft.Data.SqlClient.SqlCommand(statement, connection);
            await command.ExecuteNonQueryAsync(ct);
            return [statement];
        }, _ => Task.FromResult(problem));

        // what a cut leaves: a copy whose restore never ended
        var cut = sql.Name + "_trial_0a1b2c3d";
        await sql.ScalarIntAsync($"CREATE DATABASE [{cut}]; SELECT 1");
        await sql.ScalarIntAsync($"ALTER DATABASE [{cut}] SET RECOVERY FULL; BACKUP DATABASE [{cut}] TO DISK = N'NUL'; BACKUP LOG [{cut}] TO DISK = N'NUL' WITH NORECOVERY; SELECT 1");

        var good = await trial.RunAsync(Steps("UPDATE dbo.TrialProbe SET Name = N'c'"), "tester", default);
        Assert.Equal((TrialState.Passed, true), (good.State, good.Rows >= 2));
        var lost = await trial.RunAsync(Steps("WITH one AS (SELECT TOP (1) * FROM dbo.TrialProbe) DELETE one"), "tester", default);
        Assert.Equal((TrialState.Refused, "dbo.TrialProbe: 2 rows before, 1 now"), (lost.State, Assert.Single(lost.Lines)));
        Assert.Equal(TrialState.Refused, (await trial.RunAsync(Steps("SELECT 1", "a problem"), "tester", default)).State);
        Assert.Equal(TrialState.Refused, (await trial.RunAsync(Steps("SELECT 1 FROM dbo.Nothing"), "tester", default)).State);

        Assert.Equal(2, await sql.ScalarIntAsync("SELECT COUNT(*) FROM dbo.TrialProbe WHERE Name IN (N'a', N'b')"));
        Assert.Equal(0, await sql.ScalarIntAsync("SELECT COUNT(*) FROM sys.databases WHERE name LIKE @name", ("@name", sql.Name + "[_]trial%")));
    }
}
