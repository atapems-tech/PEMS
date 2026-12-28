using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.Application.Definitions;

/// <summary>Reads a lookup of an earlier version, which names a table and its columns, as one that names the model over it and its fields (the same words as
/// <c>tools/unify/model_targets.py</c>).</summary>
public static partial class OldTargets
{
    private const string Old = "entity:";

    private static readonly HashSet<string> Texts = new(["sort", "search", "fields", "subLabel", "text", "label", "pattern", "require", "numbering", "title",
        "defaultSort", "order"], StringComparer.Ordinal);

    /// <summary>What a word stands for: the model over its table, or the table itself where no model holds it.</summary>
    private sealed record Words(string? Model, Dictionary<string, string>? Fields, string? Table, string? Key, Dictionary<string, string>? Columns);

    /// <summary>A table no model holds: its key when it is one column, and the columns a definition names without asking the database, with the field type of
    /// each.</summary>
    public sealed record BareTable(string Name, string? Key, IReadOnlyDictionary<string, string> Columns);

    private static readonly Lazy<Dictionary<string, Words>> Map = new(() =>
    {
        using var stream = typeof(OldTargets).Assembly.GetManifestResourceStream("PEMS.Definitions.old-targets.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, Words>>(stream, JsonSerializerOptions.Web)!;
    });

    private static readonly Lazy<Dictionary<string, string>> Tables = new(() => ModelsByWord.ToDictionary(m => m.Value, m => m.Key, StringComparer.Ordinal));

    private static readonly Lazy<Dictionary<string, string>> ByName = new(() => ModelsByWord.Keys.ToDictionary(k => Field(null, k), StringComparer.Ordinal));

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")]
    private static partial Regex WordEnd();

    [GeneratedRegex(@"\{([^{}]*)\}")]
    private static partial Regex Part();

    [GeneratedRegex(@"(?<![\w.'])(?<![\w.]-)([a-z][a-z0-9\-]*)\.([A-Z][A-Za-z0-9]*)(?:\.([A-Z][A-Za-z0-9]*))?(?![\w\-.])")]
    private static partial Regex Path();

    /// <summary>The model over the table of each word.</summary>
    public static IReadOnlyDictionary<string, string> ModelsByWord
        => Map.Value.Where(m => m.Value.Model is not null).ToDictionary(m => m.Key, m => m.Value.Model!, StringComparer.Ordinal);

    /// <summary>The tables no model holds, by their word.</summary>
    public static IReadOnlyDictionary<string, BareTable> BareTables
        => Map.Value.Where(m => m.Value.Table is not null)
            .ToDictionary(m => m.Key, m => new BareTable(m.Value.Table!, m.Value.Key, m.Value.Columns ?? new()), StringComparer.Ordinal);

    /// <summary>The model a target names, in the words of today; the target itself when it names one already or no model holds the table.</summary>
    public static string? Model(string? target)
        => target is not null && target.StartsWith(Old, StringComparison.Ordinal) && Map.Value.TryGetValue(target[Old.Length..], out var words)
            ? words.Model ?? target : target;

    /// <summary>The table an import maps to columns by their names, for the model that holds it; null for a model with its own table.</summary>
    public static string? TableOf(string? model) => model is null ? null : model.StartsWith(Old, StringComparison.Ordinal) ? model[Old.Length..]
        : Tables.Value.GetValueOrDefault(model);

    /// <summary>The field of the model over <paramref name="table"/> for a column; <c>EmployeeId.Position</c> is a field of the row that one points
    /// to.</summary>
    public static string Field(string? table, string column)
    {
        var dot = column.IndexOf('.', StringComparison.Ordinal);
        var first = dot < 0 ? column : column[..dot];
        var named = first.Length > 2 && first.EndsWith("Id", StringComparison.Ordinal) ? first[..^2] : first;
        var own = (table is null ? null : Map.Value.GetValueOrDefault(table)?.Fields?.GetValueOrDefault(first))
            ?? WordEnd().Replace(named, "-").ToLowerInvariant();
        return dot < 0 ? own : $"{own}.{Field(named, column[(dot + 1)..])}";
    }

    public static string Label(string? table, string label)
        => label.Contains('{', StringComparison.Ordinal)
            ? Part().Replace(label, m => IsColumn(m.Groups[1].Value) ? "{" + Field(table, m.Groups[1].Value) + "}" : m.Value) : IsColumn(label)
            ? Field(table, label) : label;

    private static bool IsColumn(string name) => name.Length > 0 && char.IsAsciiLetterUpper(name[0]);

    /// <summary>The payload in the words of today; the payload itself when it names no table and no column.</summary>
    public static JsonObject Read(JsonObject payload)
    {
        var tables = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var field in (payload["fields"] as JsonArray ?? []).OfType<JsonObject>())
            if ((Str(field["slug"]) ?? Str(field["name"])) is { } name)
                tables[name] = Str(field["target"]) is { } target && target.StartsWith(Old, StringComparison.Ordinal) ? target[Old.Length..] : null;
        if (!Holds(payload)) return payload;
        var read = payload.DeepClone().AsObject();
        new Reader(tables).Change(read, null, within: false);
        return read;
    }

    private static bool Holds(JsonNode? node) => node switch
    {
        JsonObject o => o.Any(p => p.Key != "import"
            && (p.Key is "linkTexts" or "follows" || p.Key.StartsWith(Old, StringComparison.Ordinal) || Path().IsMatch(p.Key) || p.Key == "lookups"
            && OldLookups(p.Value) || Holds(p.Value))),
        JsonArray list => list.Any(Holds),
        _ => Str(node) is { } text && (text.StartsWith(Old, StringComparison.Ordinal) || Path().IsMatch(text)),
    };

    private static bool OldLookups(JsonNode? lookups)
        => (lookups switch { JsonArray list => list, JsonObject o => o.Select(p => p.Value), _ => [] })
            .Any(l => l is JsonObject one ? Shown(one["label"]).Concat(Shown(one["columns"])).Any(Names) : Str(l) is { } text
                && text.Contains('.', StringComparison.Ordinal) && Names(text[(text.IndexOf('.', StringComparison.Ordinal) + 1)..]));

    private static IEnumerable<string> Shown(JsonNode? node) => node is JsonObject o ? o.Select(p => Str(p.Value)).OfType<string>() : Str(node) is { } text
        ? [text] : [];

    private static bool Names(string label) => IsColumn(label) || Part().Matches(label).Any(m => IsColumn(m.Groups[1].Value));

    /// <summary>One read of a payload.</summary>
    private sealed class Reader(Dictionary<string, string?> tables)
    {
        public void Change(JsonNode? node, string? name, bool within)
        {
            if (node is JsonArray list)
            {
                for (var i = 0; i < list.Count; i++)
                    if (Str(list[i]) is { } text) { if (within && Text(text) is var read && read != text) list[i] = read; }
                    else Change(list[i], name, within);
                return;
            }
            if (node is not JsonObject o || name == "import") return;   // an import maps columns by their names
            if (Str(o["target"]) is { } target && target.StartsWith(Old, StringComparison.Ordinal)) Pointing(o, target[Old.Length..]);
            if (o["targets"] is JsonArray targets) for (var i = 0; i < targets.Count; i++) targets[i] = Model(Str(targets[i]));
            if (o["targets"] is JsonArray) o.Remove("targetLabel");   // a row of many models is labelled by its model
            if (name == "linkTexts" && Str(o["entity"]) is { } linked && Model(Old + linked) is { } model && model.Contains('.', StringComparison.Ordinal))
            {
                Rename(o, "entity", "model");
                o["model"] = model;
                foreach (var column in new[] { "label", "second", "active" }) Relabel(o, column, linked);
            }
            if (name == "follows" && Str(o["entity"]) is { } followed && o["values"] is JsonObject values)
            {
                o.Remove("entity");   // the lookup says it
                foreach (var column in values.Select(v => v.Key).ToList())
                    if (Str(values[column]) is { } value && value.Contains('{', StringComparison.Ordinal)) values[column] = Label(followed, value);
            }
            foreach (var (key, value) in o.ToList())
            {
                if (key == "lookups") Lookups(value);
                if (Str(value) is { } text) { if (key == "model" || Texts.Contains(key) || within) o[key] = key == "model" ? Model(text) : Text(text); }
                else Change(value, key, Texts.Contains(key));
                if (key.StartsWith(Old, StringComparison.Ordinal) && Model(key) is { } kind) Rename(o, key, kind);   // the kinds of a reference
                if (within && name == "require" && Text(key) is var renamed && renamed != key) Rename(o, key, renamed);
            }
        }

        private static void Pointing(JsonObject o, string table)
        {
            if (Model(Old + table) is not { } model) return;
            o["target"] = model;
            Relabel(o, "targetLabel", table);
            if (o["field"] is null) Relabel(o, "label", table);
            if ((o["mustExist"] as JsonObject)?["where"] is JsonObject where)
                foreach (var column in where.Select(w => w.Key).ToList()) Rename(where, column, Field(table, column));
            if ((o["typed"] as JsonObject)?["by"] is JsonArray by) for (var i = 0; i < by.Count; i++) by[i] = Label(table, Str(by[i]) ?? "");
        }

        private void Lookups(JsonNode? node)
        {
            if (node is JsonArray list) { foreach (var one in list.OfType<JsonObject>()) Lookup(one); return; }
            if (node is not JsonObject named) return;
            foreach (var (name, value) in named.ToList())
                if (value is JsonObject one) Lookup(one);
                else if (Str(value) is { } text && text.IndexOf('.', StringComparison.Ordinal) is > 0 and var dot)
                    named[name] = text[..(dot + 1)] + Label(TableOf(text[..dot]), text[(dot + 1)..]);
        }

        private void Lookup(JsonObject one)
        {
            var table = Str(one["target"]) is { } target ? OldTargets.TableOf(target) : TableOf(Str(one["field"]) ?? "");
            Relabel(one, "label", table);
            if (one["columns"] is JsonObject columns) foreach (var name in columns.Select(c => c.Key).ToList()) Relabel(columns, name, table);
        }

        private static void Relabel(JsonObject o, string name, string? table)
        {
            if (o[name] is JsonObject byLanguage) foreach (var language in byLanguage.Select(l => l.Key).ToList()) Relabel(byLanguage, language, table);
            else if (Str(o[name]) is { } label) o[name] = Label(table, label);
        }

        private string Text(string text)
            => Path().Replace(text, m => TableOf(m.Groups[1].Value) is not { } table ? m.Value : m.Groups[1].Value + "."
                + Field(table, m.Groups[3].Success ? $"{m.Groups[2].Value}Id.{m.Groups[3].Value}" : m.Groups[2].Value));

        private string? TableOf(string field) => tables.TryGetValue(field, out var table) ? table : ByName.Value.GetValueOrDefault(field);

        private static void Rename(JsonObject o, string from, string to)
        {
            if (from == to || o.ContainsKey(to)) return;
            var (at, value) = (o.IndexOf(from), o[from]);
            o.RemoveAt(at);
            o.Insert(at, to, value);
        }
    }
}
