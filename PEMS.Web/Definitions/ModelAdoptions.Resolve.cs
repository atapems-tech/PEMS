using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>Finding the table and the columns of an adopted model.</summary>
public static partial class ModelAdoptions
{
    /// <summary>
    /// the table of a table-only adoption, read from the definition (no EF entity, no catalog row): the bracketed names of the table, the key and every mapped
    /// column; a table-per-type store reads the view over the child and the base table like an entity with a <c>base</c>. A name is a plain identifier (checked
    /// by <see cref="Validate"/>; here again before it is bracketed). The side tables of a child or link field still resolve from the EF model by their entity
    /// name.
    /// </summary>
    private static (AdoptedTable? Table, IReadOnlyList<string> Problems) ResolveTable(RecordType type, ModelAdoption adopt, AdoptedStore store, IModel model,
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

    /// <summary>
    /// What <paramref name="adopt"/> reads from one table, by the column <paramref name="columnOf"/> finds for a name (it notes a problem when there is none):
    /// each field, the constants, the stored values, the references, the side tables and the model's own columns. With a problem the table is not used.
    /// </summary>
    private static AdoptedTable Mapped(RecordType type, ModelAdoption adopt, IModel model, string where, string tableName, string key,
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
        // a reference on two columns reads as target/id and is written to both
        var references = new Dictionary<string, AdoptedReference>(StringComparer.Ordinal);
        foreach (var (slug, map) in adopt.References)
        {
            var idColumn = columnOf(map.Id);
            var typeColumn = map.Type is null ? null : columnOf(map.Type);
            if (idColumn is null || (map.Type is not null && typeColumn is null)) continue;
            var resolved = new AdoptedReference(idColumn, typeColumn, map.Types);
            references[slug] = resolved;
            columns[slug] = ReadSql(resolved, type.Field(slug)?.Targets ?? map.Types.Keys.ToList());
        }
        ResolveSides(adopt, model, where, columns, problems, out var children, out var links);
        if (problems.Count == 0) OwnColumns(type, adopt, tableName, present, columns, constants);
        return new AdoptedTable(tableName, columns) { References = references, Values = values, Constants = constants, Children = children, Links = links };
    }

    /// <summary>
    /// Resolves the table of the adopted model <paramref name="type"/> from the EF metadata (<paramref name="model"/>) of its catalog entity and records it
    /// (<see cref="TableOf"/>); the problems (an entity that is not in the catalog or not mapped, a property that is not a mapped column) are reported and the
    /// model is left unresolved (its reads fail closed).
    /// </summary>
    /// <remarks><paramref name="present"/>: the own columns the database has, as <c>[schema].[table].[x-slug]</c>; null when it was not asked (every one counts
    /// as there).</remarks>
    public static IReadOnlyList<string> Register(RecordType type, EntityCatalog catalog, IModel model, IReadOnlySet<string>? present = null)
    {
        var (table, problems) = Resolve(type, catalog, model, present);
        if (table is not null) Set(type.Key, table);
        return problems;
    }

    /// <summary>What <see cref="Register"/> records, without recording it (the schema plans a draft by it); no table when the adoption is refused.</summary>
    public static (AdoptedTable? Table, IReadOnlyList<string> Problems) Resolve(RecordType type, EntityCatalog catalog, IModel model,
        IReadOnlySet<string>? present = null)
    {
        if (type.Adopt is not { } adopt) return (null, []);
        var where = $"model {type.Key}: adopt";
        if (AdoptedTables.Refused(type.Key, adopt, catalog, model) is { } refused) return (null, [$"{where}: {refused}"]);
        if (adopt.Store is { } named) return ResolveTable(type, adopt, named, model, where, present);   // no entity, the definition names the table
        if (catalog.Get(adopt.Entity) is not { } entity || model.FindEntityType(entity.ClrType) is not { } efType || efType.GetTableName() is not { } tableName)
            return (null, [$"{where}: '{adopt.Entity}' is not a mapped entity of the catalog."]);
        var store = StoreObjectIdentifier.Table(tableName, efType.GetSchema());
        var problems = new List<string>();
        // a table-per-type entity: each property is a column of the child table or of the base table
        StoreObjectIdentifier? baseStore = null;
        IEntityType? baseType = null;
        if (adopt.Base is { } baseName)
        {
            baseType = catalog.Get(baseName) is { } baseEntity ? model.FindEntityType(baseEntity.ClrType) : null;
            if (baseType?.GetTableName() is not { } baseTable || efType.BaseType != baseType || TableName(baseType) == TableName(efType))
                return (null, [$"{where}: '{baseName}' is not the mapped base entity of {entity.Name} with a table of its own."]);
            baseStore = StoreObjectIdentifier.Table(baseTable, baseType.GetSchema());
        }
        var childColumns = new HashSet<string>(StringComparer.Ordinal);
        var baseColumns = new HashSet<string>(StringComparer.Ordinal);
        string? ColumnOf(string propertyName)
        {
            var property = efType.FindProperty(propertyName);
            if (property?.GetColumnName(store) is { } own) { childColumns.Add(Bracket(own)); return Bracket(own); }
            if (baseStore is { } inBase && property?.GetColumnName(inBase) is { } inherited) { baseColumns.Add(Bracket(inherited)); return Bracket(inherited); }
            problems.Add($"{where}: '{propertyName}' is not a mapped column of {entity.Name}.");
            return null;
        }
        var mapped = Mapped(type, adopt, model, where, TableName(efType), entity.KeyProperty, ColumnOf, present, problems);
        if (problems.Count > 0) return (null, problems);
        if (baseType is null) return (mapped, []);
        // the model reads the view [module].[model]; the writes go to the two real tables
        if (!RecordSql.IsModelKey(type.Key, out var moduleSlug, out var modelSlug)) return (null, [$"{where}: only a model adopts an entity over two tables."]);
        var key = mapped.Columns["id"];
        if (baseType.FindProperty(entity.KeyProperty)?.GetColumnName(baseStore!.Value) is not { } baseKeyName)
            return (null, [$"{where}: the key of {entity.Name} is not a column of its base table."]);
        baseColumns.Remove(key);
        if (childColumns.FirstOrDefault(c => c != key && baseColumns.Contains(c)) is { } twice)
            return (null, [$"{where}: the column {twice} is mapped in both tables of {entity.Name}; the view cannot carry both under one name."]);
        var table = mapped with
        {
            Table = ModelSql.Table(moduleSlug, modelSlug), BaseColumns = baseColumns,
                Parts = new AdoptedParts(TableName(efType), TableName(baseType), key, Bracket(baseKeyName)),
        };
        return (table, adopt.Write ? Unfilled(where, adopt, baseType, baseStore!.Value, baseColumns, Bracket(baseKeyName)) : []);
    }

    /// <summary>A base column that takes no null, has no default and is not mapped makes every insert fail: said at start (the model still reads); One a field
    /// left got a default</summary>
    private static List<string> Unfilled(string where, ModelAdoption adopt, IEntityType baseType, StoreObjectIdentifier store, HashSet<string> baseColumns,
        string key)
    {
        var left = adopt.Earlier is not { } earlier ? []
            : earlier.Columns.Values.Concat(earlier.Values.Values.Select(v => v.Column))
            .Concat(earlier.References.Values.SelectMany(r => new[] { r.Id, r.Type ?? r.Id })).ToHashSet(StringComparer.Ordinal);
        return baseType.GetProperties()
            .Where(p => !p.IsNullable && !left.Contains(p.Name) && p.ValueGenerated == ValueGenerated.Never && p.GetDefaultValueSql(store) is null
            && !p.TryGetDefaultValue(store, out _)
                && p.GetColumnName(store) is { } name && !baseColumns.Contains(Bracket(name)) && Bracket(name) != key)
            .Select(p => $"{where}: base column '{p.GetColumnName(store)}' is required and not mapped.").ToList();
    }
}
