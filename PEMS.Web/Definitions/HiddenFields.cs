using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1268: the values of a data source that belong to a field the user may not read (the field's <c>read</c> roles). The record engine already sends such a value empty; with these names a page
/// and an export leave its column and label out too. A source that reads no record type hides nothing.
/// </summary>
public sealed class HiddenFields(IDefinitionStore store, RecordTypeRegistry types)
{
    private static readonly IReadOnlySet<string> None = new HashSet<string>();

    /// <summary>The names, in the rows of the data source <paramref name="key"/>, of the values a user with <paramref name="roles"/> may not read: the field itself, its aliases and its lookup labels.</summary>
    public async Task<IReadOnlySet<string>> OfAsync(string key, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (await store.GetPublishedAsync("data-source", key, ct: ct) is not { } source || JsonNode.Parse(source.PayloadJson)?["parameters"] is not JsonObject parameters
            || EntityJson.Str(parameters["recordType"]) is not { } typeKey || await types.GetAsync(typeKey, ct) is not { } type || type.HiddenFrom(roles) is not { Count: > 0 } hidden) return None;
        bool Hides(JsonNode? field) => EntityJson.Str(field) is { } name && hidden.Contains(name);
        var aliases = (parameters[RecordGridProvider.AliasParameter] as JsonObject ?? []).Where(a => Hides(a.Value)).Select(a => a.Key);
        var labels = (parameters["lookups"] as JsonArray ?? []).OfType<JsonObject>().Where(l => Hides(l["field"])).Select(l => EntityJson.Str(l["name"])).OfType<string>();
        return hidden.Concat(aliases).Concat(labels).ToHashSet(StringComparer.Ordinal);
    }
}

/// <summary>
/// SCRUM-1268: the hydrate stage of a page: the columns of a list and the values of a details view that show a field the user may not read are taken out of this request's copy of the page.
/// </summary>
public sealed partial class HiddenFieldsHydrator(HiddenFields hidden) : IDefinitionHydrator
{
    public int Order => 60;

    [GeneratedRegex(@"^/d/([a-z0-9][a-z0-9._-]*)(?:[?].*)?$")]
    private static partial Regex Source();

    public async Task HydrateAsync(ResolvedDefinition definition, PipelineRequest request, CancellationToken ct = default)
    {
        if (definition.Source.Kind != "page") return;
        var shown = new List<(string Source, JsonArray Items)>();
        Find(definition.Payload, shown);
        foreach (var bySource in shown.GroupBy(s => s.Source, StringComparer.Ordinal))
        {
            var names = await hidden.OfAsync(bySource.Key, request.Roles, ct);
            if (names.Count == 0) continue;
            foreach (var (_, items) in bySource)
                for (var i = items.Count - 1; i >= 0; i--)
                    if (EntityJson.Str((items[i] as JsonObject)?["key"]) is { } name && names.Contains(name)) items.RemoveAt(i);
        }
    }

    // a list is an object with a url and columns; a details view binds its record to a source and shows fields
    private static void Find(JsonNode? node, List<(string Source, JsonArray Items)> found)
    {
        switch (node)
        {
            case JsonObject o:
                if (o["columns"] is JsonArray columns && KeyOf(o["url"]) is { } list) found.Add((list, columns));
                if ((o["inputs"] as JsonObject)?["fields"] is JsonArray fields && KeyOf(((o["bindings"] as JsonObject)?["record"] as JsonObject)?["source"]) is { } record) found.Add((record, fields));
                foreach (var (_, child) in o) Find(child, found);
                break;
            case JsonArray a:
                foreach (var child in a) Find(child, found);
                break;
        }
    }

    private static string? KeyOf(JsonNode? url) => EntityJson.Str(url) is { } text && Source().Match(text) is { Success: true } m ? m.Groups[1].Value : null;
}
