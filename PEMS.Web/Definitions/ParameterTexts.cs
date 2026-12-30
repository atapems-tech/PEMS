using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The names of the choices or statuses of a field stand once, in its model or flow. A field without choices or statuses gives no map, so the value is
/// shown as it is.</summary>
public sealed partial class ParameterSettings
{
    [GeneratedRegex(@"""(?<name>texts|labels)"":\s*""(?<field>[a-z][a-z0-9-]*\.[a-z][a-z0-9-]*\.[a-z][a-z0-9-]*(?:\.stored)?)""",
        RegexOptions.CultureInvariant)]
    private static partial Regex NamedTexts();

    [GeneratedRegex(@"\bchoices\['(?<field>[a-z][a-z0-9-]*\.[a-z][a-z0-9-]*\.[a-z][a-z0-9-]*)'\]", RegexOptions.CultureInvariant)]
    private static partial Regex NamedChoices();

    /// <summary>Whether <paramref name="text"/> names a field as <c>texts</c> does: module.model.field.</summary>
    public static bool IsNamed(string? text) => text is not null && NamedTexts().Match($"\"texts\":\"{text}\"").Groups["field"].Value == text;

    // the choices of a field in place of a list of options: { "of": "shop.order.kind", "only": ["draft", "sent"], "any": { "fa": "همه", "en": "All" } },
    // "also": [ { value, label } ] for choices of the page itself, and "by": "slug" where the slug of a choice is posted (a step of a flow named by it)
    private const string Options = "options", Of = "of", Only = "only", Any = "any", Also = "also", By = "by", Slug = "slug";

    /// <summary>The <paramref name="payload"/> with the texts, labels, choices and options it names by a field; the same object when it names none. The titles
    /// of a value list are rows, so they are given only to <paramref name="roles"/> that may read the list.</summary>
    internal async Task<JsonNode?> WithTextsAsync(JsonNode? payload, CancellationToken ct, IReadOnlyCollection<string>? roles = null)
    {
        var text = payload?.ToJsonString(PemsJson.Options) ?? "";
        var asked = NamedTexts().Matches(text).Concat(NamedChoices().Matches(text)).Select(m => m.Groups["field"].Value).ToHashSet(StringComparer.Ordinal);
        var lists = NamedOptions(payload).Select(o => FieldOf(o)!).ToHashSet(StringComparer.Ordinal);
        if (asked.Count + lists.Count == 0) return payload;
        var (maps, choices) = (new Dictionary<string, JsonObject?>(StringComparer.Ordinal),
            new Dictionary<string, IReadOnlyList<RecordChoice>>(StringComparer.Ordinal));
        foreach (var named in asked)
            if (await FieldAsync(named.Split('.'), ct) is (var type, var field, var flow))
                maps[named] = field is { Choices: null, List: { } list } ? roles is null ? null
                        : TextsOf(await RecordLookups.ListChoicesAsync(services, list, roles, ct)) : TextsOf(type, field, flow, named.EndsWith(".stored", StringComparison.Ordinal));
        foreach (var named in lists)
            if (await FieldAsync(named.Split('.'), ct) is (var type, var field, var flow)) choices[named] = ChoicesOf(type, field, flow, live: true);
        return WithOptions(WithTexts(payload!, named => maps.GetValueOrDefault(named)), named => choices.GetValueOrDefault(named) ?? []);
    }

    /// <summary>A page or a form as its check reads it: a named list holds one value.</summary>
    public static string CheckedLists(string payloadJson)
        => payloadJson.Contains("\"labels\"", StringComparison.Ordinal) || payloadJson.Contains("\"of\"", StringComparison.Ordinal)
            ? WithOptions(WithTexts(JsonNode.Parse(payloadJson)!, _ => One), _ => null).ToJsonString() : payloadJson;

    private static JsonObject? One => Map([("value", "text", null)]);

    private static string? FieldOf(JsonObject holder) => holder[Options] is JsonObject asked && Str(asked[Of]) is { } field && IsNamed(field) ? field : null;

    private static IEnumerable<JsonObject> NamedOptions(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => NamedOptions(p.Value)).Concat(FieldOf(o) is null ? [] : [o]),
        JsonArray a => a.SelectMany(NamedOptions),
        _ => [],
    };

    /// <summary>Writes the options <paramref name="node"/> names by a field, in the order of <c>only</c>, else all of them; <c>any</c> is the empty choice
    /// before them and <c>also</c> the choices of the page itself after them. A list that is null is not read yet: one value stands for it. Pure.</summary>
    public static JsonNode WithOptions(JsonNode node, Func<string, IReadOnlyList<RecordChoice>?> choices)
    {
        foreach (var holder in NamedOptions(node).ToList())
        {
            var (asked, of) = ((JsonObject)holder[Options]!, choices(FieldOf(holder)!));
            var shown = of is null ? [new RecordChoice("value", "text", null)]
                : asked[Only] is JsonArray only ? only.Select(o => of.FirstOrDefault(c => c.Slug == Str(o) || c.Value == Str(o))).OfType<RecordChoice>() : of;
            var bySlug = Str(asked[By]) == Slug;
            var options = new JsonArray(shown
                .Select(c => (JsonNode)new JsonObject { ["value"] = bySlug ? c.Slug : c.Value, ["label"] = Both(c.En, c.Fa, c.Value) }).ToArray());
            if (asked[Any] is { } any) options.Insert(0, new JsonObject { ["value"] = "", ["label"] = any.DeepClone() });
            foreach (var own in asked[Also] as JsonArray ?? []) options.Add(own?.DeepClone());
            holder[Options] = options;
        }
        return node;
    }

    /// <summary>A copy of <paramref name="node"/> with every named <c>texts</c> replaced by the map <paramref name="texts"/> gives (none leaves the value as it
    /// is) and every named list by its values. Pure.</summary>
    public static JsonNode WithTexts(JsonNode node, Func<string, JsonObject?> texts)
    {
        var text = NamedTexts().Replace(node.ToJsonString(PemsJson.Options),
            m => $"\"{m.Groups["name"].Value}\":{texts(m.Groups["field"].Value)?.ToJsonString(PemsJson.Options) ?? "null"}");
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

    private async Task<(RecordModel Type, RecordField Field, string? Flow)?> FieldAsync(string[] named, CancellationToken ct)
    {
        if (await services.GetRequiredService<RecordModelRegistry>().GetAsync($"{named[0]}.{named[1]}", ct) is not { } type
            || type.Field(named[2]) is not { } field) return null;
        var flow = field.Type != "status" ? null
            : await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync(SlugKinds.Flow, type.FlowKey, "core", ct);
        return (type, field, flow?.PayloadJson);
    }

    /// <summary>The titles of a field in fa and en: of its choices, or of the statuses of its flow; with <paramref name="stored"/> the word the table keeps for
    /// a status. Null without one. Pure.</summary>
    public static JsonObject? TextsOf(RecordModel type, RecordField field, string? flowJson, bool stored = false)
    {
        var choices = ChoicesOf(type, field, flowJson);
        if (field.Type != "status") return TextsOf(choices);
        return Map(stored ? choices.Select(c => (c.Slug, (string?)c.Value, (string?)null))
            : choices.Select(c => (c.Slug, c.En, c.Fa)).Concat(choices.Select(c => (c.Value, c.En, c.Fa))));
    }

    /// <summary>What a field may hold, each with the word the table keeps: its choices, or the statuses of its flow, only the ones in use when
    /// <paramref name="live"/>. Pure.</summary>
    public static IReadOnlyList<RecordChoice> ChoicesOf(RecordModel type, RecordField field, string? flowJson, bool live = false)
    {
        if (field.Type != "status") return field.Choices ?? [];
        var words = type.Adopt?.Values.GetValueOrDefault(field.Name)?.Values;
        return Objects(JsonNode.Parse(flowJson ?? "{}")?["statuses"]).Where(s => Str(s["slug"]) is not null && !(live && On(s["retired"])))
            .Select(s => (Slug: Str(s["slug"])!, Title: s["title"])).Select(s => new RecordChoice(s.Slug, Str(s.Title?["en"]), Str(s.Title?["fa"]))
                { Value = words?.GetValueOrDefault(s.Slug) ?? s.Slug }).ToList();
    }

    private static JsonObject? TextsOf(IEnumerable<RecordChoice> choices) => Map(choices.Select(c => (c.Value, c.En, c.Fa)));

    private static JsonObject? Map(IEnumerable<(string Value, string? En, string? Fa)> named)
    {
        var map = new JsonObject();
        foreach (var (value, en, fa) in named.Where(n => n.Value.Length > 0))
            map.TryAdd(value, Both(en, fa, value));
        return map.Count == 0 ? null : map;
    }

    private static JsonObject Both(string? en, string? fa, string value) => new() { ["fa"] = fa ?? en ?? value, ["en"] = en ?? value };
}
