using System.Text;
using System.Text.Json;
using PEMS.Application.Checks;
using PEMS.Shared.Configuration;
using PEMS.UI.Abstractions;
using PEMS.Web.Configuration;

namespace PEMS.Web.Checks;

/// <summary><c>PEMS.Web.exe check [--json] [answers file]</c>: the checks of this server before anything is changed. The answers are settings in the form of
/// the settings files (<c>Data__Directory=...</c>, <c>ConnectionStrings__PEMSConnection=...</c>) and win over the settings that are there.</summary>
public static class CheckCommand
{
    public const string Name = "check";
    public const int Good = 0, Stops = 1, NotUnderstood = 2;

    public static async Task<int> RunAsync(string[] args, TextWriter write)
    {
        var json = args.Contains("--json");
        var files = args.Skip(1).Where(a => a != "--json").ToList();
        if (files.Count > 1 || files.Any(f => f.StartsWith('-') || !File.Exists(f)))
        {
            await write.WriteLineAsync("PEMS.Web check [--json] [answers file]: the answers file was not found, or an argument is not known.");
            return NotUnderstood;
        }
        var checks = await ServerChecks.RunAsync(new CheckInput(Settings(files.FirstOrDefault())));
        var stops = checks.Any(c => c.State == CheckState.Stop);
        await write.WriteLineAsync(json ? Json(checks, stops) : Lines(checks));
        return stops ? Stops : Good;
    }

    private static ConfigurationManager Settings(string? answers)
    {
        var settings = new ConfigurationManager();
        settings.AddEnvironmentVariables("ASPNETCORE_").AddEnvironmentVariables();
        settings.AddPemsEnvFiles(settings["ASPNETCORE_ENVIRONMENT"] ?? Environments.Production, AppContext.BaseDirectory);
        if (answers is not null) settings.AddInMemoryCollection(EnvFiles.Parse(File.ReadLines(answers)).ToDictionary(v => v.Key, v => (string?)v.Value));
        return settings;
    }

    private static string Json(IReadOnlyList<ServerCheck> checks, bool stops)
        => JsonSerializer.Serialize(new { state = stops ? CheckState.Stop : checks.Max(c => c.State), checks }, PemsJson.Options);

    private static string Lines(IReadOnlyList<ServerCheck> checks)
    {
        var text = new StringBuilder();
        foreach (var check in checks)
        {
            text.AppendLine($"{check.State,-4}  {check.Group,-8}  {DefaultTexts.In(check.Found, "en")}");
            if (check.ToDo is not null) text.AppendLine($"{"",16}{DefaultTexts.In(check.ToDo, "en")}");
        }
        return text.ToString();
    }
}
