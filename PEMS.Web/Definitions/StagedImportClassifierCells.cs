using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The cells of a row with the names the messages give them.</summary>
public static partial class StagedImportClassifier
{
    /// <summary>The texts of one row as values of <paramref name="type"/>, for an import without a review. A field of <paramref name="lists"/> takes the one
    /// active row its text names; the messages say what did not fit.</summary>
    public static (Dictionary<string, object?> Values, IReadOnlyList<Message> Problems) ValuesOf(RecordModel type, IReadOnlyDictionary<string, string> texts,
        IReadOnlyDictionary<string, IReadOnlyList<LookupCandidate>> lists, string? userName)
    {
        var messages = new List<Message>();
        var lookups = texts.Keys.Where(lists.ContainsKey).Select(name => new LookupSpec(name, [AnyName], false, null)).ToList();
        var cells = new Cells(lookups, new HashSet<string>(), new Data(Lookups: lists, UserName: userName), messages, "", name => NameOf(type, name));
        foreach (var (name, text) in texts) if (RecordFields.Of(type, name) is { } field) cells.Take(field, text);
        cells.Resolve();
        return (cells.Values, messages);
    }

    /// <summary>The texts of one row or child as values of its model.</summary>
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
                    messages.Say(shown.Path, "invalid", Levels.Warning, EngineText("stagedImport.invalidValueFieldLeftEmpty", Msg(shown.En, shown.Fa), text));
                else messages.Say(shown.Path, "invalid", Levels.Error, EngineText("stagedImport.invalidValue", Msg(shown.En, shown.Fa), text));
            }
        }

        public void Missing(string name)
            => messages.Say(label(name).Path, "required", Levels.Error, EngineText("stagedImport.required", Msg(label(name).En, label(name).Fa)));

        /// <summary>The lookups by text, in declaration order (a lookup within a parent comes after it).</summary>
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
                    if (spec.WarnBlank) messages.Say(spec.Field, "blank", Levels.Warning, EngineText("stagedImport.notGiven", Msg(shown.En, shown.Fa)));
                    TakeFirst(spec, rows);
                    return;
                }
                text = blank;
                messages.Say(spec.Field, "blank", Levels.Warning, EngineText("stagedImport.emptyUsed", Msg(shown.En, shown.Fa), blank));
            }
            var hits = Hits(spec, rows, text);
            if (hits is null) return;
            if (hits.Count == 1) Values[spec.Field] = hits[0].Id;
            else if (hits.Count > 1)
                Fail(Outcomes.Ambiguous, spec, "ambiguous",
                    EngineText("stagedImport.moreThanOneRow", Msg(shown.En, shown.Fa), text));
            else if (TakeFirst(spec, rows) || spec.Ignore) return;   // missing: ignore, the field stays empty without a word (the old matchers answered null)
            else if (spec.Create) Creates[spec.Field] = MultiSpace.Replace(text.Trim(), " ");
            else if (spec.Soft)
                messages.Say(spec.Field, "not-found", Levels.Warning, EngineText("stagedImport.notFoundFieldLeftEmpty", Msg(shown.En, shown.Fa), text));
            else Fail(Outcomes.Unresolved, spec, "not-found", EngineText("stagedImport.valueNotFound", Msg(shown.En, shown.Fa), text));
        }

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

        private void Fail(string outcome, LookupSpec spec, string code, TranslatableText text)
        {
            messages.Say(spec.Field, code, Levels.Error, text);
            Failure ??= (outcome, spec.Field);
        }
    }
}
