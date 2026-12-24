using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Imports;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1305 (E2-A, IA3): the pure plan of <c>record.import.commit</c>: which staged rows it writes, in which order and units, and what a refusal undoes (parity 16, 18-22).
/// The handler follows the plan step by step in one transaction (<see cref="Steps"/>): begin, the writes (in <c>group</c> mode each group after a savepoint), the commit step,
/// the batch update, commit.
/// </summary>
public static class StagedImportCommit
{
    public const string Rows = "rows", AllOrNothing = "all-or-nothing", Group = "group";
    public static readonly IReadOnlyCollection<string> Modes = [Rows, AllOrNothing, Group];
    public const string Include = "Include", Rejected = "Rejected", InReview = "InReview";

    public static class Steps
    {
        public const string Begin = "begin", Unit = "unit", Create = "create", Update = "update", Hook = "hook", Batch = "batch", Commit = "commit";
    }

    /// <summary>The <c>commit</c> object of the profile, and its <c>hooks.commit</c> step.</summary>
    public sealed record Options(string Mode = Rows, string? GroupBy = null, string? ParentKey = null, bool Partial = false, bool Auto = false, int Flush = 0, string? Hook = null)
    {
        public static Options From(JsonObject? p)
        {
            var c = p?["commit"] as JsonObject;
            return new Options(EntityJson.Str(c?["mode"]) ?? Rows, EntityJson.Str(c?["groupBy"]), EntityJson.Str(c?["parentKey"]), On(c?["partial"]), On(c?["auto"]),
                WholeNumber(c?["flush"]) ?? 0, EntityJson.Str((p?["hooks"] as JsonObject)?["commit"]));
        }
    }

    /// <summary>
    /// A staged row as the plan sees it. <paramref name="Outcome"/> is the classifier's (from <c>resolvedJson</c>); a row staged before v2 has none, and its classification
    /// <c>Valid</c> reads as <c>New</c> (the AVL commit of today).
    /// </summary>
    public sealed record StagedRow(int Id, int RowNumber, string? Decision, string? Level, string Outcome, bool ReplaceExisting = false, int? TargetRecordId = null, string? GroupKey = null,
        string? ParentKey = null, bool IsSplitParent = false, string? SplitKey = null, string? Status = null)
    {
        public static StagedRow FromStaged(IReadOnlyDictionary<string, object?> r)
        {
            static int? Int(object? v) => v is null ? null : Convert.ToInt32(v, CultureInfo.InvariantCulture);
            var resolved = r.GetValueOrDefault("resolvedJson") is string json && JsonNode.Parse(json) is JsonObject o ? o : null;
            var classification = r.GetValueOrDefault("classification") as string;
            var outcome = On(resolved?[StagedImportUse.Mode]) ? StagedImportClassifier.Outcomes.New   // planned as a new row; the commit uses the record of its key when there is one
                : EntityJson.Str(resolved?["outcome"])
                ?? (string.Equals(classification, "Valid", StringComparison.Ordinal) ? StagedImportClassifier.Outcomes.New : classification ?? StagedImportClassifier.Outcomes.Invalid);
            return new StagedRow(Int(r.GetValueOrDefault("id")) ?? 0, Int(r.GetValueOrDefault("rowNumber")) ?? 0, r.GetValueOrDefault("decision") as string, r.GetValueOrDefault("level") as string, outcome,
                r.GetValueOrDefault("replaceExisting") is true, Int(r.GetValueOrDefault("targetRecordId")), r.GetValueOrDefault("groupKey") as string, EntityJson.Str(resolved?["parentKey"]),
                On(resolved?["splitParent"]), EntityJson.Str(resolved?["splitKey"]), r.GetValueOrDefault("rowStatus") as string ?? classification);
        }

        /// <summary>SCRUM-1250 (E1-b): the lookup texts the commit creates a row for (<c>creates</c> of the staged row's <c>resolvedJson</c>, field to text), or null when there are none.</summary>
        public static IReadOnlyDictionary<string, string>? CreatesOf(string? resolvedJson)
            => resolvedJson is not null && JsonNode.Parse(resolvedJson) is JsonObject o && o["creates"] is JsonObject c && c.Count > 0
                ? c.ToDictionary(x => x.Key, x => EntityJson.Str(x.Value) ?? "", StringComparer.Ordinal) : null;

        /// <summary>The changes an update writes, from the staged row's <c>resolvedJson</c> (field to new value, null clears).</summary>
        public static JsonObject ChangesOf(string? resolvedJson)
            => resolvedJson is not null && JsonNode.Parse(resolvedJson) is JsonObject o && o["changes"] is JsonObject c ? (JsonObject)c.DeepClone() : [];
    }

    /// <summary>The rows a partial commit or a reject takes: posted <c>rows</c> (ids separated by commas) or <c>status</c> (a row status text).</summary>
    public sealed record Selection(IReadOnlyCollection<int> Ids, string? Status)
    {
        public static Selection? From(IReadOnlyDictionary<string, string?> values)
        {
            var ids = (values.GetValueOrDefault("rows") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(part => int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0).Where(number => number > 0).Distinct().ToList();
            var status = values.GetValueOrDefault("status") is { Length: > 0 } st ? st.Trim() : null;
            return ids.Count == 0 && status is null ? null : new Selection(ids, ids.Count > 0 ? null : status);
        }
    }

    /// <summary>One step of the plan: its kind, the staged row it writes, the unit (group) it opens, and the staged parent row whose new id a child takes (null: the existing parent by code).</summary>
    public sealed record Step(string Kind, int? RowId = null, string? Unit = null, int? ParentRowId = null);

    /// <summary>The plan: its steps, whether a refused row undoes everything (all-or-nothing), or why nothing may be committed.</summary>
    public sealed record Planned(IReadOnlyList<Step> Steps, bool UndoAllOnRefusal, TranslatableText? Refusal);

    /// <summary>A row the commit may write: no error, and new, an update, or a different existing value the reviewer chose to replace (EFLA).</summary>
    public static bool Committable(StagedRow r)
        => r.Level != StagedImportClassifier.Levels.Error
           && (r.Outcome is StagedImportClassifier.Outcomes.New or StagedImportClassifier.Outcomes.Update || (r.Outcome == StagedImportClassifier.Outcomes.AlreadyAssigned && r.ReplaceExisting));

    /// <summary>
    /// The plan of a commit over the batch's rows that are not committed yet:
    /// <list type="bullet">
    /// <item>a partial commit takes the chosen rows (by id or status) and refuses an error row among them (MRS: invalid rows are rejected, never committed);</item>
    /// <item>else the included committable rows; an included error row refuses the commit (EFLA), and so does any error row in <c>all-or-nothing</c> mode (organization);</item>
    /// <item>split parents come before the other rows, then source order; a child names its parent's staged row when that is written too, else it falls back to the existing parent (FL);</item>
    /// <item><c>group</c> mode opens a unit per group key, in first-seen order (strategy assignments).</item>
    /// </list>
    /// </summary>
    public static Planned Plan(IReadOnlyList<StagedRow> rows, Options options, Selection? selection)
    {
        var live = rows.Where(r => r.Decision != Rejected).ToList();
        List<StagedRow> chosen;
        if (options.Partial)
        {
            if (selection is null) return new([], false, Msg("Choose the rows to commit.", "ردیف‌هایی را که ثبت نهایی می‌شوند انتخاب کنید."));
            var picked = live.Where(r => selection.Ids.Contains(r.Id) || (selection.Status is { } s && r.Status == s)).ToList();
            if (picked.Any(r => r.Level == StagedImportClassifier.Levels.Error))
                return new([], false, Msg("Invalid rows cannot be committed; they can only be rejected.", "ردیف‌های Invalid قابل Commit نیستند - فقط قابل Reject هستند."));
            chosen = picked.Where(Committable).ToList();
        }
        else
        {
            if (options.Mode == AllOrNothing && live.Any(r => r.Level == StagedImportClassifier.Levels.Error))
                return new([], true, Msg("The file has rows with errors, so nothing was committed. Fix the file and stage it again.", "فایل ردیف‌های دارای خطا دارد، پس چیزی ثبت نشد. فایل را اصلاح و دوباره بارگذاری کنید."));
            if (live.Any(r => r.Decision == Include && r.Level == StagedImportClassifier.Levels.Error))
                return new([], false, Msg("An included row has errors. Exclude it, or fix the file and stage it again.", "یک ردیف انتخاب‌شده خطا دارد. آن را کنار بگذارید یا فایل را اصلاح و دوباره بارگذاری کنید."));
            chosen = live.Where(r => r.Decision == Include && Committable(r)).ToList();
        }

        var ordered = chosen.OrderBy(r => r.IsSplitParent ? 0 : 1).ThenBy(r => r.RowNumber).ThenBy(r => r.Id).ToList();
        var parents = ordered.Where(r => r.IsSplitParent && r.SplitKey is not null).GroupBy(r => r.SplitKey!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);
        Step Write(StagedRow r) => new(r.Outcome == StagedImportClassifier.Outcomes.New ? Steps.Create : Steps.Update, r.Id, null,
            r.ParentKey is { } pk && parents.TryGetValue(pk, out var parentId) ? parentId : null);

        var steps = new List<Step> { new(Steps.Begin) };
        if (options.Mode == Group)
        {
            var n = 0;
            foreach (var unit in ordered.GroupBy(r => r.GroupKey ?? ""))
            {
                steps.Add(new(Steps.Unit, null, (++n).ToString(CultureInfo.InvariantCulture)));
                steps.AddRange(unit.Select(Write));
            }
        }
        else steps.AddRange(ordered.Select(Write));
        if (options.Hook is not null) steps.Add(new(Steps.Hook));
        steps.Add(new(Steps.Batch));
        steps.Add(new(Steps.Commit));
        return new(steps, options.Mode == AllOrNothing, null);
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, E1-a): what the stage keeps of a classified row's values for the commit: the shown values, and under <see cref="StagedImportGroups.Marker"/> the child rows of its groups
    /// (their shown values, and <c>$creates</c>, the lookup texts the commit creates a row for).
    /// </summary>
    public static Dictionary<string, object?> PayloadOf(StagedImportClassifier.ClassifiedRow row)
    {
        var payload = row.Values.ToDictionary(x => x.Key, x => RecordValues.Shown(x.Value), StringComparer.Ordinal);
        if (row.Groups is { Count: > 0 } groups)
            payload[StagedImportGroups.Marker] = groups.ToDictionary(g => g.Key, g => g.Value.Select(c =>
            {
                var child = c.Values.ToDictionary(x => x.Key, x => RecordValues.Shown(x.Value), StringComparer.Ordinal);
                if (c.Creates.Count > 0) child["$creates"] = c.Creates;
                return child;
            }).ToList(), StringComparer.Ordinal);
        return payload;
    }

    /// <summary>What the stage keeps of a classified row for the commit and the review: the outcome, the changes of an update, the split parent and key, and the messages (fa and en).</summary>
    public static string ResolvedJson(StagedImportClassifier.ClassifiedRow row, string? splitField)
    {
        var o = new JsonObject { ["outcome"] = row.Outcome };
        if (row.Changes is { Count: > 0 } changes)
            o["changes"] = new JsonObject(changes.Select(c => KeyValuePair.Create(c.Key, RecordValues.Shown(c.Value) is { } v ? JsonValue.Create(EntityJson.Show(v)) : (JsonNode?)null)));
        if (row.ParentKey is not null) o["parentKey"] = row.ParentKey;
        if (row.Use) o[StagedImportUse.Mode] = true;   // SCRUM-1250 (ERP round 1): a repeat that is committed against the record the first line made (or makes it when that line was not committed)
        if (row.Creates is { Count: > 0 } creates) o["creates"] = new JsonObject(creates.Select(c => KeyValuePair.Create(c.Key, (JsonNode?)JsonValue.Create(c.Value))));   // SCRUM-1250 (E1-b)
        if (row.IsSplitParent)
        {
            o["splitParent"] = true;
            if (splitField is not null && row.Values.GetValueOrDefault(splitField) is { } key) o["splitKey"] = EntityJson.Show(RecordValues.Shown(key));
        }
        if (row.Messages.Count > 0)
            o["messages"] = new JsonArray(row.Messages.Select(m => (JsonNode)new JsonObject
            {
                ["field"] = m.Field, ["code"] = m.Code, ["level"] = m.Level,
                ["en"] = m.Text.Resolve(CultureInfo.GetCultureInfo("en")), ["fa"] = m.Text.Resolve(CultureInfo.GetCultureInfo("fa")),
            }).ToArray());
        return o.ToJsonString();
    }

    /// <summary>The batch counters of the stage: included, error, repeated or already there, conflicting, unresolved.</summary>
    public sealed record Counts(int Valid, int Invalid, int Duplicate, int Conflict, int Unresolved)
    {
        public static Counts Of(IReadOnlyList<StagedImportClassifier.ClassifiedRow> rows)
        {
            bool Error(StagedImportClassifier.ClassifiedRow r) => r.Level == StagedImportClassifier.Levels.Error;
            return new Counts(
                rows.Count(r => r.Include),
                rows.Count(Error),
                rows.Count(r => !Error(r) && r.Outcome is StagedImportClassifier.Outcomes.DuplicateInFile or StagedImportClassifier.Outcomes.DuplicateExisting
                    or StagedImportClassifier.Outcomes.Existing or StagedImportClassifier.Outcomes.NoChange),
                rows.Count(r => r.Outcome is StagedImportClassifier.Outcomes.Conflict or StagedImportClassifier.Outcomes.AlreadyAssigned),
                rows.Count(r => r.Outcome is StagedImportClassifier.Outcomes.Unresolved or StagedImportClassifier.Outcomes.Ambiguous));
        }
    }

    /// <summary>What a commit did: rows created and updated, rows skipped (already in the target, or gone) and refused (compute or rules), the reasons, or a refusal with the step's row errors.</summary>
    public sealed record Result(int Created, int Updated, int SkippedRows, int RefusedRows, IReadOnlyList<TranslatableText> Reasons, TranslatableText? Refusal, IReadOnlyList<ImportStepError> StepErrors)
    {
        public int Committed => Created + Updated;
        public int Skipped => SkippedRows + RefusedRows;

        public static Result Refused(TranslatableText refusal, IReadOnlyList<ImportStepError>? errors = null) => new(0, 0, 0, 0, [], refusal, errors ?? []);
    }

    /// <summary>A refusal of one staged row, with its row number.</summary>
    public static TranslatableText RowReason(IReadOnlyDictionary<string, object?> stagedRow, TranslatableText reason)
    {
        var n = Convert.ToString(stagedRow.GetValueOrDefault("sourceRowNumber") ?? stagedRow.GetValueOrDefault("rowNumber"), CultureInfo.InvariantCulture);
        return Msg($"Row {n}: " + reason.Resolve(CultureInfo.GetCultureInfo("en")), $"ردیف {n}: " + reason.Resolve(CultureInfo.GetCultureInfo("fa")));
    }

    /// <summary>
    /// The answer of a direct import (<c>commit.auto</c>, Import Center), word for word as before: "N added, N duplicates skipped, N invalid skipped", then the first 10 reasons.
    /// </summary>
    public static TranslatableText DirectMessage(IReadOnlyList<StagedImportClassifier.ClassifiedRow> staged, Counts counts, Result result)
    {
        var added = result.Committed;
        var duplicates = counts.Duplicate + result.SkippedRows;
        var invalid = counts.Invalid + result.RefusedRows;
        string Reasons(CultureInfo c)
        {
            var reasons = staged.Where(r => r.Level == StagedImportClassifier.Levels.Error).Select(r => (c.TwoLetterISOLanguageName == "fa" ? "ردیف " : "Row ") + r.SourceRowNumber.ToString(CultureInfo.InvariantCulture) + ": " + r.ErrorText(c))
                .Concat(result.Reasons.Select(t => t.Resolve(c))).Take(10).ToList();
            return reasons.Count > 0 ? " | " + string.Join(" ; ", reasons) : "";
        }
        return Msg($"Import finished: {added} added, {duplicates} duplicates skipped, {invalid} invalid skipped." + Reasons(CultureInfo.GetCultureInfo("en")),
            $"ایمپورت تمام شد: {added} اضافه شد، {duplicates} تکراری رد شد، {invalid} نامعتبر رد شد." + Reasons(CultureInfo.GetCultureInfo("fa")));
    }

    /// <summary>
    /// What one unit of a commit wrote: all of it in <c>rows</c> and <c>all-or-nothing</c> mode, one group in <c>group</c> mode (undone with its savepoint when a row of it is refused).
    /// </summary>
    internal sealed class Unit(string? savepoint)
    {
        public string? Savepoint { get; } = savepoint;
        public int Rows, Created, Updated, Skipped, Refused;
        public bool Failed;
        public TranslatableText? Reason;
        public List<TranslatableText> Reasons { get; } = [];
        public List<IReadOnlyDictionary<string, object?>> Written { get; } = [];
        public List<ImportStepRow> Committed { get; } = [];
        public List<string> Keys { get; } = [];
        /// <summary>SCRUM-1111: the written records with a field that names another line of the file, set when every line is written.</summary>
        public List<(int Id, string Field, string Text)> Lines { get; } = [];
        /// <summary>SCRUM-1350: the rows of a group that are posted together to the action of the profile when the group ends.</summary>
        public List<StagedImportRuns.Waiting> Waiting { get; } = [];
        /// <summary>The staged rows that are written, each with the id of the record it wrote or was committed against.</summary>
        public Dictionary<int, int> Ids { get; } = [];

        /// <summary>Takes a finished group into this (the total): its writes when it succeeded, else all its rows as refused and its keys back out of the live keys.</summary>
        public void Close(Unit group, HashSet<string> liveKeys)
        {
            if (ReferenceEquals(group, this)) return;
            if (group.Failed)
            {
                Refused += group.Rows;
                if (group.Reason is not null) Reasons.Add(group.Reason);
                foreach (var k in group.Keys) liveKeys.Remove(k);
                return;
            }
            Created += group.Created;
            Updated += group.Updated;
            Skipped += group.Skipped;
            Refused += group.Refused;
            Reasons.AddRange(group.Reasons);
            Written.AddRange(group.Written);
            Committed.AddRange(group.Committed);
            Lines.AddRange(group.Lines);
            foreach (var (staged, target) in group.Ids) Ids[staged] = target;
        }
    }
}
