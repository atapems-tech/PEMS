using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Checks;
using PEMS.Licensing.Formats;
using PEMS.Persistence.Initialization;
using PEMS.Persistence.Recovery;
using PEMS.Shared.Updates;
using PEMS.Tests.TestSupport;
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
        => new(updates, start, BackupStore.DatabaseOnly("", 1, null, NullLogger<BackupStore>.Instance), null!, null!, null!, new(), NullLogger<UpdateStart>.Instance);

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

    [Theory]   // SCRUM-1591
    [InlineData("en", UpdateStage.Done, "4:05 minutes", "548 tables with 24,752 rows")]
    [InlineData("fa", UpdateStage.WentBack, "۴:۰۵ دقیقه", "548 جدول با 24,752 سطر")]
    public async Task The_page_says_how_long_a_step_goes_on_and_closes_with_a_report(string culture, UpdateStage end, string closed, string compared)
    {
        var updates = Of("2027.1.0");
        Directory.CreateDirectory(updates.Program);
        File.WriteAllText(Path.Combine(_root, "program", InstalledNames.Record), "");
        var licence = new PEMS.Licensing.LicenseManager(new(false, "", 24, 24, 5, 30, 24, "", "", ""), null!, null!, null!, null!);
        async Task<string> Page() => CodePagesRig.Html(await CodePagesRig.In(culture, () => new PEMS.Web.Controllers.UpdatesController(updates, new WayBackOffer(updates, null!, new ConfigurationBuilder().Build(), null!), licence, CodePagesRig.Pages(),
            NullLogger<PEMS.Web.Controllers.UpdatesController>.Instance) { ControllerContext = new() { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() } }.Index()));

        var begun = DateTime.UtcNow.AddMinutes(-10);
        var state = new UpdateState { File = "u.pemsupdate", From = "2027.1.0", To = "2027.2.0", By = "admin", Backup = "20270102-060624291" }
            .Goes(UpdateStage.Uploaded, begun).Goes(UpdateStage.Checked, DateTime.UtcNow.AddSeconds(-65));
        States.Write(state);
        Assert.Contains(culture == "en" ? "1:05 minutes so far" : "تاکنون ۱:۰۵ دقیقه", await Page());

        File.WriteAllText(updates.TrialFile, System.Text.Json.JsonSerializer.Serialize(TrialResult.Of([], 548, 24752), PemsJson.Options));
        States.Write((state.Goes(UpdateStage.Tried, begun.AddMinutes(2)) with { StartAtUtc = begun.AddMinutes(3) }).Goes(UpdateStage.Saved, begun.AddMinutes(4)).Goes(end, begun.AddMinutes(3).AddSeconds(245)));
        var page = await Page();
        Assert.All(new[] { closed, compared, "20270102-060624291", "2027.2.0" }, text => Assert.Contains(text, page));
    }

    [Theory]
    [InlineData("2027.3.0", "2027.1.0", null, null, null)]
    [InlineData("2027.1.0", "2026.9.0", null, "Older", "2027.1.0")]
    [InlineData("2027.3.0", "2027.2.0", "2027.1.0", "OtherOrigin", "2027.2.0")]
    [InlineData("2028.1.0", "2027.2.0", "2027.2.0", "StepFirst", "2027.2.0")]
    public void A_way_that_is_not_supported_is_refused_with_the_version_that_comes_first(string to, string from, string? oldest, string? fault, string? detail)
    {
        var way = UpdateChecks.WayOf(new ProductList { Kind = PackageKind.Update, Product = to, OldestOrigin = oldest, From = new ListOrigin(from, "hash") }, "2027.1.0");
        Assert.Equal((fault, detail), (way?.Fault, way?.Detail));
    }

    [Fact]   // SCRUM-1592
    public void The_way_back_is_offered_for_its_hours_and_is_planned_once()
    {
        var updates = Of("2027.2.0");
        Directory.CreateDirectory(updates.FolderOf("2027.1.0"));
        Directory.CreateDirectory(_root + "/updates");
        File.WriteAllText(Path.Combine(_root, "program", InstalledNames.Record), "");
        WayBackOffer Offer(int hours) => new(updates, null!, new ConfigurationBuilder().AddInMemoryCollection([new(WayBackOffer.Hours, hours.ToString())]).Build(), null!);
        Assert.Null(Offer(72).Now());

        Stands(UpdateStage.Done);
        updates.Keep([UpdateCheck.Good("before", "2027.1.0")]);
        updates.KeepBefore(updates.Now!);
        Assert.Equal(("2027.1.0", true), (Offer(72).Now()!.Value.Before.Version, Offer(72).Now()!.Value.Before.IsLossless));
        Assert.Null(Offer(0).Now());

        Assert.True(updates.GoesBack(updates.Before!, DateTime.UtcNow, "admin"));
        Assert.Equal((UpdateStage.Tried, "2027.1.0", new WayBack(null)), (updates.Now!.Stage, updates.Now.To, updates.Now.Back));
        Assert.False(updates.GoesBack(updates.Before!, DateTime.UtcNow, "admin"));
        Assert.Null(Offer(72).Now());

        Assert.True(updates.Goes(UpdateStage.Tried, UpdateStage.Done));
        updates.Close();
        Assert.Equal(("BackNothing", ""), (updates.Ended[0].Word, updates.Ended[0].Sha256));
        updates.KeepBefore(updates.Now!);
        Assert.Null(updates.Before);
    }

    [Fact]
    public void A_way_back_that_was_not_proved_brings_the_backup()   // SCRUM-1592
    {
        var updates = Of("2027.2.0");
        States.Write(new UpdateState { File = "u", From = "2027.1.0", To = "2027.2.0", Backup = "b1" }.Goes(UpdateStage.Done, DateTime.UtcNow));
        updates.Keep([UpdateCheck.Note("before", "2027.1.0", "why")]);
        updates.KeepBefore(updates.Now!);
        Assert.True(updates.GoesBack(updates.Before!, DateTime.UtcNow, null));
        Assert.Equal(new WayBack("b1"), updates.Now!.Back);
    }

    [Fact]
    public void Every_check_has_a_name_a_text_and_says_what_to_do()   // SCRUM-1594
    {
        foreach (var check in new[] { "room", "updater", "since", "jobs", "people", "time", "backup", "database", "tables", "rows", "definitions", "conflict", "misfit" })
        {
            var line = UpdateCheck.Stop(check, "a", "b", "c");
            Assert.All(new[] { line.Name, line.Found, line.ToDo }, text => Assert.All(DefaultTexts.Languages, l => Assert.DoesNotContain("environment.", DefaultTexts.In(text!, l))));
        }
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
