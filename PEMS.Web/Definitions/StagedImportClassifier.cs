using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1289 (E2-IA2, redesign SCRUM-1250; spec reports/e2-slice-specs-2026-12-11.md §3, parity items 8-16): the staged-import classifier v2, pure (no SQL, no services).
// It takes its own input record SourceRow (sheet, row number, text by target field), the stage action's parameters (the import profile) and the data the stage loads
// (context values, lookup candidates, existing target rows by identity key), and decides per row: the converted values, lookups by text, legacy value maps, split rows,
// the identity key, in-file repeats, the existing-row mode, and the old status text of each pipeline. The rows are worked out in StagedImportClassifierLine.cs.
// Reused: StagedImportParser.Normalize, BuildIdentityKey and FormatTemplate, RecordFields.Of, RecordValues.Convert and Default, StagedImportStageAction.IdentityField.

/// <summary>The pure staged-import classifier v2 (SCRUM-1289): see <see cref="Classify"/>.</summary>
public static partial class StagedImportClassifier
{
    /// <summary>One source row: its sheet, its row number in the file, and its cell text by target field name (the reader's columns already mapped to fields).</summary>
    public sealed record SourceRow(string Sheet, int RowNumber, IReadOnlyDictionary<string, string?> Values,
        IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string>>>? Groups = null);

    /// <summary>SCRUM-1250 (wave 2, E1-a): one child row of a group (a repeated column block): its converted values and the lookup texts the commit creates a row for (<c>creates</c>, by field).</summary>
    public sealed record ChildRow(IReadOnlyDictionary<string, object?> Values, IReadOnlyDictionary<string, string> Creates);

    /// <summary>One row a lookup can resolve to: matched by code, name or alias, active rows only; <paramref name="ParentId"/> for a lookup <c>within</c> a parent field;
    /// <paramref name="ParentCode"/> (SCRUM-1350) is the code of the parent row, for a lookup with <c>parentCode</c> (the parent is named by its text in another column).</summary>
    public sealed record LookupCandidate(int Id, string? Code, string? Name, IReadOnlyList<string>? Aliases = null, bool Active = true, int? ParentId = null, string? ParentCode = null,
        IReadOnlyDictionary<string, string>? Compared = null);

    /// <summary>A target row that already holds an identity key: its id and its values by field name.</summary>
    public sealed record ExistingTarget(int Id, IReadOnlyDictionary<string, object?> Values);

    /// <summary>What the stage loads before classifying: the context values (contextMap), lookup candidates by field, existing target rows by identity key, the user.</summary>
    public sealed record Data(IReadOnlyDictionary<string, object?>? Context = null, IReadOnlyDictionary<string, IReadOnlyList<LookupCandidate>>? Lookups = null,
        IReadOnlyDictionary<string, ExistingTarget>? Existing = null, string? UserName = null, IReadOnlyDictionary<string, RecordType>? GroupTypes = null);

    /// <summary>A message on a row: the field it is about (or null), a code, its level (<see cref="Levels"/>) and its fa/en text.</summary>
    public sealed record Message(string? Field, string Code, string Level, TranslatableText Text);

    /// <summary>One classified (staged) row. A split source row gives several, each with the source row number.</summary>
    public sealed record ClassifiedRow(string Sheet, int SourceRowNumber, string Outcome, string Status, string Action, string Level, bool Include, string IdentityKey,
        IReadOnlyDictionary<string, object?> Values, IReadOnlyDictionary<string, object?>? Changes, int? TargetRecordId, IReadOnlyList<Message> Messages, bool IsSplitParent, string? ParentKey,
        IReadOnlyDictionary<string, IReadOnlyList<ChildRow>>? Groups = null, IReadOnlyDictionary<string, string>? Creates = null, bool Use = false)
    {
        /// <summary>The error messages in <paramref name="culture"/> joined by "; " (the old <c>validationErrors</c> text), or null when the row has none.</summary>
        public string? ErrorText(CultureInfo culture)
        {
            var errors = Messages.Where(m => m.Level == Levels.Error).Select(m => m.Text.Resolve(culture)).ToList();
            return errors.Count == 0 ? null : string.Join("; ", errors);
        }
    }

    /// <summary>The classified rows in source order.</summary>
    public sealed record Result(IReadOnlyList<ClassifiedRow> Rows)
    {
        public int Count(string outcome) => Rows.Count(r => r.Outcome == outcome);
    }

    /// <summary>The generic outcomes. The profile's <c>statuses</c> (and <c>actions</c>) name the text a pipeline shows for each, keyed by the camel-case outcome.</summary>
    public static class Outcomes
    {
        public const string New = "New", Invalid = "Invalid", Unresolved = "Unresolved", Ambiguous = "Ambiguous", DuplicateInFile = "DuplicateInFile", Contradiction = "Contradiction",
            DuplicateExisting = "DuplicateExisting", Existing = "Existing", Conflict = "Conflict", Update = "Update", NoChange = "NoChange", AlreadyAssigned = "AlreadyAssigned";
    }

    /// <summary>The row levels.</summary>
    public static class Levels
    {
        public const string Valid = "Valid", Warning = "Warning", Error = "Error";
    }

    /// <summary>The existing-row modes of the profile's <c>existing</c>.</summary>
    public static class Modes
    {
        public const string Never = "never", Skip = "skip", Update = "update", FillBlanks = "fill-blanks", Confirm = "confirm";
        /// <summary>SCRUM-1250 (ERP round 1): the existing record is left as it is and the row is committed against it (<see cref="StagedImportUse"/>).</summary>
        public const string Use = StagedImportUse.Mode;
        public static readonly IReadOnlyCollection<string> All = [Never, Skip, Update, FillBlanks, Confirm, Use];
    }

    private static readonly Regex MultiSpace = new(@"\s+", RegexOptions.Compiled);

    // the default status texts are the AVL ones (the shipped generic pipeline), so a profile without statuses classifies as today
    private static readonly Dictionary<string, string> DefaultStatus = new(StringComparer.Ordinal)
    {
        [Outcomes.New] = "Valid", [Outcomes.Unresolved] = "Unresolved{Field}", [Outcomes.Ambiguous] = "Conflict{Field}", [Outcomes.Contradiction] = "Conflict",
    };

    private static readonly Dictionary<string, string> DefaultAction = new(StringComparer.Ordinal)
    {
        [Outcomes.New] = "Create", [Outcomes.Update] = "Update",
        [Outcomes.Existing] = "Skip", [Outcomes.NoChange] = "Skip", [Outcomes.DuplicateInFile] = "Skip", [Outcomes.DuplicateExisting] = "Skip",
        [Outcomes.Conflict] = "Conflict", [Outcomes.AlreadyAssigned] = "Conflict", [Outcomes.Ambiguous] = "Conflict", [Outcomes.Contradiction] = "Conflict",
        [Outcomes.Invalid] = "Reject", [Outcomes.Unresolved] = "Reject",
    };

    private sealed record LookupSpec(string Field, IReadOnlyList<string> Match, bool Soft, string? Within, bool Create = false, string? WhenBlank = null, bool First = false,
        string? Source = null, bool Synthetic = false, bool Ignore = false, bool WarnBlank = false, string? ParentSource = null,
        IReadOnlyDictionary<string, string>? Agree = null);

    /// <summary>SCRUM-1250 (wave 2, MDR): a group without a record type (<c>Type</c> null) is a bag of texts: its blocks are worked out by its own <c>derive</c> rules and written by the profile's <c>links</c>.</summary>
    private sealed record GroupSpec(string Name, RecordType? Type, string? Link, bool Replace, IReadOnlyList<LookupSpec> Lookups, IReadOnlySet<string> Lenient, IReadOnlyList<JsonObject> Derive, bool Keyed, bool FromRepeat, JsonObject Spec);

    /// <summary>Adds a message in both languages.</summary>
    private static void Say(this List<Message> messages, string? field, string code, string level, string en, string fa) => messages.Add(new(field, code, level, Msg(en, fa)));

    private sealed record KeyPart(string? Field, string? Date, IReadOnlyList<string>? Coalesce);

    private sealed record SplitSpec(string Field, IReadOnlyList<string> Separators, JsonObject? Parent, string? Link);

    private sealed record Piece(IReadOnlyDictionary<string, string?> Values, bool IsParent, string? ParentKey);

    /// <summary>
    /// Classifies <paramref name="rows"/> for <paramref name="target"/> by the profile <paramref name="parameters"/> (the parameters of the <c>record.import.stage</c> action). Properties read:
    /// <c>normalizers</c>, <c>values</c> (legacy value maps, field to old text to new text, applied before conversion), <c>lookups</c> (field to <c>{ match: [code|name|aliases], missing: error|warn, within }</c>),
    /// <c>defaults</c>, <c>required</c>, <c>split</c> (<c>{ field, separators, parent: { field: template }, link }</c>), <c>identityKey</c> (field names, <c>{ date }</c>, <c>{ coalesce: [..] }</c>),
    /// <c>inFileDuplicate</c> (warn|error), <c>conflictOn</c>, <c>existing</c> (a mode of <see cref="Modes"/>, or <c>{ mode, keepWhenBlank }</c>), <c>existingFirst</c>, <c>statuses</c>, <c>actions</c>.
    /// Without the new properties the result is the AVL classification of today (Valid, Invalid, DuplicateInFile, DuplicateExisting).
    /// </summary>
    public static Result Classify(RecordType target, JsonObject parameters, IEnumerable<SourceRow> rows, Data? data = null)
    {
        var run = new Run(target, parameters, data ?? new Data());
        return new Result(rows.SelectMany(source => Pieces(source, run.SplitRule).Select(piece => new Line(run, source, piece).Classify())).ToList());
    }

    /// <summary>
    /// SCRUM-1305 (IA3): the identity key of a row by the profile's <c>identityKey</c> (field names, <c>{ date }</c>, <c>{ coalesce }</c>), the key <see cref="Classify"/> gives a staged row, so the stage
    /// can key the existing target rows the same way; "" when the profile has none.
    /// </summary>
    public static string IdentityKeyOf(JsonObject parameters, IReadOnlyDictionary<string, object?> row) => KeyOf(KeyParts(parameters["identityKey"]), row);

    /// <summary>The profile's text for an outcome (<c>statuses</c> or <c>actions</c>, keyed by the camel-case outcome), else the default; <c>{Field}</c> is the Pascal-case field.</summary>
    private static string Text(JsonObject? map, IReadOnlyDictionary<string, string> defaults, string outcome, string? field)
    {
        var key = char.ToLowerInvariant(outcome[0]) + outcome[1..];
        var text = EntityJson.Str(map?[key]) ?? defaults.GetValueOrDefault(outcome) ?? outcome;
        return text.Replace("{Field}", Pascal(field), StringComparison.Ordinal);
    }

    private static string Pascal(string? field)
        => field is null ? "" : string.Concat(field.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries).Select(s => char.ToUpperInvariant(s[0]) + s[1..]));

    /// <summary>SCRUM-1350: the text of a column of the file as the classifier reads it: after the profile's normalizer and value map of that name.</summary>
    public static string CellText(JsonObject parameters, string name, string? text)
        => Legacy(parameters["values"] as JsonObject, name, StagedImportParser.Normalize(text ?? "", EntityJson.Str((parameters["normalizers"] as JsonObject)?[name])));

    private static string Legacy(JsonObject? legacy, string field, string text)
    {
        if (text.Length == 0 || legacy?[field] is not JsonObject map) return text;
        foreach (var (from, to) in map)
            if (string.Equals(from.Trim(), text, StringComparison.OrdinalIgnoreCase) && EntityJson.Str(to) is { } mappedText) return mappedText;
        return EntityJson.Str(map["*"]) ?? text;   // SCRUM-1250 (wave 2, E1-a): "*" is the new text of every other text
    }

    private static bool Matches(LookupCandidate c, string how, string text) => how switch
    {
        "code" => SameText(c.Code, text),
        "name" => SameText(c.Name, text),
        "aliases" or "import-aliases" => c.Aliases?.Any(a => SameText(a, text)) == true,
        // SCRUM-1250 (wave 2, E1-a): the last try of the old discipline match: the text starts with the code, or holds the name, or the name holds it; the first row that does is taken
        "loose" => Loose(c, text),
        _ => false,
    };

    private static bool Loose(LookupCandidate c, string text) => PEMS.Application.Numbering.CodeListSteps.Near(c.Code, c.Name, text);

    private static string Key(string? s) => MultiSpace.Replace((s ?? "").Trim(), " ").ToLowerInvariant();

    internal static bool SameText(string? a, string? b) => !string.IsNullOrWhiteSpace(a) && Key(a) == Key(b);

    internal static bool Blank(object? v) => v is null or DBNull || v is string s && string.IsNullOrWhiteSpace(s);

    /// <summary>
    /// Whether a repeated line says something else than the first line with its key about <paramref name="name"/>: a field by its value, or by its text while the commit still has to find or make its row;
    /// SCRUM-1111 (ERP finish B3): the name of a group by its child rows, where a line without one says nothing.
    /// </summary>
    private static bool Conflicts(string name, ChildRow first, IReadOnlyDictionary<string, IReadOnlyList<ChildRow>>? firstGroups, ChildRow now, IReadOnlyDictionary<string, IReadOnlyList<ChildRow>>? groups)
    {
        if (groups?.GetValueOrDefault(name) is not { } children) return Differs(first, now, name);
        var before = firstGroups?.GetValueOrDefault(name) ?? [];
        return children.Count > 0 && (children.Count != before.Count
            || children.Zip(before).Any(pair => pair.First.Values.Keys.Concat(pair.First.Creates.Keys).Any(field => Differs(pair.Second, pair.First, field))));
    }

    private static bool Differs(ChildRow a, ChildRow b, string field)
        => !Same(a.Creates.GetValueOrDefault(field) ?? a.Values.GetValueOrDefault(field), b.Creates.GetValueOrDefault(field) ?? b.Values.GetValueOrDefault(field));

    /// <summary>Two values are the same when both are blank, equal as numbers, or equal as text after trimming and collapsing spaces, ignoring case.</summary>
    private static bool Same(object? a, object? b)
    {
        if (Blank(a) || Blank(b)) return Blank(a) && Blank(b);
        if (a is DateTime da && b is DateTime db) return da == db;
        var ta = EntityJson.Show(a);
        var tb = EntityJson.Show(b);
        if (decimal.TryParse(ta, NumberStyles.Number, CultureInfo.InvariantCulture, out var na) && decimal.TryParse(tb, NumberStyles.Number, CultureInfo.InvariantCulture, out var nb)) return na == nb;
        return Key(ta) == Key(tb);
    }

    private static string KeyOf(IReadOnlyList<KeyPart> parts, IReadOnlyDictionary<string, object?> row)
    {
        var values = parts.Select((part, i) => (Name: "k" + i.ToString(CultureInfo.InvariantCulture), Value: part switch
        {
            { Field: { } field } => row.GetValueOrDefault(field),
            { Date: { } date } => row.GetValueOrDefault(date) is DateTime day ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : row.GetValueOrDefault(date),
            { Coalesce: { } names } => names.Select(n => row.GetValueOrDefault(n)).FirstOrDefault(v => !Blank(v)),
            _ => null,
        })).ToDictionary(x => x.Name, x => x.Value, StringComparer.Ordinal);
        return StagedImportParser.BuildIdentityKey(values, [.. values.Keys]);
    }

    private static IEnumerable<Piece> Pieces(SourceRow source, SplitSpec? split)
    {
        if (split is null || source.Values.GetValueOrDefault(split.Field) is not { } text)
        {
            yield return new(source.Values, false, null);
            yield break;
        }
        var codes = text.Split(split.Separators.ToArray(), StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (codes.Count <= 1)
        {
            yield return new(codes.Count == 1 ? With(source.Values, split.Field, codes[0]) : source.Values, false, null);
            yield break;
        }
        var shown = source.Values.ToDictionary(x => x.Key, x => (object?)x.Value, StringComparer.Ordinal);
        var parent = new Dictionary<string, string?>(source.Values, StringComparer.Ordinal);
        foreach (var (field, template) in split.Parent ?? [])
            parent[field] = StagedImportParser.FormatTemplate(EntityJson.Str(template), shown);
        var parentKey = parent.GetValueOrDefault(split.Field);
        yield return new(parent, true, null);
        foreach (var code in codes)
        {
            var child = With(source.Values, split.Field, code);
            if (split.Link is { } link) child = With(child, link, parentKey);
            yield return new(child, false, parentKey);
        }
    }

    private static Dictionary<string, string?> With(IReadOnlyDictionary<string, string?> values, string field, string? text)
        => new(values, StringComparer.Ordinal) { [field] = text };

    private static List<LookupSpec> Lookups(JsonNode? node)
    {
        if (node is not JsonObject o) return [];
        return o.Where(x => x.Value is JsonObject).Select(x =>
        {
            var spec = (JsonObject)x.Value!;
            var match = EntityJson.Names(spec["match"]);
            var missing = EntityJson.Str(spec["missing"]);
            return new LookupSpec(x.Key, match.Count > 0 ? match : ["code", "name"], missing is "warn" or "ignore", EntityJson.Str(spec["within"]),
                missing is "create" or StagedImportRelations.File, EntityJson.Str(spec["whenBlank"]), EntityJson.Str(spec["else"]) == "first",
                EntityJson.Str(spec["source"]), EntityJson.Str(spec["entity"]) is not null, missing == "ignore", On(spec["warnWhenBlank"]),
                EntityJson.Str((spec["parentCode"] as JsonObject)?["source"]),   // SCRUM-1350: the column that holds the text of the parent row
                (spec["agree"] as JsonObject)?.Where(a => EntityJson.Str(a.Value) is not null).ToDictionary(a => a.Key, a => EntityJson.Str(a.Value)!, StringComparer.Ordinal));
        }).ToList();
    }

    private static List<GroupSpec> GroupSpecs(JsonNode? node, IReadOnlyDictionary<string, RecordType>? types)
        => (from entry in node as JsonObject ?? []
            let type = types?.GetValueOrDefault(entry.Key)
            where entry.Value is JsonObject spec && (spec["recordType"] is null || type is not null)
            let g = (JsonObject)entry.Value!
            select new GroupSpec(entry.Key, type, EntityJson.Str(g["link"]), On(g["replace"]), Lookups(g["lookups"]), EntityJson.Names(g["lenient"]).ToHashSet(StringComparer.Ordinal),
                Objects(g["derive"]), g["recordType"] is null || g["key"] is not null || g["existing"] is not null, On(g["fromRepeat"]), g)).ToList();

    private static List<JsonObject> Objects(JsonNode? list) => (list as JsonArray ?? []).OfType<JsonObject>().ToList();

    private static List<KeyPart> KeyParts(JsonNode? node)
        => node is not JsonArray a ? [] : a.Select(x => x switch
        {
            JsonObject o when EntityJson.Str(o["date"]) is { } d => new KeyPart(null, d, null),
            JsonObject o when o["coalesce"] is JsonArray => new KeyPart(null, null, EntityJson.Names(o["coalesce"])),
            _ => new KeyPart(EntityJson.Str(x) ?? "", null, null),
        }).ToList();

    private static (string Mode, IReadOnlyCollection<string> KeepWhenBlank) Existing(JsonNode? node) => node switch
    {
        JsonObject o => (EntityJson.Str(o["mode"]) ?? Modes.Never, EntityJson.Names(o["keepWhenBlank"]).ToHashSet(StringComparer.Ordinal)),
        _ => (EntityJson.Str(node) ?? Modes.Never, new HashSet<string>(StringComparer.Ordinal)),
    };

    private static SplitSpec? Split(JsonNode? node)
    {
        if (node is not JsonObject o || EntityJson.Str(o["field"]) is not { } field) return null;
        var separators = EntityJson.Names(o["separators"]).Where(s => s.Length > 0).ToList();
        return new SplitSpec(field, separators.Count > 0 ? separators : [",", ";"], o["parent"] as JsonObject, EntityJson.Str(o["link"]));
    }
}
