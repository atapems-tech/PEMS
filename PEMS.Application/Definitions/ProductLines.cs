using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>One line in which an installation's own copy of a definition differs from the product's. <c>Path</c> is a JSON pointer in which an item of a list
/// stands by its name, so it means the same line after another one was taken over; <c>Own</c> and <c>Product</c> are the values in words (empty: not there),
/// <c>Updated</c> says that the product changed it since the copy was made.</summary>
public sealed record ProductLine(string Path, string Kind, string Place, string Own, string Product, bool Updated)
{
    public const string Added = "added", Changed = "changed", Removed = "removed", Moved = "moved";

    /// <summary>False for what only this installation has and its records may use (an item with a slug): it is taken out in its own form.</summary>
    public bool CanTake { get; init; } = true;
}

/// <summary>What an own copy differs in from the product's version, line by line, and one of these lines taken over. Pure.</summary>
public static class ProductLines
{
    private const int Longest = 120;

    private static readonly string[] Names = ["slug", "key", "name", ModelFieldLines.Fills, "id"];

    /// <summary>The lines, those the product changed since <paramref name="before"/> (the product's version the copy was made from) first.</summary>
    public static IReadOnlyList<ProductLine> Of(JsonObject own, JsonObject product, JsonObject? before, string? culture)
    {
        var lines = new List<ProductLine>();
        new Reader(lines, before is not null, DefinitionChanges.IsPersian(culture)).Read(own, product, before, [], []);
        return lines.OrderByDescending(l => l.Updated).ToList();
    }

    /// <summary>Puts the product's line at <paramref name="path"/> into the own copy; false when the line is not there.</summary>
    public static bool Take(JsonObject own, JsonObject product, string path)
    {
        var names = JsonPointer.Segments(path);
        if (names.Count == 0) return false;
        JsonNode? mine = own, theirs = product;
        foreach (var name in names.SkipLast(1)) (mine, theirs) = (At(mine, name), At(theirs, name));
        var (there, wanted) = (At(mine, names[^1]), At(theirs, names[^1]));
        if (JsonNode.DeepEquals(there, wanted)) return false;
        if (Lists(there, wanted) is var (kept, order)) Arrange(kept, order);
        else if (mine is JsonObject holder)
        {
            if (wanted is null) holder.Remove(names[^1]); else holder[names[^1]] = wanted.DeepClone();
        }
        else if (mine is JsonArray list && theirs is JsonArray lines) Put(list, lines, names[^1], wanted);
        else return false;
        return true;
    }

    /// <summary>Writes one line of a definition by its path: a new one (<paramref name="adds"/>; an item of a list after the one named, empty: first, null:
    /// last), another value, or none (null). False when a new line is there already, any other one is not, or the value has another name than its
    /// place.</summary>
    public static bool Write(JsonObject root, string path, JsonNode? value, bool adds, string? after = null)
    {
        var names = JsonPointer.Segments(path);
        var holder = names.SkipLast(1).Aggregate((JsonNode?)root, At);
        if (names.Count == 0 || holder is null || (At(holder, names[^1]) is not null) == adds) return false;
        if (holder is JsonObject here)
        {
            if (value is null) here.Remove(names[^1]); else here[names[^1]] = value.DeepClone();
            return true;
        }
        var list = (JsonArray)holder;
        var at = adds ? after switch { null => list.Count, "" => 0, _ => IndexOf(list, after) + 1 } : IndexOf(list, names[^1]);
        if (adds && (NameOf(value) != names[^1] || (at == 0 && after is { Length: > 0 }))) return false;
        if (!adds) list.RemoveAt(at);
        if (value is not null) list.Insert(at, value.DeepClone());
        return true;
    }

    public static JsonNode? ValueAt(JsonObject root, string path) => JsonPointer.Segments(path).Aggregate((JsonNode?)root, At);

    /// <summary>The item before this one in its list, empty for the first; null when it is no item of a list.</summary>
    public static string? Before(JsonObject root, string path)
        => JsonPointer.Segments(path) is { Count: > 0 } names && names.SkipLast(1).Aggregate((JsonNode?)root, At) is JsonArray list
            && IndexOf(list, names[^1]) is >= 0 and var at ? at == 0 ? "" : NameOf(list[at - 1]) : null;

    private static void Put(JsonArray list, JsonArray product, string name, JsonNode? wanted)
    {
        var at = IndexOf(list, name);
        if (at >= 0) list.RemoveAt(at);
        if (wanted is null) return;
        if (at < 0)   // after the nearest item before it that is here too
            at = product.Take(IndexOf(product, name)).Reverse().Select(item => IndexOf(list, NameOf(item)!)).FirstOrDefault(i => i >= 0, -1) + 1;
        list.Insert(at, wanted.DeepClone());
    }

    // what both have goes into the product's order; what only one has keeps its place
    private static void Arrange(JsonArray list, JsonArray product)
    {
        var both = new Queue<string>(Common(product, list));
        var ordered = list.Select(item => (IndexOf(product, NameOf(item)!) >= 0 ? At(list, both.Dequeue()) : item)?.DeepClone()).ToArray();
        list.Clear();
        foreach (var item in ordered) list.Add(item);
    }

    private static List<string> Common(JsonArray list, JsonArray other) => list.Select(i => NameOf(i)!).Where(name => IndexOf(other, name) >= 0).ToList();

    private static int IndexOf(JsonArray list, string name)
    {
        for (var at = 0; at < list.Count; at++) if (NameOf(list[at]) == name) return at;
        return -1;
    }

    private static JsonNode? At(JsonNode? node, string name) => node switch
    {
        JsonObject o => o[name],
        JsonArray list when IndexOf(list, name) is >= 0 and var at => list[at],
        _ => null,
    };

    /// <summary>The name an item of a list is known by: a text by itself, a part by its slug, key or name.</summary>
    private static string? NameOf(JsonNode? item) => item is JsonObject o ? Names.Select(n => Str(o[n])).FirstOrDefault(n => n is { Length: > 0 }) : Str(item);

    // two lists whose items all have a name of their own; any other list is one line as a whole
    private static (JsonArray Own, JsonArray Product)? Lists(JsonNode? own, JsonNode? product)
    {
        static bool Named(JsonArray list) => list.Select(NameOf).OfType<string>().Distinct(StringComparer.Ordinal).Count() == list.Count;
        return (own, product) is (JsonArray a, JsonArray b) && Named(a) && Named(b) ? (a, b) : null;
    }

    private static bool IsText(JsonObject o) => o.Count > 0 && o.All(p => p.Key is "en" or "fa");

    private sealed class Reader(List<ProductLine> lines, bool knowsBefore, bool persian)
    {
        public void Read(JsonNode? own, JsonNode? product, JsonNode? before, string[] path, string[] place)
        {
            if (JsonNode.DeepEquals(own, product)) return;
            if ((own, product) is (JsonObject a, JsonObject b) && !IsText(a) && !IsText(b))
                foreach (var name in b.Select(p => p.Key).Union(a.Select(p => p.Key), StringComparer.Ordinal).Where(name => !IsPieces(name, path)))
                    Read(a[name], b[name], At(before, name), [.. path, name], [.. place, .. Word(name, a[name] ?? b[name])]);
            else if (Lists(own, product) is var (list, wanted))
            {
                foreach (var name in wanted.Concat(list).Select(i => NameOf(i)!).Distinct(StringComparer.Ordinal))
                    Read(At(list, name), At(wanted, name), At(before, name), [.. path, name], [.. place, TitleOf(At(list, name) ?? At(wanted, name), name)]);
                if (!Common(list, wanted).SequenceEqual(Common(wanted, list), StringComparer.Ordinal))
                    Add(ProductLine.Moved, null, null, before is not JsonArray was || !Common(was, wanted).SequenceEqual(Common(wanted, was), StringComparer.Ordinal),
                        path, place);
            }
            else
                Add(own is null ? ProductLine.Added : product is null ? ProductLine.Removed : ProductLine.Changed, own, product,
                    !JsonNode.DeepEquals(before, product), path, place);
        }

        private void Add(string kind, JsonNode? own, JsonNode? product, bool updated, string[] path, string[] place)
            => lines.Add(new(JsonPointer.Of(path), kind, string.Join(" › ", place), Told(own), Told(product), knowsBefore && updated)
                { CanTake = product is not null || own is not JsonObject { } item || Str(item["slug"]) is null });

        // the pieces of a definition are written out where they are used, so they are not told a second time
        private static bool IsPieces(string name, string[] path) => name == SharedPieces.Section && (path.Length == 0 || path[^1] == "payload");

        private string[] Word(string name, JsonNode? value) => name == "payload" ? []
            : [value is JsonObject held && held["title"] is not null ? TitleOf(held, name) : DefinitionChanges.Named(name, persian)];

        private string TitleOf(JsonNode? item, string name)
            => item is JsonObject part && DefinitionChanges.TitleOf(part, persian) is { Length: > 0 } title ? title : name;

        private string Told(JsonNode? value)
        {
            var text = value switch
            {
                null => "",
                JsonObject o when IsText(o) => string.Join(" / ", o.Select(p => Str(p.Value)).OfType<string>()),
                JsonObject o when o["title"] is not null => DefinitionChanges.TitleOf(o, persian),
                JsonArray list when list.All(i => i is JsonValue) => string.Join(Say(persian, "list.comma"), list.Select(i => i!.ToString())),
                JsonValue one => one.ToString(),
                _ => value.ToJsonString(Readable),
            };
            return text.Length > Longest ? text[..Longest] + "…" : text;
        }

        private static readonly JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    }
}
