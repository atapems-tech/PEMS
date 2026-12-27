namespace PEMS.Web.Definitions;

/// <summary>The cells of a row with the names the messages give them.</summary>
public static partial class StagedImportClassifier
{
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
}
