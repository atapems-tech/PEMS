using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.UI.Abstractions;

namespace PEMS.Application.Definitions;

/// <summary>The names the stored definitions of an earlier version give their models, lists and addresses, each with the one of today.</summary>
public sealed partial class StoredNames
{
    private readonly List<(Regex Pattern, string Target)> _routes = [];

    /// <summary>The table classes of this version by name; empty when the caller does not know them.</summary>
    public IReadOnlySet<string> Tables { get; init; } = new HashSet<string>();

    public bool IsGone(string? table) => table is not null && Tables.Count > 0 && !Tables.Contains(table);

    /// <summary>The record type a model was made from, to the key of the model.</summary>
    public Dictionary<string, string> Types { get; } = new(StringComparer.Ordinal);

    /// <summary>The choice list of a record type or a field, to the options of the model.</summary>
    public Dictionary<string, string> Options { get; } = new(StringComparer.Ordinal);

    /// <summary>The names the fields of a model had in its record type, by the key of the model: old name to field.</summary>
    public Dictionary<string, IReadOnlyDictionary<string, string>> Fields { get; } = new(StringComparer.Ordinal);

    // the same for the fields of a form a link fills in advance
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _forms = new(StringComparer.Ordinal);

    [GeneratedRegex(@"^/f/(?<form>[^/?#]+)\?")]
    private static partial Regex FormLink();

    [GeneratedRegex("(?<=[?&])[A-Za-z][A-Za-z0-9]*(?==)")]
    private static partial Regex QueryName();

    /// <summary>Reads what a published model or module says of the names it had.</summary>
    public void Learn(string kind, string key, JsonObject payload)
    {
        if (kind == DefinitionSections.Model)
        {
            var legacy = (payload["model"] as JsonObject)?["legacy"];
            if (On(legacy) || legacy is JsonObject)
            {
                var type = Str((legacy as JsonObject)?["recordType"]) ?? key.Replace('.', '-');
                Types[type] = key;
                Options[type + "-options"] = key + ".options";
                var columns = Fields[key] = ColumnsOf(legacy as JsonObject, payload["fields"]);
                foreach (var (form, value) in new[] { "form", "forms" }.SelectMany(s => payload[s] as JsonObject ?? []))
                {
                    var written = value?.ToJsonString() ?? "";
                    // a line that fills a field of the model ("field") still has the old name
                    bool Says(string text) => written.Contains(text, StringComparison.Ordinal);
                    _forms[form] = columns.Where(c => !Says($"\"{c.Key}\"") && !Says($"\"field\":\"{c.Value}\""))
                        .ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal);
                }
            }
            foreach (var field in Objects(payload["fields"]))
                if (Str(field["formerOptions"]) is { } list) Options[list] = $"{key}.{Str(field["slug"])}.options";
        }
        if (kind != DefinitionSections.Module || payload["routes"] is not JsonObject tables) return;
        foreach (var table in tables.Select(t => t.Value).OfType<JsonObject>())
            foreach (var route in Objects((table["payload"] as JsonObject ?? table)["routes"]))
                if (Str(route["pattern"]) is { } pattern && Str(route["target"]) is { } target) _routes.Add((PatternOf(pattern), target));
    }

    private static IEnumerable<JsonObject> Objects(JsonNode? list) => (list as JsonArray ?? []).OfType<JsonObject>();

    // a field nothing is said of was called orderDate for order-date
    private static Dictionary<string, string> ColumnsOf(JsonObject? legacy, JsonNode? fields)
    {
        var columns = (legacy?["columns"] as JsonObject ?? []).Where(c => Str(c.Value) is not null)
            .ToDictionary(c => c.Key, c => Str(c.Value)!, StringComparer.Ordinal);
        var known = columns.Values.Concat(Objects(legacy?["choices"]).Select(c => Str(c["field"]))).ToHashSet();
        var byName = new ModelFieldLines(new JsonObject { ["fields"] = fields?.DeepClone() });
        foreach (var slug in Slug.SlugsIn(fields))
            if (byName.Filled(slug) is var old && old != slug && !known.Contains(slug)) columns.TryAdd(old, slug);
        return columns;
    }

    // Name/{id} takes any one word there, Name/{*rest} everything after it
    private static Regex PatternOf(string pattern)
        => new("^/" + string.Join('/', pattern.Trim('/').Split('/').Select(part => part.StartsWith("{*", StringComparison.Ordinal) ? ".*"
            : part.StartsWith('{') ? $"(?<{part.Trim('{', '}', '?')}>[^/?#]+)" : Regex.Escape(part))).Replace("/.*", "(/.*)?") + @"(?=$|[?#])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The address of today of an old one; the text itself when it is none.</summary>
    public string Address(string text)
    {
        if (!text.StartsWith('/')) return text;
        if (FormLink().Match(text) is { Success: true } link && _forms.TryGetValue(link.Groups["form"].Value, out var fields))
            return QueryName().Replace(text, m => fields.GetValueOrDefault(m.Value, m.Value));
        foreach (var (pattern, target) in _routes)
            if (pattern.Match(text) is { Success: true } match)
            {
                var address = target;
                foreach (var name in match.Groups.Keys) address = address.Replace("{" + name + "}", match.Groups[name].Value, StringComparison.Ordinal);
                var rest = text[match.Length..];
                return address + (address.Contains('?') && rest.StartsWith('?') ? "&" + rest[1..] : rest);
            }
        return text;
    }
}

/// <summary>Reads a stored definition of an earlier version as one of today: the words that were renamed, the inputs that went with nobody using them, the
/// names of record types and the old addresses. Used once per database, by the conversion at the start.</summary>
public static class StoredWords
{
    private static readonly string[] GoneOfField = ["mask", "mergeFields", "images", "formerOptions"], GoneOfRights = ["matrix", "actions", "viewWithAny"];

    /// <summary>The payload of a definition or a part in the words of today; <paramref name="lost"/> gets a line for what cannot be said any more.</summary>
    public static JsonObject Read(string kind, JsonObject payload, StoredNames names, ICollection<string> lost)
    {
        var read = OldTargets.Read(OldWords.Read(payload)).DeepClone().AsObject();
        ComponentSettings.Split(read);
        if (kind == DefinitionSections.Module) { read.Remove("routes"); (read["settings"] as JsonObject)?.Remove("documentTargets"); }
        if (kind == DefinitionSections.Model) read.Remove("link");   // the page of a document by its type, which only a dropped address asked for
        // a flow names its model; the model named the flow too
        if (read["model"] is JsonObject head) Without(head, ["legacy", "workflow", "origin"]);
        foreach (var own in new[] { "flow", "screen", "module" }.Select(name => read[name]).OfType<JsonObject>()) Without(own, ["origin", "replaces"]);
        Contents(read);
        if (kind == "permission-set") Rights(read, names);
        else if (kind == DefinitionSections.Module)
            foreach (var rights in EntriesOf(read["permissions"])) Rights(rights, names);
        // the version before remembered the starting rows under their list of today
        if (kind == "reference-data") read.Remove("legacy");
        foreach (var rows in EntriesOf(read["seed"])) rows.Remove("legacy");
        if (kind is DefinitionSections.Flow or "workflow") Timers(read, lost);
        Change(read, names, lost);
        return read;
    }

    // what the entries of a section say
    private static IEnumerable<JsonObject> EntriesOf(JsonNode? section)
        => (section as JsonObject ?? []).Select(p => p.Value).OfType<JsonObject>().Select(entry => entry["payload"] as JsonObject ?? entry);

    // a module lists the definitions of other modules it has; its own have its name in their key
    private static void Contents(JsonObject module)
    {
        if (module["contents"] is not JsonObject contents || Str((module["module"] as JsonObject)?["slug"]) is not { } name) return;
        foreach (var (list, keys) in contents.ToList())
        {
            var others = (keys as JsonArray ?? []).Select(Str).Where(k => k?.StartsWith(name + ".", StringComparison.Ordinal) == false).ToList();
            if (others.Count == 0) contents.Remove(list);
            else contents[list] = new JsonArray(others.Select(k => (JsonNode?)k).ToArray());
        }
        if (contents.Count == 0) module.Remove("contents");
    }

    // the rights a matrix gave are stored grants of the roles by now
    private static void Rights(JsonObject set, StoredNames names)
    {
        Without(set, GoneOfRights);
        if (set["entities"] is JsonObject tables) Without(tables, tables.Select(t => t.Key).Where(names.IsGone).ToList());
    }

    private static void Without(JsonObject node, IEnumerable<string> names)
    {
        foreach (var name in names) node.Remove(name);
    }

    // a timer without where never ran in a flow of a model; the reminders of the model do the same work
    private static void Timers(JsonObject flow, ICollection<string> lost)
    {
        if (flow["timers"] is not JsonArray timers) return;
        foreach (var timer in timers.Where(t => t is not JsonObject one || one["where"] is null).ToList())
        {
            timers.Remove(timer);
            lost.Add("a timer without a condition; a reminder of the model does the same: " + timer?.ToJsonString());
        }
    }

    private static void Change(JsonNode? node, StoredNames names, ICollection<string> lost)
    {
        if (node is JsonArray list)
        {
            for (var i = 0; i < list.Count; i++)
                if (Str(list[i]) is { } text) { if (names.Address(text) is var now && now != text) list[i] = now; }
                else Change(list[i], names, lost);
            return;
        }
        if (node is not JsonObject o) return;
        Layout(o);
        Grid(o);
        Adopted(o);
        if (o["name"] is not null || o["slug"] is not null) Without(o, GoneOfField);
        if (o["handler"] is not null && o["parameters"] is JsonObject given) Handler(Str(o["handler"])!, given, names, lost);
        if (Str(o["provider"]) is "entity" or "entity-options")
            lost.Add($"the provider {Str(o["provider"])} is gone; name the model over {Str((o["parameters"] as JsonObject)?["entity"])} with record");
        if (o["lookups"] is JsonObject lookups)
            foreach (var (field, lookup) in lookups)
                if (Str((lookup as JsonObject)?["entity"]) is { } table && names.IsGone(table))
                    lost.Add($"the lookup {field} names the table {table}; it needs the model over it");
        if (WholeNumber(o["skipRows"]) is { } skipped)
        {
            o.Remove("skipRows");
            if (skipped > 0 && o["header"] is null) o["header"] = new JsonObject { ["row"] = skipped };
        }
        foreach (var (name, value) in o.ToList())
            if (Str(value) is not { } text) Change(value, names, lost);
            else if (name is "recordType" or "target" or "model" && names.Types.TryGetValue(text, out var model)) o[name] = model;
            else if (names.Options.TryGetValue(text, out var options)) o[name] = options;
            else if (names.Address(text) is var now && now != text) o[name] = now;
    }

    /// <summary>The layouts form-page and print-page are the one of a list: the buttons of a form page stand in its footer.</summary>
    private static void Layout(JsonObject page)
    {
        if (Str(page["layout"]) is not ("form-page" or "print-page")) return;
        page["layout"] = "list-page";
        if (page["regions"] is not JsonObject regions || regions["actions"] is not JsonArray buttons) return;
        regions.Remove("actions");
        if (regions["footer"] is JsonArray footer) foreach (var button in buttons) footer.Add(button?.DeepClone());
        else regions["footer"] = buttons;
    }

    /// <summary>A grid that says no look keeps the one it had when none was said, and a minimal one its height.</summary>
    private static void Grid(JsonObject part)
    {
        if ((Str(part["component"]) ?? Str(part["list"])) != "data-grid") return;
        if (part[ComponentSettings.SettingsKey] is not JsonObject look) part[ComponentSettings.SettingsKey] = look = [];
        look["variant"] ??= "default";
        if (Str(look["variant"]) == "minimal") look["fit"] ??= "content";
    }

    /// <summary>A model over an old table names the fields that have a column of their own in place of the ones that do not.</summary>
    private static void Adopted(JsonObject payload)
    {
        if (payload["storage"] is not JsonObject storage || storage["adopt"] is not JsonObject adopt || !adopt.ContainsKey("same")) return;
        var named = new[] { adopt["same"], adopt["columns"], storage["changed"] }.SelectMany(NamesIn).ToHashSet();
        var own = Slug.SlugsIn(payload["fields"]).Where(f => !named.Contains(f)).ToList();
        adopt.Remove("same");
        if (own.Count > 0) adopt["own"] = new JsonArray(own.Select(f => (JsonNode?)f).ToArray());
    }

    private static IEnumerable<string?> NamesIn(JsonNode? said)
        => said switch { JsonObject names => names.Select(n => n.Key), JsonArray list => list.Select(Str), _ => [] };

    private static void Handler(string handler, JsonObject given, StoredNames names, ICollection<string> lost)
    {
        if (handler == "file.export") given.Remove("title");
        if (handler == "record.toggle" && Str(given["field"]) is { } field)
        {
            if (field is not ("is-active" or "isActive")) lost.Add($"record.toggle switches is-active only; {field} needs record.update");
            given.Remove("field");
        }
        if (handler == "editor.image") lost.Add("the handler editor.image is gone; a form that stores pictures names an action of image.save");
        if (handler.StartsWith("entity.", StringComparison.Ordinal) && Str(given["entity"]) is { } table && names.IsGone(table))
            lost.Add($"{handler} names the table {table}; it needs the model over it");
    }
}
