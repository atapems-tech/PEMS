namespace PEMS.Web.Configuration;

/// <summary>Where the files of this installation lie: everything that is not the program stands below one folder, <see cref="Setting"/>. Left empty, each file
/// keeps the place it has without it. A single path of the settings still wins: a full path stays as it is, a relative one lies below the folder.</summary>
public sealed class DataFolders(string? directory)
{
    /// <summary>A full path, from the settings or as the environment variable Data__Directory.</summary>
    public const string Setting = "Data:Directory";

    public static DataFolders Of(IConfiguration configuration) => new(configuration[Setting]);

    public string? Root { get; } = string.IsNullOrWhiteSpace(directory) ? null : Full(directory.Trim());

    public string? Settings => In("settings");
    public string? Secrets => In("secrets");
    public string? Uploads => In("uploads");
    public string? Keys => In("keys");
    public string? Seal => In("seal");
    public string? Logs => In("logs");
    public string? Backups => In("backups");
    public string? Updates => In("updates");

    public IReadOnlyList<string> All => new[] { Settings, Secrets, Uploads, Keys, Seal, Logs, Backups, Updates }.OfType<string>().ToList();

    /// <summary>The full path of a path setting; <paramref name="without"/> is the folder a relative one lies below when there is no data folder.</summary>
    public string PathOf(string setting, string without) => Path.GetFullPath(setting, Root ?? without);

    /// <summary>Makes each folder that is missing and writes one small file into it; the folders that refuse, with the reason of the system. Without <paramref
    /// name="make"/> only the folders that are there are tried.</summary>
    public IReadOnlyDictionary<string, string> Refused(bool make = true)
    {
        var refused = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var folder in make || Root is null ? All : [Root, .. All.Where(Directory.Exists)])
            try
            {
                Directory.CreateDirectory(folder);
                var probe = Path.Combine(folder, $".write-{Guid.NewGuid():N}");
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { refused[folder] = ex.Message; }
        return refused;
    }

    private string? In(string name) => Root is null ? null : Path.Combine(Root, name);

    private static string Full(string directory) => Path.IsPathFullyQualified(directory) ? Path.GetFullPath(directory)
        : throw new InvalidOperationException($"Setting '{Setting}' must be a full path, such as D:\\PEMS-data; it is '{directory}'.");
}
