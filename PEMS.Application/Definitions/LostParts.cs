using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.Application.Definitions;

/// <summary>What a container shows and the program loses: a form field the user fills in and no step of its action reads (the form says "saved"), and a part of
/// a page in a region its layout does not have (the page stays empty there). Said at validate and publish; what is lost today too is not named, so a stored
/// definition is never refused for it. tools/unify/lost_parts.py holds the same rules.</summary>
public static partial class LostParts
{
    private const string Name = "name", Handler = "handler", Run = "action.run";

    // the steps that name each value they read; any other handler reads the posted values its own way, so nothing is said of its form
    private static readonly string[] Naming = ["record.", "values.", "action.", "workflow.", "person.", "rows.", "notification.", "access."];

    // of those, the actions of an import: they read the rows and the status the user chose by themselves
    private const string Import = "record.import.";

    // read without being named: the comment of a step, the file of an import, the version and the key of the record
    private static readonly string[] Always = ["comment", "file", "rowVersion", "id"];

    [GeneratedRegex(@"[A-Za-z_][\w-]*", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    /// <param name="served">The payload of a layout, a form, a page or an action as it is served now (kind, key); null when there is none.</param>
    public static async Task<IReadOnlyList<DefinitionFieldError>> FindAsync(string kind, string key, JsonObject payload, JsonObject? published,
        Func<string, string, Task<string?>> served)
    {
        var found = await PlacesAsync(kind, key, payload, served);
        if (found.Count == 0) return [];
        var known = published is null ? [] : (await PlacesAsync(kind, key, published, served)).Select(p => (p.Kind, p.Key, p.Name)).ToHashSet();
        // a form or a page that is served from another place today (its own row, a screen it moves out of) loses there what it lost before
        foreach (var (k, name) in found.Where(p => !known.Contains((p.Kind, p.Key, p.Name))).Select(p => (p.Kind, p.Key)).Distinct().ToList())
            if (await served(k, name) is { } now)
                known.UnionWith((await PlacesAsync(new(k, name, now, null, null, null, ""), None, served)).Select(p => (p.Kind, p.Key, p.Name)));
        return found.Where(p => !known.Contains((p.Kind, p.Key, p.Name))).Select(p => p.Error).ToList();
    }

    private static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>();

    private sealed record Place(string Kind, string Key, string Name, DefinitionFieldError Error);

    private static async Task<List<Place>> PlacesAsync(string kind, string key, JsonObject payload,
        Func<string, string, Task<string?>> served)
    {
        var held = DefinitionSections.Expand(kind, key, payload).Definitions;
        var own = held.Where(d => d.Kind == "action").GroupBy(d => d.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().PayloadJson);
        var found = new List<Place>();
        foreach (var d in held.Where(d => d.Kind is "form" or "page" or DefinitionSections.Screen)) found.AddRange(await PlacesAsync(d, own, served));
        return found;
    }

    /// <param name="own">The actions of the container of the form or page, by key.</param>
    private static async Task<IReadOnlyList<Place>> PlacesAsync(SectionedDefinition d, IReadOnlyDictionary<string, string> own,
        Func<string, string, Task<string?>> served)
    {
        if (JsonNode.Parse(d.PayloadJson) is not JsonObject root) return [];
        var (page, at) = d.Kind == DefinitionSections.Screen ? (root["page"] as JsonObject ?? [], "/page") : (root, "");
        if (d.Kind != "form") return Regions(d, page, at, page["regions"] is null ? null : await served("layout", Str(page["layout"]) ?? "")).ToList();
        var fields = (root["fields"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var filled = fields.Where(IsFilled).ToList();
        if (filled.Count == 0 || await ReadAsync(root, async k => own.GetValueOrDefault(k) ?? await served("action", k)) is not { } read) return [];
        return filled.Select(f => Str(f[Name])!).Where(n => !read.Contains(n) && !Steers(n, root, fields))
            .Select(n => new Place(d.Kind, d.Key, n, Unread(d, n, fields.FindIndex(f => Str(f[Name]) == n)))).ToList();
    }

    private static DefinitionFieldError Unread(SectionedDefinition form, string field, int at)
        => DefinitionFieldError.Told(form.At($"/fields/{at}"), "unread-field", "Def_Err_UnknownField", InBoth("form.unreadField", form.Key, field));

    // a field the user fills in; a required box is a confirmation, and the form itself reads it
    private static bool IsFilled(JsonObject field)
        => Str(field[Name]) is { Length: > 0 } name && !Always.Contains(name) && !On(field["readOnly"]) && !On(field["hidden"])
            && !(Str(field["kind"]) == "checkbox" && On(field["required"]));

    // a field another part of the form names (a condition, the choices of another field) steers the form
    private static bool Steers(string name, JsonObject form, List<JsonObject> fields)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (part, value) in form) if (part is not ("fields" or "columns" or "id")) Words(value, words);
        foreach (var field in fields.Where(f => Str(f[Name]) != name)) foreach (var (part, value) in field) if (part != Name) Words(value, words);
        return words.Contains(name);
    }

    // the words of the actions of the form; null when one of them may read a value without naming it
    private static async Task<HashSet<string>?> ReadAsync(JsonObject form, Func<string, Task<string?>> action)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        var asked = new Queue<string>(new[] { form }.Concat((form["submitActions"] as JsonArray ?? []).OfType<JsonObject>())
            .SelectMany(o => new[] { Str(o["actionKey"]), Str(o["action"]) }).OfType<string>());
        if (asked.Count == 0) return null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (asked.TryDequeue(out var key))
        {
            if (!seen.Add(key)) continue;
            if (await action(key) is not { } json || JsonNode.Parse(json) is not { } root) return null;
            foreach (var step in Steps(root))
            {
                var (handler, given) = (Str(step[Handler])!, step["parameters"] as JsonObject);
                if (handler.StartsWith(Import, StringComparison.Ordinal) || !Naming.Any(n => handler.StartsWith(n, StringComparison.Ordinal))) return null;
                if (handler is "record.save" or "record.create" or "record.update" && given?["fields"] is null && given?["map"] is null) return null;
                if (handler == Run && step["values"] is null && Str(given?["action"]) is { } next) asked.Enqueue(next);   // it is given every value
            }
            Words(root, words);
        }
        return words;
    }

    private static IEnumerable<JsonObject> Steps(JsonNode? node) => node switch
    {
        JsonObject o => (Str(o[Handler]) is null ? [] : new[] { o }).Concat(o.SelectMany(p => Steps(p.Value))),
        JsonArray list => list.SelectMany(Steps),
        _ => [],
    };

    // the inputs whose own names are those of fields, and those whose word is one of the engine
    private static readonly HashSet<string> KeyedByField = new(StringComparer.Ordinal)
        { "values", "set", "match", "map", "fields", "where", "defaults", "compute", "as", "lookups", "add" };
    private static readonly HashSet<string> OfTheEngine = new(StringComparer.Ordinal) { "type", "kind", "icon", "format" };

    /// <summary>Every name the parts of a model use as a value, also inside their expressions. The inputs themselves, types, texts for people and addresses in
    /// <paramref name="module"/> name no field.</summary>
    public static IReadOnlySet<string> NamesIn(JsonNode? node, string module)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        Read(node, false);
        return words;

        void Read(JsonNode? part, bool keyed)
        {
            if (part is JsonArray list) foreach (var item in list) Read(item, false);
            else if (part is JsonObject o)
            {
                if (o.ContainsKey("en") || o.ContainsKey("fa")) return;
                if (keyed) foreach (var key in o.Select(p => p.Key)) words.UnionWith(Word().Matches(key).Select(m => m.Value));
                foreach (var (name, value) in o)
                    if (keyed || !OfTheEngine.Contains(name)) Read(value, KeyedByField.Contains(name));
            }
            else if (Str(part) is { } text && !text.StartsWith(module + ".", StringComparison.Ordinal)) Words(part, words);
        }
    }

    // the words of the names and texts of a node, without what is written for people
    private static void Words(JsonNode? node, HashSet<string> into)
    {
        if (node is JsonArray list) foreach (var item in list) Words(item, into);
        else if (node is JsonObject o)
        {
            if (o.ContainsKey("en") || o.ContainsKey("fa")) return;
            foreach (var (name, value) in o) { Take(name); Words(value, into); }
        }
        else if (Str(node) is { } text) Take(text);

        void Take(string text) { foreach (Match word in Word().Matches(text)) into.Add(word.Value); }
    }

    private static IEnumerable<Place> Regions(SectionedDefinition page, JsonObject root, string at, string? layout)
    {
        if (layout is null || root["regions"] is not JsonObject filled) yield break;
        var regions = RegionsOf(JsonNode.Parse(layout)).ToHashSet(StringComparer.Ordinal);
        foreach (var name in filled.Where(r => !regions.Contains(r.Key) && r.Value is JsonArray { Count: > 0 }).Select(r => r.Key))
        {
            yield return new(page.Kind, page.Key, name, DefinitionFieldError.Told(page.At(at + "/regions/" + DefinitionSections.Escape(name)), "unknown-region",
                "Def_Err_UnknownField", InBoth("page.unknownRegion", Str(root["layout"]), name, Joined(regions))));
        }
    }

    private static IEnumerable<string> RegionsOf(JsonNode? node) => node switch
    {
        JsonObject o => (Str(o["region"]) is { } region ? new[] { region } : []).Concat(o.SelectMany(p => RegionsOf(p.Value))),
        JsonArray list => list.SelectMany(RegionsOf),
        _ => [],
    };
}
