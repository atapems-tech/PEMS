using Hangfire;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Checks;
using PEMS.Licensing;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;
using PEMS.Persistence.Context;
using PEMS.Persistence.Recovery;
using PEMS.Shared.Updates;
using PEMS.UI.Abstractions;
using PEMS.Web.Checks;

namespace PEMS.Web.Updates;

/// <summary>What the checks of a file found.</summary>
/// <param name="List">The list of the update; null when nobody can believe it.</param>
/// <param name="MayTry">The new version can be laid beside this one and tried, whatever else is wrong.</param>
public sealed record CheckedFile(IReadOnlyList<ServerCheck> Checks, ProductList? List, bool MayTry);

/// <summary>Everything that has to be right before an update, on one list: the file, this server, and, as long as it waits, what may change until it begins.
/// What the trial finds stands between the two (<see cref="UpdateTrial"/>). No check ends at the first fault, and one that could not be made says because of
/// which one.</summary>
public sealed class UpdateChecks(ProgramUpdates updates, LicenseManager licence, BackupStore backups, PeopleAtWork people, IConfiguration settings, IServiceScopeFactory scopes)
{
    private const long SmallestMb = 200;
    private const int Backups = 3;   // of the trial, of the update, and of a way back
    private static readonly TimeSpan MostSilence = TimeSpan.FromMinutes(1);

    /// <summary>So long before it begins everybody has read the notice and saved the work.</summary>
    public static readonly TimeSpan Warning = TimeSpan.FromMinutes(15);

    /// <summary>The line of the work that runs now: an update that is due waits for it.</summary>
    public const string JobsKey = UpdateCheck.Group + "." + Jobs;

    /// <summary>The names of the checks of a file, in the order of the page.</summary>
    private const string File = "file", Way = "way", Whole = "whole", Content = "content", Fits = "fits", Licence = "licence", Server = "server", Room = "room",
        Trial = "trial", Updater = "updater", Since = "since", Jobs = "jobs", People = "people", Time = "time";

    public async Task<CheckedFile> OfFileAsync(string file, CancellationToken ct)
    {
        var (read, wrong) = UpdateFile.Read(file, TrustedKeySet.OfThisBuild);
        var server = (await ServerChecks.RunAsync(new CheckInput(settings), ct)).Where(c => c.State == CheckState.Stop).ToList();
        var here = server.Count == 0 ? [UpdateCheck.Good(Server)] : server;
        if (wrong is not null)
            return new([Fault(File, wrong), .. new[] { Way, Whole, Content, Fits, Licence }.Select(c => UpdateCheck.Open(c, File)), .. here, await RoomAsync(0, ct), UpdateCheck.Open(Trial, File)],
                null, false);

        var list = read!.List;
        var installed = ProductFolder.ListOf(updates.Program, TrustedKeySet.OfThisBuild).Value?.List.Parts ?? [];
        var parts = list.Parts.Concat(installed.Where(p => p.Kind != ListPart.Core && list.Parts.All(n => n.Name != p.Name)));
        var misfits = VersionOrder.Misfits(parts, list.Product).Select(p => Fault(Fits, "Misfit", $"{p.Name} {p.Version}")).ToList();
        var way = WayOf(list, updates.Version);
        List<ServerCheck> files = way is null ? OfFiles(UpdateFile.Check(file, updates.Program, TrustedKeySet.OfThisBuild)) : [UpdateCheck.Open(Whole, Way), UpdateCheck.Open(Content, Way)];
        var room = await RoomAsync(list.Files.Sum(f => f.Size), ct);
        var mayTry = way is null && files.All(c => c.State == CheckState.Good) && room.State != CheckState.Stop;
        return new([UpdateCheck.Good(File), way is var (fault, detail) ? Fault(Way, fault, detail) : UpdateCheck.Good(Way, updates.Version, list.Product), .. files,
            .. misfits.Count > 0 ? misfits : [UpdateCheck.Good(Fits)],
            await licence.MayInstallAsync(list, ct) ? UpdateCheck.Good(Licence) : Fault(Licence, "Licence", $"{list.BuildDate:yyyy-MM-dd}"),
            .. here, room, .. mayTry ? [] : new[] { UpdateCheck.Open(Trial, way is not null ? Way : room.State == CheckState.Stop ? Room : Whole) }], list, mayTry);
    }

    /// <summary>What may have changed since the trial. Nothing of it is kept: it is looked at whenever somebody asks.</summary>
    /// <param name="begins">when the update is to begin; null on the page, where it has no time yet.</param>
    /// <param name="minutes">how long PEMS may be closed.</param>
    public async Task<IReadOnlyList<ServerCheck>> NowAsync(UpdateState state, DateTime? begins, int? minutes, string? by, CancellationToken ct)
    {
        var silent = updates.UpdaterSeenUtc is not { } seen || DateTime.UtcNow - seen > MostSilence;
        var (working, jobs) = (people.Others(by), JobStorage.Current.GetMonitoringApi().ProcessingCount() + (backups.IsBusy ? 1 : 0));
        var early = begins - DateTime.UtcNow < Warning;
        var needed = (int)Math.Ceiling(state.Took.TotalMinutes);
        return
        [
            silent ? UpdateCheck.Stop(Updater) : UpdateCheck.Good(Updater),
            await RoomAsync(0, ct),
            await ChangedSinceAsync(state, ct) ? UpdateCheck.Stop(Since) : UpdateCheck.Good(Since),
            jobs == 0 ? UpdateCheck.Good(Jobs) : early ? UpdateCheck.Stop(Jobs, jobs) : UpdateCheck.Note(Jobs, jobs),
            working == 0 ? UpdateCheck.Good(People) : early ? UpdateCheck.Stop(People, working, Warning.TotalMinutes) : UpdateCheck.Note(People, working, Warning.TotalMinutes),
            minutes < needed ? UpdateCheck.Stop(Time, needed, minutes) : UpdateCheck.Good(Time, needed),
        ];
    }

    /// <summary>A definition that was published after the trial was not in the copy it ran on.</summary>
    private async Task<bool> ChangedSinceAsync(UpdateState state, CancellationToken ct)
    {
        if (!state.Times.TryGetValue(UpdateStage.Checked, out var tried)) return true;
        using var scope = scopes.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<PEMSDbContext>().DefinitionVersions.AnyAsync(v => v.PublishedAtUtc > tried, ct);
    }

    private static List<ServerCheck> OfFiles(IReadOnlyList<UpdateRefusal> wrongs)
    {
        var foreign = wrongs.Where(w => w.Problem == UpdateProblem.UserData).Select(w => Fault(Content, w)).ToList();
        var broken = wrongs.Where(w => w.Problem != UpdateProblem.UserData).Select(w => Fault(Whole, w)).ToList();
        return [.. broken.Count > 0 ? broken : [UpdateCheck.Good(Whole)], .. foreign.Count > 0 ? foreign : [UpdateCheck.Good(Content)]];
    }

    /// <summary>The new version, and the backups of the whole way, on each drive they lie on.</summary>
    private async Task<ServerCheck> RoomAsync(long files, CancellationToken ct)
    {
        var places = new List<(string Folder, long Mb)> { (updates.Program, files / ProgramUpdates.Mb + SmallestMb) };
        if (backups.Folder is { } folder) places.Add((folder, Backups * (await backups.NeededAsync(ct) / ProgramUpdates.Mb + 1)));
        foreach (var drive in places.GroupBy(p => Path.GetPathRoot(Path.GetFullPath(p.Folder))!, StringComparer.OrdinalIgnoreCase))
            if (MachineChecks.FreeMb(drive.Key) is { } free && free < drive.Sum(p => p.Mb)) return UpdateCheck.Stop(Room, drive.Key, free, drive.Sum(p => p.Mb));
        return UpdateCheck.Good(Room);
    }

    /// <summary>Why this update does not start from the installed version, with the version that comes first; null when it does.</summary>
    public static (string Fault, string? Detail)? WayOf(ProductList list, string installed)
        => VersionOrder.Compare(list.Product, installed) <= 0 ? ("Older", list.Product)
            : list.From!.Product == installed ? null
            : VersionOrder.Compare(installed, list.OldestOrigin ?? installed) < 0 ? ("StepFirst", list.OldestOrigin) : ("OtherOrigin", list.From.Product);

    private static ServerCheck Fault(string check, UpdateRefusal wrong) => Fault(check, wrong.Problem.ToString(), wrong.Detail);

    private static ServerCheck Fault(string check, string fault, string? detail)
        => UpdateCheck.Stop(check, DefaultTexts.Format("update.fault." + fault, detail, ProductVersionHere));

    private static string ProductVersionHere => PEMS.Shared.Configuration.ProductBuild.Of(typeof(UpdateChecks).Assembly).Version.ToString();
}
