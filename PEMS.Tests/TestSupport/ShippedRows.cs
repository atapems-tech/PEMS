using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// The rows of a SHIPPED rows-pipeline source over rows the test gives: every pipeline it stands on, joins or adds is run from its shipped definition, and a source that is read from the database
/// is answered with the rows of the test (already narrowed as its own filters would). Pure: no database, no rights.
/// </summary>
public sealed class ShippedRows(DateTime now, Dictionary<string, List<Dictionary<string, object?>>> stored)
{
    private static readonly Lazy<IReadOnlyDictionary<string, JsonObject>> Sources = new(() =>
        new[] { "module", "model", "flow", "screen" }.Select(k => Path.Combine(ShippedDefinitions.Folder, k, "core")).Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder, "*.json"))
            .Select(file => JsonNode.Parse(File.ReadAllText(file))?["payload"]?["sources"] as JsonObject).OfType<JsonObject>().SelectMany(s => s)
            .ToDictionary(s => s.Key, s => (JsonObject)s.Value!["payload"]!, StringComparer.Ordinal));

    /// <summary>Answers a stored source the test gives no rows for (the in-memory tables: <see cref="InMemoryRecordSteps.Rows"/>); null: the source is refused.</summary>
    public Func<string, IReadOnlyDictionary<string, string?>, List<Dictionary<string, object?>>>? ReadStored { get; init; }

    public static Dictionary<string, object?> Row(params (string Name, object? Value)[] columns) => columns.ToDictionary(c => c.Name, c => c.Value, StringComparer.Ordinal);

    public static JsonObject Source(string key) => Sources.Value[key];

    public List<Dictionary<string, object?>> Read(string key, params (string Name, string? Value)[] given)
        => Read(key, given.Where(g => g.Value is not null).ToDictionary(g => g.Name, g => g.Value, StringComparer.OrdinalIgnoreCase));

    public List<Dictionary<string, object?>> Read(string key, IReadOnlyDictionary<string, string?> given)
    {
        if (stored.TryGetValue(key, out var rows)) return rows.Select(r => new Dictionary<string, object?>(r, StringComparer.Ordinal)).ToList();
        var source = Sources.Value[key];
        if ((string?)source["provider"] != RowsPipelineProvider.ProviderKey && ReadStored is not null) return ReadStored(key, given);
        if ((string?)source["provider"] != RowsPipelineProvider.ProviderKey) throw new InvalidOperationException($"The test gives no rows for the stored source '{key}'.");
        var parameters = (JsonObject)source["parameters"]!;
        var stages = (JsonArray)parameters["stages"]!;
        if (!RowsPipelineProvider.Given(parameters["needs"]?.ToJsonString(), given)) return [];
        if (Asked(parameters["args"], given) is not { } asked) return [];
        var from = Read((string)parameters["source"]!, asked);
        var joined = new Dictionary<int, List<Dictionary<string, object?>>>();
        for (var i = 0; i < stages.Count; i++)
            if ((stages[i]!["join"] ?? stages[i]!["union"]) is JsonObject other)
                joined[i] = Asked(other["args"], given) is { } narrowed ? Read((string)other["source"]!, narrowed) : [];
        return RowsPipelineStages.Run(stages, from, joined, given.ToDictionary(g => g.Key, g => (object?)g.Value, StringComparer.Ordinal), now);
    }

    private static Dictionary<string, string?>? Asked(JsonNode? args, IReadOnlyDictionary<string, string?> given)
        => RowsPipelineProvider.Filters(args as JsonObject, given)?.ToDictionary(f => f.Key[2..], f => f.Value, StringComparer.OrdinalIgnoreCase);
}
