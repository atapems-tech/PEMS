using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.Application.Definitions;

/// <summary>A word of the definitions that has a new name, or a part that went: one line of <c>moved-words.json</c>. It changes every object that says
/// <paramref name="With"/>. A word and a new name may be a path from that object (<c>inputs.treeUrl</c>).</summary>
/// <param name="With">What the object says: a text, <c>"*"</c> for anything, <c>"^…"</c> for a pattern, the name <c>"*"</c> for one of its parts,
/// <c>null</c> for a part it does not have; without it every object that has the word.</param>
/// <param name="Word">The old word; without it the whole object is meant. A last name <c>*</c> (<c>set.*</c>) means every part, or every
/// entry of a list, whose value fits what <paramref name="With"/> says of it.</param>
/// <param name="Now">The new names; without them the word goes.</param>
/// <param name="As">The new value, where <c>*</c> is the old one and <c>$1</c> what the pattern of <paramref name="With"/> found in it; without it the value
/// stays.</param>
/// <param name="NotIn">The name of an object the word stays in.</param>
/// <param name="Shipped"><c>true</c>: what is meant becomes what the product ships at the same place of the same definition, a list under a new name with the
/// customer's own entries kept. An object: what the object lacks comes from the one of the product that says this. <c>"missing"</c>: a word the object lacks
/// is added as the product has it.</param>
public sealed record MovedWord(JsonObject? With, string? Word, IReadOnlyList<string>? Now, string? As, string? NotIn, JsonNode? Shipped)
{
    private sealed record Reading(JsonObject? Product, ICollection<string> Lost);

    /// <summary>The payload with the words of today, one after the other; <paramref name="product"/> is the definition as it ships now, and
    /// <paramref name="lost"/> gets a line for what has no place any more.</summary>
    public static JsonObject Read(JsonObject payload, IEnumerable<MovedWord> words, JsonObject? product, ICollection<string> lost)
    {
        var read = payload.DeepClone().AsObject();
        foreach (var word in words) word.Change(read, null, product, new(product, lost));
        return read;
    }

    private void Change(JsonNode? node, string? place, JsonNode? product, Reading reading)
    {
        if (node is JsonArray list)
            for (var i = list.Count - 1; i >= 0; i--) Change(list[i], null, (product as JsonArray)?.ElementAtOrDefault(i), reading);
        if (node is not JsonObject o) return;
        foreach (var (name, value) in o.ToList()) Change(value, name, (product as JsonObject)?[name], reading);
        if (place is not null && place == NotIn || !Fits(o, With)) return;
        if (Shipped is JsonObject like) Fill(o, Find(reading.Product, like));
        else if (Fits(Shipped, "missing")) Add(o, product as JsonObject);
        else if (Word is null) Replace(o, place, product, reading);
        else if (Last(Word) == "*") Values(o);
        else if (Holder(o, Word) is { } holder && holder.ContainsKey(Last(Word))) Rename(o, holder, product, reading);
    }

    // the whole object: as the product has it, else it goes; one the product does not have stays, and is told
    private void Replace(JsonObject o, string? place, JsonNode? product, Reading reading)
    {
        if (Shipped is null || product is null) reading.Lost.Add($"this is gone: {o.ToJsonString()}");
        if (Shipped is not null) { if (product is not null) o.ReplaceWith(product.DeepClone()); }
        else if (o.Parent is JsonArray list) list.Remove(o);
        else if (place is not null) (o.Parent as JsonObject)?.Remove(place);
    }

    private void Values(JsonObject o)
    {
        var path = Word!.Split('.')[..^1];
        if (path.Aggregate((JsonNode?)o, (node, name) => (node as JsonObject)?[name]) is JsonArray list)
            for (var i = 0; i < list.Count; i++) { if (Fits(list[i], Asked(Word!))) list[i] = Said(list[i]); }
        else if (Holder(o, Word!) is { } holder)
            foreach (var (name, value) in holder.ToList()) if (Fits(value, Asked(Word!))) holder[name] = Said(value);
    }

    // the old value in the words of the new one
    private string Said(JsonNode? value)
    {
        var said = As!.Replace("*", value?.ToString(), StringComparison.Ordinal);
        return Asked(Word!) is JsonValue asked && asked.TryGetValue<string>(out var pattern) && pattern[0] == '^'
            ? said.Replace("$1", Regex.Match(value?.ToString() ?? "", pattern).Groups[1].Value, StringComparison.Ordinal) : said;
    }

    // what With says of the part at a path
    private JsonNode? Asked(string path) => path.Split('.').Aggregate((JsonNode?)With, (node, name) => (node as JsonObject)?[name]);

    private void Add(JsonObject o, JsonObject? product)
    {
        if (Holder(product, Word!)?[Last(Word!)] is { } now && Holder(o, Word!, make: true) is { } into && !into.ContainsKey(Last(Word!)))
            into[Last(Word!)] = now.DeepClone();
    }

    private void Rename(JsonObject o, JsonObject holder, JsonNode? product, Reading reading)
    {
        var (word, value) = (Last(Word!), holder[Last(Word!)]);
        var at = holder.IndexOf(word);
        holder.RemoveAt(at);
        // told: a word that goes, and a new name for which the product has nothing
        if (Now is null ? Shipped is null : Shipped is not null && product is null)
            reading.Lost.Add($"{Word} is gone: {value?.ToJsonString()}");
        if (Shipped is not null)
        {
            foreach (var name in Now ?? [Word!])
                if ((Holder(product as JsonObject, name) ?? [])[Last(name)] is { } theirs) Take(Holder(o, name, make: true)!, Last(name), at, theirs);
            return;
        }
        foreach (var now in Now ?? [])
        {
            var into = Holder(o, now, make: true)!;
            var said = As is null ? value?.DeepClone() : Said(value);
            if (into == holder && !into.ContainsKey(Last(now))) into.Insert(at, Last(now), said);
            else into[Last(now)] = said;
        }
    }

    // what the product has under the name; of a list, the entries whose name the customer's own list does not have
    private static void Take(JsonObject into, string name, int at, JsonNode theirs)
    {
        if (into[name] is JsonArray own && theirs is JsonArray more)
        {
            var names = own.Select(e => (string?)(e as JsonObject)?["name"]).ToHashSet();
            foreach (var entry in more) if (names.Add((string?)(entry as JsonObject)?["name"])) own.Add(entry?.DeepClone());
        }
        else if (into.ContainsKey(name)) into[name] = theirs.DeepClone();
        else into.Insert(Math.Min(at, into.Count), name, theirs.DeepClone());
    }

    private static string Last(string path) => path[(path.LastIndexOf('.') + 1)..];

    // the object that holds the last name of a path
    private static JsonObject? Holder(JsonObject? o, string path, bool make = false)
    {
        foreach (var part in path.Split('.')[..^1])
        {
            if (make && o![part] is not JsonObject) o[part] = new JsonObject();
            o = o?[part] as JsonObject;
        }
        return o;
    }

    private static bool Fits(JsonNode? node, JsonNode? asked) => asked switch
    {
        null => true,
        JsonObject parts when node is JsonArray list => parts.Count == 1 && parts["*"] is JsonValue entry && list.Any(one => Fits(one, entry)),
        JsonObject parts => node is JsonObject o
            && parts.All(p => p.Key == "*" ? o.Any(one => Fits(one.Value, p.Value)) : p.Value is null ? o[p.Key] is null
                : o[p.Key] is { } own && Fits(own, p.Value)),
        JsonValue value when value.TryGetValue<string>(out var text) => text == "*"
            || node is JsonValue said && said.TryGetValue<string>(out var word) && (text[0] == '^' ? Regex.IsMatch(word, text) : word == text),
        _ => JsonNode.DeepEquals(node, asked),
    };

    private static JsonObject? Find(JsonNode? node, JsonObject like) => node switch
    {
        JsonObject o when Fits(o, like) => o,
        JsonObject o => o.Select(p => Find(p.Value, like)).FirstOrDefault(found => found is not null),
        JsonArray list => list.Select(item => Find(item, like)).FirstOrDefault(found => found is not null),
        _ => null,
    };

    private static void Fill(JsonObject o, JsonObject? from)
    {
        foreach (var (name, value) in from ?? [])
            if (!o.ContainsKey(name)) o[name] = value?.DeepClone();
            else if (o[name] is JsonObject own && value is JsonObject more) Fill(own, more);
    }
}
