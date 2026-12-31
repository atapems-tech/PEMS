using System.Text.Json.Nodes;
using PEMS.UI.Abstractions;

namespace PEMS.Application.Definitions;

/// <summary>One difference between the published version and the draft, as a sentence.</summary>
public sealed record DefinitionChange(string List, string Slug, string Kind, string Text);

/// <summary>What a publish changes, in sentences for people who do not read JSON: every item of a list with slugs is found again by its slug, so a new, changed
/// or removed field, status or step is named by its title. Pure.</summary>
public static class DefinitionChanges
{
    public static IReadOnlyList<DefinitionChange> Of(JsonObject? published, JsonObject current, string? culture)
    {
        var fa = IsPersian(culture);
        var changes = new List<DefinitionChange>();
        foreach (var name in (published ?? []).Select(p => p.Key).Union(current.Select(p => p.Key), StringComparer.Ordinal))
        {
            var (was, now) = (published?[name], current[name]);
            if (JsonNode.DeepEquals(was, now)) continue;
            if (Items(was) is { } before && Items(now) is { } after && (before.Count > 0 || after.Count > 0)) changes.AddRange(OfList(name, before, after, fa));
            else if (Held(was) is { } held && Held(now) is { } holds) changes.AddRange(OfHeld(name, held, holds, culture));
            else changes.Add(new(name, "", "changed", Say(fa, "definitionChange.changed", Named(name, fa))));
        }
        return changes;
    }

    public static bool IsPersian(string? culture) => (culture ?? "").StartsWith("fa", StringComparison.OrdinalIgnoreCase);

    /// <summary>The title of an item in the language asked, the other language, or its slug.</summary>
    public static string TitleOf(JsonObject item, bool fa)
        => item["title"] is JsonObject t && (Word(t[fa ? "fa" : "en"]) ?? Word(t[fa ? "en" : "fa"])) is { } text ? text : Word(item["title"])
            ?? Word(item["slug"]) ?? "";

    private static IEnumerable<DefinitionChange> OfList(string list, List<JsonObject> before, List<JsonObject> after, bool fa)
    {
        var old = before.ToDictionary(Slug, StringComparer.Ordinal);
        var what = Named(list, fa);
        foreach (var item in after)
        {
            var name = $"{what} {Quoted(TitleOf(item, fa), fa)}";
            if (!old.Remove(Slug(item), out var was)) yield return new(list, Slug(item), "added", Say(fa, "definitionChange.added", name));
            else if (!JsonNode.DeepEquals(was, item))
                yield return new(list, Slug(item), "changed", Say(fa, "definitionChange.changedIn", name,
                    string.Join(Say(fa, "list.comma"), Differing(was, item).Select(p => Named(p, fa)))));
        }
        foreach (var gone in old.Values)
            yield return new(list, Slug(gone), "removed",
                Say(fa, "definitionChange.removed", $"{what} {Quoted(TitleOf(gone, fa), fa)}"));
        var kept = before.Select(Slug).Where(s => !old.ContainsKey(s)).ToList();
        if (!kept.SequenceEqual(after.Select(Slug).Where(kept.Contains), StringComparer.Ordinal))
            yield return new(list, "", "moved", Say(fa, "definitionChange.moved", what));
    }

    /// <summary>The changes inside the definitions another one holds: the workflows of a model, the screens of a module.</summary>
    private static IEnumerable<DefinitionChange> OfHeld(string list, JsonObject before, JsonObject after, string? culture)
    {
        var fa = IsPersian(culture);
        foreach (var key in before.Select(p => p.Key).Union(after.Select(p => p.Key), StringComparer.Ordinal))
        {
            var (was, now) = (before[key] as JsonObject, after[key] as JsonObject);
            if (JsonNode.DeepEquals(was, now)) continue;
            var name = $"{Named(list, fa)} {Quoted(TitleOf((now ?? was)!, fa), fa)}";
            var inside = was is null || now is null ? [] : Of((JsonObject)was["payload"]!, (JsonObject)now["payload"]!, culture);
            if (inside.Count > 0) foreach (var change in inside) yield return change with { Text = $"{name}: {change.Text}" };
            else yield return was is null ? new(list, key, "added", Say(fa, "definitionChange.added", name))
                : now is null ? new(list, key, "removed", Say(fa, "definitionChange.removed", name))
                : new(list, key, "changed", Say(fa, "definitionChange.changed", name));
        }
    }

    private static JsonObject? Held(JsonNode? node)
        => node is null ? [] : node is JsonObject entries && entries.All(e => e.Value is JsonObject entry && entry["payload"] is JsonObject) ? entries : null;

    private static IEnumerable<string> Differing(JsonObject was, JsonObject now)
        => was.Select(p => p.Key).Union(now.Select(p => p.Key), StringComparer.Ordinal).Where(p => !JsonNode.DeepEquals(was[p], now[p]));

    private static List<JsonObject>? Items(JsonNode? node)
    {
        if (node is null) return [];
        if (node is not JsonArray array) return null;
        var items = array.OfType<JsonObject>().Where(o => Slug(o).Length > 0).DistinctBy(Slug).ToList();
        return items.Count == array.Count ? items : null;
    }

    private static string Slug(JsonObject item) => Word(item["slug"]) ?? "";

    internal static string Quoted(string name, bool fa) => fa ? $"«{name}»" : $"\"{name}\"";

    /// <summary>What people call a part of a definition; its own name when there is no word for it.</summary>
    internal static string Named(string name, bool fa)
        => DefaultTexts.Find("definitionWord." + name) is { } word ? DefaultTexts.In(word, fa ? "fa" : "en") : name;
}
