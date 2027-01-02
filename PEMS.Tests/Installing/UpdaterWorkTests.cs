using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Licensing.Formats;
using PEMS.Shared.Updates;
using PEMS.Tests.TestSupport;
using PEMS.Updater;

namespace PEMS.Tests.Installing;

/// <summary>SCRUM-1577: the part of the updater, with made-up versions in a folder and a server that only notes what it is told. Every turn has a new worker, so each
/// stage is also taken up as after a cut.</summary>
public sealed class UpdaterWorkTests : IDisposable
{
    private const string Old = "2027.1.0", New = "2027.2.0";

    private readonly MadeVersions _made = new();
    private readonly Server _server = new();
    private readonly ProgramFolder _program;
    private readonly UpdateStateFile _states;

    public UpdaterWorkTests()
    {
        _program = new ProgramFolder(Path.Combine(_made.Dir, "program"));
        _states = new UpdateStateFile(Path.Combine(_made.Dir, "updates"));
        Directory.CreateDirectory(_program.Versions);
        Directory.CreateDirectory(_states.Folder);
        Directory.Move(_made.Installed(Old), Of(Old));
        (_server.Programs["PEMS"], _server.Programs["PEMS-Updater"]) = (Path.Combine(Of(Old), "PEMS.Web.exe"), Path.Combine(Of(Old), "PEMS.Updater.exe"));
        File.Copy(_made.File("made"), Path.Combine(_states.Folder, "u.pemsupdate"));
        _states.Write(new UpdateState { File = "u.pemsupdate", Stage = UpdateStage.Checked });
    }

    public void Dispose() => _made.Dispose();

    private sealed class Server : IServices, ILocalProgram
    {
        public Dictionary<string, string> Programs { get; } = new();
        public Func<string, ProgramAnswer?> Answers { get; set; } = version => new("Ready", null, version);
        public bool Stopped { get; set; }
        public string? Listed { get; private set; }
        public string Version => Path.GetFileName(Path.GetDirectoryName(Programs["PEMS"]))!;

        public string? ProgramOf(string service) => Programs.GetValueOrDefault(service);
        public void PointTo(string service, string program) => Programs[service] = program;
        public bool IsStopped(string service) => Stopped;
        public void Start(string service) => Stopped = false;
        public Task StopAsync(string service, CancellationToken ct) { Stopped = true; return Task.CompletedTask; }
        public void Lists(string instance, string version) => Listed = instance + " " + version;
        public Task<ProgramAnswer?> StateAsync(int port, CancellationToken ct) => Task.FromResult(Stopped ? null : Answers(Version));
    }

    private string Of(string version) => Path.Combine(_program.Versions, version);

    private async Task<UpdateState> TurnAsync()
    {
        await new UpdaterWork(_program, "PEMS", 443, _states, _server, _server, _made.Key.Trust, NullLogger.Instance) { Look = TimeSpan.FromMilliseconds(1) }.TurnAsync(default);
        return _states.Read()!;
    }

    private void Saved() => _states.Write(_states.Read()!.Goes(UpdateStage.Saved, DateTime.UtcNow));

    [Fact]
    public async Task A_good_update_ends_in_the_new_version_with_the_old_one_beside_it()
    {
        Directory.CreateDirectory(Of("2026.1.0"));
        var ready = await TurnAsync();
        Assert.Equal((true, Old, New, UpdateStage.Checked), (ready.Unpacked, ready.From, ready.To, ready.Stage));
        Assert.Equal(Old, _server.Version);   // nothing runs yet that was not started

        Saved();
        Assert.Equal(UpdateStage.Switched, (await TurnAsync()).Stage);
        Assert.Equal(UpdateStage.Done, (await TurnAsync()).Stage);
        Assert.Equal(New, _server.Version);

        await TurnAsync();
        Assert.Equal([Old, New, "before.txt"], Directory.EnumerateFileSystemEntries(_program.Versions).Select(Path.GetFileName).Order());
        Assert.Equal(Path.Combine(Of(New), "PEMS.Updater.exe"), _server.Programs["PEMS-Updater"]);
        Assert.Equal("PEMS " + New, _server.Listed);
    }

    private async Task UpdatedAsync()
    {
        await TurnAsync();
        Saved();
        for (var turn = 0; turn < 3; turn++) await TurnAsync();
    }

    private void Back(string to) => _states.Write(new UpdateState { File = "", From = New, To = to, Back = new WayBack(null) }.Goes(UpdateStage.Saved, DateTime.UtcNow));

    [Fact]
    public async Task The_way_back_leads_to_the_version_before_and_to_no_other()   // SCRUM-1592
    {
        await UpdatedAsync();
        Back("2026.1.0");
        Assert.Equal((UpdateStage.Refused, "NoBefore"), ((await TurnAsync()).Stage, _states.Read()!.Fault));

        Back(Old);
        Assert.Equal(UpdateStage.Switched, (await TurnAsync()).Stage);
        Assert.Equal((UpdateStage.Done, Old), ((await TurnAsync()).Stage, _server.Version));
        await TurnAsync();
        Assert.Equal([Old], Directory.EnumerateFileSystemEntries(_program.Versions).Select(Path.GetFileName));
        Assert.Equal(Path.Combine(Of(Old), "PEMS.Updater.exe"), _server.Programs["PEMS-Updater"]);

        _states.Write(new UpdateState { File = "u.pemsupdate", Stage = UpdateStage.Checked });   // and the next update
        await UpdatedAsync();
        Assert.Equal((UpdateStage.Done, New), (_states.Read()!.Stage, _server.Version));
    }

    [Fact]
    public async Task A_folder_of_before_that_was_changed_is_not_opened()   // SCRUM-1592
    {
        await UpdatedAsync();
        File.WriteAllText(Path.Combine(Of(Old), "old.dll"), "other");
        Back(Old);
        Assert.Equal((UpdateStage.Refused, New), ((await TurnAsync()).Stage, _server.Version));
    }

    [Fact]
    public async Task A_damaged_file_is_refused_and_leaves_nothing()
    {
        File.WriteAllText(Path.Combine(_states.Folder, "u.pemsupdate"), "half");
        var refused = await TurnAsync();
        Assert.Equal((UpdateStage.Refused, nameof(UpdateProblem.NotAFile)), (refused.Stage, refused.Fault));
        await TurnAsync();
        Assert.Equal([Of(Old)], Directory.EnumerateFileSystemEntries(_program.Versions));
    }

    [Fact]
    public async Task A_folder_that_was_changed_since_is_not_started()
    {
        await TurnAsync();
        File.WriteAllText(Path.Combine(Of(New), "new.dll"), "other");
        Saved();
        Assert.Equal((UpdateStage.Refused, Old), ((await TurnAsync()).Stage, _server.Version));
    }

    [Theory]
    [InlineData(false)]   // it says why
    [InlineData(true)]    // it ends by itself
    public async Task A_version_that_does_not_start_gives_way_to_the_old_one(bool ends)
    {
        _server.Answers = version =>
        {
            if (version == New)
            {
                _server.Stopped = ends;
                return ends ? null : new("Stopped", "no table", New);
            }
            if (_states.Read() is { Stage: UpdateStage.GoingBack } back) _states.Write(back.Goes(UpdateStage.WentBack, DateTime.UtcNow));   // what the old program does
            return new("Ready", null, version);
        };
        await TurnAsync();
        Saved();
        await TurnAsync();
        var back = await TurnAsync();
        Assert.Equal((UpdateStage.GoingBack, "NotReady"), (back.Stage, back.Fault));
        Assert.Equal((UpdateStage.WentBack, Old), ((await TurnAsync()).Stage, _server.Version));
        await TurnAsync();
        Assert.Equal([Of(Old)], Directory.EnumerateFileSystemEntries(_program.Versions));
    }

    [Fact]
    public async Task An_old_version_that_cannot_come_back_asks_for_help()
    {
        _server.Answers = version => new("Stopped", "no " + version, version);
        await TurnAsync();
        Saved();
        await TurnAsync();
        await TurnAsync();
        var left = await TurnAsync();
        Assert.Equal((UpdateStage.NeedsHelp, "no " + Old), (left.Stage, left.Detail));
    }

    [Fact]
    public async Task A_cut_between_stop_and_start_is_taken_up()
    {
        await TurnAsync();
        Saved();
        await TurnAsync();
        (_server.Stopped, _server.Programs["PEMS"]) = (true, Path.Combine(Of(New), "PEMS.Web.exe"));
        Assert.Equal(UpdateStage.Done, (await TurnAsync()).Stage);
        Assert.False(_server.Stopped);
    }
}
