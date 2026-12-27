using System.Globalization;

namespace PEMS.Web.Definitions;

/// <summary>The values of a column on their way to another type, as the FROM of a statement: <c>t</c> the table, <c>v.[v0]</c> the text form of the value there
/// is, <c>n.[new]</c> what it becomes.</summary>
public sealed record FieldValues(string From)
{
    private const string Unfit = "NULLIF(v.[v0], N'') IS NOT NULL AND n.[new] IS NULL";

    /// <summary>The rows, the values the new type takes and the values it does not take.</summary>
    public string Counts => $"SELECT COUNT(*), COUNT(n.[new]), COUNT(CASE WHEN {Unfit} THEN 1 END) FROM {From};";

    /// <summary>Some of the values that do not fit.</summary>
    public string Samples(int most) => $"SELECT DISTINCT TOP ({most.ToString(CultureInfo.InvariantCulture)}) LEFT(v.[v0], 200) FROM {From} WHERE {Unfit};";

    public string Fill(string column) => $"UPDATE t SET t.[{column}] = n.[new] FROM {From} WHERE n.[new] IS NOT NULL;";

    /// <summary>The values of <paramref name="sources"/> (columns of <c>t</c>, or <c>o.[value]</c> of <paramref name="old"/>, a select of [key] and [value]) as
    /// the field takes them, the first that fits.</summary>
    public static FieldValues Of(ModelTable model, ModelField field, IReadOnlyList<StoredValue> sources, string? old = null)
    {
        (string, string)? target = model.Targets.TryGetValue(field.Slug, out var to) ? to : null;
        var texts = sources.Select((s, i) => $"{FieldConversion.Text(s)} AS [v{i}]");
        var values = sources.Select((s, i) => FieldConversion.To(field, $"v.[v{i}]", s.Type, target)).ToList();
        var value = values.Count == 1 ? values[0] : $"COALESCE({string.Join(", ", values)})";
        return new($"{model.Table} t{(old is null ? "" : $" LEFT JOIN ({old}) o ON o.[key] = t.{model.Key}")} CROSS APPLY (SELECT {string.Join(", ", texts)}) "
            + $"v CROSS APPLY (SELECT {value} AS [new]) n");
    }
}

/// <summary>
/// a declared type change (<see cref="FieldChange"/>) of a field that has values: a new column of the new type takes the place of the old one, which stays
/// whole beside it. In a column the engine made, the old one is renamed to an archive (<c>[due~1]</c>: no slug has a <c>~</c>); a column of an adopted table
/// stays as it is and the field gets its own <c>[x-due]</c>. The values that fit are filled in from the column there was and, where that is empty, from the
/// newest archive of the same type (so a change back or an undo brings back what did not fit). Pure; the applier runs the steps in one transaction.
/// </summary>
public static class FieldRetype
{
    /// <summary>The steps of the change of <paramref name="field"/>; null when it has none to do: no entry, done already, or a column that is only made or
    /// widened. A change that cannot be made is one step with its <see cref="SchemaChange.Refusal"/>.</summary>
    public static IReadOnlyList<SchemaChange>? Plan(ModelTable model, ExistingTable existing, ModelField field)
    {
        if (!model.Changed.TryGetValue(field.Slug, out var change)) return null;
        var column = model.ColumnOf(field.Slug);
        var leaves = change.Column is not null && model.Store is not null;
        var changes = new List<SchemaChange>();
        string? archive = null;
        SchemaChange Step(string what, string target, string sql) => new(what, model.Module, model.Slug, target, sql);
        if (existing.Columns.TryGetValue(column, out var declared))
        {
            var held = Held(existing, column, change, field);
            var same = SameArchive(existing, column, field);
            // a wider column is widened in place, unless an archive holds the longer values an earlier change left out
            if (held == field.Type && (string.Equals(declared, field.SqlType, StringComparison.OrdinalIgnoreCase)
                || (ModelSchemaPlanner.Widens(declared, field.SqlType)
                    && !(same is not null && ModelSchemaPlanner.Widens(declared, existing.Columns[same]))))) return null;
            foreach (var index in existing.IndexColumns.Where(i => string.Equals(i.Column, column, StringComparison.OrdinalIgnoreCase)).Select(i => i.Index)
                .Distinct(StringComparer.OrdinalIgnoreCase))
                changes.Add(Step("drop-index", $"{model.Table} {index}",
                    $"DROP INDEX [{index.Replace("]", "]]", StringComparison.Ordinal)}] ON {model.Table};"));
            archive = $"{column}~{(existing.Columns.Keys.Max(k => ArchiveNumber(k, column)) + 1).ToString(CultureInfo.InvariantCulture)}";
            changes.Add(Step("rename-column", $"{model.Table}.[{archive}]",
                (existing.Types.ContainsKey(column) ? "" : ModelSql.MarkType(model.Table, column, held) + " ")
                + $"EXEC sp_rename {ModelAdoptions.Literal($"{model.Table}.[{column}]")}, {ModelAdoptions.Literal(archive)}, N'COLUMN';"));
        }
        else if (!leaves) return null;
        else
            foreach (var left in existing.Required.Where(r => r.Field == field.Slug))
            {
                if (left.Keyed || Zero(left.Declared) is not { } zero)
                    return Refused($"the type of '{field.Slug}' cannot change: its old column {left.Table}.{left.Column} must have a value of its own in every "
                        + "new row. Add a new field instead.",
                        $"نوع «{field.Slug}» نمی‌تواند تغییر کند: ستون پیشین آن {left.Table}.{left.Column} در هر ردیف تازه مقدار خودش را می‌خواهد. به‌جای آن "
                        + "فیلد تازه‌ای بیفزایید.");
                changes.Add(Step("add-default", $"{left.Table}.{left.Column}", $"ALTER TABLE {left.Table} ADD DEFAULT ({zero}) FOR {left.Column};"));
            }
        if (leaves && !existing.OldTypes.ContainsKey(field.Slug))
            return Refused($"the type of '{field.Slug}' cannot change: its old column cannot be read as storage.changed names it.",
                $"نوع «{field.Slug}» نمی‌تواند تغییر کند: ستون پیشین آن به شکلی که storage.changed نام می‌برد خوانده نمی‌شود.");
        changes.Add(Step("add-column", $"{model.Table}.[{column}]", ModelSql.AddColumn(model, field)));
        if (change.Convert && Values(model, existing, field, archive) is { } values)
            changes.Add(Step("fill-column", $"{model.Table}.[{column}]", values.Fill(column)) with { Count = values.Counts });
        return changes;

        IReadOnlyList<SchemaChange> Refused(string en, string fa)
            => [Step("add-column", $"{model.Table}.[{column}]", ModelSql.AddColumn(model, field)) with { Refusal = $"{en} | {fa}" }];
    }

    /// <summary>
    /// The values a changed field takes: from its column (named <paramref name="archive"/> once it was renamed), then from the newest archive of the same type,
    /// then from its old column of an adopted table; null when there is none of them. Read before the change by <c>Designer.TypeChange</c>, after it by the
    /// fill.
    /// </summary>
    public static FieldValues? Values(ModelTable model, ExistingTable existing, ModelField field, string? archive = null)
    {
        if (!model.Changed.TryGetValue(field.Slug, out var change)) return null;
        var column = model.ColumnOf(field.Slug);
        var sources = new List<StoredValue>();
        if (existing.Columns.TryGetValue(column, out var declared))
        {
            sources.Add(new($"t.[{archive ?? column}]", declared, Held(existing, column, change, field)));
            if (SameArchive(existing, column, field) is { } same) sources.Add(new($"t.[{same}]", existing.Columns[same], field.Type));
        }
        string? old = null;
        if (change.Column is not null && model.Store is { } store && existing.OldTypes.TryGetValue(field.Slug, out var type))
        {
            old = OldValues(store, field.Slug);
            sources.Add(new("o.[value]", type, change.Type));
        }
        return sources.Count == 0 ? null : FieldValues.Of(model, field, sources, old);
    }

    /// <summary>The field type whose values the column holds: as marked, else as the definition says it was.</summary>
    private static string Held(ExistingTable existing, string column, FieldChange change, ModelField field) => existing.Types.GetValueOrDefault(column)
        ?? (change.Column is null ? change.Type : null) ?? field.Type;

    private static string? SameArchive(ExistingTable existing, string column, ModelField field)
        => existing.Columns.Keys.Where(k => ArchiveNumber(k, column) > 0 && existing.Types.GetValueOrDefault(k) == field.Type)
            .MaxBy(k => ArchiveNumber(k, column));

    /// <summary>The key of each row of an adopted table and the value of a field as its old mapping reads it.</summary>
    public static string OldValues(AdoptedTable store, string field)
        => $"SELECT {store.Columns["id"]} AS [key], {store.Columns[field]} AS [value] FROM "
            + $"{(store.Parts is null ? store.Table : $"({ModelAdoptions.ViewSelect(store)}) m")}";

    private static int ArchiveNumber(string name, string column)
        => name.StartsWith(column + "~", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(name.AsSpan(column.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;

    // what an old column that takes no NULL stores from now on in a new row; null for a type that has no empty value
    private static string? Zero(string declared) => declared.Split('(')[0].ToLowerInvariant() switch
    {
        "nvarchar" or "varchar" or "nchar" or "char" => "N''",
        "int" or "bigint" or "smallint" or "tinyint" or "bit" or "decimal" or "numeric" or "float" or "real" or "money" or "smallmoney" => "0",
        "date" or "datetime" or "datetime2" or "smalldatetime" or "datetimeoffset" => "'19000101'",
        _ => null,
    };
}
