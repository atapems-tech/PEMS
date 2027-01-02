using System.Text.Json;
using System.Text.Json.Serialization;

namespace PEMS.Shared.Updates;

/// <summary>Where an update stands (plan/adr/0018). The program writes until <see cref="Saved"/> and after the way back, the updater in between.</summary>
public enum UpdateStage { Uploaded, Checked, Tried, Saved, Switched, GoingBack, Done, WentBack, NeedsHelp, Refused }

/// <summary>The one update an installation is at, the file <c>state.json</c> in the folder <c>updates</c>. Program and updater speak through it, also those of two
/// versions: a field keeps its name.</summary>
public sealed record UpdateState
{
    /// <summary>The name of the update file in the same folder.</summary>
    public required string File { get; init; }
    public UpdateStage Stage { get; init; }
    public DateTime SinceUtc { get; init; }
    public string? From { get; init; }
    public string? To { get; init; }

    /// <summary>The updater made the folder of the new version beside the old one; it does so as soon as the file is checked.</summary>
    public bool Unpacked { get; init; }

    /// <summary>Who uploaded it, and who started it, now or for a time.</summary>
    public string? By { get; init; }
    public DateTime? StartAtUtc { get; init; }

    /// <summary>The backup the way back restores.</summary>
    public string? Backup { get; init; }

    /// <summary>The port this server asks the program at.</summary>
    public int Port { get; init; }

    /// <summary>Why it was refused or went back: a name the page has a text for, and the file, version or words of the system it is about.</summary>
    public string? Fault { get; init; }
    public string? Detail { get; init; }

    /// <summary>When it came to each stage.</summary>
    public IReadOnlyDictionary<UpdateStage, DateTime> Times { get; init; } = new Dictionary<UpdateStage, DateTime>();

    /// <summary>Nothing of it is going on any more.</summary>
    [JsonIgnore] public bool IsOver => Stage is UpdateStage.Done or UpdateStage.WentBack or UpdateStage.Refused;

    /// <summary>From the backup until the new or the old version is right nobody works in the program.</summary>
    [JsonIgnore] public bool IsClosed => Stage is UpdateStage.Saved or UpdateStage.Switched or UpdateStage.GoingBack or UpdateStage.NeedsHelp;

    public UpdateState Goes(UpdateStage to, DateTime nowUtc, string? fault = null, string? detail = null)
        => this with { Stage = to, SinceUtc = nowUtc, Fault = fault ?? Fault, Detail = detail ?? Detail, Times = new Dictionary<UpdateStage, DateTime>(Times) { [to] = nowUtc } };
}

/// <summary>Reads and writes the state; a cut leaves the old or the new one, never a half.</summary>
public sealed class UpdateStateFile(string folder)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

    public string Folder { get; } = folder;
    private string Place => Path.Combine(Folder, "state.json");

    /// <summary>Null when there never was an update.</summary>
    public UpdateState? Read()
    {
        if (!File.Exists(Place)) return null;
        // the other one may put a new file in this place at the same moment
        using var file = new FileStream(Place, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return JsonSerializer.Deserialize<UpdateState>(file, Json);
    }

    public UpdateState Write(UpdateState state)
    {
        Directory.CreateDirectory(Folder);
        var half = Place + ".half";
        File.WriteAllText(half, JsonSerializer.Serialize(state, Json));
        for (var tries = 5; ; tries--)
            try
            {
                File.Move(half, Place, overwrite: true);
                return state;
            }
            catch (Exception ex) when (tries > 1 && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }   // it is being read
    }
}

/// <summary>The names an installation gives its parts; the installer, the program and the updater share them.</summary>
public static class InstalledNames
{
    public const string Record = "installation.env", Versions = "versions", Program = "PEMS.Web.exe", Updater = "PEMS.Updater.exe";

    /// <summary>A service that ends with this is started again by Windows: "try again" in the codes of Unix.</summary>
    public const int EndsToStartAgain = 75;

    public static string UpdaterOf(string instance) => instance + "-Updater";
}
