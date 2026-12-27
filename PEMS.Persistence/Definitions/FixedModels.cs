using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Seed;

namespace PEMS.Persistence.Definitions;

/// <summary>
/// SCRUM-1398: the shipped models with a fixed access (<c>access.fixed</c>: <c>{ read, write, owns }</c>, the roles that read and write and the further
/// tables the model keeps). Such a model is always read as the package gives it, whatever a stored version says (<see cref="Over"/>), and no other model
/// may adopt a table it owns (<see cref="OwnerOf"/>). What is fixed is named by the definitions only: the package decides, never the database.
/// </summary>
public sealed class FixedModels
{
    public const string Property = "fixed", Kind = "model";

    private static readonly Lazy<FixedModels> Package =
        new(() => new(ShippedDefinitionFiles.OfKind(Path.Combine(AppContext.BaseDirectory, SystemDefinitionSeeder.FolderName), Kind)
        .Select(d => KeyValuePair.Create(d.Key, d.Payload))));

    /// <summary>The fixed models of the package this application runs with.</summary>
    public static FixedModels Shipped => Package.Value;

    private readonly Dictionary<string, string> _payloads = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _owners = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="models">The model payloads by key; the ones without <c>fixed</c> are left out.</param>
    public FixedModels(IEnumerable<KeyValuePair<string, JsonObject>> models)
    {
        foreach (var (key, payload) in models)
        {
            if (payload[Property] is not JsonObject access) continue;
            _payloads[key] = payload.ToJsonString();
            var table = (payload["adopt"] as JsonObject)?["table"] as JsonObject;
            var owned = (access["owns"] as JsonArray ?? []).Append(Name(table)).Append(Name(table?["base"] as JsonObject));
            foreach (var name in owned.Select(n => n?.ToString()).OfType<string>()) _owners[name.Contains('.') ? name : "dbo." + name] = key;
        }
    }

    public IReadOnlyCollection<string> Keys => _payloads.Keys;

    /// <summary>Every owned table (<c>schema.table</c>) and the model that owns it.</summary>
    public IReadOnlyDictionary<string, string> Owners => _owners;

    /// <summary>The payload of the package; null when the model is not a fixed one.</summary>
    public string? PayloadOf(string key) => _payloads.GetValueOrDefault(key);

    /// <summary>The fixed model that owns a table; null when none does.</summary>
    public string? OwnerOf(string? schema, string table) => _owners.GetValueOrDefault($"{(string.IsNullOrEmpty(schema) ? "dbo" : schema)}.{table}");

    /// <summary>The definition as it is served: a fixed model with the payload of the package, any other as it is.</summary>
    public PublishedDefinition Over(PublishedDefinition stored)
        => stored.Kind == Kind && stored.AppKey == "core" && PayloadOf(stored.Key) is { } payload && payload != stored.PayloadJson
            ? stored with { PayloadJson = payload, ContentHash = AdminDefinitionTables.Hash(payload) } : stored;

    private static string? Name(JsonObject? table) => table is null ? null : $"{table["schema"] ?? "dbo"}.{table["name"]}";
}
