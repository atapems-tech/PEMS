using System.Text;
using System.Text.Json;
using PEMS.Application.Checks;
using PEMS.Shared.Configuration;
using PEMS.UI.Abstractions;
using PEMS.Web.Configuration;
using PEMS.Web.Installing;

namespace PEMS.Web.Checks;

/// <summary><c>PEMS.Web.exe check [--json] [--problems] [--only=group] [--language=fa] [answers file]</c>: the checks of this server before anything is changed. The answers are settings in the form of
/// the settings files (<c>Data__Directory=...</c>, <c>ConnectionStrings__PEMSConnection=...</c>) and win over the settings that are there, or the answers of
/// the installer (<see cref="InstallAnswers"/>).</summary>
public static class CheckCommand
{
    public const string Name = "check";
    private const string Only = "--only=";
    public const int Good = 0, Stops = 1, NotUnderstood = 2;

    public static async Task<int> RunAsync(string[] args, TextWriter write)
    {
        var (json, problems) = (args.Contains("--json"), args.Contains("--problems"));
        var only = args.FirstOrDefault(a => a.StartsWith(Only, StringComparison.Ordinal));
        var groups = ServerChecks.Groups.Where(g => only is null || g.Group == only[Only.Length..]).ToList();
        var files = args.Skip(1).Where(a => a != "--json" && a != "--problems" && a != only && !a.StartsWith(InstallCommand.Language, StringComparison.Ordinal)).ToList();
        if (groups.Count == 0 || files.Count > 1 || files.Any(f => f.StartsWith('-') || !File.Exists(f)))
        {
            await write.WriteLineAsync("PEMS.Web check [--json] [--problems] [--only=group] [answers file]: the answers file was not found, "
                + "or an argument is not known.");
            return NotUnderstood;
        }
        var given = files.Count == 0 ? null : EnvFiles.Parse(File.ReadLines(files[0]));
        var install = given?.Keys.Any(k => k.StartsWith(InstallAnswers.Prefix, StringComparison.OrdinalIgnoreCase)) == true ? new InstallAnswers(given) : null;
        if (install?.Wrong() is { Count: > 0 } wrong)
        {
            await write.WriteLineAsync(string.Join(Environment.NewLine, wrong));
            return NotUnderstood;
        }
        var settings = Settings(install?.ForChecks() ?? given?.ToDictionary(v => v.Key, v => (string?)v.Value));
        var checks = await ServerChecks.RunAsync(new CheckInput(settings), groups: groups);
        var stops = checks.Any(c => c.State == CheckState.Stop);
        await write.WriteLineAsync(json ? Json(checks, stops) : Lines(checks.Where(c => !problems || c.State != CheckState.Good), InstallCommand.LanguageOf(args) ?? "en"));
        return stops ? Stops : Good;
    }

    /// <summary>The settings a start on this server would read, and the answers over them.</summary>
    public static ConfigurationManager Settings(IReadOnlyDictionary<string, string?>? answers)
    {
        var settings = new ConfigurationManager();
        settings.AddEnvironmentVariables("ASPNETCORE_").AddEnvironmentVariables();
        settings.AddPemsEnvFiles(settings["ASPNETCORE_ENVIRONMENT"] ?? Environments.Production, AppContext.BaseDirectory,
            answers is null ? null : Installation.Settings);   // before it is installed it reads what the service will read
        if (answers is not null) settings.AddInMemoryCollection(answers);
        return settings;
    }

    private static string Json(IReadOnlyList<ServerCheck> checks, bool stops)
        => JsonSerializer.Serialize(new { state = stops ? CheckState.Stop : checks.Max(c => c.State), checks }, PemsJson.Options);

    private static string Lines(IEnumerable<ServerCheck> checks, string language)
    {
        var text = new StringBuilder();
        foreach (var check in checks)
        {
            text.AppendLine($"{check.State,-4}  {check.Group,-8}  {DefaultTexts.In(check.Found, language)}");
            if (check.ToDo is not null) text.AppendLine($"{"",16}{DefaultTexts.In(check.ToDo, language)}");
        }
        return text.ToString();
    }
}
