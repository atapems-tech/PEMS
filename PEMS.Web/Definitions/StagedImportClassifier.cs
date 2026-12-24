using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1289 (E2-IA2, redesign SCRUM-1250; spec reports/e2-slice-specs-2026-12-11.md §3, parity items 8-16): the staged-import classifier v2, pure (no SQL, no services).
// It takes its own input record SourceRow (sheet, row number, text by target field), the stage action's parameters (the import profile) and the data the stage loads
// (context values, lookup candidates, existing target rows by identity key), and decides per row: the converted values, lookups by text, legacy value maps, split rows,
// the identity key, in-file repeats, the existing-row mode, and the old status text of each pipeline. IA3 wires it into record.import.stage; nothing calls it yet.
// Reused: StagedImportParser.Normalize, BuildIdentityKey and FormatTemplate, RecordFields.Of, RecordValues.Convert and Default, StagedImportStageAction.IdentityField.

/// <summary>The pure staged-import classifier v2 (SCRUM-1289): see <see cref="Classify"/>.</summary>
public static class StagedImportClassifier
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
        data ??= new Data();
        var p = parameters;
        var normalizers = p["normalizers"] as JsonObject;
        var legacy = p["values"] as JsonObject;
        var defaults = p["defaults"] as JsonObject;
        var required = target.Fields.Where(f => f.Required && f.Numbering is null).Select(f => f.Name).Concat(EntityJson.Names(p["required"])).ToHashSet(StringComparer.Ordinal);
        var lookups = Lookups(p["lookups"]);
        var keyParts = KeyParts(p["identityKey"]);
        var keyNames = keyParts.Select((_, i) => "k" + i.ToString(CultureInfo.InvariantCulture)).ToList();
        var (mode, keepWhenBlank) = Existing(p["existing"]);
        var inFileLevel = EntityJson.Str(p["inFileDuplicate"]) == "error" ? Levels.Error : Levels.Warning;
        var inFileUse = EntityJson.Str(p["inFileDuplicate"]) == StagedImportUse.Mode;   // SCRUM-1250 (ERP round 1): a repeat is committed against the record the first row made
        var matchPool = new StagedImportUse.Pool(p["existing"], data.Existing?.Values);   // existing.match: the existing record by a field's text, before the identity key
        var conflictOn = EntityJson.Names(p["conflictOn"]);
        var existingFirst = p["existingFirst"] is JsonValue ef && ef.TryGetValue<bool>(out var first) && first;
        var invalidFirst = p["invalidFirst"] is JsonValue inf && inf.TryGetValue<bool>(out var fieldErrorFirst) && fieldErrorFirst;   // SCRUM-1350 (ERP round 1): a field error (invalid, required) names the outcome even when a lookup failed too
        var statuses = p["statuses"] as JsonObject;
        var actions = p["actions"] as JsonObject;
        var split = Split(p["split"]);
        var lenient = EntityJson.Names(p["lenient"]).ToHashSet(StringComparer.Ordinal);   // SCRUM-1250 (wave 2, E1-a): a value that does not fit is left empty with a warning
        var groups = GroupSpecs(p["groups"], data.GroupTypes);
        var replaces = groups.Any(g => g.Replace || g.Keyed);   // a group that replaces its child rows (E1-a), or keeps its own key (MDR), is always written
        var derive = (p["derive"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var transient = EntityJson.Names(p["transient"]).ToHashSet(StringComparer.Ordinal);   // SCRUM-1250 (wave 2, MDR): texts the rules and links read that no field of the target keeps
        var onCreate = p["onCreate"] as JsonObject;   // values a NEW row takes when it has none (an existing row keeps its own)
        var warnWhen = (p["warnWhen"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var skipExistingWhen = (p["existing"] as JsonObject)?["skipWhen"] as JsonObject;   // an existing row with these values is left as it is
        var idField = StagedImportStageAction.IdentityField(target);
        var seen = new Dictionary<string, (int Row, ChildRow Line, Dictionary<string, IReadOnlyList<ChildRow>>? Groups)>(StringComparer.Ordinal);
        var output = new List<ClassifiedRow>();

        foreach (var source in rows)
            foreach (var piece in Pieces(source, split))
            {
                var messages = new List<Message>();
                var mapped = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var (k, v) in data.Context ?? new Dictionary<string, object?>()) mapped[k] = v;

                // the source text of each field: normalised, mapped through the legacy values, converted (or kept for its lookup)
                var written = new List<string>();
                var creates = new Dictionary<string, string>(StringComparer.Ordinal);
                var lookupText = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (name, text) in piece.Values)
                {
                    var field = RecordFields.Of(target, name);
                    if (field is null)
                    {
                        if (transient.Contains(name) && !string.IsNullOrWhiteSpace(text)) mapped[name] = StagedImportParser.Normalize(text, EntityJson.Str(normalizers?[name]));
                        continue;
                    }
                    written.Add(field.Name);
                    var normalized = Legacy(legacy, field.Name, StagedImportParser.Normalize(text ?? "", EntityJson.Str(normalizers?[field.Name])));
                    mapped[field.Name] = null;
                    if (normalized.Length == 0) continue;
                    if (lookups.Any(l => l.Field == field.Name)) { lookupText[field.Name] = normalized; continue; }
                    var converted = RecordValues.Convert(field, normalized, data.UserName);
                    if (converted is EntityJson.NotConvertible)
                    {
                        var soft = lenient.Contains(field.Name);
                        messages.Add(new(field.Name, "invalid", soft ? Levels.Warning : Levels.Error,
                            TranslatableText.Of(("en", $"{field.Name}: invalid value '{normalized}'" + (soft ? "; the field is left empty." : "")), ("fa", $"{field.Name}: مقدار «{normalized}» معتبر نیست" + (soft ? "؛ این فیلد خالی می‌ماند." : "")))));
                    }
                    else
                        mapped[field.Name] = converted;
                }

                foreach (var synthetic in lookups.Where(l => l.Synthetic))   // a lookup the profile names without a field of the target: its text is the cell of its source field
                {
                    var sourceName = synthetic.Source ?? synthetic.Field;
                    var sourceText = Legacy(legacy, synthetic.Field, StagedImportParser.Normalize(piece.Values.GetValueOrDefault(sourceName) ?? "", EntityJson.Str(normalizers?[sourceName])));
                    if (sourceText.Length > 0) lookupText[synthetic.Field] = sourceText;
                }

                // lookups by text, in declaration order (a lookup within a parent comes after it)
                var fallbacks = new HashSet<string>(StringComparer.Ordinal);   // the fields whose value is only the first row of `else: first` (the file named none that was found)
                var lookupFailure = ResolveLookups(lookups, lookupText, mapped, creates, messages, name => data.Lookups?.GetValueOrDefault(name) ?? [], name => name, fallbacks);
                foreach (var checkedLookup in lookups.Where(l => l.Agree is not null))   // SCRUM-1086: cells that must say the same as the row the lookup found
                    if (mapped.GetValueOrDefault(checkedLookup.Field) is int foundId && data.Lookups?.GetValueOrDefault(checkedLookup.Field)?.FirstOrDefault(c => c.Id == foundId) is { } found)
                        messages.AddRange(StagedImportConfirm.Disagreements(checkedLookup.Field, checkedLookup.Agree!, found, piece.Values));

                // the child rows of the repeated column blocks (E1-a): converted by the group's record type, their lookups resolved, the profile's derived fields worked out from them
                Dictionary<string, IReadOnlyList<ChildRow>>? childRows = null;
                if (groups.Count > 0)
                {
                    childRows = new Dictionary<string, IReadOnlyList<ChildRow>>(StringComparer.Ordinal);
                    foreach (var group in groups)
                    {
                        var sources = group.Spec["cells"] is JsonObject ? StagedImportRelations.Cells(group.Spec, piece.Values) : source.Groups?.GetValueOrDefault(group.Name) ?? [];   // SCRUM-1111: a child of the line's own cells
                        childRows[group.Name] = sources.Select((s, i) => Child(group, s, i + 1, sources.Count, data, messages)).ToList();
                    }
                    if (messages.All(m => m.Level != Levels.Error))
                        foreach (var rule in derive) Derive(target, rule, mapped, childRows, written, messages, data.UserName, source.Sheet);
                }

                foreach (var rule in warnWhen)   // a row the profile warns about: a text of the row and, perhaps, the count of a group's blocks (MDR: issued, but no revision found)
                {
                    var text = StagedImportParser.Normalize(source.Values.GetValueOrDefault(EntityJson.Str(rule["field"]) ?? "") ?? "", null);
                    if (rule["ignoreSpaces"] is JsonValue ig && ig.TryGetValue<bool>(out var spaces) && spaces) text = text.Replace(" ", "", StringComparison.Ordinal);
                    if (!string.Equals(text, EntityJson.Str(rule["equals"]) ?? "\u0000", StringComparison.OrdinalIgnoreCase)) continue;
                    if (EntityJson.Str(rule["group"]) is { } warnGroup && rule["count"] is JsonValue cv && cv.TryGetValue<int>(out var count) && (childRows?.GetValueOrDefault(warnGroup)?.Count ?? 0) != count) continue;
                    var warning = rule["message"] as JsonObject;
                    messages.Add(new(null, "warn-when", Levels.Warning, TranslatableText.Of(("en", EntityJson.Str(warning?["en"]) ?? "Check this row."), ("fa", EntityJson.Str(warning?["fa"]) ?? "این ردیف را بررسی کنید."))));
                }

                // defaults and required: the stage's rules of today
                if (defaults is not null)
                    foreach (var (name, v) in defaults)
                        if (mapped.GetValueOrDefault(name) is null or "" && RecordFields.Of(target, name) is { } df && RecordValues.Default(df, v, data.UserName) is var dv and not EntityJson.NotConvertible)
                            mapped[name] = dv;
                foreach (var f in target.Fields.Where(f => f.Default is not null))
                    if (mapped.GetValueOrDefault(f.Name) is null or "" && RecordValues.Default(f, f.Default, data.UserName) is var fv and not EntityJson.NotConvertible)
                        mapped[f.Name] = fv;

                var idKey = StagedImportParser.BuildIdentityKey(KeyRow(keyParts, keyNames, mapped), keyNames);
                // the record that already holds the key: a row with none is a new record and takes the profile's onCreate values before the required fields are asked;
                // a row with one may leave a required field empty when the update keeps the record's own value (keepWhenBlank, fill-blanks)
                var held = string.IsNullOrEmpty(idKey) ? null : data.Existing?.GetValueOrDefault(idKey);
                if (held is null && onCreate is not null)
                    foreach (var (name, v) in onCreate)
                        if (mapped.GetValueOrDefault(name) is null or "" && RecordFields.Of(target, name) is { } cf && RecordValues.Default(cf, v is JsonValue tv && tv.TryGetValue<string>(out var template) && StagedImportTemplates.Expand(template, n => mapped.GetValueOrDefault(n)) is { } expanded ? JsonValue.Create(EntityJson.Show(expanded)) : v, data.UserName) is var cv2 and not EntityJson.NotConvertible)
                            mapped[name] = cv2;
                bool Kept(string name) => held is not null && (mode is Modes.Confirm or Modes.Skip && !written.Contains(name)   // SCRUM-1086: a sheet that only sets some fields never asks for another one, also when the record has none; a skipped record is not written at all
                    || !Blank(held.Values.GetValueOrDefault(name)) && (mode == Modes.FillBlanks || mode == Modes.Update && keepWhenBlank.Contains(name)));
                foreach (var req in required)
                    if (mapped.GetValueOrDefault(req) is null or "" && !creates.ContainsKey(req) && !Kept(req) && !messages.Any(m => m.Field == req && m.Level == Levels.Error))
                        messages.Add(new(req, "required", Levels.Error, TranslatableText.Of(("en", $"{req}: required"), ("fa", $"{req}: الزامی است"))));

                // SCRUM-1111 (ERP finish B3): the profile's own refusals of a line, over the line and the record it would change
                if (messages.All(m => m.Level != Levels.Error) && StagedImportRelations.Refused(p["refuse"], ("values", mapped), ("existing", held?.Values)) is { } lineRefused)
                    messages.Add(new(null, "refused", Levels.Error, lineRefused));

                if (idField is not null && !string.IsNullOrEmpty(idKey)) mapped[idField] = idKey;

                // the outcome: errors first, then the in-file repeat and the existing row (in the profile's order)
                string outcome;
                string? statusField = null;
                ExistingTarget? existing = null;
                Dictionary<string, object?>? changes = null;
                var dupLevel = Levels.Warning;
                if (messages.Any(m => m.Level == Levels.Error))
                    (outcome, statusField) = lookupFailure is { } lf && !(invalidFirst && messages.Any(m => m.Level == Levels.Error && m.Code is "invalid" or "required")) ? (lf.Outcome, lf.Field) : (Outcomes.Invalid, null);
                else
                {
                    string? decided = null;
                    if (existingFirst) decided = AgainstExisting();
                    decided ??= InFile();
                    if (!existingFirst) decided ??= AgainstExisting();
                    outcome = decided ?? Outcomes.New;
                }

                string? InFile()
                {
                    if (string.IsNullOrEmpty(idKey)) return null;
                    if (!seen.TryGetValue(idKey, out var firstSeen)) { seen[idKey] = (source.RowNumber, new ChildRow(mapped, creates), childRows); return null; }
                    foreach (var group in groups.Where(g => g.FromRepeat && childRows?.GetValueOrDefault(g.Name) is { Count: > 0 } && firstSeen.Groups?.GetValueOrDefault(g.Name) is { Count: 0 }))
                        firstSeen.Groups![group.Name] = childRows![group.Name];   // SCRUM-1385: the line that is written takes the child a later line of the same key names
                    var n = firstSeen.Row.ToString(CultureInfo.InvariantCulture);
                    if (conflictOn.Any(f => Conflicts(f, firstSeen.Line, firstSeen.Groups, new ChildRow(mapped, creates), childRows)))
                    {
                        messages.Add(new(null, "contradiction", Levels.Error, TranslatableText.Of(("en", $"Row {n} of the file has the same key with other data."), ("fa", $"ردیف {n} فایل همین کلید را با داده‌ی دیگری دارد."))));
                        dupLevel = Levels.Error;
                        return Outcomes.Contradiction;
                    }
                    messages.Add(new(null, "duplicate-in-file", inFileLevel, TranslatableText.Of(("en", $"This row repeats row {n} of the file."), ("fa", $"این ردیف تکرار ردیف {n} فایل است."))));
                    dupLevel = inFileLevel;
                    return Outcomes.DuplicateInFile;
                }

                string? AgainstExisting()
                {
                    var old = matchPool.Any ? matchPool.Find(mapped) : null;
                    if (old is null && !string.IsNullOrEmpty(idKey)) old = data.Existing?.GetValueOrDefault(idKey);
                    if (old is null) return null;
                    existing = old;
                    if (skipExistingWhen is { Count: > 0 } && skipExistingWhen.All(w => string.Equals(EntityJson.Show(old.Values.GetValueOrDefault(w.Key)), w.Value?.ToString(), StringComparison.OrdinalIgnoreCase)))
                    {
                        messages.Add(new(null, "skipped", Levels.Warning, TranslatableText.Of(("en", "The existing record is left as it is."), ("fa", "رکورد موجود بدون تغییر می‌ماند."))));
                        return Outcomes.Existing;
                    }
                    var compared = conflictOn.Count > 0 ? conflictOn : written;
                    switch (mode)
                    {
                        case Modes.Skip:
                            if (!compared.Any(f => !Same(old.Values.GetValueOrDefault(f), mapped.GetValueOrDefault(f)))) return Outcomes.Existing;
                            messages.Add(new(null, "conflict", Levels.Warning, TranslatableText.Of(("en", "The record already exists with other data."), ("fa", "این رکورد از قبل با داده‌ی دیگری وجود دارد."))));
                            return Outcomes.Conflict;
                        case Modes.Confirm:
                            changes = compared.Where(f => !Same(old.Values.GetValueOrDefault(f), mapped.GetValueOrDefault(f))).Distinct().ToDictionary(f => f, f => mapped.GetValueOrDefault(f), StringComparer.Ordinal);
                            if (changes.Count == 0) { changes = null; return Outcomes.NoChange; }
                            if (StagedImportConfirm.Fills(changes.Keys, old.Values)) return Outcomes.Update;   // SCRUM-1086: nothing is overwritten
                            messages.Add(new(null, "already-assigned", Levels.Warning, TranslatableText.Of(("en", "The record already has another value; set replace to change it."), ("fa", "این رکورد مقدار دیگری دارد؛ برای تغییر، جایگزینی را بزنید."))));
                            return Outcomes.AlreadyAssigned;
                        case Modes.Use:   // nothing of the record changes: the row is committed against it (its postings and links run)
                            return Outcomes.Update;
                        case Modes.Update:
                        case Modes.FillBlanks:
                            changes = new Dictionary<string, object?>(StringComparer.Ordinal);
                            foreach (var f in written.Distinct().Where(f => f != idField && !creates.ContainsKey(f)))   // a field whose row the commit creates is set by the commit
                            {
                                var before = old.Values.GetValueOrDefault(f);
                                var after = mapped.GetValueOrDefault(f);
                                if (mode == Modes.FillBlanks) { if (Blank(before) && !Blank(after)) changes[f] = after; continue; }
                                if (fallbacks.Contains(f) && keepWhenBlank.Contains(f) && !Blank(before)) continue;   // the first row of `else: first` is not what the file said: a kept field keeps the record's own value
                                if (Blank(after)) { if (!keepWhenBlank.Contains(f) && !Blank(before)) changes[f] = null; }
                                else if (!Same(before, after)) changes[f] = after;
                            }
                            if (changes.Count == 0 && creates.Count == 0 && !replaces) { changes = null; return Outcomes.NoChange; }   // a group that replaces its child rows (E1-a) is always written
                            return Outcomes.Update;
                        default:
                            messages.Add(new(null, "duplicate-existing", Levels.Warning, TranslatableText.Of(("en", "A record with this key already exists."), ("fa", "رکوردی با همین کلید از قبل وجود دارد."))));
                            return Outcomes.DuplicateExisting;
                    }
                }

                var usesFirst = inFileUse && outcome == Outcomes.DuplicateInFile;
                var level = outcome switch
                {
                    Outcomes.Invalid or Outcomes.Unresolved or Outcomes.Ambiguous or Outcomes.Contradiction => Levels.Error,
                    Outcomes.DuplicateInFile => dupLevel,
                    Outcomes.DuplicateExisting or Outcomes.Conflict or Outcomes.AlreadyAssigned => Levels.Warning,
                    _ => messages.Any(m => m.Level == Levels.Warning) ? Levels.Warning : Levels.Valid,
                };
                output.Add(new ClassifiedRow(source.Sheet, source.RowNumber, outcome, Text(statuses, DefaultStatus, outcome, statusField), Text(actions, DefaultAction, outcome, statusField), level,
                    outcome is Outcomes.New or Outcomes.Update || usesFirst, idKey, mapped, changes, existing?.Id, messages, piece.IsParent, piece.ParentKey, childRows, creates.Count > 0 ? creates : null, usesFirst));
            }
        return new Result(output);
    }

    /// <summary>
    /// SCRUM-1305 (IA3): the identity key of a row by the profile's <c>identityKey</c> (field names, <c>{ date }</c>, <c>{ coalesce }</c>), the key <see cref="Classify"/> gives a staged row, so the stage
    /// can key the existing target rows the same way; "" when the profile has none.
    /// </summary>
    public static string IdentityKeyOf(JsonObject parameters, IReadOnlyDictionary<string, object?> row)
    {
        var parts = KeyParts(parameters["identityKey"]);
        var names = parts.Select((_, i) => "k" + i.ToString(CultureInfo.InvariantCulture)).ToList();
        return StagedImportParser.BuildIdentityKey(KeyRow(parts, names, row), names);
    }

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

    private static Dictionary<string, object?> KeyRow(IReadOnlyList<KeyPart> parts, IReadOnlyList<string> names, IReadOnlyDictionary<string, object?> row)
    {
        var keyRow = new Dictionary<string, object?>(StringComparer.Ordinal);
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            keyRow[names[i]] = part switch
            {
                { Field: { } f } => row.GetValueOrDefault(f),
                { Date: { } d } => row.GetValueOrDefault(d) is DateTime dt ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : row.GetValueOrDefault(d),
                { Coalesce: { } c } => c.Select(k => row.GetValueOrDefault(k)).FirstOrDefault(v => !Blank(v)),
                _ => null,
            };
        }
        return keyRow;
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
                EntityJson.Str(spec["source"]), EntityJson.Str(spec["entity"]) is not null, missing == "ignore", spec["warnWhenBlank"] is JsonValue wb && wb.TryGetValue<bool>(out var warnBlank) && warnBlank,
                EntityJson.Str((spec["parentCode"] as JsonObject)?["source"]),   // SCRUM-1350: the column that holds the text of the parent row
                (spec["agree"] as JsonObject)?.Where(a => EntityJson.Str(a.Value) is not null).ToDictionary(a => a.Key, a => EntityJson.Str(a.Value)!, StringComparer.Ordinal));
        }).ToList();
    }

    private static List<GroupSpec> GroupSpecs(JsonNode? node, IReadOnlyDictionary<string, RecordType>? types)
    {
        var list = new List<GroupSpec>();
        if (node is not JsonObject o) return list;
        foreach (var (name, spec) in o)
            if (spec is JsonObject g && (g["recordType"] is null || types?.GetValueOrDefault(name) is not null))
                list.Add(new GroupSpec(name, types?.GetValueOrDefault(name), EntityJson.Str(g["link"]), g["replace"] is JsonValue r && r.TryGetValue<bool>(out var replace) && replace, Lookups(g["lookups"]),
                    EntityJson.Names(g["lenient"]).ToHashSet(StringComparer.Ordinal), (g["derive"] as JsonArray ?? []).OfType<JsonObject>().ToList(), g["recordType"] is null || g["key"] is not null || g["existing"] is not null, g["fromRepeat"] is JsonValue f && f.TryGetValue<bool>(out var fromRepeat) && fromRepeat, g));
        return list;
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, E1-a): the lookups of one row by text. A text matches the pool of its field by the spec's ways in order: one hit is its id, several are ambiguous (an error), none is
    /// <c>missing</c> (error, warn, or <c>create</c>: the text is kept for the commit to create a row). <c>whenBlank</c> is the text used when the cell is empty (with a warning), <c>else: first</c>
    /// takes the first active row when there is no text or no hit. <paramref name="poolOf"/> gives the candidates of a field, <paramref name="label"/> its name in a message.
    /// </summary>
    private static (string Outcome, string Field)? ResolveLookups(IReadOnlyList<LookupSpec> specs, Dictionary<string, string> lookupText, Dictionary<string, object?> mapped, Dictionary<string, string> creates,
        List<Message> messages, Func<string, IReadOnlyList<LookupCandidate>> poolOf, Func<string, string> label, ISet<string>? fallbacks = null)
    {
        (string Outcome, string Field)? failure = null;
        foreach (var spec in specs)
        {
            var pool = poolOf(spec.Field).Where(c => c.Active).ToList();
            var shown = label(spec.Field);
            if (!lookupText.TryGetValue(spec.Field, out var text))
            {
                if (spec.WarnBlank && spec.WhenBlank is null)
                    messages.Add(new(spec.Field, "blank", Levels.Warning, TranslatableText.Of(("en", $"{shown}: not given."), ("fa", $"{shown}: مشخص نشده است."))));
                if (spec.WhenBlank is { } blank)
                {
                    text = blank;
                    messages.Add(new(spec.Field, "blank", Levels.Warning, TranslatableText.Of(("en", $"{shown}: empty; '{blank}' is used."), ("fa", $"{shown}: خالی است؛ «{blank}» استفاده می‌شود."))));
                }
                else
                {
                    if (spec.First && pool.OrderBy(c => c.Id).FirstOrDefault() is { } fallback) { mapped[spec.Field] = fallback.Id; fallbacks?.Add(spec.Field); }
                    continue;
                }
            }
            int? parent = null;
            if (spec.Within is { } within)
            {
                if (mapped.GetValueOrDefault(within) is int pid) parent = pid;
                else if (lookupText.ContainsKey(within)) continue;   // the parent itself failed and is reported
            }
            var scoped = pool.Where(c => spec.Within is null || c.ParentId == parent).ToList();
            if (spec.ParentSource is { } parentSource)   // SCRUM-1350 (ERP round 1): parentCode: only the rows whose parent row holds the text of that column; no text there, no lookup (its required rule reports it)
            {
                if (mapped.GetValueOrDefault(parentSource) is not string parentText || string.IsNullOrWhiteSpace(parentText)) continue;
                scoped = scoped.Where(c => SameText(c.ParentCode, parentText)).ToList();
            }
            var hits = new List<LookupCandidate>();
            foreach (var how in spec.Match)
            {
                hits = scoped.Where(c => Matches(c, how, text)).ToList();
                if (how == "loose") hits = hits.Take(1).ToList();
                if (hits.Count > 0) break;
            }
            if (hits.Count == 1) { mapped[spec.Field] = hits[0].Id; continue; }
            if (hits.Count > 1)
            {
                messages.Add(new(spec.Field, "ambiguous", Levels.Error, TranslatableText.Of(("en", $"{shown}: '{text}' matches more than one row."), ("fa", $"{shown}: «{text}» با بیش از یک ردیف جور است."))));
                failure ??= (Outcomes.Ambiguous, spec.Field);
            }
            else if (spec.First && pool.OrderBy(c => c.Id).FirstOrDefault() is { } first) { mapped[spec.Field] = first.Id; fallbacks?.Add(spec.Field); }
            else if (spec.Create) creates[spec.Field] = MultiSpace.Replace(text.Trim(), " ");
            else if (spec.Ignore) { }   // missing: ignore, the field stays empty without a word (the old matchers answered null)
            else if (spec.Soft)
                messages.Add(new(spec.Field, "not-found", Levels.Warning, TranslatableText.Of(("en", $"{shown}: '{text}' was not found; the field is left empty."), ("fa", $"{shown}: «{text}» پیدا نشد؛ این فیلد خالی می‌ماند."))));
            else
            {
                messages.Add(new(spec.Field, "not-found", Levels.Error, TranslatableText.Of(("en", $"{shown}: '{text}' was not found."), ("fa", $"{shown}: «{text}» پیدا نشد."))));
                failure ??= (Outcomes.Unresolved, spec.Field);
            }
        }
        return failure;
    }

    /// <summary>One child row: its texts converted by the group's record type, its lookups resolved, its required fields (but the link to the parent) checked; its messages join the row's.</summary>
    private static ChildRow Child(GroupSpec group, IReadOnlyDictionary<string, string> values, int number, int total, Data data, List<Message> messages)
    {
        if (group.Type is not { } groupType)
        {
            // a group without a record type (SCRUM-1250, wave 2, MDR): the block stays a bag of texts, worked out by the group's own rules; the last block says so (the links read it)
            var bag = values.ToDictionary(x => x.Key, x => (object?)x.Value, StringComparer.Ordinal);
            foreach (var rule in group.Derive) ChildDerive(rule, bag);
            bag["$last"] = number == total;
            return new ChildRow(bag, new Dictionary<string, string>());
        }
        var mapped = new Dictionary<string, object?>(StringComparer.Ordinal);
        var creates = new Dictionary<string, string>(StringComparer.Ordinal);
        var lookupText = new Dictionary<string, string>(StringComparer.Ordinal);
        string Label(string field) => $"{group.Name}[{number}].{field}";
        if (group.Spec["cells"] is JsonObject && group.Derive.Count > 0)   // SCRUM-1111: the texts of a child of the line's cells are worked out before they are converted
        {
            var texts = values.ToDictionary(x => x.Key, x => (object?)x.Value, StringComparer.Ordinal);
            foreach (var rule in group.Derive) ChildDerive(rule, texts);
            values = texts.ToDictionary(x => x.Key, x => EntityJson.Show(x.Value), StringComparer.Ordinal);
        }
        var before = messages.Count(m => m.Level == Levels.Error);
        foreach (var (name, text) in values)
        {
            if (RecordFields.Of(groupType, name) is not { } field) continue;
            mapped[field.Name] = null;
            if (string.IsNullOrEmpty(text)) continue;
            if (group.Lookups.Any(l => l.Field == field.Name)) { lookupText[field.Name] = text; continue; }
            var converted = RecordValues.Convert(field, text, data.UserName);
            if (converted is EntityJson.NotConvertible)
            {
                var soft = group.Lenient.Contains(field.Name);
                messages.Add(new(Label(field.Name), "invalid", soft ? Levels.Warning : Levels.Error,
                    TranslatableText.Of(("en", $"{Label(field.Name)}: invalid value '{text}'" + (soft ? "; the field is left empty." : "")), ("fa", $"{Label(field.Name)}: مقدار «{text}» معتبر نیست" + (soft ? "؛ این فیلد خالی می‌ماند." : "")))));
            }
            else mapped[field.Name] = converted;
        }
        ResolveLookups(group.Lookups, lookupText, mapped, creates, messages, key => data.Lookups?.GetValueOrDefault(group.Name + "." + key) ?? [], Label);
        foreach (var req in groupType.Fields.Where(f => f.Required && f.Numbering is null && f.Name != group.Link).Select(f => f.Name))
            if (mapped.GetValueOrDefault(req) is null or "" && !creates.ContainsKey(req) && (group.Spec["onCreate"] as JsonObject)?.ContainsKey(req) != true)
                messages.Add(new(Label(req), "required", Levels.Error, TranslatableText.Of(("en", $"{Label(req)}: required"), ("fa", $"{Label(req)}: الزامی است"))));
        if (messages.Count(m => m.Level == Levels.Error) == before   // SCRUM-1111: the group's own refusals of a child, over its values and its texts
            && StagedImportRelations.Refused(group.Spec["refuse"], ("values", mapped), ("cells", values.ToDictionary(x => x.Key, x => (object?)x.Value, StringComparer.Ordinal))) is { } refused)
            messages.Add(new(group.Name, "refused", Levels.Error, refused));
        return new ChildRow(mapped, creates);
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, E1-a): one <c>derive</c> rule: a field of the row worked out from its child rows or from another field of the row. <c>{ field, group, from, pick: latest | last-filled, order, keep }</c>
    /// takes the field <c>from</c> of the last child by <c>order</c> (latest) or of the last child that has a value (last-filled); <c>keep</c> leaves the field as it is when there is none.
    /// <c>ifGroup</c> (any rule) applies the rule only to a row that has child rows in that group.
    /// <c>{ field, from, cases: { text: result }, blank, else }</c> maps another field's text; <c>{ field, copy }</c> copies another field. The result is converted as the field's text would be.
    /// </summary>
    private static void Derive(RecordType target, JsonObject rule, Dictionary<string, object?> mapped, IReadOnlyDictionary<string, IReadOnlyList<ChildRow>> groups, List<string> written, List<Message> messages, string? userName, string sheet)
    {
        if (RecordFields.Of(target, EntityJson.Str(rule["field"])) is not { } field) return;
        if (EntityJson.Str(rule["ifGroup"]) is { } onlyWith && (groups.GetValueOrDefault(onlyWith)?.Count ?? 0) == 0) return;   // the rule applies only to a row that has child rows
        // SCRUM-1250 (wave 2, MDR): conditions of any rule: the sheet name holds a word, another field has a value, this field has none yet
        if (rule["whenSheet"] is JsonObject whenSheet && !EntityJson.Names(whenSheet["contains"]).Any(w => w.Length > 0 && sheet.Contains(w, StringComparison.OrdinalIgnoreCase))) return;
        if (EntityJson.Str(rule["whenField"]) is { } whenField && Blank(mapped.GetValueOrDefault(whenField))) return;
        if (rule["whenBlank"] is JsonValue wb && wb.TryGetValue<bool>(out var onlyBlank) && onlyBlank && !Blank(mapped.GetValueOrDefault(field.Name))) return;
        var keep = rule["keep"] is JsonValue kv && kv.TryGetValue<bool>(out var kept) && kept;   // leaves the field as it is when the rule gives nothing
        object? value;
        if (EntityJson.Str(rule["group"]) is { } groupName)
        {
            var from = EntityJson.Str(rule["from"]) ?? "";
            var children = (groups.GetValueOrDefault(groupName) ?? []).ToList();
            if (EntityJson.Str(rule["order"]) is { } order) children = children.OrderBy(c => c.Values.GetValueOrDefault(order), Comparer<object?>.Create(CompareValues)).ToList();
            value = EntityJson.Str(rule["pick"]) == "last-filled"
                ? children.Select(c => c.Values.GetValueOrDefault(from)).LastOrDefault(v => !Blank(v))
                : children.LastOrDefault()?.Values.GetValueOrDefault(from);
        }
        else if (rule["cases"] is JsonObject cases)
        {
            var source = EntityJson.Show(mapped.GetValueOrDefault(EntityJson.Str(rule["from"]) ?? ""));
            value = Blank(source) ? EntityJson.Str(rule["blank"]) : EntityJson.Str(rule["else"]);
            if (!Blank(source))
                foreach (var (key, result) in cases)
                    if (string.Equals(key, source, StringComparison.OrdinalIgnoreCase)) { value = EntityJson.Str(result); break; }
        }
        else if (EntityJson.Str(rule["copy"]) is { } copy) value = mapped.GetValueOrDefault(copy);
        else if (rule["fromSheet"] is JsonObject fromSheet)   // the sheet name, or what follows a word in it
        {
            var after = EntityJson.Str(fromSheet["after"]);
            var at = after is null ? -1 : sheet.IndexOf(after, StringComparison.OrdinalIgnoreCase);
            value = (at >= 0 ? sheet[(at + after!.Length)..] : sheet).Trim();
        }
        else if (EntityJson.Str(rule["set"]) is { } set) value = StagedImportTemplates.Expand(set, name => mapped.GetValueOrDefault(name));
        else return;
        if (Blank(value) && keep) return;
        if (Blank(value)) value = null;
        if (value is DateTime time) value = time.ToString("s", CultureInfo.InvariantCulture);

        var converted = value is null ? null : RecordValues.Convert(field, EntityJson.Show(value), userName);
        if (converted is EntityJson.NotConvertible)
            messages.Add(new(field.Name, "invalid", Levels.Error, TranslatableText.Of(("en", $"{field.Name}: the derived value does not fit."), ("fa", $"{field.Name}: مقدار محاسبه‌شده معتبر نیست."))));
        else
        {
            mapped[field.Name] = converted;
            if (!written.Contains(field.Name)) written.Add(field.Name);
        }
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, MDR): one rule of a group without a record type, over the texts of its block: <c>{ field, from, cases, else, blank }</c> maps a text, <c>{ field, join: [templates], separator }</c> joins the
    /// parts that have something to say, <c>{ field, copy }</c> copies, <c>{ field, set }</c> sets a template (<c>{now}</c>); <c>whenBlank</c> applies the rule only to a field with no value, <c>keep</c> leaves it when the rule gives nothing.
    /// </summary>
    private static void ChildDerive(JsonObject rule, Dictionary<string, object?> bag)
    {
        if (EntityJson.Str(rule["field"]) is not { } field) return;
        if (rule["whenBlank"] is JsonValue wb && wb.TryGetValue<bool>(out var onlyBlank) && onlyBlank && !Blank(bag.GetValueOrDefault(field))) return;
        object? Of(string name) => bag.GetValueOrDefault(name);
        object? value;
        if (rule["cases"] is JsonObject cases)
        {
            var source = EntityJson.Show(Of(EntityJson.Str(rule["from"]) ?? ""));
            value = Blank(source) ? EntityJson.Str(rule["blank"]) : EntityJson.Str(rule["else"]);
            if (!Blank(source))
                foreach (var (key, result) in cases)
                    if (string.Equals(key, source, StringComparison.OrdinalIgnoreCase)) { value = EntityJson.Str(result); break; }
        }
        else if (rule["join"] is JsonArray parts)
        {
            var joined = string.Join(EntityJson.Str(rule["separator"]) ?? " ", parts.Select(x => StagedImportTemplates.Text(EntityJson.Str(x) ?? "", Of)).Where(t => !string.IsNullOrEmpty(t)));
            value = joined.Length == 0 ? null : joined;
        }
        else if (EntityJson.Str(rule["copy"]) is { } copy) value = Of(copy);
        else if (EntityJson.Str(rule["set"]) is { } set) value = StagedImportTemplates.Expand(set, Of);
        else return;
        if (value is DateTime time) value = time.ToString("s", CultureInfo.InvariantCulture);
        if (Blank(value))
        {
            if (!(rule["keep"] is JsonValue kv && kv.TryGetValue<bool>(out var kept) && kept)) bag.Remove(field);
            return;
        }
        bag[field] = value;
    }

    private static int CompareValues(object? a, object? b)
        => a is IComparable ca && b is not null && a.GetType() == b.GetType() ? ca.CompareTo(b) : string.CompareOrdinal(EntityJson.Show(a), EntityJson.Show(b));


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
