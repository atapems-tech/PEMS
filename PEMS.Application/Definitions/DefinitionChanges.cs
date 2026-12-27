using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>One difference between the published version and the draft, as a sentence.</summary>
/// <param name="List">The part it is in (<c>fields</c>, <c>statuses</c>, <c>access</c>).</param>
/// <param name="Slug">The item of the list; empty for a part that is no list of slugs.</param>
/// <param name="Kind"><c>added</c>, <c>changed</c>, <c>removed</c> or <c>moved</c>.</param>
public sealed record DefinitionChange(string List, string Slug, string Kind, string Text);

/// <summary>
/// what a publish changes, in sentences for people who do not read JSON: every item of a list with slugs is found again by its slug, so a new, changed or
/// removed field, status or step is named by its title. What has no words here is named as it is written in the definition. Pure.
/// </summary>
public static class DefinitionChanges
{
    // what a list holds, and the words of the inputs people change most; anything else keeps its own name
    private static readonly Dictionary<string, (string En, string Fa)> Words = new(StringComparer.Ordinal)
    {
        ["fields"] = ("Field", "فیلد"), ["statuses"] = ("Status", "وضعیت"), ["transitions"] = ("Step", "گام"), ["list"] = ("The list", "فهرست"),
        ["choices"] = ("choices", "گزینه‌ها"), ["form"] = ("The form", "فرم"), ["rules"] = ("The rules", "قاعده‌ها"), ["access"] = ("The access", "دسترسی"),
            ["storage"] = ("The storage", "نگهداری داده"),
        ["title"] = ("name", "نام"), ["type"] = ("type", "نوع"), ["required"] = ("required", "الزامی بودن"), ["help"] = ("help", "راهنما"),
            ["default"] = ("default value", "مقدار پیش‌فرض"),
        ["formula"] = ("formula", "فرمول"), ["read"] = ("who may read it", "چه کسی می‌خواند"), ["write"] = ("who may write it", "چه کسی می‌نویسد"),
            ["maxLength"] = ("size", "اندازه"),
        ["target"] = ("the model it points to", "مدلی که به آن ارجاع می‌دهد"), ["retired"] = ("in use or not", "در کار بودن"),
            ["initial"] = ("where records start", "آغاز رکوردها"),
        ["final"] = ("whether it is an end", "پایان بودن"), ["tone"] = ("colour", "رنگ"), ["from"] = ("where it starts", "مبدأ"),
            ["to"] = ("where it leads", "مقصد"),
        ["roles"] = ("who may do it", "چه کسی انجام می‌دهد"), ["condition"] = ("condition", "شرط"),
            ["effects"] = ("what happens after it", "آنچه پس از آن رخ می‌دهد"),
        ["responsible"] = ("who is responsible", "مسئول"), ["columns"] = ("columns", "ستون‌ها"),
    };

    public static IReadOnlyList<DefinitionChange> Of(JsonObject? published, JsonObject current, string? culture)
    {
        var fa = IsPersian(culture);
        var changes = new List<DefinitionChange>();
        foreach (var name in (published ?? []).Select(p => p.Key).Union(current.Select(p => p.Key), StringComparer.Ordinal))
        {
            var (was, now) = (published?[name], current[name]);
            if (JsonNode.DeepEquals(was, now)) continue;
            if (Items(was) is { } before && Items(now) is { } after && (before.Count > 0 || after.Count > 0)) changes.AddRange(OfList(name, before, after, fa));
            else changes.Add(new(name, "", "changed", fa ? $"{Named(name, fa)} تغییر کرد." : $"{Named(name, fa)} changed."));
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
            var name = $"{what} {(fa ? "«" : "\"")}{TitleOf(item, fa)}{(fa ? "»" : "\"")}";
            if (!old.Remove(Slug(item), out var was)) yield return new(list, Slug(item), "added", fa ? $"{name} تازه است." : $"{name} is new.");
            else if (!JsonNode.DeepEquals(was, item))
                yield return new(list, Slug(item), "changed",
                    (fa ? $"{name} تغییر کرد: " : $"{name} changed: ") + string.Join(fa ? "، " : ", ", Differing(was, item).Select(p => Named(p, fa))) + ".");
        }
        foreach (var gone in old.Values)
            yield return new(list, Slug(gone), "removed", fa ? $"{what} «{TitleOf(gone, fa)}» حذف می‌شود." : $"{what} \"{TitleOf(gone, fa)}\" is removed.");
        var kept = before.Select(Slug).Where(s => !old.ContainsKey(s)).ToList();
        if (!kept.SequenceEqual(after.Select(Slug).Where(kept.Contains), StringComparer.Ordinal))
            yield return new(list, "", "moved", fa ? $"ترتیب تغییر کرد: {what}." : $"The order changed: {what}.");
    }

    private static IEnumerable<string> Differing(JsonObject was, JsonObject now)
        => was.Select(p => p.Key).Union(now.Select(p => p.Key), StringComparer.Ordinal).Where(p => !JsonNode.DeepEquals(was[p], now[p]));

    /// <summary>A list whose items all have a slug of their own (nothing is an empty one); null for anything else.</summary>
    private static List<JsonObject>? Items(JsonNode? node)
    {
        if (node is null) return [];
        if (node is not JsonArray array) return null;
        var items = array.OfType<JsonObject>().Where(o => Slug(o).Length > 0).DistinctBy(Slug).ToList();
        return items.Count == array.Count ? items : null;
    }

    private static string Slug(JsonObject item) => Word(item["slug"]) ?? "";

    private static string Named(string name, bool fa) => Words.TryGetValue(name, out var word) ? (fa ? word.Fa : word.En) : name;
}
