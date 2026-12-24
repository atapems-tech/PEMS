using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2, E1-a, Robust Flexible DEC, generic engine): repeated column blocks of a staged import. A wide workbook repeats one block of columns for each revision, round or
// period (REV 0, REV 1, ...); the profile's `groups` names the block (where it starts), the columns inside it (by header words) and the record type the blocks become. Pure: no database,
// no record type, no module name. The reader (StagedImportReader) calls Blocks and Extract per sheet and per row; the classifier converts the values by the group's record type; the
// commit (StagedImportGroupWrites) writes them as child rows of the row they came from.

/// <summary>The profile's <c>groups</c>: the blocks of repeated columns of a sheet and the child rows they become.</summary>
public static class StagedImportGroups
{
    public const string Marker = "$groups";   // the key of a staged row's payload that holds its child rows

    /// <summary>One column of a block: its field, its value kind (<c>text</c>, <c>date</c> or <c>int</c>), the header rule, a text normaliser and the other fields that get the same value.</summary>
    public sealed record Field(string Name, string Kind, IReadOnlyList<string> Is, IReadOnlyList<string> StartsWith, IReadOnlyList<string> Contains, IReadOnlyList<string> All,
        IReadOnlyList<string> Not, string? Normalize, IReadOnlyList<string> Also)
    {
        /// <summary>True when the normalised header is one of <see cref="Is"/>, starts with, contains one of the words (or all of <see cref="All"/>) and holds none of <see cref="Not"/>.</summary>
        public bool Matches(string header)
        {
            var positive = Is.Any(w => header == w) || StartsWith.Any(w => header.StartsWith(w, StringComparison.Ordinal)) || Contains.Any(w => header.Contains(w, StringComparison.Ordinal))
                           || (All.Count > 0 && All.All(w => header.Contains(w, StringComparison.Ordinal)));
            return positive && !Not.Any(w => header.Contains(w, StringComparison.Ordinal));
        }
    }

    /// <summary>The reading part of a group: where a block starts, its fields, when a block is empty, the field that takes the block's position, fallbacks, the key that merges blocks, the lead column.</summary>
    public sealed record Spec(string Name, string StartWord, string StartMatch, int Skip, IReadOnlyList<Field> Fields, IReadOnlyList<string> EmptyWhen, string? IndexField,
        IReadOnlyDictionary<string, string> Fallback, string? UniqueField, IReadOnlyList<string> Prefer, string? Lead,
        IReadOnlyList<string>? StartWords = null, string? Bounds = null, string? Pick = null, IReadOnlyDictionary<string, IReadOnlyList<string>>? DropWhen = null)
    {
        /// <summary>SCRUM-1250 (wave 2, MDR): the words a block start may be (<c>start.header</c> as a list); the single <see cref="StartWord"/> when none.</summary>
        public IReadOnlyList<string> Starts => StartWords is { Count: > 0 } words ? words : [StartWord];
    }

    /// <summary>The first and last column (1-based, both inside) of one block, and the column the block is read around (<paramref name="Anchor"/>: its start, unless the group's <c>bounds</c> is <c>midpoint</c>).</summary>
    public sealed record Block(int Start, int End, int Anchor = 0)
    {
        public int Centre => Anchor > 0 ? Anchor : Start;
    }

    public static IReadOnlyList<Spec> From(JsonObject? parameters)
    {
        var list = new List<Spec>();
        if (parameters?["groups"] is not JsonObject groups) return list;
        foreach (var (name, node) in groups)
        {
            if (node is not JsonObject g || g["start"] is not JsonObject start) continue;
            var startWords = start["header"] is JsonArray ? Words(start["header"]) : [];
            if (startWords.Count == 0 && EntityJson.Str(start["header"]) is not { Length: > 0 }) continue;
            var word = startWords.Count > 0 ? startWords[0] : EntityJson.Str(start["header"])!;
            var dropWhen = (g["dropWhen"] as JsonObject ?? []).ToDictionary(x => x.Key, x => (IReadOnlyList<string>)EntityJson.Names(x.Value).ToList(), StringComparer.Ordinal);
            var fields = (g["fields"] as JsonArray ?? []).OfType<JsonObject>().Select(f =>
            {
                var header = f["header"] as JsonObject ?? [];
                return new Field(EntityJson.Str(f["field"]) ?? "", EntityJson.Str(f["type"]) ?? "text",
                    Words(header["is"]), Words(header["startsWith"]), Words(header["contains"]), Words(header["all"]), Words(header["not"]),
                    EntityJson.Str(f["normalize"]), EntityJson.Names(f["also"]));
            }).Where(f => f.Name.Length > 0).ToList();
            var fallback = (g["fallback"] as JsonObject ?? []).Where(x => EntityJson.Str(x.Value) is not null).ToDictionary(x => x.Key, x => EntityJson.Str(x.Value)!, StringComparer.Ordinal);
            var unique = g["unique"] as JsonObject;
            list.Add(new Spec(name, StagedImportReader.NormaliseHeader(word), EntityJson.Str(start["match"]) ?? "starts-with",
                start["skip"] is JsonValue sv && sv.TryGetValue<int>(out var skip) ? skip : 0, fields, EntityJson.Names(g["emptyWhen"]), EntityJson.Str(g["indexField"]), fallback,
                EntityJson.Str(unique?["field"]), EntityJson.Names(unique?["prefer"]), EntityJson.Str(g["lead"]),
                startWords, EntityJson.Str(g["bounds"]), EntityJson.Str(g["pick"]), dropWhen));
        }
        return list;
    }

    private static IReadOnlyList<string> Words(JsonNode? n) => EntityJson.Names(n).Select(StagedImportReader.NormaliseHeader).Where(w => w.Length > 0).ToList();

    /// <summary>The blocks of a sheet: every column whose normalised header matches the start word begins one; the first <see cref="Spec.Skip"/> matches belong to the fixed part of the sheet; a block ends before the next.</summary>
    public static IReadOnlyList<Block> Blocks(Spec spec, IReadOnlyList<string> headers, int lastCol)
    {
        var starts = new List<int>();
        for (var c = 1; c <= lastCol && c < headers.Count; c++)
        {
            var h = headers[c];
            var hit = spec.Starts.Any(w => spec.StartMatch switch
            {
                "equals" => h == w,
                "contains" => h.Contains(w, StringComparison.Ordinal),
                _ => h.StartsWith(w, StringComparison.Ordinal),
            });
            if (hit) starts.Add(c);
        }
        starts = starts.Skip(spec.Skip).ToList();
        // bounds midpoint (SCRUM-1250, MDR): the column that names a block (its revision) sits anywhere in it; the block runs to the middle between two such columns, the first from column 1, the last to the end
        if (spec.Bounds == "midpoint")
            return starts.Select((s, i) => new Block(i == 0 ? 1 : (starts[i - 1] + s) / 2 + 1, i + 1 < starts.Count ? (s + starts[i + 1]) / 2 : lastCol, s)).ToList();
        return starts.Select((s, i) => new Block(s, i + 1 < starts.Count ? starts[i + 1] - 1 : lastCol, s)).ToList();
    }

    /// <summary>
    /// The child rows of one data row: for each block, each filled cell goes to the first field (in the profile's order) that is still empty and whose header rule it meets, so a header
    /// that two rules fit feeds the first one that is free. A block with none of <see cref="Spec.EmptyWhen"/> filled is no row; the field <see cref="Spec.IndexField"/> takes the block's
    /// position when empty; <see cref="Spec.Fallback"/> fills an empty field from another; blocks with the same <see cref="Spec.UniqueField"/> merge into the one with most <see cref="Spec.Prefer"/> fields.
    /// <paramref name="text"/> is the cell text of a column, <paramref name="date"/> its date as ISO text, or null when it is not a date.
    /// </summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, string>> Extract(Spec spec, IReadOnlyList<Block> blocks, IReadOnlyList<string> headers, Func<int, string> text, Func<int, string?> date)
    {
        var rows = new List<Dictionary<string, string>>();
        for (var b = 0; b < blocks.Count; b++)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            var taken = new HashSet<string>(StringComparer.Ordinal);
            if (spec.Pick == "nearest")
            {
                // each field takes the filled cell of the nearest column of the block (to its anchor) whose header it names (SCRUM-1250, MDR); a cell that is no date or number leaves the field empty
                foreach (var field in spec.Fields)
                {
                    var column = Enumerable.Range(blocks[b].Start, Math.Max(0, Math.Min(blocks[b].End, headers.Count - 1) - blocks[b].Start + 1))
                        .Where(c => field.Matches(headers[c]) && text(c).Length > 0).OrderBy(c => Math.Abs(c - blocks[b].Centre)).ThenBy(c => c).Cast<int?>().FirstOrDefault();
                    if (column is not { } at) continue;
                    var raw = text(at);
                    string? value = field.Kind switch
                    {
                        "date" => date(at),
                        "int" => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n.ToString(CultureInfo.InvariantCulture) : null,
                        _ => raw,
                    };
                    if (value is null) continue;
                    if (field.Normalize is not null) value = StagedImportParser.Normalize(value, field.Normalize);
                    values[field.Name] = value;
                    foreach (var other in field.Also) values[other] = value;
                }
            }
            else
            for (var c = blocks[b].Start; c <= blocks[b].End && c < headers.Count; c++)
            {
                var raw = text(c);
                if (raw.Length == 0) continue;
                var field = spec.Fields.FirstOrDefault(f => !taken.Contains(f.Name) && f.Matches(headers[c]));
                if (field is null) continue;
                string? value = field.Kind switch
                {
                    "date" => date(c),
                    "int" => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n.ToString(CultureInfo.InvariantCulture) : null,
                    _ => raw,
                };
                if (value is null) continue;   // a cell that is no date or number is read and left out; its field stays free for no other column of the block
                if (field.Normalize is not null) value = StagedImportParser.Normalize(value, field.Normalize);
                values[field.Name] = value;
                taken.Add(field.Name);
                foreach (var other in field.Also) values[other] = value;
            }
            if (spec.EmptyWhen.Count > 0 && spec.EmptyWhen.All(f => !values.TryGetValue(f, out var v) || v.Length == 0)) continue;
            if (spec.DropWhen is { Count: > 0 } drop && drop.Any(d => values.TryGetValue(d.Key, out var v) && d.Value.Any(w => string.Equals(w, v, StringComparison.OrdinalIgnoreCase)))) continue;   // a placeholder in the key column (W.F.C) is no block
            foreach (var (to, from) in spec.Fallback)
                if (!values.ContainsKey(to) && values.TryGetValue(from, out var fromValue)) values[to] = fromValue;
            if (spec.IndexField is { } index && !values.ContainsKey(index)) values[index] = b.ToString(CultureInfo.InvariantCulture);
            rows.Add(values);
        }
        if (spec.UniqueField is { } unique && rows.Count > 1)
            rows = rows.Select((r, i) => (Row: r, At: i)).GroupBy(x => x.Row.GetValueOrDefault(unique) is { Length: > 0 } key ? key : "\u0000" + x.At.ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal)   // a block with no key is never merged with another
                .Select(g => g.Select(x => x.Row).OrderByDescending(r => spec.Prefer.Count(f => r.TryGetValue(f, out var v) && v.Length > 0)).First()).ToList();
        return rows.Select(r => (IReadOnlyDictionary<string, string>)r).ToList();
    }

    /// <summary>The start check of the profile's <c>groups</c>, each problem at its pointer.</summary>
    public static void Validate(JsonNode? node, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject groups) { errors.Add(new("/groups", "wrong-type", "Def_Err_Type", "groups maps a group name to its block rules.")); return; }
        foreach (var (name, spec) in groups)
        {
            var at = "/groups/" + name;
            if (!StagedImportProfile.KeyRule.IsMatch(name)) errors.Add(new(at, "invalid-name", "Def_Err_Key", "A group name is lower-case letters, digits and hyphens."));
            if (spec is not JsonObject g) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A group is an object.")); continue; }
            if (g["bounds"] is { } bounds && EntityJson.Str(bounds) is not "midpoint") errors.Add(new(at + "/bounds", "wrong-type", "Def_Err_Type", "bounds is midpoint."));
            if (g["pick"] is { } pick && EntityJson.Str(pick) is not "nearest") errors.Add(new(at + "/pick", "wrong-type", "Def_Err_Type", "pick is nearest."));
            if (g["cells"] is not null) continue;   // SCRUM-1111: a child of the line's own cells has no block (StagedImportRelations.Validate)
            if (g["start"] is not JsonObject start || (start["header"] is JsonArray { Count: > 0 } ? Words(start["header"]).Count == 0 : string.IsNullOrWhiteSpace(EntityJson.Str(start["header"]))))
                errors.Add(new(at + "/start/header", "required", "Def_Err_Required", "start.header is the word the header of the first column of a block starts with."));
            else if (start["match"] is { } match && EntityJson.Str(match) is not ("starts-with" or "equals" or "contains"))
                errors.Add(new(at + "/start/match", "wrong-type", "Def_Err_Type", "start.match is starts-with, equals or contains."));
            if (g["fields"] is not JsonArray { Count: > 0 } fields) { errors.Add(new(at + "/fields", "required", "Def_Err_Required", "A group lists the fields of its block.")); continue; }
            for (var i = 0; i < fields.Count; i++)
            {
                if (fields[i] is not JsonObject f || string.IsNullOrWhiteSpace(EntityJson.Str(f["field"])) || f["header"] is not JsonObject)
                { errors.Add(new($"{at}/fields/{i}", "wrong-type", "Def_Err_Type", "A group field is { field, header: { is | startsWith | contains | all, not }, type, normalize, also }.")); continue; }
                if (f["type"] is { } type && EntityJson.Str(type) is not ("text" or "date" or "int")) errors.Add(new($"{at}/fields/{i}/type", "wrong-type", "Def_Err_Type", "type is text, date or int."));
            }
        }
    }
}
