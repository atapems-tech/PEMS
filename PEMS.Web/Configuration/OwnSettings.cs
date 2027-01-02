using PEMS.Shared.Configuration;
using PEMS.Web.Security;

namespace PEMS.Web.Configuration;

/// <summary>The settings a person gives in the installer or on the page of the server settings. They lie in the data folder and count from the next start
/// on; a value that is not given there keeps what the files of the program say.</summary>
public sealed class OwnSettings(DataFolders folders, IConfiguration running)
{
    private string? Open => PathIn(folders.Settings, EnvFiles.OwnName + ".env");
    private string? Secret => PathIn(folders.Secrets, EnvFiles.OwnName + ".secrets.env");

    /// <summary>Without a data folder there is no place outside the program.</summary>
    public bool MayKeep => folders.Root is not null;

    /// <summary>What the next start will read.</summary>
    public string? this[string key] => Kept(Open).GetValueOrDefault(key) ?? running[key];

    /// <summary>Something was changed since this start.</summary>
    public bool Waits => Kept(Open).Concat(Kept(Secret)).Any(s => (running[s.Key] ?? "") != s.Value);

    /// <summary>Adds the values to the ones that are there; the secrets go into their own file, which others may not read.</summary>
    /// <param name="write">how a file is written; else only the administrators and the account of this program may read it.</param>
    public void Keep(IReadOnlyDictionary<string, string> settings, IReadOnlyDictionary<string, string> secrets, Action<string, string>? write = null)
    {
        write ??= PrivateFile.Write;
        if (settings.Count > 0) write(Open!, Text(Kept(Open), settings));
        if (secrets.Count > 0) write(Secret!, Text(Kept(Secret), secrets));
    }

    /// <summary>For values that are read each time they are used: they count at once.</summary>
    public void KeepNow(IReadOnlyDictionary<string, string> settings)
    {
        Keep(settings, new Dictionary<string, string>());
        foreach (var (key, value) in settings) running[key] = value;
    }

    /// <summary>After the files of a backup came back: the database stays the one this program works with, also when the backup knows an older password or
    /// another server.</summary>
    public void KeepConnection(string name)
    {
        var key = "ConnectionStrings:" + name;
        if (running[key] is { } now && Kept(Secret).ContainsKey(key)) Keep(new Dictionary<string, string>(), new Dictionary<string, string> { [key] = now });
    }

    /// <summary>After the files of a backup came back: these values stay as they were before.</summary>
    public void KeepAsNow(IEnumerable<string> keys) => Keep(keys.ToDictionary(key => key, key => running[key] ?? ""), new Dictionary<string, string>());

    private static string Text(IReadOnlyDictionary<string, string> kept, IReadOnlyDictionary<string, string> given)
    {
        var all = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in kept.Concat(given)) all[key] = value;
        return string.Join(Environment.NewLine, all.Select(s => EnvFiles.Line(s.Key, s.Value)).Prepend("# Written by PEMS; a page or the installer changes it.")) + Environment.NewLine;
    }

    private static IReadOnlyDictionary<string, string> Kept(string? file)
        => File.Exists(file) ? EnvFiles.Parse(File.ReadAllLines(file)) : new Dictionary<string, string>();

    private static string? PathIn(string? folder, string name) => folder is null ? null : Path.Combine(folder, name);
}
