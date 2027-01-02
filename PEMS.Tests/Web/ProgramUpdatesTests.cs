using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Licensing.Formats;
using PEMS.Persistence.Initialization;
using PEMS.Persistence.Recovery;
using PEMS.Shared.Updates;
using PEMS.UI.Abstractions;
using PEMS.Web.Configuration;
using PEMS.Web.Updates;

namespace PEMS.Tests.Web;

/// <summary>SCRUM-189, SCRUM-292: the part of the program in an update, in folders of its own; no database and no service.</summary>
public sealed class ProgramUpdatesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pems-updates-" + Guid.NewGuid().ToString("N"));

    public ProgramUpdatesTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private ProgramUpdates Of(string version) => new(Path.Combine(_root, "updates"), Path.Combine(_root, "program", "versions", version), version);
    private UpdateStateFile States => new(Path.Combine(_root, "updates"));

    private void Stands(UpdateStage stage) => States.Write(new UpdateState { File = "u.pemsupdate", From = "2027.1.0", To = "2027.2.0" }.Goes(stage, DateTime.UtcNow));

    private static UpdateStart StartOf(ProgramUpdates updates, ProgramStart start)
        => new(updates, start, BackupStore.DatabaseOnly("", 1, null, NullLogger<BackupStore>.Instance), null!, null!, null!, null!, NullLogger<UpdateStart>.Instance);

    [Fact]
    public async Task A_file_comes_in_pieces_and_one_that_is_sent_again_replaces_itself()
    {
        var updates = Of("2027.1.0");
        Task<bool> Send(string text, long at) => updates.TakePieceAsync(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(text)), at, 6, default);

        Assert.True(await Send("abc", 0));
        Assert.True(await Send("xxx", 3));
        Assert.True(await Send("def", 3));
        Assert.False(await Send("ghi", 9));
        Assert.True(updates.Begins("admin"));
        Assert.Equal("abcdef", File.ReadAllText(updates.FileOf(updates.Now!)));
        Assert.Equal((UpdateStage.Uploaded, "admin"), (updates.Now!.Stage, updates.Now.By));

        Assert.True(await Send("abc", 0));
        Assert.False(updates.Begins("admin"));   // one at a time
        Assert.True(updates.Goes(UpdateStage.Uploaded, UpdateStage.Refused, "GivenUp"));
        Assert.False(updates.Goes(UpdateStage.Uploaded, UpdateStage.Checked));   // a check that ends after that changes nothing
        Assert.True(updates.Begins("admin"));
    }

    [Fact]
    public void An_update_that_is_over_is_kept_once_and_its_file_goes()   // SCRUM-291
    {
        var updates = Of("2027.1.0");
        Stands(UpdateStage.Tried);
        File.WriteAllText(updates.FileOf(updates.Now!), "update");
        updates.Close();
        Assert.Empty(updates.Ended);   // it is not over

        Assert.True(updates.Goes(UpdateStage.Tried, UpdateStage.Refused, "GivenUp"));
        var file = updates.FileOf(updates.Now!);
        updates.Close();
        Assert.False(File.Exists(file));
        updates.Close();
        var kept = Assert.Single(Of("2027.1.0").Ended);
        Assert.Equal((UpdateStage.Refused, "GivenUp", "2027.2.0"), (kept.Result, kept.Fault, kept.To));

        File.WriteAllText(file, "update");   // a cut before the file went
        updates.Close();
        Assert.Single(updates.Ended);
    }

    [Theory]
    [InlineData("2027.3.0", "2027.1.0", null, null, null)]
    [InlineData("2027.1.0", "2026.9.0", null, "Older", "2027.1.0")]
    [InlineData("2027.3.0", "2027.2.0", "2027.1.0", "OtherOrigin", "2027.2.0")]
    [InlineData("2028.1.0", "2027.2.0", "2027.2.0", "StepFirst", "2027.2.0")]
    public void A_way_that_is_not_supported_is_refused_with_the_version_that_comes_first(string to, string from, string? oldest, string? fault, string? detail)
    {
        var way = UpdateWatch.Way(new ProductList { Kind = PackageKind.Update, Product = to, OldestOrigin = oldest, From = new ListOrigin(from, "hash") }, "2027.1.0");
        Assert.Equal((fault, detail), (way?.Fault, way?.Detail));
    }

    [Fact]
    public void Every_reason_of_a_refused_file_has_a_text()
        => Assert.All(Enum.GetNames<UpdateProblem>(), p => Assert.NotEmpty(DefaultTexts.Format("update.fault." + p, "file", "2027.1.0").Texts["en"]));

    [Fact]
    public async Task The_old_version_stays_closed_until_the_updater_has_decided()
    {
        Stands(UpdateStage.Saved);
        var start = new ProgramStart();
        var waits = StartOf(Of("2027.1.0"), start).TakeUpAsync(default);
        Assert.False(waits.IsCompleted);
        Assert.Equal(StartState.Updating, start.Now.State);

        Stands(UpdateStage.Refused);
        Assert.False(await waits.WaitAsync(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task The_new_version_opens_only_when_the_update_is_done()
    {
        Stands(UpdateStage.Switched);
        var start = new ProgramStart();
        var update = StartOf(Of("2027.2.0"), start);
        Assert.False(await update.TakeUpAsync(default));
        var waits = update.ConfirmAsync(default);
        Assert.False(waits.IsCompleted);
        Assert.Equal((StartState.Updated, false), (start.Now.State, start.IsReady));

        Stands(UpdateStage.Done);
        await waits.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task An_update_that_needs_help_does_not_open_the_new_version()
    {
        Stands(UpdateStage.NeedsHelp);
        await Assert.ThrowsAsync<StartStopException>(() => StartOf(Of("2027.2.0"), new ProgramStart()).TakeUpAsync(default));
    }
}
