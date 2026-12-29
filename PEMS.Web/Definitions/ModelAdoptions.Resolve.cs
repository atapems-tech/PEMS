using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>Finding the table and the columns of an adopted model.</summary>
public static partial class ModelAdoptions
{
    private static (AdoptedTable? Table, IReadOnlyList<string> Problems) ResolveTable(RecordModel type, ModelAdoption adopt, AdoptedStore store, IModel model,
        string where, IReadOnlySet<string>? present)
    {
        if (!AdoptedStore.IsIdentifier(store.Name) || !AdoptedStore.IsIdentifier(store.Schema) || !AdoptedStore.IsIdentifier(store.Key))
            return (null, [$"{where}: the table name is not a plain identifier."]);
        var baseColumns = new HashSet<string>(StringComparer.Ordinal);
        var childColumns = new HashSet<string>(StringComparer.Ordinal);
        var problems = new List<string>();
        string? ColumnOf(string name)
        {
            if (!AdoptedStore.IsIdentifier(name)) { problems.Add($"{where}: '{name}' is not a plain column name."); return null; }
            if (store.Base is { } b && b.Columns.Contains(name)) { baseColumns.Add(Bracket(name)); return Bracket(name); }
            childColumns.Add(Bracket(name));
            return Bracket(name);
        }
        var tableName = $"{Bracket(store.Schema)}.{Bracket(store.Name)}";
        var mapped = Mapped(type, adopt, model, where, tableName, store.Key, ColumnOf, present, problems);
        if (problems.Count > 0) return (null, problems);
        if (store.Base is not { } baseStore) return (mapped, []);
        if (!RecordSql.IsModelKey(type.Key, out var moduleSlug, out var modelSlug)) return (null, [$"{where}: only a model adopts a table over two tables."]);
        var key = mapped.Columns["id"];
        if (!AdoptedStore.IsIdentifier(baseStore.Name) || !AdoptedStore.IsIdentifier(baseStore.Schema) || !AdoptedStore.IsIdentifier(baseStore.Key))
            return (null, [$"{where}: the base table name is not a plain identifier."]);
        baseColumns.Remove(key);
        if (childColumns.FirstOrDefault(c => c != key && baseColumns.Contains(c)) is { } twice)
            return (null, [$"{where}: the column {twice} is mapped in both tables; the view cannot carry both under one name."]);
        return (mapped with
        {
            Table = ModelSql.Table(moduleSlug, modelSlug), BaseColumns = baseColumns,
            Parts = new AdoptedParts(tableName, $"{Bracket(baseStore.Schema)}.{Bracket(baseStore.Name)}", key, Bracket(baseStore.Key)),
        }, []);
    }

    private static AdoptedTable Mapped(RecordModel type, ModelAdoption adopt, IModel model, string where, string tableName, string key,
        Func<string, string?> columnOf, IReadOnlySet<string>? present,
        List<string> problems)
    {
        var columns = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (slug, name) in adopt.Columns.Concat(adopt.System).Append(new KeyValuePair<string, string>("id", key)))
            if (columnOf(name) is { } column) columns[slug] = column;
        // a required system column the table lacks reads a constant
        var constants = Required.Where(adopt.Absent.Contains).ToHashSet(StringComparer.Ordinal);
        foreach (var slug in constants) columns[slug] = ConstantSql(slug);
        // a field that keeps the entity's stored values reads as the model's slugs and is written as stored
        var values = new Dictionary<string, AdoptedValues>(StringComparer.Ordinal);
        foreach (var (slug, map) in adopt.Values)
        {
            if (columnOf(map.Column) is not { } valueColumn) continue;
            values[slug] = map with { Column = valueColumn };
            columns[slug] = ValuesReadSql(valueColumn, map.Values, FlowOf(type, slug, columns));
        }
        ResolveSides(adopt, model, where, columns, problems, out var children, out var links);
        if (problems.Count == 0) OwnColumns(type, adopt, tableName, present, columns, constants);
        return new AdoptedTable(tableName, columns) { Values = values, Constants = constants, Children = children, Links = links };
    }

    /// <summary>Resolves the table of the adopted model <paramref name="type"/> (its side rows from the EF metadata <paramref name="model"/>)
    /// and records it (<see cref="TableOf"/>).</summary>
    public static IReadOnlyList<string> Register(RecordModel type, IModel model, IReadOnlySet<string>? present = null)
    {
        var (table, problems) = Resolve(type, model, present);
        if (table is not null) Set(type.Key, table);
        return problems;
    }

    /// <summary>What <see cref="Register"/> records, without recording it (the schema plans a draft by it); no table when the adoption is refused.</summary>
    public static (AdoptedTable? Table, IReadOnlyList<string> Problems) Resolve(RecordModel type, IModel model,
        IReadOnlySet<string>? present = null)
    {
        if (type.Adopt is not { } adopt) return (null, []);
        var where = $"model {type.Key}: adopt";
        if (AdoptedTables.Refused(type.Key, adopt, model) is { } refused) return (null, [$"{where}: {refused}"]);
        return adopt.Store is { } store ? ResolveTable(type, adopt, store, model, where, present) : (null, [$"{where}: it names no table."]);
    }
}
