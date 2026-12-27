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
public static partial class ModelSchemaPlanner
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
                        problems.Add(InstallNote.Kept(Both($"{where}: the column '{field.Slug}' is {declared}, the model says {field.SqlType}; "
                            + "narrowing or changing a type waits until storage.changed says what becomes of the values, "
                            + "the column is kept.", $"ستون «{field.Slug}» {declared} است و مدل {field.SqlType} می‌گوید؛ تا storage.changed نگوید می‌ماند.")));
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
