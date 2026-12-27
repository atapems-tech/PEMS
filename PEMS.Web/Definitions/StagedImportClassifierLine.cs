using System.Globalization;
using System.Text.Json.Nodes;

namespace PEMS.Web.Definitions;

/// <summary>How one line of the file becomes a classified row: its texts converted, its lookups found, its child rows, defaults and checks, then what the
/// commit does with it.</summary>
public static partial class StagedImportClassifier
{
    /// <summary>What a profile says for every row of a file, read once, and the first line of each key of the file.</summary>
    private sealed class Run(RecordType target, JsonObject p, Data data)
    {
        public RecordType Target => target;
        public JsonObject Profile => p;
        public Data Data => data;
        public JsonObject? Normalizers { get; } = p["normalizers"] as JsonObject;
        public JsonObject? Legacy { get; } = p["values"] as JsonObject;
        public IReadOnlySet<string> Required { get; } = target.Fields.Where(f => f.Required && f.Numbering is null).Select(f => f.Name)
            .Concat(EntityJson.Names(p["required"])).ToHashSet(StringComparer.Ordinal);
        public IReadOnlyList<LookupSpec> LookupSpecs { get; } = Lookups(p["lookups"]);
        public IReadOnlyList<KeyPart> Key { get; } = KeyParts(p["identityKey"]);
        public (string Mode, IReadOnlyCollection<string> KeepWhenBlank) Update { get; } = Existing(p["existing"]);
        public string InFile { get; } = Str(p["inFileDuplicate"]) ?? "";
        // existing.match: the existing record by a field's text, before the identity key
        public StagedImportUse.Pool Matches { get; } = new(p["existing"], data.Existing?.Values);
        public IReadOnlyList<string> ConflictOn { get; } = [.. EntityJson.Names(p["conflictOn"])];
        public bool ExistingFirst { get; } = On(p["existingFirst"]);
        public bool InvalidFirst { get; } = On(p["invalidFirst"]);   // a field error (invalid, required) names the outcome even when a lookup failed too
        public SplitSpec? SplitRule { get; } = Split(p["split"]);
        // a value that does not fit is left empty with a warning
        public IReadOnlySet<string> Lenient { get; } = EntityJson.Names(p["lenient"]).ToHashSet(StringComparer.Ordinal);
        public IReadOnlyList<GroupSpec> Groups { get; } = GroupSpecs(p["groups"], data.GroupTypes);
        public IReadOnlyList<JsonObject> DeriveRules { get; } = Objects(p["derive"]).ToList();
        // texts the rules and links read that no field of the target keeps
        public IReadOnlySet<string> Transient { get; } = EntityJson.Names(p["transient"]).ToHashSet(StringComparer.Ordinal);
        public IReadOnlyList<JsonObject> WarnWhen { get; } = Objects(p["warnWhen"]).ToList();
        public JsonObject? SkipWhen { get; } = (p["existing"] as JsonObject)?["skipWhen"] as JsonObject;   // an existing row with these values is left as it is
        public string? IdField { get; } = StagedImportStageAction.IdentityField(target);
        public Dictionary<string, (int Row, ChildRow Line, Dictionary<string, IReadOnlyList<ChildRow>>? Groups)> Seen { get; } = new(StringComparer.Ordinal);

        public string Normalized(string name, string? text) => StagedImportParser.Normalize(text ?? "", Str(Normalizers?[name]));
    }

    /// <summary>What a message calls a field: its path in the row, and its title in English and in Persian.</summary>
    private readonly record struct FieldName(string Path, string En, string Fa);

    private static FieldName NameOf(RecordType type, string field) => RecordFields.Of(type, field) is { } known
        ? new(field, known.Named("en"), known.Named("fa")) : new(field, field, field);

    /// <summary>The name of a field of the numbered child of a group.</summary>
    private static FieldName NameOf(RecordType type, string field, string group, int number)
    {
        var name = NameOf(type, field);
        return new($"{group}[{number}].{field}", $"{name.En} ({number})", $"{name.Fa} ({number})");
    }

    /// <summary>
    /// The texts of one row or child as values of its record type: a field takes the converted text, a lookup field the row its text finds
    /// (<paramref name="pool"/> is the prefix of its candidates), or the text the commit creates a row for (<see cref="Creates"/>). <paramref name="label"/>
    /// gives the name of a field in a message: its path, and what a reader of each language sees.
    /// </summary>
    private sealed class Cells(IReadOnlyList<LookupSpec> lookups, IReadOnlySet<string> lenient, Data data, List<Message> messages, string pool,
        Func<string, FieldName> label)
    {
        public Dictionary<string, object?> Values { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Creates { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> LookupTexts { get; } = new(StringComparer.Ordinal);
        /// <summary>The fields whose value is only the first row of <c>else: first</c> (the file named none that was found).</summary>
        public HashSet<string> Fallbacks { get; } = new(StringComparer.Ordinal);
        /// <summary>The first lookup that failed: the outcome it gives the row, and its field.</summary>
        public (string Outcome, string Field)? Failure { get; private set; }

        public bool Empty(string name) => Values.GetValueOrDefault(name) is null or "";

        public void Take(RecordField field, string text)
        {
            Values[field.Name] = null;
            if (text.Length == 0) return;
            if (lookups.Any(l => l.Field == field.Name)) LookupTexts[field.Name] = text;
            else if (RecordValues.Convert(field, text, data.UserName) is var value and not EntityJson.NotConvertible) Values[field.Name] = value;
            else
            {
                var shown = label(field.Name);
                if (lenient.Contains(field.Name))
                    messages.Say(shown.Path, "invalid", Levels.Warning, $"{shown.En}: invalid value '{text}'; the field is left empty.",
                        $"{shown.Fa}: مقدار «{text}» معتبر نیست؛ این فیلد خالی می‌ماند.");
                else messages.Say(shown.Path, "invalid", Levels.Error, $"{shown.En}: invalid value '{text}'", $"{shown.Fa}: مقدار «{text}» معتبر نیست");
            }
        }

        public void Missing(string name)
            => messages.Say(label(name).Path, "required", Levels.Error, $"{label(name).En}: required", $"{label(name).Fa}: الزامی است");

        /// <summary>
        /// the lookups by text, in declaration order (a lookup within a parent comes after it). A text matches the pool of its field by the spec's ways in
        /// order: one hit is its id, several are ambiguous (an error), none is <c>missing</c> (error, warn, or <c>create</c>: the text is kept for the commit
        /// to create a row). <c>whenBlank</c> is the text used when the cell is empty (with a warning), <c>else: first</c> takes the first active row when
        /// there is no text or no hit.
        /// </summary>
        public void Resolve()
        {
            foreach (var spec in lookups) Resolve(spec);
        }

        private void Resolve(LookupSpec spec)
        {
            var rows = (data.Lookups?.GetValueOrDefault(pool + spec.Field) ?? []).Where(c => c.Active).ToList();
            var shown = label(spec.Field);
            if (!LookupTexts.TryGetValue(spec.Field, out var text))
            {
                if (spec.WhenBlank is not { } blank)
                {
                    if (spec.WarnBlank) messages.Say(spec.Field, "blank", Levels.Warning, $"{shown.En}: not given.", $"{shown.Fa}: مشخص نشده است.");
                    TakeFirst(spec, rows);
                    return;
                }
                text = blank;
                messages.Say(spec.Field, "blank", Levels.Warning, $"{shown.En}: empty; '{blank}' is used.", $"{shown.Fa}: خالی است؛ «{blank}» استفاده می‌شود.");
            }
            var hits = Hits(spec, rows, text);
            if (hits is null) return;
            if (hits.Count == 1) Values[spec.Field] = hits[0].Id;
            else if (hits.Count > 1)
                Fail(Outcomes.Ambiguous, spec, "ambiguous", $"{shown.En}: '{text}' matches more than one row.",
                    $"{shown.Fa}: «{text}» با بیش از یک ردیف جور است.");
            else if (TakeFirst(spec, rows) || spec.Ignore) return;   // missing: ignore, the field stays empty without a word (the old matchers answered null)
            else if (spec.Create) Creates[spec.Field] = MultiSpace.Replace(text.Trim(), " ");
            else if (spec.Soft)
                messages.Say(spec.Field, "not-found", Levels.Warning, $"{shown.En}: '{text}' was not found; the field is left empty.",
                    $"{shown.Fa}: «{text}» پیدا نشد؛ این فیلد خالی می‌ماند.");
            else Fail(Outcomes.Unresolved, spec, "not-found", $"{shown.En}: '{text}' was not found.", $"{shown.Fa}: «{text}» پیدا نشد.");
        }

        /// <summary>The rows the text finds by the first way that finds any; null when the parent the lookup depends on is not known (it is reported for the
        /// parent).</summary>
        private List<LookupCandidate>? Hits(LookupSpec spec, List<LookupCandidate> rows, string text)
        {
            if (spec.Within is { } within)
            {
                var parent = Values.GetValueOrDefault(within) as int?;
                if (parent is null && LookupTexts.ContainsKey(within)) return null;
                rows = rows.Where(c => c.ParentId == parent).ToList();
            }
            // parentCode: only the rows whose parent row holds the text of that column; no text there, no lookup (its required rule reports it)
            if (spec.ParentSource is { } parentSource)
            {
                if (Values.GetValueOrDefault(parentSource) is not string parentText || string.IsNullOrWhiteSpace(parentText)) return null;
                rows = rows.Where(c => SameText(c.ParentCode, parentText)).ToList();
            }
            return spec.Match.Select(how => rows.Where(c => Matches(c, how, text)).Take(how == "loose" ? 1 : 2).ToList())
                .FirstOrDefault(hits => hits.Count > 0) ?? [];
        }

        private bool TakeFirst(LookupSpec spec, List<LookupCandidate> rows)
        {
            if (!spec.First || rows.MinBy(c => c.Id) is not { } first) return false;
            Values[spec.Field] = first.Id;
            Fallbacks.Add(spec.Field);
            return true;
        }

        private void Fail(string outcome, LookupSpec spec, string code, string en, string fa)
        {
            messages.Say(spec.Field, code, Levels.Error, en, fa);
            Failure ??= (outcome, spec.Field);
        }
    }

    /// <summary>One line (or a part of a split line) on its way to a classified row.</summary>
    private sealed class Line
    {
        private readonly Run _run;
        private readonly SourceRow _source;
        private readonly Piece _piece;
        private readonly List<Message> _messages = [];
        private readonly List<string> _written = [];   // the fields the file (or a rule) gives
        private readonly Cells _cells;
        private readonly Dictionary<string, object?> _values;
        private Dictionary<string, IReadOnlyList<ChildRow>>? _children;
        private string _key = "";
        private ExistingTarget? _existing;
        private Dictionary<string, object?>? _changes;

        public Line(Run run, SourceRow source, Piece piece)
        {
            (_run, _source, _piece) = (run, source, piece);
            _cells = new Cells(run.LookupSpecs, run.Lenient, run.Data, _messages, "", name => NameOf(run.Target, name));
            _values = _cells.Values;
        }

        private bool HasError => _messages.Any(m => m.Level == Levels.Error);

        public ClassifiedRow Classify()
        {
            ReadTexts();
            _cells.Resolve();
            foreach (var spec in _run.LookupSpecs.Where(l => l.Agree is not null))   // cells that must say the same as the row the lookup found
                if (_values.GetValueOrDefault(spec.Field) is int id
                    && _run.Data.Lookups?.GetValueOrDefault(spec.Field)?.FirstOrDefault(c => c.Id == id) is { } found)
                    _messages.AddRange(StagedImportConfirm.Disagreements(spec.Field, spec.Agree!, found, _piece.Values));
            ReadGroups();
            foreach (var rule in _run.WarnWhen) Warn(rule);
            Complete();

            var (outcome, field) = Decide();
            // a repeat is committed against the record the first row made
            var usesFirst = _run.InFile == StagedImportUse.Mode && outcome == Outcomes.DuplicateInFile;
            return new ClassifiedRow(_source.Sheet, _source.RowNumber, outcome, Text(_run.Profile["statuses"] as JsonObject, DefaultStatus, outcome, field),
                Text(_run.Profile["actions"] as JsonObject, DefaultAction, outcome, field),
                LevelOf(outcome), outcome is Outcomes.New or Outcomes.Update
                    || usesFirst, _key, _values, _changes, _existing?.Id, _messages, _piece.IsParent, _piece.ParentKey, _children,
                _cells.Creates.Count > 0 ? _cells.Creates : null, usesFirst);
        }

        /// <summary>The source text of each field: normalised, mapped through the legacy values, converted (or kept for its lookup).</summary>
        private void ReadTexts()
        {
            foreach (var (name, value) in _run.Data.Context ?? new Dictionary<string, object?>()) _values[name] = value;
            foreach (var (name, text) in _piece.Values)
                if (RecordFields.Of(_run.Target, name) is { } field)
                {
                    _written.Add(field.Name);
                    _cells.Take(field, Legacy(_run.Legacy, field.Name, _run.Normalized(field.Name, text)));
                }
                else if (_run.Transient.Contains(name) && !string.IsNullOrWhiteSpace(text)) _values[name] = _run.Normalized(name, text);

            // a lookup the profile names without a field of the target: its text is the cell of its source field
            foreach (var spec in _run.LookupSpecs.Where(l => l.Synthetic))
            {
                var from = spec.Source ?? spec.Field;
                var text = Legacy(_run.Legacy, spec.Field, _run.Normalized(from, _piece.Values.GetValueOrDefault(from)));
                if (text.Length > 0) _cells.LookupTexts[spec.Field] = text;
            }
        }

        /// <summary>The child rows of the repeated column blocks (E1-a): converted by the group's record type, their lookups resolved, the profile's derived
        /// fields worked out from them.</summary>
        private void ReadGroups()
        {
            if (_run.Groups.Count == 0) return;
            _children = new Dictionary<string, IReadOnlyList<ChildRow>>(StringComparer.Ordinal);
            foreach (var group in _run.Groups)
            {
                // a child of the line's own cells
                var blocks = group.Spec["cells"] is JsonObject ? StagedImportRelations.Cells(group.Spec, _piece.Values)
                    : _source.Groups?.GetValueOrDefault(group.Name) ?? [];
                _children[group.Name] = blocks.Select((block, i) => Child(group, block, i + 1, blocks.Count, _run.Data, _messages)).ToList();
            }
            if (HasError) return;
            foreach (var rule in _run.DeriveRules) Derive(_run.Target, rule, _values, _children, _written, _messages, _run.Data.UserName, _source.Sheet);
        }

        /// <summary>A row the profile warns about: a text of the row and, perhaps, the count of a group's blocks (MDR: issued, but no revision
        /// found).</summary>
        private void Warn(JsonObject rule)
        {
            var text = StagedImportParser.Normalize(_source.Values.GetValueOrDefault(Str(rule["field"]) ?? "") ?? "", null);
            if (On(rule["ignoreSpaces"])) text = text.Replace(" ", "", StringComparison.Ordinal);
            if (Str(rule["equals"]) is not { } equals || !string.Equals(text, equals, StringComparison.OrdinalIgnoreCase)) return;
            if (Str(rule["group"]) is { } group && WholeNumber(rule["count"]) is { } count && (_children?.GetValueOrDefault(group)?.Count ?? 0) != count)
                return;
            var message = rule["message"] as JsonObject;
            _messages.Say(null, "warn-when", Levels.Warning, Str(message?["en"]) ?? "Check this row.", Str(message?["fa"]) ?? "این ردیف را بررسی کنید.");
        }

        /// <summary>The defaults, the identity key, the required fields and the profile's own refusals.</summary>
        private void Complete()
        {
            foreach (var (name, value) in _run.Profile["defaults"] as JsonObject ?? []) Default(name, RecordFields.Of(_run.Target, name), value);
            foreach (var field in _run.Target.Fields.Where(f => f.Default is not null)) Default(field.Name, field, field.Default);

            _key = KeyOf(_run.Key, _values);
            // the record that already holds the key: a row with none is a new record and takes the profile's onCreate values (an existing row keeps its own)
            // before the required fields are asked; a row with one may leave a required field empty when the update keeps the record's own value
            // (keepWhenBlank, fill-blanks)
            var held = Held();
            if (held is null)
                foreach (var (name, value) in _run.Profile["onCreate"] as JsonObject ?? [])
                    Default(name, RecordFields.Of(_run.Target, name),
                        Str(value) is { } template && StagedImportTemplates.Expand(template, n => _values.GetValueOrDefault(n)) is { } expanded
                            ? JsonValue.Create(EntityJson.Show(expanded)) : value);
            foreach (var name in _run.Required)
                if (_cells.Empty(name) && !_cells.Creates.ContainsKey(name) && !Kept(name, held)
                    && !_messages.Any(m => m.Field == name && m.Level == Levels.Error)) _cells.Missing(name);

            // the profile's own refusals of a line, over the line and the record it would change
            if (!HasError && StagedImportRelations.Refused(_run.Profile["refuse"], ("values", _values), ("existing", held?.Values)) is { } refused)
                _messages.Add(new(null, "refused", Levels.Error, refused));
            if (_run.IdField is { } idField && _key.Length > 0) _values[idField] = _key;
        }

        private void Default(string name, RecordField? field, JsonNode? value)
        {
            if (field is not null && _cells.Empty(name)
                && RecordValues.Default(field, value, _run.Data.UserName) is var given and not EntityJson.NotConvertible) _values[name] = given;
        }

        private ExistingTarget? Held() => _key.Length == 0 ? null : _run.Data.Existing?.GetValueOrDefault(_key);

        private bool Kept(string name, ExistingTarget? held)
        {
            if (held is null) return false;
            var (mode, keepWhenBlank) = _run.Update;
            // a sheet that only sets some fields never asks for another one, also when the record has none; a skipped record is not written at all
            return mode is Modes.Confirm or Modes.Skip && !_written.Contains(name)
                || !Blank(held.Values.GetValueOrDefault(name)) && (mode == Modes.FillBlanks || mode == Modes.Update && keepWhenBlank.Contains(name));
        }

        // ---- what the commit does with the row

        /// <summary>The outcome, and the field its status text names: errors first, then the in-file repeat and the existing row (in the profile's
        /// order).</summary>
        private (string Outcome, string? Field) Decide()
        {
            if (!HasError) return ((_run.ExistingFirst ? AgainstExisting() ?? InFile() : InFile() ?? AgainstExisting()) ?? Outcomes.New, null);
            var byField = _run.InvalidFirst && _messages.Any(m => m.Level == Levels.Error && m.Code is "invalid" or "required");
            return _cells.Failure is { } failure && !byField ? failure : (Outcomes.Invalid, null);
        }

        private string InFileLevel => _run.InFile == "error" ? Levels.Error : Levels.Warning;

        private string LevelOf(string outcome) => outcome switch
        {
            Outcomes.Invalid or Outcomes.Unresolved or Outcomes.Ambiguous or Outcomes.Contradiction => Levels.Error,
            Outcomes.DuplicateInFile => InFileLevel,
            Outcomes.DuplicateExisting or Outcomes.Conflict or Outcomes.AlreadyAssigned => Levels.Warning,
            _ => _messages.Any(m => m.Level == Levels.Warning) ? Levels.Warning : Levels.Valid,
        };

        private string? InFile()
        {
            if (_key.Length == 0) return null;
            var line = new ChildRow(_values, _cells.Creates);
            if (!_run.Seen.TryGetValue(_key, out var first))
            {
                _run.Seen[_key] = (_source.RowNumber, line, _children);
                return null;
            }
            // the line that is written takes the child a later line of the same key names
            foreach (var name in _run.Groups.Where(g => g.FromRepeat).Select(g => g.Name))
                if (_children?[name] is { Count: > 0 } children && first.Groups?[name] is { Count: 0 }) first.Groups[name] = children;
            var row = first.Row.ToString(CultureInfo.InvariantCulture);
            if (_run.ConflictOn.Any(f => Conflicts(f, first.Line, first.Groups, line, _children)))
            {
                _messages.Say(null, "contradiction", Levels.Error, $"Row {row} of the file has the same key with other data.",
                    $"ردیف {row} فایل همین کلید را با داده‌ی دیگری دارد.");
                return Outcomes.Contradiction;
            }
            _messages.Say(null, "duplicate-in-file", InFileLevel, $"This row repeats row {row} of the file.", $"این ردیف تکرار ردیف {row} فایل است.");
            return Outcomes.DuplicateInFile;
        }

        private string? AgainstExisting()
        {
            _existing = (_run.Matches.Any ? _run.Matches.Find(_values) : null) ?? Held();
            if (_existing is not { Values: var old }) return null;
            if (_run.SkipWhen is { Count: > 0 } skip
                && skip.All(w => string.Equals(EntityJson.Show(old.GetValueOrDefault(w.Key)), w.Value?.ToString(), StringComparison.OrdinalIgnoreCase)))
            {
                _messages.Say(null, "skipped", Levels.Warning, "The existing record is left as it is.", "رکورد موجود بدون تغییر می‌ماند.");
                return Outcomes.Existing;
            }
            switch (_run.Update.Mode)
            {
                case Modes.Skip:
                    if (Different(old).Count == 0) return Outcomes.Existing;
                    _messages.Say(null, "conflict", Levels.Warning, "The record already exists with other data.",
                        "این رکورد از قبل با داده‌ی دیگری وجود دارد.");
                    return Outcomes.Conflict;
                case Modes.Confirm:
                    var changes = Different(old);
                    if (changes.Count == 0) return Outcomes.NoChange;
                    _changes = changes;
                    if (StagedImportConfirm.Fills(changes.Keys, old)) return Outcomes.Update;   // nothing is overwritten
                    _messages.Say(null, "already-assigned", Levels.Warning, "The record already has another value; set replace to change it.",
                        "این رکورد مقدار دیگری دارد؛ برای تغییر، جایگزینی را بزنید.");
                    return Outcomes.AlreadyAssigned;
                case Modes.Use:   // nothing of the record changes: the row is committed against it (its postings and links run)
                    return Outcomes.Update;
                case Modes.Update or Modes.FillBlanks:
                    // a field whose row the commit creates is set by the commit
                    var updated = _written.Distinct().Where(f => f != _run.IdField && !_cells.Creates.ContainsKey(f) && Updates(f, old.GetValueOrDefault(f)))
                        .ToDictionary(f => f, f => Blank(_values.GetValueOrDefault(f)) ? null : _values.GetValueOrDefault(f), StringComparer.Ordinal);
                    // a group that replaces its child rows (E1-a), or keeps its own key (MDR), is always written
                    if (updated.Count == 0 && _cells.Creates.Count == 0 && !_run.Groups.Any(g => g.Replace || g.Keyed)) return Outcomes.NoChange;
                    _changes = updated;
                    return Outcomes.Update;
                default:
                    _messages.Say(null, "duplicate-existing", Levels.Warning, "A record with this key already exists.",
                        "رکوردی با همین کلید از قبل وجود دارد.");
                    return Outcomes.DuplicateExisting;
            }
        }

        /// <summary>The compared fields (<c>conflictOn</c>, else the ones the file gives) the record holds another value of, with the new values.</summary>
        private Dictionary<string, object?> Different(IReadOnlyDictionary<string, object?> old)
            => (_run.ConflictOn.Count > 0 ? _run.ConflictOn : _written).Distinct().Where(f => !Same(old.GetValueOrDefault(f), _values.GetValueOrDefault(f)))
                .ToDictionary(f => f, f => _values.GetValueOrDefault(f), StringComparer.Ordinal);

        /// <summary>Whether an update writes the field over the record's value <paramref name="before"/>.</summary>
        private bool Updates(string field, object? before)
        {
            var (mode, keepWhenBlank) = _run.Update;
            var after = _values.GetValueOrDefault(field);
            if (mode == Modes.FillBlanks) return Blank(before) && !Blank(after);
            // the first row of `else: first` is not what the file said: a kept field keeps the record's own value
            if (keepWhenBlank.Contains(field) && (Blank(after) || _cells.Fallbacks.Contains(field) && !Blank(before))) return false;
            return !Same(before, after);
        }
    }

    /// <summary>One child row: its texts converted by the group's record type, its lookups resolved, its required fields (but the link to the parent) checked;
    /// its messages join the row's.</summary>
    private static ChildRow Child(GroupSpec group, IReadOnlyDictionary<string, string> values, int number, int total, Data data, List<Message> messages)
    {
        static Dictionary<string, object?> Bag(IReadOnlyDictionary<string, string> texts)
            => texts.ToDictionary(x => x.Key, x => (object?)x.Value, StringComparer.Ordinal);
        if (group.Type is not { } type)
        {
            // a group without a record type: the block stays a bag of texts, worked out by the group's own rules; the last block says so (the links read it)
            var bag = Bag(values);
            foreach (var rule in group.Derive) ChildDerive(rule, bag);
            bag["$last"] = number == total;
            return new ChildRow(bag, new Dictionary<string, string>());
        }
        if (group.Spec["cells"] is JsonObject && group.Derive.Count > 0)   // the texts of a child of the line's cells are worked out before they are converted
        {
            var texts = Bag(values);
            foreach (var rule in group.Derive) ChildDerive(rule, texts);
            values = texts.ToDictionary(x => x.Key, x => EntityJson.Show(x.Value), StringComparer.Ordinal);
        }
        var before = messages.Count(m => m.Level == Levels.Error);
        var cells = new Cells(group.Lookups, group.Lenient, data, messages, group.Name + ".", field => NameOf(type, field, group.Name, number));
        foreach (var (name, text) in values)
            if (RecordFields.Of(type, name) is { } field) cells.Take(field, text ?? "");
        cells.Resolve();
        foreach (var name in type.Fields.Where(f => f.Required && f.Numbering is null && f.Name != group.Link).Select(f => f.Name))
            if (cells.Empty(name) && !cells.Creates.ContainsKey(name) && (group.Spec["onCreate"] as JsonObject)?.ContainsKey(name) != true) cells.Missing(name);
        if (messages.Count(m => m.Level == Levels.Error) == before   // the group's own refusals of a child, over its values and its texts
            && StagedImportRelations.Refused(group.Spec["refuse"], ("values", cells.Values), ("cells", Bag(values))) is { } refused)
            messages.Add(new(group.Name, "refused", Levels.Error, refused));
        return new ChildRow(cells.Values, cells.Creates);
    }
}
