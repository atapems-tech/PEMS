using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1370: the definitions that ship inside the program: the JSON files of <c>PEMS.Web/AcceptedPages</c>, in the envelope and the schema of every other definition file (a screen with its
/// <c>pages</c>, a layout). They are resources of the assembly, so they need no database, no folder on the server and no setting, and nothing a user stores or posts can stand in the place of one:
/// this store asks no other store, and no host finds a definition here by an address. A page of it is drawn by <see cref="CodePages"/>.
/// </summary>
public sealed class CodeDefinitions : IDefinitionStore
{
    private const string Prefix = "code-definitions/";
    private static readonly Lazy<CodeDefinitions> Shipped = new(() => new CodeDefinitions(Files().Select(f => f.Json)));
    private readonly Dictionary<(string Kind, string Key), PublishedDefinition> _all = [];

    public static CodeDefinitions Instance => Shipped.Value;

    public CodeDefinitions(IEnumerable<string> files)
    {
        foreach (var definition in files.SelectMany(Read)) _all.Add((definition.Kind, definition.Key), definition);
    }

    public IReadOnlyCollection<PublishedDefinition> All => _all.Values;

    public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default) => Task.FromResult(_all.GetValueOrDefault((kind, key)));

    /// <summary>The files of the folder: name and content.</summary>
    public static IEnumerable<(string Name, string Json)> Files()
    {
        var assembly = typeof(CodeDefinitions).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!, Encoding.UTF8);
            yield return (name[Prefix.Length..], reader.ReadToEnd());
        }
    }

    private static IEnumerable<PublishedDefinition> Read(string json)
    {
        var file = JsonNode.Parse(json)!.AsObject();
        var (kind, key, payload) = ((string)file["kind"]!, (string)file["key"]!, file["payload"]!.AsObject());
        if (!DefinitionSections.IsContainerKind(kind)) return [Published(kind, key, payload.ToJsonString(), file["title"]?.ToJsonString())];
        var held = DefinitionSections.Expand(kind, key, payload);
        if (held.Problems.Count > 0) throw new JsonException($"The {kind} '{key}': {held.Problems[0].Pointer} {held.Problems[0].Message}");
        return held.Definitions.Select(d => Published(d.Kind, d.Key, d.PayloadJson, d.TitleJson));
    }

    private static PublishedDefinition Published(string kind, string key, string payload, string? title)
        => new(kind, key, "core", 1, payload, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant(), title);
}
