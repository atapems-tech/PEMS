using System.Text.Json.Nodes;
using PEMS.Application.Imports;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// what the commit would find about the one child of a line, already told by the stage. For a group with "existing" (StagedImportRelations):
//   - a saved child with other match fields, and a rule of "uniqueRows" that a saved row or another line of the file breaks, make the line an error with the
//   group's own text;
//   - a line whose record does not change but whose child is new or changes is written (without this it is skipped as unchanged);
//   - "tally": true on one group keeps in the staged row (group-key) what happens to the child, new, changed or same, so a page can count them
//   (record-aggregate over the rows of the batch).
// The commit asks everything again: between the two the data may have changed.
public static class StagedImportChildren
{
    public const string New = "new", Changed = "changed", Same = "same", Tally = "tally";
    private const int ChunkSize = 1000;

    /// <summary>The saved rows a group is compared with: the children by the id of their record, and per unique rule the rows that hold its where.</summary>
    public sealed record Saved(RecordType Type, IReadOnlyDictionary<int, IReadOnlyList<IReadOnlyDictionary<string, object?>>> ByRecord,
        IReadOnlyList<IReadOnlyList<IReadOnlyDictionary<string, object?>>> ByRule);

    /// <summary>What the stage learns: the errors of the lines (by 1-based position) and the effect on the child per position (0-based) and group.</summary>
    public sealed record Result(IReadOnlyList<ImportStepError> Errors, IReadOnlyDictionary<(int Row, string Group), string> Effects);

    private static IEnumerable<(string Name, JsonObject Spec)> Groups(JsonObject profile)
        => (profile["groups"] as JsonObject ?? []).Where(g => g.Value is JsonObject o && o["recordType"] is not null && o["existing"] is JsonObject)
            .Select(g => (g.Key, (JsonObject)g.Value!));

    private static IReadOnlyList<JsonObject> Rules(JsonObject group) => Objects(group["uniqueRows"]).ToList();

    /// <summary>The group whose effect the staged row keeps, or null.</summary>
    public static string? TallyOf(JsonObject profile) => Groups(profile).Where(g => On(g.Spec[Tally])).Select(g => g.Name).FirstOrDefault();

    /// <summary>The check of <c>tally</c>: true or false, on one group with <c>existing</c>, and not beside a commit by groups, which has the same
    /// column.</summary>
    public static string? Problem(JsonObject profile, JsonObject group)
        => group[Tally] is not { } node ? null
            : !IsYesNo(node) || group["existing"] is null || (profile["commit"] as JsonObject)?["groupBy"] is not null
              || (profile["groups"] as JsonObject ?? []).Count(g => On((g.Value as JsonObject)?[Tally])) > 1
                ? "tally is true or false, on one group with existing, in a profile whose commit has no groupBy." : null;

    private static string Key(object? value) => EntityJson.Show(RecordValues.Shown(value)).Trim().ToUpperInvariant();

    /// <summary>The fields of a child as the commit writes them: the cells that only feed a rule are not its fields.</summary>
    private static Dictionary<string, object?> Written(RecordType type, StagedImportClassifier.ChildRow child)
        => child.Values.Where(v => type.Field(v.Key) is not null).ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);

    /// <summary>Whether a new or changed child is a row the unique rule is about; null when the where cannot be told from the values alone (the commit then
    /// asks).</summary>
    private static bool? Under(JsonObject? where, IReadOnlyDictionary<string, object?> child)
    {
        foreach (var (name, wanted) in where ?? [])
        {
            if (wanted is not JsonValue) return null;
            // a field the file does not write (the active flag) has its value of a new row
            if (child.TryGetValue(name, out var value) && Key(value) != wanted.ToString().Trim().ToUpperInvariant()) return false;
        }
        return true;
    }

    /// <summary>The errors and effects of the lines. Pure.</summary>
    public static Result Compare(JsonObject profile, IReadOnlyList<StagedImportClassifier.ClassifiedRow> rows, IReadOnlyDictionary<string, Saved> saved)
    {
        var errors = new List<ImportStepError>();
        var effects = new Dictionary<(int, string), string>();
        foreach (var (name, spec) in Groups(profile))
        {
            if (!saved.TryGetValue(name, out var known)) continue;
            var existing = (JsonObject)spec["existing"]!;
            var rules = Rules(spec);
            var inFile = rules.Select(_ => new HashSet<string>(StringComparer.Ordinal)).ToList();
            var lines = rows.Select((row, at) => (Row: row, At: at)).Where(x => x.Row.Include || x.Row.Outcome == StagedImportClassifier.Outcomes.NoChange)
                .SelectMany(x => (x.Row.Groups?.GetValueOrDefault(name) ?? []).Select(child => (x.Row, x.At, Values: Written(known.Type, child))));
            foreach (var (row, at, values) in lines)
            {
                void Refuse(JsonNode? message, string en, string fa)
                    => errors.Add(new ImportStepError(at + 1, row.SourceRowNumber, name, Str((message as JsonObject)?["en"])
                        ?? en, Str((message as JsonObject)?["fa"]) ?? fa));
                var held = row.TargetRecordId is { } id ? known.ByRecord.GetValueOrDefault(id) ?? [] : [];
                var changes = held.Count == 1 ? StagedImportRelations.ChildChanges(existing, held[0], values) : null;
                if (held.Count > 0 && changes is null)
                {
                    Refuse(existing["message"], "The record already has another row.", "این رکورد ردیف دیگری دارد.");
                    continue;
                }
                var effect = effects[(at, name)] = changes is null ? New : changes.Count > 0 ? Changed : Same;
                if (effect == Same) continue;
                for (var r = 0; r < rules.Count; r++)
                    if (Repeats(rules[r], values, held.FirstOrDefault(), known.Type, known.ByRule[r], inFile[r]))
                        Refuse(rules[r]["message"], "Another row already has these values.", "ردیف دیگری همین مقادیر را دارد.");
            }
        }
        return new Result(errors, effects);
    }

    /// <summary>Whether a rule of <c>uniqueRows</c> finds the values of a child in an earlier line of the file, or in a saved row other than its own
    /// (<paramref name="own"/>).</summary>
    private static bool Repeats(JsonObject rule, IReadOnlyDictionary<string, object?> values, IReadOnlyDictionary<string, object?>? own, RecordType type,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> saved, HashSet<string> inFile)
    {
        var fields = EntityJson.Names(rule["fields"]);
        if (fields.Any(f => !values.ContainsKey(f) || Key(values[f]).Length == 0) || Under(rule["where"] as JsonObject, values) != true) return false;
        var id = RecordSql.SystemName(type, "id");
        var ownKey = own is null ? null : Key(own.GetValueOrDefault(id));
        return !inFile.Add(string.Join("\u001f", fields.Select(f => Key(values[f]))))
            || saved.Any(o => Key(o.GetValueOrDefault(id)) != ownKey && fields.All(f => Key(o.GetValueOrDefault(f)) == Key(values[f])));
    }

    /// <summary>The line as it is committed: one that is skipped as unchanged is written when the child of it is new or changes.</summary>
    public static StagedImportClassifier.ClassifiedRow Written(StagedImportClassifier.ClassifiedRow row, int index, Result result, JsonObject profile)
        => row.Outcome != StagedImportClassifier.Outcomes.NoChange || !result.Effects.Any(e => e.Key.Row == index && e.Value != Same) ? row
            : row with
            {
                Outcome = StagedImportClassifier.Outcomes.Update,
                Status = Str((profile["statuses"] as JsonObject)?["update"]) ?? StagedImportClassifier.Outcomes.Update,
                Action = Str((profile["actions"] as JsonObject)?["update"]) ?? "Update",
                Level = row.Messages.Any(m => m.Level == StagedImportClassifier.Levels.Warning) ? StagedImportClassifier.Levels.Warning
                    : StagedImportClassifier.Levels.Valid,
                Include = true,
            };

    /// <summary>Reads what the lines are compared with, then compares them; null when no group of the profile has an <c>existing</c> child.</summary>
    internal static async Task<Result?> ReadAsync(IServiceProvider services, PEMSDbContext db, JsonObject profile,
        IReadOnlyDictionary<string, RecordType> types,
        IReadOnlyList<StagedImportClassifier.ClassifiedRow> rows, string? userName, CancellationToken ct)
    {
        var saved = new Dictionary<string, Saved>(StringComparer.Ordinal);
        foreach (var (name, spec) in Groups(profile))
        {
            if (!types.TryGetValue(name, out var type) || Str(spec["link"]) is not { } link) continue;
            var ids = rows.Where(r => r.Groups?.GetValueOrDefault(name) is { Count: > 0 }).Select(r => r.TargetRecordId).OfType<int>().Distinct()
                .Cast<object?>().ToList();
            var held = await RowsAsync(services, db, type, ((JsonObject)spec["existing"]!)["where"] as JsonObject, link, ids, userName, ct);
            var byRule = new List<IReadOnlyList<IReadOnlyDictionary<string, object?>>>();
            foreach (var rule in Rules(spec))
            {
                var first = EntityJson.Names(rule["fields"]).FirstOrDefault() ?? "";
                var asked = rows.SelectMany(r => r.Groups?.GetValueOrDefault(name) ?? []).Select(c => c.Values.GetValueOrDefault(first))
                    .Where(v => Key(v).Length > 0).DistinctBy(Key).ToList();
                byRule.Add(await RowsAsync(services, db, type, rule["where"] as JsonObject, first, asked, userName, ct));
            }
            saved[name] = new Saved(type, held.Where(h => RecordLookups.Id(h.GetValueOrDefault(link)) is not null)
                .GroupBy(h => RecordLookups.Id(h[link])!.Value)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<IReadOnlyDictionary<string, object?>>)g.ToList()), byRule);
        }
        return saved.Count == 0 ? null : Compare(profile, rows, saved);
    }

    private static async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> RowsAsync(IServiceProvider services, PEMSDbContext db, RecordType type,
        JsonObject? where, string field,
        IReadOnlyList<object?> values, string? userName, CancellationToken ct)
    {
        var found = new List<IReadOnlyDictionary<string, object?>>();
        if (RecordFields.Of(type, field) is null) return found;
        var names = RecordFields.All(type);
        foreach (var chunk in values.Chunk(ChunkSize))
        {
            var parameters = new List<object?>();
            var filter = new RecordFilter(type, parameters);
            filter.Add($"{RecordSql.Column(type, field)} IN ({string.Join(", ", chunk.Select(v => filter.Param(v)))})");
            await filter.WhereAsync(services, where, null, userName, ct);
            found.AddRange(await RecordDb.RowsAsync(db,
                $"SELECT {string.Join(", ", names.Select(n => RecordSql.Column(type, n)))} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY "
                + $"{RecordSql.Sys(type, "id")};", parameters, names, ct));
        }
        return found;
    }
}
