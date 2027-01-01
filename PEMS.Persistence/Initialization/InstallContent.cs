using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using PEMS.Persistence.Definitions;
using PEMS.Shared.Configuration;

namespace PEMS.Persistence.Initialization;

/// <summary>
/// What an application version installs, as one hash: the shipped definition files with their migrations, the build of its own programs (tables and permissions also
/// come from code, data files are embedded) and the settings the parts read (<paramref name="settings"/>). Read once, at the first question.
/// </summary>
public sealed class InstallContent(string folder, IReadOnlyCollection<Assembly> programs, IEnumerable<KeyValuePair<string, string?>> settings)
{
    private readonly Lazy<string> _hash = new(() => HashOf(folder, programs, settings));

    public string Hash => _hash.Value;

    /// <summary>The names of the migration files of the definitions, in their order.</summary>
    public IReadOnlyList<string> Migrations => DefinitionMigrations.Files(folder).Select(f => Path.GetFileNameWithoutExtension(f)).ToList();

    /// <summary>The version of the application, for the record; null without a program.</summary>
    public ProductBuild? Build { get; } = programs.FirstOrDefault() is { } main ? ProductBuild.Of(main) : null;

    /// <summary>A program and the programs of the same product it is built from (<c>PEMS.*</c>).</summary>
    public static IReadOnlyCollection<Assembly> ProgramsOf(Assembly main)
    {
        var product = main.GetName().Name!.Split('.')[0] + ".";
        var found = new Dictionary<string, Assembly>(StringComparer.Ordinal) { [main.GetName().Name!] = main };
        var waiting = new Queue<Assembly>([main]);
        while (waiting.TryDequeue(out var next))
            foreach (var name in next.GetReferencedAssemblies().Where(n => n.Name!.StartsWith(product, StringComparison.Ordinal) && !found.ContainsKey(n.Name)))
                waiting.Enqueue(found[name.Name!] = Assembly.Load(name));
        return found.Values;
    }

    private static string HashOf(string folder, IEnumerable<Assembly> programs, IEnumerable<KeyValuePair<string, string?>> settings)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string name, byte[] value)
        {
            hash.AppendData(Encoding.UTF8.GetBytes($"{name}\n{value.Length}\n"));   // the length between them: two parts never read as one other part
            hash.AppendData(value);
        }
        var files = (Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories) : []).Concat(DefinitionMigrations.Files(folder));
        foreach (var (name, path) in files.Select(f => (Name: Path.GetRelativePath(folder, f).Replace('\\', '/'), f))
            .OrderBy(f => f.Name, StringComparer.Ordinal)) Add("file " + name, File.ReadAllBytes(path));
        foreach (var program in programs.OrderBy(p => p.GetName().Name, StringComparer.Ordinal))
            Add("program " + program.GetName().Name, program.ManifestModule.ModuleVersionId.ToByteArray());
        foreach (var (name, value) in settings.OrderBy(s => s.Key, StringComparer.OrdinalIgnoreCase))
            Add("setting " + name.ToLowerInvariant(), Encoding.UTF8.GetBytes(value ?? ""));
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
}
