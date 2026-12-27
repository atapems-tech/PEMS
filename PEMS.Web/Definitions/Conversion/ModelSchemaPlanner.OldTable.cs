using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>Conversion of an existing customer database: the statements that move the table of an old record type to its model. Pure.</summary>
public static partial class ModelSchemaPlanner
{
    private const string RecordKeyColumn = "RecordKey";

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
                $"ALTER SCHEMA {ModelSql.Name(model.Module)} TRANSFER {ModelLegacy.Table(legacy.RecordType)};"));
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

    /// <summary>The index of the record keys names its column in its filter, and SQL Server renames no such column: it goes first, and the plan of the model
    /// makes its own.</summary>
    private static SchemaChange FreeRecordKey(ModelTable model, ModelLegacy legacy)
    {
        var target = ModelSql.Table(model.Module, model.Slug);
        return new("drop-index", model.Module, model.Slug, target,
            $"DROP INDEX IF EXISTS [UX_{ModelLegacy.TableName(legacy.RecordType)}_RecordKey] ON {target};");
    }

    /// <summary>The name a record table has in the module's schema after its transfer and before its rename, <c>[module].[old_name]</c>.</summary>
    public static string TransferredName(string module, ModelLegacy legacy) => ModelSql.Name(module) + ".[" + ModelLegacy.TableName(legacy.RecordType) + "]";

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
                + $"JOIN {ModelLegacy.Table(c.RecordType)} v ON v.[Id] = t.[{c.Column}] WHERE t.{ModelSql.Name(c.Field)} IS NULL;");
    }

    /// <summary>The distinct values a filled choice field holds (at most 100), to tell the ones that are not among its choices.</summary>
    public static string HeldChoices(ModelTable model, ModelLegacyChoice choice)
        => $"SELECT DISTINCT TOP (100) t.{ModelSql.Name(choice.Field)} FROM {ModelSql.Table(model.Module, model.Slug)} t WHERE t.{ModelSql.Name(choice.Field)} "
            + "IS NOT NULL;";

    /// <summary>1 when a row still waits for the fill of <paramref name="choice"/> (its old column points to a value list row, its choice is empty), else
    /// 0.</summary>
    public static string ChoicePending(ModelTable model, ModelLegacyChoice choice)
        => $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {ModelSql.Table(model.Module, model.Slug)} t INNER JOIN {ModelLegacy.Table(choice.RecordType)} v ON v.[Id] "
            + $"= t.[{choice.Column}] WHERE t.{ModelSql.Name(choice.Field)} IS NULL) THEN 1 ELSE 0 END;";
}
