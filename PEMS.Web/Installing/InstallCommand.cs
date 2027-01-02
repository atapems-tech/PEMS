using System.Security.Principal;
using System.Text;
using PEMS.Application.Checks;
using PEMS.Domain.Common;
using PEMS.Shared.Configuration;
using PEMS.UI;
using PEMS.UI.Abstractions;
using PEMS.Web.Checks;
using PEMS.Web.Configuration;
using PEMS.Web.Security;
using PEMS.Web.Updates;

namespace PEMS.Web.Installing;

/// <summary><c>PEMS.Web.exe install|repair|remove --answers file [--language=fa] [--page=file]</c>: what the installer does, without its pages.
/// Ends with 0 when it worked, 1 when it was stopped and taken back, 2 when it was not understood. <c>propose</c> changes nothing: it says the port and the
/// database an installation with this name gets. The file <c>--page</c> gets what the last page of the installer shows: the address in the first line, empty
/// when it stopped, and the report.</summary>
public static class InstallCommand
{
    private const int Good = 0, Stopped = 1, NotUnderstood = 2;

    public static bool Knows(string[] args) => args is ["install" or "repair" or "remove" or "propose", ..];

    public const string Language = "--language=";
    private const string Page = "--page=";

    /// <summary>The language the pages of the installer are in; null for a person in front of a console.</summary>
    public static string? LanguageOf(string[] args) => Value(args, Language);
    private static string? Value(string[] args, string name) => args.FirstOrDefault(a => a.StartsWith(name, StringComparison.Ordinal))?[name.Length..];

    public static async Task<int> RunAsync(string[] all, TextWriter screen, CancellationToken ct = default)
    {
        var args = all.Where(a => !a.StartsWith(Language, StringComparison.Ordinal) && !a.StartsWith(Page, StringComparison.Ordinal)).ToArray();
        if (args is not [var what, "--answers", var file] || !File.Exists(file))
        {
            await screen.WriteLineAsync("PEMS.Web install|repair|remove|propose --answers file: the answers file was not found, or an argument is not known.");
            return NotUnderstood;
        }
        var answers = InstallAnswers.Read(file);
        if (answers.Wrong(first: what == "install") is { Count: > 0 } wrong)
        {
            foreach (var line in wrong) await screen.WriteLineAsync(line);
            return NotUnderstood;
        }
        if (what == "propose")
        {
            await screen.WriteAsync($"{answers.Port} {answers.DatabaseName}");
            return Good;
        }
        if (!OperatingSystem.IsWindows() || !IsAdministrator())
        {
            await screen.WriteLineAsync("Run this as an administrator of a Windows server.");
            return Stopped;
        }
        using var machine = new WindowsMachine();
        var log = new InstallLog(screen, answers.Secrets, new DataFolders(answers.DataFolder).Logs, LanguageOf(all) ?? "en");
        return await RunAsync(what, answers, machine, log, Value(all, Page), ct);
    }

    /// <param name="page">The file for the last page of the installer.</param>
    public static async Task<int> RunAsync(string what, InstallAnswers answers, IMachine machine, InstallLog log, string? page, CancellationToken ct,
        string? source = null)
    {
        var version = ProductBuild.Of(typeof(InstallCommand).Assembly).Version;
        var installation = new Installation(answers, machine, log, source ?? AppContext.BaseDirectory, version);
        var begun = Clock.UtcNow;
        var address = "";
        var good = false;
        (string Name, string Content)? sent = null;
        List<TranslatableText> report = [];
        List<ServerCheck> checks = [];
        try
        {
            log.Say(TranslatableText.Literal($"PEMS {version}: {what} {answers.Instance}"));
            if (what == "remove") await installation.RemoveAsync();
            else if (what == "repair") await installation.RepairAsync(ct);
            else
            {
                await PassAsync(answers, log, checks, ct);
                await installation.InstallAsync(ct);
            }
            good = true;
            if (what != "remove")
            {
                address = answers.Address!.GetLeftPart(UriPartial.Authority);
                report = Ready(answers, address, version, Clock.UtcNow - begun);
            }
        }
        catch (Exception ex)
        {
            if (log.Step is { } step) report.Add(Text("stopped", step));
            report.Add(Text("why", InstallStop.Of(ex)));
            if (what != "remove") report.AddRange([Text(log.Step is null ? "untouched" : "back"), Text("next")]);   // a removal goes only forward
            sent = VersionReports.OfInstall(version.ToString(), checks, log.Step is { } at ? DefaultTexts.In(at, "en") : null, DefaultTexts.In(InstallStop.Of(ex), "en"), log.Without);
        }

        foreach (var line in report) log.Say(line);
        var kept = log.Keep();
        report.Add(Text("log", kept));
        log.Show(report[^1]);
        if (sent is var (name, content))
        {
            var beside = Path.Combine(Path.GetDirectoryName(kept)!, name);
            await File.WriteAllTextAsync(beside, content, ct);
            report.Add(Text("report", beside));
            log.Show(report[^1]);
        }
        if (page is not null) await File.WriteAllLinesAsync(page, report.Select(log.In).Prepend(address), new UnicodeEncoding(false, false), ct);
        foreach (var (told, file) in new[] { ("key", SetupCode.KeyFileName), ("code", SetupCode.FileName) })
            if (address.Length > 0 && Path.Combine(new DataFolders(answers.DataFolder).Secrets!, file) is var needed && File.Exists(needed))
                log.Show(Text(told, address + SetupGate.Address, (await File.ReadAllTextAsync(needed, ct)).Trim()));
        return good ? Good : Stopped;
    }

    private static TranslatableText Text(string name, params object?[] with) => DefaultTexts.Format("install." + name, with);

    private static List<TranslatableText> Ready(InstallAnswers answers, string address, Version version, TimeSpan took) =>
    [
        Text("ready", version, PemsDates.Length(took)), Text("address", address), Text("programPlace", answers.ProgramFolder), Text("dataPlace", answers.DataFolder),
        Text("databasePlace", answers.DatabaseName, answers.DatabaseServer),
    ];

    /// <summary>The checks of this server; nothing is changed when one of them stops.</summary>
    private static async Task PassAsync(InstallAnswers answers, InstallLog log, List<ServerCheck> found, CancellationToken ct)
    {
        var checks = await ServerChecks.RunAsync(new CheckInput(CheckCommand.Settings(answers.ForChecks())), ct);
        found.AddRange(checks);
        if (Told(CheckState.Note) is { } notes) log.Say(notes);
        if (Told(CheckState.Stop) is { } stops) throw new InstallStop(stops);

        TranslatableText? Told(CheckState state) => checks.All(c => c.State != state) ? null
            : TranslatableText.Of([.. DefaultTexts.Languages.Select(language => (language, (string?)string.Join(Environment.NewLine,
                checks.Where(c => c.State == state).SelectMany(c => new[] { c.Found, c.ToDo }).OfType<TranslatableText>().Select(t => DefaultTexts.In(t, language)))))]);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool IsAdministrator()
    {
        using var who = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(who).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
