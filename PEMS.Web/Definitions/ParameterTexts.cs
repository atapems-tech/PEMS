using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The names of the choices or statuses of a field stand once, in its model or flow. A field without choices or statuses gives no map, so the value is
/// shown as it is.</summary>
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

    /// <summary>A copy of <paramref name="node"/> with every named <c>texts</c> replaced by the map <paramref name="texts"/> gives (none leaves the value as it
    /// is) and every named list by its values. Pure.</summary>
    public static JsonNode WithTexts(JsonNode node, Func<string, JsonObject?> texts)
    {
        var text = NamedTexts().Replace(node.ToJsonString(PemsJson.Options),
            m => $"\"texts\":{texts(m.Groups["field"].Value)?.ToJsonString(PemsJson.Options) ?? "null"}");
        return JsonNode.Parse(NamedChoices().Replace(text, m => Listed((texts(m.Groups["field"].Value) ?? []).Select(v => v.Key))))!;
    }

    /// <summary>The <paramref name="rules"/> of a model with <c>choices['shop.order.kind']</c> of its own fields replaced by their values, so a rule holds no
    /// list of its own. Pure.</summary>
    public static JsonNode? WithChoices(JsonNode? rules, IReadOnlyList<RecordField> fields, string? model = null)
        => rules is null ? null : JsonNode.Parse(NamedChoices().Replace(rules.ToJsonString(PemsJson.Options), m =>
        {
            var named = m.Groups["field"].Value.Split('.');
            var choices = model is null || model == $"{named[0]}.{named[1]}" ? fields.FirstOrDefault(f => f.Name == named[2])?.Choices : null;
            return choices is { Count: > 0 } ? Listed(choices.Select(c => c.Value)) : m.Value;
        }));

    private static string Listed(IEnumerable<string> values) => $"[{string.Join(", ", values.Select(v => $"'{Word(v)}'"))}]";

    private static string Word(string value) => JsonValue.Create(value.Replace("\\", "\\\\").Replace("'", "\\'")).ToJsonString(PemsJson.Options)[1..^1];

    private async Task<JsonObject?> TextsOfAsync(string[] named, CancellationToken ct)
    {
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync($"{named[0]}.{named[1]}", ct) is not { } type
            || type.Field(named[2]) is not { } field) return null;
        var flow = field.Type != "status" ? null
            : await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync(SlugKinds.Workflow, type.FlowKey, "core", ct);
        return TextsOf(type, field, flow?.PayloadJson, named.Length > 3);
    }

    /// <summary>The titles of a field in fa and en: of its choices, or of the statuses of its flow; with <paramref name="stored"/> the word the table keeps for
    /// a status. Null without one. Pure.</summary>
    public static JsonObject? TextsOf(RecordType type, RecordField field, string? flowJson, bool stored = false)
    {
        if (field.Type != "status") return Map((field.Choices ?? []).Select(c => (c.Value, c.En, c.Fa)));
        var words = type.Adopt?.Values.GetValueOrDefault(field.Name)?.Values;
        var statuses = Objects(JsonNode.Parse(flowJson ?? "{}")?["statuses"])
            .Select(s => (Slug: Str(s["slug"]) ?? "", En: Str(s["title"]?["en"]), Fa: Str(s["title"]?["fa"]))).ToList();
        if (stored) return Map(statuses.Select(s => (s.Slug, words?.GetValueOrDefault(s.Slug), (string?)null)));
        return Map(statuses.Concat(statuses.Where(s => words?.ContainsKey(s.Slug) == true).Select(s => (words![s.Slug], s.En, s.Fa))));
    }

    private static JsonObject? Map(IEnumerable<(string Value, string? En, string? Fa)> named)
    {
        var map = new JsonObject();
        foreach (var (value, en, fa) in named.Where(n => n.Value.Length > 0))
            map.TryAdd(value, new JsonObject { ["fa"] = fa ?? en ?? value, ["en"] = en ?? value });
        return map.Count == 0 ? null : map;
    }
}
