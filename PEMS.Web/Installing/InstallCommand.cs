using System.Security.Principal;
using PEMS.Application.Checks;
using PEMS.Shared.Configuration;
using PEMS.Web.Checks;
using PEMS.Web.Configuration;
using PEMS.Web.Security;

namespace PEMS.Web.Installing;

/// <summary><c>PEMS.Web.exe install|repair|remove --answers file</c>: what the installer does, without its pages. Ends with 0 when it worked, 1 when it was
/// stopped and taken back, 2 when it was not understood. <c>propose</c> changes nothing: it says the port and the database an installation with this name
/// gets.</summary>
public static class InstallCommand
{
    private const int Good = 0, Stopped = 1, NotUnderstood = 2;

    public static bool Knows(string[] args) => args is ["install" or "repair" or "remove" or "propose", ..];

    public static async Task<int> RunAsync(string[] args, TextWriter screen, CancellationToken ct = default)
    {
        if (args is not [var what, "--answers", var file] || !File.Exists(file))
        {
            await screen.WriteLineAsync("PEMS.Web install|repair|remove|propose --answers file: the answers file was not found, or an argument is not known.");
            return NotUnderstood;
        }
        var answers = InstallAnswers.Read(file);
        if (answers.Wrong() is { Count: > 0 } wrong)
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
        return await RunAsync(what, answers, machine, new InstallLog(screen, answers.Secrets), ct);
    }

    private static async Task<int> RunAsync(string what, InstallAnswers answers, IMachine machine, InstallLog log, CancellationToken ct)
    {
        var folders = new DataFolders(answers.DataFolder);
        var version = ProductBuild.Of(typeof(InstallCommand).Assembly).Version;
        var installation = new Installation(answers, machine, log, AppContext.BaseDirectory, version);
        try
        {
            log.Say($"PEMS {version}: {what} {answers.Instance}");
            if (what == "remove") await installation.RemoveAsync();
            else if (what == "repair") await installation.RepairAsync(ct);
            else if (!await PassesAsync(answers, log, ct)) return Stopped;
            else await installation.InstallAsync(ct);

            if (what != "remove") Next(answers, folders, log);
            return Good;
        }
        catch (Exception ex)
        {
            log.Say($"{what} stopped: {ex.Message}");
            return Stopped;
        }
        finally { log.Show("The log: " + log.Keep(folders.Logs)); }
    }

    /// <summary>The checks of this server; nothing is changed when one of them stops.</summary>
    private static async Task<bool> PassesAsync(InstallAnswers answers, InstallLog log, CancellationToken ct)
    {
        var checks = await ServerChecks.RunAsync(new CheckInput(CheckCommand.Settings(answers.ForChecks())), ct);
        log.Say(CheckCommand.Lines(checks.Where(c => c.State != CheckState.Good)));
        if (checks.All(c => c.State != CheckState.Stop)) return true;
        log.Say("Nothing was changed. Put the lines with Stop right, then install again.");
        return false;
    }

    private static void Next(InstallAnswers answers, DataFolders folders, InstallLog log)
    {
        var address = answers.Address!.GetLeftPart(UriPartial.Authority);
        log.Say("The program is ready: " + address);
        var code = Path.Combine(folders.Secrets!, SetupCode.FileName);
        if (File.Exists(code)) log.Show($"Setup code for {address}{SetupGate.Address}: {File.ReadAllText(code).Trim()}");
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool IsAdministrator()
    {
        using var who = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(who).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
