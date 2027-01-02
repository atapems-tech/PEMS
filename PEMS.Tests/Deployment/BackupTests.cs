using System.IO.Compression;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Persistence.Recovery;

namespace PEMS.Tests.Deployment;

/// <summary>SCRUM-190: which backups may go, what a backup of the data folder puts back, and a backup that is not as it was written. Without a
/// database.</summary>
public sealed class BackupTests : IDisposable
{
    private static readonly DateTime Now = new(2027, 1, 20, 12, 0, 0, DateTimeKind.Utc);
    private readonly string _root = Directory.CreateTempSubdirectory("pems-backup-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static BackupInfo Made(string id, int daysAgo, BackupKind kind = BackupKind.Planned, BackupState state = BackupState.Good)
        => new() { Id = id, CreatedAtUtc = Now.AddDays(-daysAgo), Kind = kind, State = state, Database = "Synthetic" };

    private static string Gone(int count, int days, DateTime? updateBeforeLast, params BackupInfo[] all)
        => string.Join(",", BackupRetention.TooMany(all, count, days, Now, updateBeforeLast).Select(b => b.Id));

    [Fact]
    public void Backups_go_by_number_and_by_age_but_never_the_newest_good_one()
    {
        Assert.Equal("c,d", Gone(2, 30, null, Made("a", 1), Made("b", 2), Made("c", 3), Made("d", 40)));
        Assert.Equal("b", Gone(5, 30, null, Made("a", 50), Made("b", 60)));
        Assert.Equal("old", Gone(1, 30, null, Made("broken", 1, state: BackupState.Broken), Made("good", 50), Made("old", 60)));
    }

    [Fact]
    public void A_backup_before_an_update_stays_until_the_next_update_is_done()
    {
        BackupInfo[] all = [Made("new", 1), Made("way-back", 90, BackupKind.BeforeUpdate), Made("older-way-back", 200, BackupKind.BeforeUpdate)];
        Assert.Equal("", Gone(1, 30, null, all));
        Assert.Equal("older-way-back", Gone(1, 30, Now.AddDays(-199), all));
    }

    [Fact]
    public void What_was_made_for_a_way_back_stays_as_long_as_it_is_offered()   // SCRUM-1594
    {
        BackupInfo[] all = [Made("new", 0), Made("before", 2, BackupKind.BeforeUpdate), Made("of-the-way-back", 1, BackupKind.BeforeWayBack), Made("older", 5, BackupKind.BeforeUpdate)];
        string Gone(int hours) => string.Join(",", BackupRetention.TooMany(all, 1, 0, Now, Now, TimeSpan.FromHours(hours)).Select(b => b.Id));
        Assert.Equal("older", Gone(72));
        Assert.Equal("before,of-the-way-back,older", string.Join(",", Gone(0).Split(',').Order()));
    }

    private string Put(string path, string text)
    {
        var full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return full;
    }

    private DataArchive Archive(Func<string, Stream>? privateFile = null)
        => new(new[] { "uploads", "secrets", "logs" }.ToDictionary(n => n, n => Path.Combine(_root, n)), privateFile ?? File.Create);

    [Fact]
    public async Task The_folders_hold_again_what_the_backup_holds_and_nothing_else()
    {
        var (kept, gone, log) = (Put("uploads/a/one.txt", "first"), Put("uploads/two.txt", "second"), Put("logs/today.txt", "then"));
        Put("secrets/own.env", "S=1");
        var zip = Path.Combine(_root, "data.zip");
        var (hash, unpacked) = await Archive().WriteAsync(zip, default);
        Assert.Equal((await DataArchive.HashAsync(zip, default), 18L), (hash, unpacked));

        File.WriteAllText(kept, "changed");
        File.Delete(gone);
        File.WriteAllText(log, "now");
        var later = Put("uploads/later.txt", "new");
        var madePrivate = new List<string>();
        await Archive(path => { madePrivate.Add(Path.GetFileName(path)); return File.Create(path); }).ReadAsync(zip, default);

        Assert.Equal(("first", "second", "now"), (File.ReadAllText(kept), File.ReadAllText(gone), File.ReadAllText(log)));
        Assert.False(File.Exists(later));
        Assert.Equal("own.env.new", Assert.Single(madePrivate));
    }

    [Fact]
    public async Task A_file_outside_its_folder_is_refused()
    {
        var zip = Path.Combine(_root, "data.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var to = new StreamWriter(archive.CreateEntry("uploads/../outside.txt").Open())) to.Write("x");
        await Assert.ThrowsAsync<InvalidDataException>(() => Archive().ReadAsync(zip, default));
        Assert.False(File.Exists(Path.Combine(_root, "outside.txt")));
    }

    /// <summary>The address of the database leads nowhere: what is refused here is refused before anybody asks it.</summary>
    private BackupStore Store() => new(new BackupPlaces(Path.Combine(_root, "backups"), new Dictionary<string, string>(), null, _ => null, File.Create),
        new DatabaseBackup("Server=nowhere.invalid;Database=Synthetic;Connect Timeout=1", 1), NullLogger<BackupStore>.Instance);

    private BackupStore StoreWith(string state)
    {
        Put("backups/one/backup.json", $$"""{ "Id": "one", "CreatedAtUtc": "2027-01-20T12:00:00Z", "State": "{{state}}", "Database": "Synthetic", "Migration": "20270101000000_Last", "FilesHash": "AA" }""");
        Put("backups/one/data.zip", "damaged");
        return Store();
    }

    [Theory]
    [InlineData("Broken", "20270101000000_Last", "not good")]
    [InlineData("Good", "20260101000000_Older", "newer version")]
    [InlineData("Good", "20270101000000_Last", "not there")]
    public async Task A_backup_that_cannot_come_back_says_why(string state, string known, string told)
    {
        var store = StoreWith(state);
        Assert.Contains(told, (await store.RefusalAsync(store.Find("one")!, [known], default))!.Texts["en"]);
    }

    [Fact]
    public async Task A_damaged_backup_changes_nothing_and_a_cut_restore_that_had_not_begun_is_closed()
    {
        var ended = await StoreWith("Good").RestoreAsync("one", "admin");
        Assert.Equal((RestoreState.NotStarted, (string?)null), (ended.State, ended.Fresh));
        Assert.Equal(ended, Store().LastRestore);

        Put("backups/restore.json", """{ "Backup": "one", "Fresh": null, "AtUtc": "2027-01-20T12:00:00Z", "By": "admin", "State": "Running" }""");
        Assert.Equal(RestoreState.NotStarted, (await Store().TakeUpAsync(default))!.State);
        Assert.Null(await Store().TakeUpAsync(default));
    }
}
