using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2, batch B; P13, P15, P16): optional inputs of a model's field that change what a write stores. A field without them is written as before.
//   "normalize": ["trim", "upper", { "cut": 50 }]   P16: the steps a posted text goes through, in order, before its size is checked (trim, upper, lower, collapse, emptyNull, alphanumeric = letters and digits only, { cut: n }, { replace: [from, to] }, { list: "," })
//   "sanitize": "rich-text"                         P16: the text is cleaned by the rich-text sanitizer on every write, whatever the form
//   "codec": "node-edge-lines"                      P15: the user edits a text, a named codec stores another form of it (FieldCodecs)
//   "clampInsteadOfRefuse": true                    P13: a number outside min and max is stored as the nearest limit
//   "defaultInsteadOfRefuse": true                  SCRUM-1385: a posted value that does not fit (no choice of the field, outside min and max) is stored as the field's default
//   "default": { "next": { "scope": ["parent"] } }  P13: the next order number among the rows with the same scope values (1 when there is none)
//   "numberingScope": ["vdr-item"]                  the {seq:N} of the field's "numbering" counts only among the rows with the same values in these fields (up to 4): C-001 for each document

/// <summary>One step of a field's <c>normalize</c>: its kind and, for <c>cut</c>, the number of characters kept.</summary>
public sealed record NormalizeStep(string Kind, int Length = 0, string? From = null, string? To = null);

public static class FieldNormalize
{
    public const int MaxSteps = 6;
    public const int MaxCut = 4000;
    public const string RichText = "rich-text";
    public static readonly IReadOnlyList<string> Kinds = ["trim", "upper", "lower", "collapse", "emptyNull", "alphanumeric"];
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    /// <summary>The steps of a valid <c>normalize</c>; null when the field names none (or the list does not validate: a draft that does not validate is never read).</summary>
    public static IReadOnlyList<NormalizeStep>? Parse(JsonNode? node)
    {
        if (node is not JsonArray list || list.Count is 0 or > MaxSteps) return null;
        var steps = new List<NormalizeStep>();
        foreach (var item in list)
        {
            if (EntityJson.Str(item) is { } kind && Kinds.Contains(kind, StringComparer.Ordinal)) steps.Add(new NormalizeStep(kind));
            else if (item is JsonObject o && o.Count == 1 && o["cut"] is JsonValue v && v.TryGetValue<int>(out var n) && n is >= 1 and <= MaxCut) steps.Add(new NormalizeStep("cut", n));
            else if (item is JsonObject r && r.Count == 1 && r["replace"] is JsonArray { Count: 2 } pair && EntityJson.Str(pair[0]) is { Length: >= 1 and <= 20 } find && pair[1] is JsonValue && EntityJson.Str(pair[1]) is { Length: <= 20 } put)
                steps.Add(new NormalizeStep("replace", 0, find, put));   // SCRUM-1250 (ERP round 1): { "replace": [" ", "_"] }: every "from" becomes "to"
            else if (item is JsonObject l && l.Count == 1 && EntityJson.Str(l["list"]) is { Length: 1 } separator)
                steps.Add(new NormalizeStep("list", 0, separator, separator + " "));   // SCRUM-1398: { "list": "," }: the entries of a list, trimmed, each once
            else return null;
        }
        return steps;
    }

    /// <summary>SCRUM-1130: the cases of <c>numberingWhen</c>; null when the node is not such a list.</summary>
    public static IReadOnlyList<(IReadOnlyDictionary<string, string> When, string Numbering)>? NumberingCases(JsonNode? node)
    {
        if (node is not JsonArray { Count: >= 1 and <= 5 } list) return null;
        var cases = new List<(IReadOnlyDictionary<string, string>, string)>();
        foreach (var item in list)
        {
            if (item is not JsonObject { Count: 2 } o || o["when"] is not JsonObject { Count: > 0 } when || EntityJson.Str(o["numbering"]) is not { } pattern || !RecordNumbers.IsComposed(pattern) || when.Any(w => EntityJson.Str(w.Value) is null)) return null;
            cases.Add((when.ToDictionary(w => w.Key, w => EntityJson.Str(w.Value)!, StringComparer.Ordinal), pattern));
        }
        return cases;
    }

    /// <summary>The definition check of <c>normalize</c>, <c>sanitize</c>, <c>clampInsteadOfRefuse</c> and a <c>default.next</c> of one field.</summary>
    public static void Validate(JsonObject f, string? type, string at, JsonArray fields, List<DefinitionFieldError> errors)
    {
        if (f["normalize"] is { } normalize && (type != "text" || Parse(normalize) is null))
            errors.Add(new(at + "/normalize", "wrong-type", "Def_Err_Type", $"normalize is a list of 1 to {MaxSteps} steps on a text field: {string.Join(", ", Kinds)} or {{ \"cut\": 1..{MaxCut} }} or {{ \"replace\": [from, to] }} or {{ \"list\": \",\" }}."));
        if (f["sanitize"] is { } sanitize && (type != "text" || EntityJson.Str(sanitize) != RichText))
            errors.Add(new(at + "/sanitize", "wrong-type", "Def_Err_Type", $"sanitize is \"{RichText}\", on a text field."));
        if (f["derived"] is { } derived && !(derived is JsonValue dv && dv.TryGetValue<bool>(out _)))   // SCRUM-1080
            errors.Add(new(at + "/derived", "wrong-type", "Def_Err_Type", "derived is true or false: false leaves the field out of the model's derived pages, forms and exports."));
        if (f["clampInsteadOfRefuse"] is { } clamp && (type is not ("number" or "decimal") || clamp is not JsonValue cv || !cv.TryGetValue<bool>(out _) || f["min"] is null && f["max"] is null))
            errors.Add(new(at + "/clampInsteadOfRefuse", "wrong-type", "Def_Err_Type", "clampInsteadOfRefuse is true or false, on a number or decimal field with min or max."));
        if (f["defaultInsteadOfRefuse"] is { } fallback && (fallback is not JsonValue fv || !fv.TryGetValue<bool>(out _) || f["default"] is not JsonValue || f["clampInsteadOfRefuse"] is not null))
            errors.Add(new(at + "/defaultInsteadOfRefuse", "wrong-type", "Def_Err_Type", "defaultInsteadOfRefuse is true or false, on a field with a default and without clampInsteadOfRefuse."));
        if (f["numberingWhen"] is { } cases && (type != "text" || f["numbering"] is null || NumberingCases(cases) is not { } read || read.Any(c => c.When.Keys.Any(k => !fields.OfType<JsonObject>().Any(o => EntityJson.Str(o["slug"]) == k))
            || RecordNumbers.Problem(c.Numbering, n => EntityJson.Str(fields.OfType<JsonObject>().FirstOrDefault(o => EntityJson.Str(o["slug"]) == n)?["type"]), withId: false) is not null)))   // SCRUM-1130
            errors.Add(new(at + "/numberingWhen", "wrong-type", "Def_Err_Type", "numberingWhen is a list of 1 to 5 { when: { field: value }, numbering } on a numbered text field; a numbering there is a composed pattern over fields of the model."));
        if (f["numberingScope"] is { } numberingScope)
        {
            if (type != "text" || EntityJson.Str(f["numbering"]) is not { } pattern || !RecordNumbering.ModelPattern.IsMatch(pattern) || NumberingScope(numberingScope) is not { } counted)
                errors.Add(new(at + "/numberingScope", "wrong-type", "Def_Err_Type", "numberingScope is a list of 1 to 4 other fields of the model, on a text field whose numbering ends with {seq:N}."));
            else
                foreach (var name in counted.Where(s => !fields.OfType<JsonObject>().Any(o => EntityJson.Str(o["slug"]) == s) || s == EntityJson.Str(f["slug"])))
                    errors.Add(new(at + "/numberingScope", "unknown-field", "Def_Err_UnknownField", $"'{name}' is not another field of the model."));
        }
        if (f["default"] is JsonObject def)
        {
            var scope = NextScope(def);
            if (type is not ("number" or "decimal") || scope is null || def.Count != 1)
                errors.Add(new(at + "/default", "wrong-type", "Def_Err_Type", "An object default is { \"next\": { \"scope\": [ fields ] } } on a number or decimal field: the next order number in the scope."));
            else
                foreach (var name in scope.Where(s => !fields.OfType<JsonObject>().Any(o => EntityJson.Str(o["slug"]) == s) || s == EntityJson.Str(f["slug"])))
                    errors.Add(new(at + "/default/next/scope", "unknown-field", "Def_Err_UnknownField", $"'{name}' is not another field of the model."));
        }
    }

    /// <summary>The fields of a valid <c>numberingScope</c> (1 to 4 slugs); null when the field has none or the list does not validate.</summary>
    public static IReadOnlyList<string>? NumberingScope(JsonNode? node)
    {
        if (node is not JsonArray list || list.Count is 0 or > 4) return null;
        var names = list.Select(EntityJson.Str).ToList();
        return names.All(Slug.IsValid) && names.Distinct(StringComparer.Ordinal).Count() == names.Count ? names!.ToList<string>() : null;
    }

    /// <summary>The scope fields of a <c>default: { next: { scope } }</c> (empty: the whole table); null when the default is not one.</summary>
    public static IReadOnlyList<string>? NextScope(JsonNode? node)
    {
        if (node is not JsonObject o || o["next"] is not JsonObject next || next.Any(p => p.Key != "scope")) return null;
        if (next["scope"] is null) return [];
        if (next["scope"] is not JsonArray list || list.Count > 4) return null;
        var names = list.Select(EntityJson.Str).ToList();
        return names.All(Slug.IsValid) ? names!.ToList<string>() : null;
    }

    /// <summary>The text after the steps, in their order; a null stays null, and <c>emptyNull</c> makes a blank text null.</summary>
    public static string? Apply(IReadOnlyList<NormalizeStep>? steps, string? text)
    {
        if (steps is null) return text;
        foreach (var step in steps)
        {
            if (text is null) return null;
            text = step.Kind switch
            {
                "trim" => text.Trim(),
                "upper" => text.ToUpperInvariant(),
                "lower" => text.ToLowerInvariant(),
                "collapse" => Spaces.Replace(text, " ").Trim(),
                "emptyNull" => string.IsNullOrWhiteSpace(text) ? null : text,
                "alphanumeric" => new string(text.Where(char.IsLetterOrDigit).ToArray()),   // SCRUM-1067: the compared form of a name
                "cut" => text.Length > step.Length ? text[..step.Length] : text,
                "list" => string.Join(step.To, RecordListUnique.Entries(text, step.From!)),
                "replace" => text.Replace(step.From!, step.To ?? "", StringComparison.Ordinal),   // SCRUM-1250 (ERP round 1)
                _ => text,
            };
        }
        return text;
    }

    /// <summary>A number brought inside the field's limits when the field clamps; else the value as it is.</summary>
    public static object? Clamp(RecordField field, object? value)
    {
        if (!field.ClampToRange || value is not (int or long or decimal or double)) return value;
        var n = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        var clamped = field.Min is { } min && n < min ? min : field.Max is { } max && n > max ? max : n;
        return clamped == n ? value : Convert.ChangeType(clamped, value.GetType(), CultureInfo.InvariantCulture);
    }

    /// <summary>The fields of <paramref name="row"/> that are cleaned as rich text on every write (<c>sanitize</c>), in place. Only a text value is cleaned.</summary>
    public static void Sanitize(IRichTextSanitizerService sanitizer, RecordType type, IDictionary<string, object?> row)
    {
        foreach (var field in type.Fields.Where(f => f.Sanitize == RichText))
            if (row.TryGetValue(field.Name, out var value) && value is string text) row[field.Name] = sanitizer.Sanitize(text);
    }

    /// <summary>The SELECT that gives the next order number of <paramref name="field"/> among the rows with the scope values of <paramref name="row"/>, read under an update lock.</summary>
    public static (string Sql, List<object?> Parameters) NextSql(RecordType type, RecordField field, IReadOnlyDictionary<string, object?> row)
    {
        var parameters = new List<object?>();
        var where = field.NextScope!.Select(s =>
        {
            if (row.GetValueOrDefault(s) is null or "") return RecordSql.Column(type, s) + " IS NULL";
            parameters.Add(row[s]);
            return $"{RecordSql.Column(type, s)} = @p{(parameters.Count - 1).ToString(CultureInfo.InvariantCulture)}";
        }).ToList();
        var column = RecordSql.Column(type, field.Name);
        return ($"SELECT ISNULL(MAX({column}), 0) + 1 FROM {RecordSql.Quoted(type.Key)} WITH (UPDLOCK, HOLDLOCK){(where.Count == 0 ? "" : " WHERE " + string.Join(" AND ", where))};", parameters);
    }

    /// <summary>The <c>next</c> step of a create: each field with a <c>default.next</c> left empty gets the next number of its scope. Never refuses (null).</summary>
    internal static async Task<ActionOutcome?> PlaceNextAsync(PEMSDbContext db, RecordType type, Dictionary<string, object?> row, CancellationToken ct)
    {
        foreach (var field in type.Fields.Where(f => f.NextScope is not null && row.GetValueOrDefault(f.Name) is null or ""))
        {
            var (sql, parameters) = NextSql(type, field, row);
            var next = Convert.ToDecimal(await RecordDb.ScalarAsync(db, sql, parameters, ct), CultureInfo.InvariantCulture);
            row[field.Name] = field.Type == "decimal" ? next : (int)next;
        }
        return null;
    }
}

/// <summary>
/// SCRUM-1250 (wave 2, P15): a named part that stores another form of a text than the one the user edits. <see cref="Encode"/> gives the stored form, or a refusal in fa and en;
/// <see cref="Decode"/> gives the edited text of a stored value (empty for an empty one). Registered in <c>EngineRegistrations.Model.cs</c>; a field names it with <c>codec</c>.
/// </summary>
public interface IFieldCodec
{
    string Key { get; }
    (string? Stored, TranslatableText? Refusal) Encode(string text);
    string Decode(string? stored);
}

public static class FieldCodecs
{
    /// <summary>The keys of the codecs the product ships: the definition check has no services, so it knows the keys from here (a new codec adds its key in the same commit).</summary>
    public static readonly IReadOnlyList<string> Keys = [NodeEdgeLinesCodec.CodecKey];

    public static void Validate(JsonObject f, string? type, string at, List<DefinitionFieldError> errors)
    {
        if (f["codec"] is { } codec && (type != "text" || !Keys.Contains(EntityJson.Str(codec) ?? "", StringComparer.Ordinal)))
            errors.Add(new(at + "/codec", "unknown-codec", "Def_Err_Type", $"codec is one of {string.Join(", ", Keys)}, on a text field."));
    }

    /// <summary>The encode step of a write: every field with a codec that <paramref name="row"/> carries as a text is replaced by its stored form; the first refusal stops the save on its form field.</summary>
    internal static ActionOutcome? Encode(IServiceProvider services, RecordType type, JsonObject? parameters, Dictionary<string, object?> row)
    {
        foreach (var field in type.Fields.Where(f => f.Codec is not null))
        {
            if (!row.TryGetValue(field.Name, out var value) || value is not string { Length: > 0 } text) continue;
            var codec = services.GetServices<IFieldCodec>().FirstOrDefault(c => c.Key == field.Codec);
            var (stored, refusal) = codec is null
                ? (null, TranslatableText.Of(("en", "The field's codec is not set up."), ("fa", "رمزگذار این فیلد درست تنظیم نشده است.")))
                : codec.Encode(text);
            if (refusal is not null)
            {
                var formField = (parameters?["map"] as JsonObject ?? []).FirstOrDefault(m => EntityJson.Str(m.Value) == field.Name).Key;
                return formField is null ? ActionOutcome.Refused(refusal) : ActionOutcome.Refused(formField, refusal);
            }
            row[field.Name] = stored;
        }
        return null;
    }

    /// <summary>The edited text of a stored value of <paramref name="field"/>; the stored value itself when the field has no codec, or the codec is not registered.</summary>
    public static string? Decode(IServiceProvider services, RecordField? field, string? stored)
        => field?.Codec is { } key && services.GetServices<IFieldCodec>().FirstOrDefault(c => c.Key == key) is { } codec ? codec.Decode(stored) : stored;
}

/// <summary>
/// SCRUM-1250 (wave 2, P15): a small graph as text lines. A line is <c>NODE|id|labelEn|labelFa[|icon]</c> or <c>EDGE|from|toOrEmpty|labelEn|labelFa|kind</c>; the stored form is the JSON
/// <c>{ "Nodes": [ { Id, LabelEn, LabelFa, IconCssClass, ChildNodeIds } ], "Edges": [ { FromNodeId, ToNodeId, LabelEn, LabelFa, Kind } ] }</c>, with the names and the order the stored
/// rows have. Lines are trimmed; blank and unknown lines are skipped; a graph needs one node; an edge names nodes that exist (case ignored; its end may be empty).
/// </summary>
public sealed class NodeEdgeLinesCodec : IFieldCodec
{
    public const string CodecKey = "node-edge-lines";
    public string Key => CodecKey;

    public (string? Stored, TranslatableText? Refusal) Encode(string text)
    {
        var nodes = new JsonArray();
        var edges = new List<(string From, string? To, JsonObject Edge)>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var parts = line.Split('|');
            if (parts[0].Equals("NODE", StringComparison.OrdinalIgnoreCase) && parts.Length >= 4)
            {
                ids.Add(parts[1].Trim());
                nodes.Add(new JsonObject { ["Id"] = parts[1].Trim(), ["LabelEn"] = parts[2].Trim(), ["LabelFa"] = parts[3].Trim(),
                    ["IconCssClass"] = parts.Length >= 5 && !string.IsNullOrWhiteSpace(parts[4]) ? parts[4].Trim() : null, ["ChildNodeIds"] = null });
            }
            else if (parts[0].Equals("EDGE", StringComparison.OrdinalIgnoreCase) && parts.Length >= 6)
            {
                var to = string.IsNullOrWhiteSpace(parts[2]) ? null : parts[2].Trim();
                edges.Add((parts[1].Trim(), to, new JsonObject { ["FromNodeId"] = parts[1].Trim(), ["ToNodeId"] = to, ["LabelEn"] = parts[3].Trim(), ["LabelFa"] = parts[4].Trim(), ["Kind"] = parts[5].Trim() }));
            }
        }
        // the two refusals, word for word as the old parser gave them
        if (nodes.Count == 0)
            return (null, TranslatableText.Of(("fa", "حداقل یک خط NODE معتبر لازم است (فرمت: NODE|id|labelEn|labelFa)."), ("en", "At least one valid NODE line is needed (format: NODE|id|labelEn|labelFa).")));
        foreach (var (from, to, _) in edges)
            if (!ids.Contains(from) || to is not null && !ids.Contains(to))
                return (null, TranslatableText.Of(("fa", $"یک خط EDGE به گره‌ی نامعتبری ارجاع می‌دهد: {from} -> {to}"), ("en", $"An EDGE line refers to an invalid node: {from} -> {to}")));
        return (new JsonObject { ["Nodes"] = nodes, ["Edges"] = new JsonArray(edges.Select(e => (JsonNode?)e.Edge).ToArray()) }.ToJsonString(), null);
    }

    public string Decode(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return "";
        JsonObject? root;
        try { root = JsonNode.Parse(stored) as JsonObject; }
        catch (System.Text.Json.JsonException) { return ""; }
        if (root is null) return "";
        static string S(JsonNode? o, string name) => o is JsonObject obj && obj[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
        var lines = new List<string>();
        foreach (var n in root["Nodes"] as JsonArray ?? []) lines.Add($"NODE|{S(n, "Id")}|{S(n, "LabelEn")}|{S(n, "LabelFa")}|{S(n, "IconCssClass")}");
        foreach (var e in root["Edges"] as JsonArray ?? []) lines.Add($"EDGE|{S(e, "FromNodeId")}|{S(e, "ToNodeId")}|{S(e, "LabelEn")}|{S(e, "LabelFa")}|{S(e, "Kind")}");
        return string.Join("\n", lines);
    }
}
