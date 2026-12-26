using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1426: the names of the choices or statuses of a field stand once, in its model or flow. Where a source or an action takes <c>texts</c> (a value to its text in fa and en), it may name the field:
/// <c>"computed": [ { "name": "statusText", "expression": "row.state", "texts": "shop.order.state" } ]</c>. Before the run it becomes the map: the word a choice is kept as, or the slug and the stored word
/// of a status, to its title, retired ones too, as rows may hold them. <c>shop.order.state.stored</c> gives the word the table keeps for a status instead of its title. A field without choices or
/// statuses gives no map, so the value is shown as it is. An expression asks whether a value is one of them with <c>values.kind in choices['shop.order.kind']</c>.
/// </summary>
public sealed partial class ParameterSettings
{
    [GeneratedRegex(@"""texts"":\s*""(?<field>[a-z][a-z0-9-]*\.[a-z][a-z0-9-]*\.[a-z][a-z0-9-]*(?:\.stored)?)""", RegexOptions.CultureInvariant)]
    private static partial Regex NamedTexts();

    [GeneratedRegex(@"\bchoices\['(?<field>[a-z][a-z0-9-]*\.[a-z][a-z0-9-]*\.[a-z][a-z0-9-]*)'\]", RegexOptions.CultureInvariant)]
    private static partial Regex NamedChoices();

    /// <summary>Whether <paramref name="text"/> names a field as <c>texts</c> does: module.model.field.</summary>
    public static bool IsNamed(string? text) => text is not null && NamedTexts().Match($"\"texts\":\"{text}\"").Groups["field"].Value == text;

    private async Task<JsonNode?> WithTextsAsync(JsonNode? parameters, CancellationToken ct)
    {
        var text = parameters?.ToJsonString(PemsJson.Options) ?? "";
        var asked = NamedTexts().Matches(text).Concat(NamedChoices().Matches(text)).Select(m => m.Groups["field"].Value).ToHashSet(StringComparer.Ordinal);
        if (asked.Count == 0) return parameters;
        var maps = new Dictionary<string, JsonObject?>(StringComparer.Ordinal);
        foreach (var named in asked) maps[named] = await TextsOfAsync(named.Split('.'), ct);
        return WithTexts(parameters!, named => maps.GetValueOrDefault(named));
    }

    /// <summary>A copy of <paramref name="node"/> with every named <c>texts</c> replaced by the map <paramref name="texts"/> gives (none leaves the value as it is) and every named list by its values. Pure.</summary>
    public static JsonNode WithTexts(JsonNode node, Func<string, JsonObject?> texts)
    {
        var text = NamedTexts().Replace(node.ToJsonString(PemsJson.Options), m => $"\"texts\":{texts(m.Groups["field"].Value)?.ToJsonString(PemsJson.Options) ?? "null"}");
        return JsonNode.Parse(NamedChoices().Replace(text, m => $"[{string.Join(", ", (texts(m.Groups["field"].Value) ?? []).Select(v => $"'{Word(v.Key)}'"))}]"))!;
    }

    /// <summary>A value inside the quotes of an expression that itself stands in JSON.</summary>
    private static string Word(string value) => JsonValue.Create(value.Replace("\\", "\\\\").Replace("'", "\\'")).ToJsonString(PemsJson.Options)[1..^1];

    private async Task<JsonObject?> TextsOfAsync(string[] named, CancellationToken ct)
    {
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync($"{named[0]}.{named[1]}", ct) is not { } type || type.Field(named[2]) is not { } field) return null;
        var flow = field.Type != "status" ? null : await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync(SlugKinds.Workflow, type.FlowKey, "core", ct);
        return TextsOf(type, field, flow?.PayloadJson, named.Length > 3);
    }

    /// <summary>The titles of a field in fa and en: of its choices, or of the statuses of its flow; with <paramref name="stored"/> the word the table keeps for a status. Null without one. Pure.</summary>
    public static JsonObject? TextsOf(RecordType type, RecordField field, string? flowJson, bool stored = false)
    {
        if (field.Type != "status") return Map((field.Choices ?? []).Select(c => (c.Value, c.En, c.Fa)));
        var words = type.Adopt?.Values.GetValueOrDefault(field.Name)?.Values;
        var statuses = (JsonNode.Parse(flowJson ?? "{}")?["statuses"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(s => (Slug: EntityJson.Str(s["slug"]) ?? "", En: EntityJson.Str(s["title"]?["en"]), Fa: EntityJson.Str(s["title"]?["fa"]))).ToList();
        if (stored) return Map(statuses.Select(s => (s.Slug, words?.GetValueOrDefault(s.Slug), (string?)null)));
        return Map(statuses.Concat(statuses.Where(s => words?.ContainsKey(s.Slug) == true).Select(s => (words![s.Slug], s.En, s.Fa))));
    }

    private static JsonObject? Map(IEnumerable<(string Value, string? En, string? Fa)> named)
    {
        var map = new JsonObject();
        foreach (var (value, en, fa) in named.Where(n => n.Value.Length > 0)) map.TryAdd(value, new JsonObject { ["fa"] = fa ?? en ?? value, ["en"] = en ?? value });
        return map.Count == 0 ? null : map;
    }
}
