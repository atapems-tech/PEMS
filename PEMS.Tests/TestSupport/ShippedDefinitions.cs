using System.Text.Json.Nodes;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Seed;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1313: the shipped definitions by old kind and key, whether one is still its own file (<c>{kind}/core/{key}.json</c>) or is held in a sectioned container (<c>model</c>, <c>flow</c>,
/// <c>screen</c>, <c>module</c>), read through the product's own reader (<see cref="ShippedDefinitionFiles"/>, the same <c>DefinitionSections</c> as the loader). Tests read the package here,
/// never by path, so they keep passing when the old kind folders go.
/// </summary>
public static class ShippedDefinitions
{
    /// <summary>The source package (PEMS.Persistence/Definitions/System of the repository); the copy next to the tests (definitions-system) when no repository is found.</summary>
    public static string Folder { get; } = Locate();

    /// <summary>The copy of the package the build puts next to the tests (definitions-system), what the seeder reads at start.</summary>
    public static string Copy => Path.Combine(AppContext.BaseDirectory, SystemDefinitionSeeder.FolderName);

    private static string Locate()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "PEMS.Persistence", "Definitions", "System"))) dir = dir.Parent;
        return dir is null ? Copy : Path.Combine(dir.FullName, "PEMS.Persistence", "Definitions", "System");
    }

    /// <summary>The definition, or null when the package has none.</summary>
    public static ShippedFileDefinition? Find(string kind, string key, string? folder = null) => ShippedDefinitionFiles.Find(folder ?? Folder, kind, key);

    /// <summary>True when the package ships the definition (as its own file or in a container).</summary>
    public static bool Exists(string kind, string key, string? folder = null) => Find(kind, key, folder) is not null;

    /// <summary>The envelope { kind, key, appKey, version, title, description, payload } as its own file carries it (a copy: the test may change it).</summary>
    public static JsonObject Load(string kind, string key, string? folder = null)
        => Find(kind, key, folder)?.Envelope.DeepClone().AsObject() ?? throw new FileNotFoundException($"The {kind} '{key}' is not shipped.", Path.Combine(folder ?? Folder, kind, "core", key + ".json"));

    /// <summary>The payload of the definition (a copy).</summary>
    public static JsonObject Payload(string kind, string key, string? folder = null) => (JsonObject)Load(kind, key, folder)["payload"]!;

    /// <summary>The text of the definition as its own file reads (the file itself while it is one).</summary>
    public static string Text(string kind, string key, string? folder = null)
        => Find(kind, key, folder) is { } found ? ShippedDefinitionFiles.Text(found) : throw new FileNotFoundException($"The {kind} '{key}' is not shipped.", Path.Combine(folder ?? Folder, kind, "core", key + ".json"));

    /// <summary>The text of a sectioned container file (model, flow, screen, module) as it is shipped: what a test reads when it asks about the whole container, not one definition it holds.</summary>
    public static string ContainerText(string kind, string key, string? folder = null)
    {
        var path = Path.Combine(folder ?? Folder, kind, "core", key + ".json");
        return File.Exists(path) ? File.ReadAllText(path, System.Text.Encoding.UTF8) : throw new FileNotFoundException($"The {kind} container '{key}' is not shipped.", path);
    }

    /// <summary>The payload (the sections) of a sectioned container file.</summary>
    public static JsonObject ContainerPayload(string kind, string key, string? folder = null) => (JsonObject)JsonNode.Parse(ContainerText(kind, key, folder))!["payload"]!;

    /// <summary>True when the package ships the container file.</summary>
    public static bool ContainerExists(string kind, string key, string? folder = null) => File.Exists(Path.Combine(folder ?? Folder, kind, "core", key + ".json"));

    /// <summary>Every shipped definition of the kind, in key order.</summary>
    public static IReadOnlyList<ShippedFileDefinition> All(string kind, string? folder = null)
        => ShippedDefinitionFiles.OfKind(folder ?? Folder, kind).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();

    /// <summary>The kinds the package ships (the old kind folders and the kinds the containers hold or flatten to).</summary>
    public static IReadOnlyList<string> Kinds(string? folder = null)
    {
        var root = folder ?? Folder;
        var kinds = Directory.GetDirectories(root).Select(Path.GetFileName).OfType<string>()
            .Where(k => PEMS.Application.Definitions.DefinitionSections.IsContainerKind(k) ? ShippedDefinitionFiles.OfKind(root, k).Count > 0
                : Directory.EnumerateFiles(Path.Combine(root, k), "*.json", SearchOption.AllDirectories).Any());
        return kinds.Concat(ShippedDefinitionFiles.Held(root).Select(d => d.Kind)).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();
    }
}
