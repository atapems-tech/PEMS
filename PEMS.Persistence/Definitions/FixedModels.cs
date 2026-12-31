using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;

namespace PEMS.Persistence.Definitions;

/// <summary>The shipped models with a fixed access (<c>access.fixed</c>: <c>{ read, write, owns }</c>, the roles that read and write and the further tables
/// the model keeps). The read-only parts of such a model (<see cref="ReadOnlyParts"/>) are always read as the package gives them, whatever a stored version
/// says (<see cref="Over"/>), and no other model may adopt a table it owns (<see cref="OwnerOf"/>). Everything else of it, its texts, new fields, lists and
/// forms, is served as it was published. The read-only parts of the admin module's models, the tables the definitions themselves are kept in, are the
/// package's too (<see cref="PlatformOf"/>).</summary>
public sealed class FixedModels
{
    public const string Property = "fixed", Kind = "model";

    private static readonly Lazy<FixedModels> Package =
        new(() => new(ShippedDefinitionFiles.OfKind(Path.Combine(AppContext.BaseDirectory, SystemDefinitionSeeder.FolderName), Kind)
        .Select(d => KeyValuePair.Create(d.Key, d.Payload))));

    /// <summary>The fixed models of the package this application runs with.</summary>
    public static FixedModels Shipped => Package.Value;

    private readonly Dictionary<string, JsonObject> _payloads = new(StringComparer.Ordinal), _platform = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _owners = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="models">The model payloads by key; the ones that are not the platform's are left out.</param>
    public FixedModels(IEnumerable<KeyValuePair<string, JsonObject>> models)
    {
        foreach (var (key, payload) in models)
        {
            if (payload[Property] is not null || key.StartsWith(Slug.AdminModule + ".", StringComparison.Ordinal)) _platform[key] = payload;
            if (payload[Property] is not JsonObject access) continue;
            _payloads[key] = payload;
            var table = (payload["adopt"] as JsonObject)?["table"] as JsonObject;
            var owned = (access["owns"] as JsonArray ?? []).Append(Name(table)).Append(Name(table?["base"] as JsonObject));
            foreach (var name in owned.Select(n => n?.ToString()).OfType<string>()) _owners[name.Contains('.') ? name : "dbo." + name] = key;
        }
    }

    public IReadOnlyCollection<string> Keys => _payloads.Keys;

    /// <summary>Every owned table (<c>schema.table</c>) and the model that owns it.</summary>
    public IReadOnlyDictionary<string, string> Owners => _owners;

    /// <summary>The model as the package has it; null when it is not a fixed one.</summary>
    public JsonObject? Of(string key) => _payloads.GetValueOrDefault(key);

    /// <summary>The model as the package has it when its read-only parts are the package's: a fixed one or one of the admin module; null for any
    /// other.</summary>
    public JsonObject? PlatformOf(string key) => _platform.GetValueOrDefault(key);

    /// <summary>The fixed model that owns a table; null when none does.</summary>
    public string? OwnerOf(string? schema, string table) => _owners.GetValueOrDefault($"{(string.IsNullOrEmpty(schema) ? "dbo" : schema)}.{table}");

    /// <summary>The definition as it is served: a model of the platform with the read-only parts of the package, any other as it is.</summary>
    public PublishedDefinition Over(PublishedDefinition stored)
    {
        if (stored.Kind != Kind || stored.AppKey != "core" || PlatformOf(stored.Key) is not { } package
            || JsonNode.Parse(stored.PayloadJson) is not JsonObject own) return stored;
        var served = ReadOnlyParts.Over(Kind, own, package);
        if (JsonNode.DeepEquals(served, own)) return stored;
        var payload = served.ToJsonString();
        return stored with { PayloadJson = payload, ContentHash = DefinitionSectionIndex.Hash(payload) };
    }

    private static string? Name(JsonObject? table) => table is null ? null : $"{table["schema"] ?? "dbo"}.{table["name"]}";
}
