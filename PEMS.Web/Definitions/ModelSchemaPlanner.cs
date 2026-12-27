using System.Globalization;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.Persistence.Initialization;

namespace PEMS.Web.Definitions;

/// <summary>One planned schema change: create-schema, create-table, add-column, add-index or widen-column, with its SQL; Move-table, rename-table,
/// rename-column and fill-choice of a converted model, and drop-empty-table (an empty model table made over a half move, only while it has no row); Drop-index,
/// rename-column, add-default and fill-column of a changed type.</summary>
public sealed record SchemaChange(string Change, string Module, string? Model, string Target, string Sql)
{
    /// <summary>A query run right after the change whose one text is noted with it in the ledger (the rows a conversion filled and left); null for
    /// none.</summary>
    public string? Count { get; init; }

    /// <summary>Why the change cannot be made (en | fa): it is not run and counts as failed, so a check blocks its set and a publish is refused as a whole;
    /// null when it can.</summary>
    public string? Refusal { get; init; }
}

/// <summary>One schema change that was run: <c>applied</c> or <c>failed</c> (with the error).</summary>
public sealed record SchemaResult(SchemaChange Change, int Version, string Result, string? Error);

/// <summary>
/// what a run of the applier planned (<see cref="Planned"/>, every change in order, also in a dry run) and did (<see cref="Done"/>, empty in a dry run);
/// <see cref="Problems"/> are what may not be done live (narrowing, a type change, a system column) and the failures.
/// </summary>
public sealed record SchemaRun(IReadOnlyList<SchemaChange> Planned, IReadOnlyList<SchemaResult> Done, IReadOnlyList<string> Problems)
{
    public bool Failed => Done.Any(d => d.Result == "failed");
}

/// <summary>What the database has of a model table: its columns (slug to declared type, in the words of <see cref="RecordSql.Declared"/>) and its index
/// names.</summary>
public sealed record ExistingTable(IReadOnlyDictionary<string, string> Columns, IReadOnlySet<string> Indexes)
{
    /// <summary>The field type each marked column holds (<see cref="ModelSql.TypeMark"/>); read only for a model with changed fields.</summary>
    public IReadOnlyDictionary<string, string> Types { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Each index with a column it covers, read only for a model with changed fields.</summary>
    public IReadOnlyList<(string Index, string Column)> IndexColumns { get; init; } = [];

    /// <summary>The SQL type a changed field reads its old column of an adopted table as (<see cref="FieldRetype.OldValues"/>).</summary>
    public IReadOnlyDictionary<string, string> OldTypes { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The old columns a changed field leaves that take no NULL and have no default, so a new row could not be saved without them.</summary>
    public IReadOnlyList<RequiredColumn> Required { get; init; } = [];
}

/// <summary>An old column of an adopted table that must have a value: its table and name (bracketed), its SQL type, and whether an empty value would break a
/// key (<see cref="Keyed"/>).</summary>
public sealed record RequiredColumn(string Field, string Table, string Column, string Declared, bool Keyed);

/// <summary>The planner: the additive changes from what the table has to what the model says, and what may not be done live. Pure.</summary>
public static class ModelSchemaPlanner
{
    public static (IReadOnlyList<SchemaChange> Changes, IReadOnlyList<string> Problems) Plan(ModelTable model, ExistingTable? existing)
    {
        // the old table is never made here; its mapped columns are checked at start (ModelAdoptions.Register)
        if (model.Adopted && (model.Store is null || existing is null)) return ([], []);
        var changes = new List<SchemaChange>();
        var problems = new List<string>();
        var where = $"model {model.Module}.{model.Slug}";
        var known = model.Fields.Select(f => f.Slug).Concat(Slug.SystemColumns).ToHashSet(StringComparer.Ordinal);
        if (model.Fields.FirstOrDefault(f => Slug.SystemColumns.Contains(f.Slug, StringComparer.Ordinal)) is { } clash)
        {
            problems.Add($"{where}: the field '{clash.Slug}' has the slug of a system column; the table is not touched.");
            return (changes, problems);
        }
        if (existing is null)
            changes.Add(new SchemaChange("create-table", model.Module, model.Slug, ModelSql.Table(model.Module, model.Slug), ModelSql.CreateTable(model)));
        else
        {
            if (!model.Adopted && !existing.Columns.ContainsKey("record-key"))   // a table made before the column
                changes.Add(new SchemaChange("add-column", model.Module, model.Slug, ModelSql.Table(model.Module, model.Slug) + ".[record-key]",
                    ModelSql.AddRecordKey(model)));
            foreach (var field in model.Fields)
            {
                if (FieldRetype.Plan(model, existing, field) is { } retype)
                    changes.AddRange(retype);
                else if (!existing.Columns.TryGetValue(model.ColumnOf(field.Slug), out var declared))
                    changes.Add(new SchemaChange("add-column", model.Module, model.Slug, $"{model.Table}.[{model.ColumnOf(field.Slug)}]",
                        ModelSql.AddColumn(model, field)));
                else if (!string.Equals(declared, field.SqlType, StringComparison.OrdinalIgnoreCase))
                {
                    if (Widens(declared, field.SqlType))
                        changes.Add(new SchemaChange("widen-column", model.Module, model.Slug, $"{model.Table}.[{model.ColumnOf(field.Slug)}]",
                            ModelSql.WidenColumn(model, field)));
                    else
                        problems.Add(InstallNote.Kept($"{where}: the column '{field.Slug}' is {declared}, the model says {field.SqlType}; narrowing or "
                            + "changing a type waits until storage.changed says what becomes of the values, the column is kept."
                            + $" | {where}: ستون «{field.Slug}» از نوع {declared} است و مدل {field.SqlType} می‌گوید؛ کوچک‌کردن یا تغییر نوع تا وقتی "
                            + "storage.changed سرنوشت مقدارها را نگوید انجام نمی‌شود و ستون می‌ماند."));
                }
            }
        }
        if (model.Adopted) return (changes, problems);   // its indexes are the old table's
        var dropped = changes.Where(c => c.Change == "drop-index").Select(c => c.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var index in model.Indexes)
        {
            if (index.Fields.FirstOrDefault(f => !known.Contains(f)) is { } unknown)
                { problems.Add($"{where}: the index names '{unknown}', which is not a field."); continue; }
            var target = ModelSql.Table(model.Module, model.Slug) + " " + ModelSql.IndexName(index);
            if (existing is not null && existing.Indexes.Contains(ModelSql.IndexName(index)) && !dropped.Contains(target)) continue;
            changes.Add(new SchemaChange("add-index", model.Module, model.Slug, target, ModelSql.CreateIndex(model, index)));
        }
        // the unique index of record-key; a moved record table keeps its record type's UX_..._RecordKey
        if (existing is null || !existing.Indexes.Any(i => i == ModelSql.RecordKeyIndex || i.EndsWith("_RecordKey", StringComparison.OrdinalIgnoreCase)))
            changes.Add(new SchemaChange("add-index", model.Module, model.Slug, ModelSql.Table(model.Module, model.Slug) + " " + ModelSql.RecordKeyIndex,
                ModelSql.CreateRecordKeyIndex(model)));
        return (changes, problems);
    }

    /// <summary>
    /// the move of the record table a model was converted from (<see cref="ModelLegacy"/>), planned when the model's table does not exist and the old table
    /// does: transfer to the module's schema, rename to the model slug, rename the system columns and the mapped field columns that exist
    /// (<paramref name="oldColumns"/>). Every name is checked and bracketed or quoted.
    /// </summary>
    /// <remarks>
    /// <paramref name="transferred"/> is a table already in the module's schema under its old name (a move that stopped after its transfer, before the move ran
    /// as one transaction): only the renames are planned. <paramref name="replaceEmpty"/> is a model table that exists but is empty (made over such a half
    /// move): it is dropped first, and only when it has no row (the statement refuses otherwise, so the move as a whole fails and nothing is lost). The applier
    /// runs the move in one transaction.
    /// </remarks>
    public static IReadOnlyList<SchemaChange> Move(ModelTable model, IReadOnlyCollection<string> oldColumns, bool transferred = false,
        bool replaceEmpty = false)
    {
        if (model.Legacy is not { } legacy) return [];
        var target = ModelSql.Table(model.Module, model.Slug);
        var moved = TransferredName(model.Module, legacy);
        var changes = new List<SchemaChange>();
        if (replaceEmpty)
            changes.Add(new("drop-empty-table", model.Module, model.Slug, target,
                $"IF EXISTS (SELECT 1 FROM {target}) THROW 50000, N'{target} has rows; the record table of {legacy.RecordType} is not moved over it.', 1; DROP "
                    + $"TABLE {target};"));
        if (!transferred)
            changes.Add(new("move-table", model.Module, model.Slug, target,
                $"ALTER SCHEMA {ModelSql.Name(model.Module)} TRANSFER {RecordSql.Quoted(legacy.RecordType)};"));
        changes.Add(new("rename-table", model.Module, model.Slug, target, $"EXEC sp_rename N'{moved}', N'{model.Slug}';"));
        var has = oldColumns.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (has.Contains(RecordKeyColumn)) changes.Add(FreeRecordKey(model, legacy));
        var renames = ModelLegacy.SystemColumns.Select(c => (c.Old, c.Slug)).Concat(legacy.Columns.Select(c => (Old: c.Key, Slug: c.Value)));
        foreach (var (column, slug) in renames)
        {
            // Id to id is a change of case only
            if (!has.Contains(column) || (has.Contains(slug) && !string.Equals(column, slug, StringComparison.OrdinalIgnoreCase))) continue;
            changes.Add(new("rename-column", model.Module, model.Slug, target + "." + ModelSql.Name(slug),
                $"EXEC sp_rename N'{target}.[{column}]', N'{slug}', N'COLUMN';"));
        }
        return changes;
    }

    private const string RecordKeyColumn = "RecordKey";

    /// <summary>The index of the record keys names its column in its filter, and SQL Server renames no such column: it goes first, and the plan of the model
    /// makes its own.</summary>
    private static SchemaChange FreeRecordKey(ModelTable model, ModelLegacy legacy)
    {
        var target = ModelSql.Table(model.Module, model.Slug);
        return new("drop-index", model.Module, model.Slug, target,
            $"DROP INDEX IF EXISTS [UX_{RecordSql.TableName(legacy.RecordType)}_RecordKey] ON {target};");
    }

    /// <summary>The name a record table has in the module's schema after its transfer and before its rename, <c>[module].[old_name]</c>.</summary>
    public static string TransferredName(string module, ModelLegacy legacy) => ModelSql.Name(module) + ".[" + RecordSql.TableName(legacy.RecordType) + "]";

    /// <summary>
    /// the column renames a moved table still lacks: a system or mapped column that still has its old name while the slug is missing (a rename that failed or
    /// did not run). Planned before the columns the model adds, so a field slug is never added empty next to the column that holds its data. A change of case
    /// only (Id to id) is not needed again.
    /// </summary>
    public static IReadOnlyList<SchemaChange> Resume(ModelTable model, ExistingTable existing)
    {
        if (model.Legacy is not { } legacy) return [];
        var target = ModelSql.Table(model.Module, model.Slug);
        var renames = ModelLegacy.SystemColumns.Select(c => (c.Old, c.Slug)).Concat(legacy.Columns.Select(c => (Old: c.Key, Slug: c.Value)));
        var actual = existing.Columns.Keys.ToDictionary(k => k, k => k, StringComparer.OrdinalIgnoreCase);
        var left = renames.Where(r => actual.ContainsKey(r.Old) && !actual.ContainsKey(r.Slug)).ToList();
        return (left.Any(r => r.Old == RecordKeyColumn) ? [FreeRecordKey(model, legacy)] : Enumerable.Empty<SchemaChange>())
            .Concat(left.Select(r => new SchemaChange("rename-column", model.Module, model.Slug, target + "." + ModelSql.Name(r.Slug),
                $"EXEC sp_rename N'{target}.[{actual[r.Old]}]', N'{r.Slug}', N'COLUMN';")))
            .ToList();
    }

    /// <summary>
    /// each choice field takes the lower-case value of the value list row its old column pointed to (rows still empty only, so it is safe to run again). With
    /// <paramref name="existing"/>, only the fills whose old column the table still has; the applier tells a fill that failed as a problem, so the next start
    /// runs it again and it is not lost.
    /// </summary>
    public static IReadOnlyList<SchemaChange> FillChoices(ModelTable model, ExistingTable? existing = null)
    {
        if (model.Legacy is null) return [];
        return Fills(model, existing).Select(c => FillChoice(model, c)).ToList();
    }

    /// <summary>The choice fills of a converted model into its choice fields; with <paramref name="existing"/>, those whose old column the table still
    /// has.</summary>
    public static IEnumerable<ModelLegacyChoice> Fills(ModelTable model, ExistingTable? existing = null)
        => (model.Legacy?.Choices ?? [])
            .Where(c => model.Fields.Any(f => f.Slug == c.Field && f.Type == "choice") && (existing is null || existing.Columns.ContainsKey(c.Column)));

    /// <summary>The fill of one choice field (rows still empty only); the value list code in lower case, with '_' and spaces as '-' (so a customer's code can
    /// be a choice slug).</summary>
    public static SchemaChange FillChoice(ModelTable model, ModelLegacyChoice c)
    {
        var target = ModelSql.Table(model.Module, model.Slug);
        return new SchemaChange("fill-choice", model.Module, model.Slug, target + "." + ModelSql.Name(c.Field),
            $"UPDATE t SET t.{ModelSql.Name(c.Field)} = LOWER(REPLACE(REPLACE(LTRIM(RTRIM(v.[{c.Value}])), N'_', N'-'), N' ', N'-')) FROM {target} t INNER "
                + $"JOIN {RecordSql.Quoted(c.RecordType)} v ON v.[Id] = t.[{c.Column}] WHERE t.{ModelSql.Name(c.Field)} IS NULL;");
    }

    /// <summary>The distinct values a filled choice field holds (at most 100), to tell the ones that are not among its choices.</summary>
    public static string HeldChoices(ModelTable model, ModelLegacyChoice choice)
        => $"SELECT DISTINCT TOP (100) t.{ModelSql.Name(choice.Field)} FROM {ModelSql.Table(model.Module, model.Slug)} t WHERE t.{ModelSql.Name(choice.Field)} "
            + "IS NOT NULL;";

    /// <summary>1 when a row still waits for the fill of <paramref name="choice"/> (its old column points to a value list row, its choice is empty), else
    /// 0.</summary>
    public static string ChoicePending(ModelTable model, ModelLegacyChoice choice)
        => $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {ModelSql.Table(model.Module, model.Slug)} t INNER JOIN {RecordSql.Quoted(choice.RecordType)} v ON v.[Id] "
            + $"= t.[{choice.Column}] WHERE t.{ModelSql.Name(choice.Field)} IS NULL) THEN 1 ELSE 0 END;";

    /// <summary>True when <paramref name="wanted"/> holds every value of <paramref name="declared"/>: a longer text, or a decimal with as many integer digits
    /// and as many decimals or more.</summary>
    public static bool Widens(string declared, string wanted)
    {
        if (TryText(declared, out var a) && TryText(wanted, out var b)) return b > a;
        if (TryDecimal(declared, out var p1, out var s1) && TryDecimal(wanted, out var p2, out var s2))
            return (p2, s2) != (p1, s1) && s2 >= s1 && p2 - s2 >= p1 - s1;
        return false;
    }

    /// <summary>Nvarchar(n) as n, nvarchar(max) as int.MaxValue.</summary>
    private static bool TryText(string type, out int length)
    {
        length = 0;
        if (!type.StartsWith("nvarchar(", StringComparison.OrdinalIgnoreCase) || !type.EndsWith(')')) return false;
        var inner = type[9..^1];
        if (inner.Equals("max", StringComparison.OrdinalIgnoreCase)) { length = int.MaxValue; return true; }
        return int.TryParse(inner, NumberStyles.None, CultureInfo.InvariantCulture, out length);
    }

    private static bool TryDecimal(string type, out int precision, out int scale)
    {
        precision = scale = 0;
        if (!type.StartsWith("decimal(", StringComparison.OrdinalIgnoreCase) || !type.EndsWith(')')) return false;
        var parts = type[8..^1].Split(',');
        return parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out precision)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out scale);
    }
}
