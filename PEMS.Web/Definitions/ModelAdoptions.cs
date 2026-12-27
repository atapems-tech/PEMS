using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

public static partial class ModelAdoptions
{
    /// <summary>The system columns a model adopts by name (<c>id</c> is always the entity's key).</summary>
    public static readonly IReadOnlyList<string> SystemSlugs = ["is-active", "created-at", "created-by", "updated-at", "updated-by"];

    /// <summary>
    /// SCRUM-1311: the optional system column of the entity's row version (its concurrency token, a <c>byte[]</c> property such as <c>RowVersion</c>). When the adoption maps it, an update with
    /// an expected version checks that column; when it does not, the model offers no version and an update that names one is refused as stale.
    /// </summary>
    public const string VersionSlug = "row-version";

    /// <summary>The system columns every adoption maps: the derived list reads them.</summary>
    public static readonly IReadOnlyList<string> Required = ["is-active", "created-at"];

    private static readonly ConcurrentDictionary<string, AdoptedTable> Tables = new(StringComparer.Ordinal);

    /// <summary>The resolved table of the adopted model <paramref name="key"/> (<c>m.x</c>); null before <see cref="Register"/> resolved it at start.</summary>
    public static AdoptedTable? TableOf(string? key) => key is not null && Tables.TryGetValue(key, out var t) ? t : null;

    /// <summary>Records the resolved table of an adopted model (at start; a test sets one directly).</summary>
    public static void Set(string key, AdoptedTable table) => Tables[key] = table;

    /// <summary>SCRUM-1398: a model whose adoption is refused now reads nothing, also when an earlier version of it was registered.</summary>
    public static void Forget(string key) => Tables.TryRemove(key, out _);

    internal static string Literal(string text) => "N'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";

    /// <summary>SCRUM-1250 (P2): what a system slug mapped to null reads as: every row is active, none has a creation time. A sub-select, so an ORDER BY may name it (SQL Server refuses a constant there).</summary>
    public static string ConstantSql(string slug) => slug == "is-active" ? "(SELECT CAST(1 AS bit))" : "(SELECT CAST(NULL AS datetime2))";

    /// <summary>SCRUM-1250 (P2): whether the model adopts a table without an active column (<c>"is-active": null</c>): no toggle, no deactivating delete, no write of is-active.</summary>
    public static bool LacksActive(RecordType type) => type.Adopt?.Absent.Contains("is-active") == true;

    /// <summary>SCRUM-1250 (P2): the refusal of switching off a record whose table has no active column.</summary>
    public static readonly TranslatableText NoActive = Msg("These records cannot be switched off: their table has no active column.", "این رکوردها غیرفعال نمی‌شوند: جدول آن‌ها ستون فعال ندارد.");

    /// <summary>
    /// SCRUM-1250 (P3): the expression that reads a field of a side row. The inner select renames the side table's columns, so the unqualified <paramref name="parentKey"/> binds to the
    /// record's own table also under an alias.
    /// </summary>
    public static string ChildReadSql(AdoptedChild child, string parentKey)
    {
        var where = child.Where.OrderBy(w => w.Key, StringComparer.Ordinal).ToList();
        var inner = $"SELECT {child.Key} AS [k]{string.Concat(where.Select((w, i) => $", {w.Key} AS [w{i.ToString(CultureInfo.InvariantCulture)}]"))}, {child.Column} AS [v] FROM {child.Child}";
        return $"(SELECT TOP (1) c.[v] FROM ({inner}) c WHERE c.[k] = {parentKey}{string.Concat(where.Select((w, i) => $" AND c.[w{i.ToString(CultureInfo.InvariantCulture)}] = {Literal(w.Value)}"))})";
    }

    /// <summary>SCRUM-1250 (P4): the expression that reads the linked ids of a record as a comma list in ascending order (empty: null).</summary>
    public static string LinksReadSql(AdoptedLinks links, string parentKey)
        => links.Text is { } text   // SCRUM-1069: one line per row
            ? $"(SELECT STRING_AGG(CAST(l.[v] AS nvarchar(max)) + {Literal(links.Separator)} + ISNULL(l.[t], N''), NCHAR(10)) WITHIN GROUP (ORDER BY {(links.Order is null ? "" : "l.[o], ")}l.[v]) FROM (SELECT {links.Key} AS [k], {links.Value} AS [v], {text} AS [t]{(links.Order is { } place ? $", {place} AS [o]" : "")} FROM {links.Links}{Filter(links)}) l WHERE l.[k] = {parentKey})"
            : $"(SELECT STRING_AGG(CAST(l.[v] AS nvarchar(20)), N',') WITHIN GROUP (ORDER BY {(links.Order is null ? "" : "l.[o], ")}l.[v]) FROM (SELECT {links.Key} AS [k], {links.Value} AS [v]{(links.Order is { } order ? $", {order} AS [o]" : "")} FROM {links.Links}{Filter(links)}) l WHERE l.[k] = {parentKey})";

    // SCRUM-1080: the rows of this list only, when several lists share the join table
    private static string Filter(AdoptedLinks links) => links.Where.Count == 0 ? "" : " WHERE 1 = 1" + links.Only("AND");

    /// <summary>
    /// SCRUM-1250 (P1): the view a table-per-type adoption reads: the mapped columns of the child and of the base table (their names unchanged) and the key, joined on the key.
    /// <c>CREATE OR ALTER</c>, so a changed column map re-plans it at the next start.
    /// </summary>
    public static string ViewSql(AdoptedTable table) => $"CREATE OR ALTER VIEW {table.Table} AS {ViewSelect(table)}";

    /// <summary>The select of the view (<see cref="ViewSql"/>).</summary>
    internal static string ViewSelect(AdoptedTable table)
    {
        var parts = table.Parts ?? throw new ArgumentException("The table is not a table-per-type adoption.", nameof(table));
        var plain = new System.Text.RegularExpressions.Regex(@"\[(?:[^\]]|\]\])+\]");
        // every bracketed column a read or a write names: the plain columns, and the ones inside a reference or value-map expression
        var names = table.Columns.Where(c => !table.Children.ContainsKey(c.Key) && !table.Links.ContainsKey(c.Key) && !table.Constants.Contains(c.Key)).SelectMany(c => table.Values.GetValueOrDefault(c.Key) is { } mapped ? [mapped.Column] : plain.Matches(c.Value).Select(m => m.Value))
            .Append(parts.Key).Distinct(StringComparer.Ordinal).ToList();
        var selected = names.Select(n => n == parts.Key ? "c." + n : (table.BaseColumns.Contains(n) ? "b." : "c.") + n);
        return $"SELECT {string.Join(", ", selected)} FROM {parts.Child} c INNER JOIN {parts.Base} b ON b.{parts.BaseKey} = c.{parts.Key}";
    }

    /// <summary>
    /// SCRUM-1250 (P3): the required columns of a new row of <paramref name="side"/> (no null, no database default, not generated) with the values a new entity of its class has
    /// (the initial values its class gives; a time left unset is now), read at each write.
    /// </summary>
    private static Func<IReadOnlyList<(string Column, object? Value)>> NewRowDefaults(IEntityType side)
    {
        var sideStore = StoreObjectIdentifier.Table(side.GetTableName()!, side.GetSchema());
        var required = side.GetProperties().Where(p => !p.IsNullable && !p.IsPrimaryKey() && p.ValueGenerated == ValueGenerated.Never && p.PropertyInfo is not null
                && p.GetDefaultValueSql(sideStore) is null && !p.TryGetDefaultValue(sideStore, out _) && p.GetColumnName(sideStore) is not null)
            .Select(p => (Column: "[" + p.GetColumnName(sideStore)!.Replace("]", "]]") + "]", p.PropertyInfo)).ToList();
        if (required.Count == 0 || side.ClrType.GetConstructor(Type.EmptyTypes) is null) return () => [];
        return () =>
        {
            var fresh = Activator.CreateInstance(side.ClrType);
            return required.Select(r => (r.Column, r.PropertyInfo!.GetValue(fresh) switch { DateTime d when d == default => Clock.Now, Enum e => (object?)e.ToString(), var v => v })).ToList();
        };
    }

    /// <summary>
    /// SCRUM-1302 (A8): the expression that reads a reference on two columns (<paramref name="columns"/>, bracketed) as <c>target/id</c>: with a type column, the target whose type value the
    /// row holds (none of <paramref name="targets"/>: empty); without one, the field's one target. An empty key reads empty.
    /// </summary>
    public static string ReadSql(AdoptedReference columns, IReadOnlyList<string> targets)
    {
        var id = $"CAST({columns.Id} AS nvarchar(20))";
        if (columns.Type is not { } typeColumn) return targets.Count == 0 ? "CAST(NULL AS nvarchar(160))" : $"({Literal(targets[0] + "/")} + {id})";
        var whens = targets.Where(columns.Types.ContainsKey).Select(t => $" WHEN {Literal(columns.Types[t])} THEN {Literal(t + "/")} + {id}").ToList();
        return whens.Count == 0 ? "CAST(NULL AS nvarchar(160))" : $"(CASE {typeColumn}{string.Concat(whens)} END)";
    }

    /// <summary>SCRUM-1302 (A8): the two columns a reference value <c>target/id</c> is written to: the key, and the type value of its target (empty for an empty or unlisted value).</summary>
    public static IReadOnlyList<(string Column, object? Value)> Split(AdoptedReference columns, object? value)
    {
        var parsed = ModelReferences.Parse(value as string);
        var written = new List<(string Column, object? Value)> { (columns.Id, parsed?.Id) };
        if (columns.Type is { } typeColumn) written.Add((typeColumn, parsed is { } r ? columns.Types.GetValueOrDefault(r.Target) : null));
        return written;
    }

    /// <summary>
    /// SCRUM-1302 (A8): the columns a write of the field <paramref name="name"/> sets, with their values: its own column, or the two columns of a reference on an adopted table; SCRUM-1323 (G-WA):
    /// the one column of a field that keeps the entity's stored values, with the stored value.
    /// </summary>
    public static IReadOnlyList<(string Column, object? Value)> WriteColumns(RecordType type, string name, object? value)
    {
        if (type.Adopt is { } adopt && adopt.IsSide(name)) return [];   // SCRUM-1250 (P3, P4): stored outside the record's own row (RecordSideRows writes it)
        if (type.Adopt is not null && TableOf(type.Key) is { } table)
        {
            if (table.Constants.Contains(name)) return [];   // SCRUM-1418: no column (yet)
            if (table.References.GetValueOrDefault(name) is { } reference) return Split(reference, value);
            if (table.Values.GetValueOrDefault(name) is { } stored) return new[] { (stored.Column, stored.Stored(value)) };
        }
        return new[] { (RecordSql.Column(type, name), value) };
    }

    /// <summary>SCRUM-1323 (G-WA): the one column a write of the field <paramref name="name"/> sets (not a reference on two columns), with its value as stored.</summary>
    public static (string Column, object? Value) WriteColumn(RecordType type, string name, object? value) => WriteColumns(type, name, value)[0];

    /// <summary>SCRUM-1418: whether the field's own column is not in the adopted table yet: it reads empty and a save that gives it a value is refused (<see cref="RecordWrites.CheckRequired"/>).</summary>
    public static bool Waits(RecordType type, string field) => type.Adopt?.IsOwn(field) == true && TableOf(type.Key)?.Constants.Contains(field) == true;

    /// <summary>SCRUM-1418: gives every field without an entry in <c>columns</c> its own column of <paramref name="table"/>; one that <paramref name="present"/> lacks (null: not asked) waits.</summary>
    private static void OwnColumns(RecordType type, ModelAdoption adopt, string table, IReadOnlySet<string>? present, Dictionary<string, string> columns, HashSet<string> constants)
    {
        foreach (var field in type.Fields.Where(f => adopt.IsOwn(f.Name)))
        {
            var column = "[" + ModelSql.OwnColumn(field.Name) + "]";
            columns[field.Name] = column;
            if (present?.Contains(table + "." + column) != false) continue;
            columns[field.Name] = $"(SELECT CAST(NULL AS {field.SqlType}))";
            constants.Add(field.Name);
        }
    }

    /// <summary>SCRUM-1350: what a shared stored value of the status field <paramref name="slug"/> needs to find the record's open task: the model and the record's key column; null for another field.</summary>
    private static (string Module, string Model, string Key)? FlowOf(RecordType type, string slug, IReadOnlyDictionary<string, string> columns)
        => type.Field(slug)?.Type == "status" && RecordSql.IsModelKey(type.Key, out var module, out var model) && columns.TryGetValue("id", out var key) ? (module, model, key) : null;

    /// <summary>SCRUM-1323 (G-WA): the expression that reads a column with a value map as the model's slugs: a listed stored value as its slug, any other as stored.</summary>
    public static string ValuesReadSql(string column, IReadOnlyDictionary<string, string> values)
        => ValuesReadSql(column, values, null);

    /// <summary>
    /// SCRUM-1350: the same where several slugs share one stored value (three phases of a flow stored as <c>Assigned</c>, so the readers of the table keep its values): the open task of the record
    /// (<c>[admin].[workflow-task]</c>, written at every entry into a status) says which of them it is in; without one it is the first listed. <paramref name="flow"/> names the model and the
    /// record's key column (null: a shared value reads as its first slug). The inner select renames the task's columns, so the key binds to the record's own table, as <see cref="ChildReadSql"/>.
    /// </summary>
    public static string ValuesReadSql(string column, IReadOnlyDictionary<string, string> values, (string Module, string Model, string Key)? flow)
    {
        if (values.Count == 0) return column;
        var whens = values.GroupBy(v => v.Value, StringComparer.Ordinal).Select(g =>
        {
            var slugs = g.Select(v => v.Key).ToList();
            if (slugs.Count == 1 || flow is not { } f) return $" WHEN {Literal(g.Key)} THEN {Literal(slugs[0])}";
            var open = $"SELECT [id] AS [i], [record] AS [r], [status] AS [s] FROM [admin].[workflow-task] WHERE [module] = {Literal(f.Module)} AND [model] = {Literal(f.Model)} AND [closed-at] IS NULL AND [status] IN ({string.Join(", ", slugs.Select(Literal))})";
            return $" WHEN {Literal(g.Key)} THEN COALESCE((SELECT TOP (1) t.[s] FROM ({open}) t WHERE t.[r] = {f.Key} ORDER BY t.[i] DESC), {Literal(slugs[0])})";
        });
        return $"(CASE {column}{string.Concat(whens)} ELSE {column} END)";
    }

    /// <summary>
    /// SCRUM-1323 (G-WA): whether the record has the system column the engine names <paramref name="name"/> (camel case, <see cref="RecordSql.SystemName"/>): a record type and a model with its own
    /// table have every one; an adopted model the ones it maps to a property (a writable one maps the ones its table lacks to null).
    /// </summary>
    public static bool HasSystem(RecordType type, string name)
        => type.Adopt is null || TableOf(type.Key) is { } table && table.Columns.ContainsKey(RecordSql.SystemName(type, name)) && !table.Constants.Contains(RecordSql.SystemName(type, name));   // SCRUM-1250 (P2): a constant is no column

    /// <summary>
    /// SCRUM-1250: the time of a stamp, as SQL: UTC on the engine's own tables; the local time of the application on an adopted table, as the EF services stamp it (<c>Clock.Now</c>, not the
    /// clock of the database server, which may run in another time zone).
    /// </summary>
    public static string Now(RecordType type)
        => type.Adopt is null ? "SYSUTCDATETIME()" : $"CAST(N'{Clock.Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff", CultureInfo.InvariantCulture)}' AS datetime2)";

    /// <summary>
    /// SCRUM-1323 (G-WA): the change stamp of an update, <c>, [UpdatedAtUtc] = SYSUTCDATETIME(), [UpdatedBy] = @p0</c> with <paramref name="user"/> the parameter (or literal) of the user: only the
    /// columns the record has (<see cref="HasSystem"/>), so an adopted table without them is updated without them. Starts with a comma when not empty.
    /// </summary>
    public static string Stamp(RecordType type, string user)
        => (HasSystem(type, "updatedAtUtc") ? $", {RecordSql.Sys(type, "updatedAtUtc")} = {Now(type)}" : "") + (HasSystem(type, "updatedBy") ? $", {RecordSql.Sys(type, "updatedBy")} = {user}" : "");

    /// <summary>Whether a field type fits a property's CLR type (nullable or not).</summary>
    public static bool Fits(string? type, Type clr)
    {
        var t = Nullable.GetUnderlyingType(clr) ?? clr;
        return type switch
        {
            "number" or "lookup" => t == typeof(int) || t == typeof(long) || t == typeof(short),
            "decimal" => t == typeof(decimal) || t == typeof(double) || t == typeof(float),
            "date" or "datetime" => t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(DateOnly),
            "bool" => t == typeof(bool),
            _ => t == typeof(string),
        };
    }

    private static bool IsScalar(Type clr)
    {
        var t = Nullable.GetUnderlyingType(clr) ?? clr;
        return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) || t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(DateOnly) || t == typeof(Guid);
    }

    private static string Bracket(string name) => "[" + name.Replace("]", "]]") + "]";

    private static string TableName(IEntityType t) => $"{Bracket(t.GetSchema() ?? "dbo")}.{Bracket(t.GetTableName()!)}";

    /// <summary>
    /// SCRUM-1250 (wave 2f): the table of a table-only adoption, read from the definition (no EF entity, no catalog row): the bracketed names of the table, the key and every mapped column; a
    /// table-per-type store reads the view over the child and the base table like an entity with a <c>base</c>. A name is a plain identifier (checked by <see cref="Validate"/>; here again
    /// before it is bracketed). The side tables of a child or link field still resolve from the EF model by their entity name.
    /// </summary>
    private static (AdoptedTable? Table, IReadOnlyList<string> Problems) ResolveTable(RecordType type, ModelAdoption adopt, AdoptedStore store, IModel model, string where, IReadOnlySet<string>? present)
    {
        if (!AdoptedStore.IsIdentifier(store.Name) || !AdoptedStore.IsIdentifier(store.Schema) || !AdoptedStore.IsIdentifier(store.Key)) return (null, [$"{where}: the table name is not a plain identifier."]);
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
        if (!AdoptedStore.IsIdentifier(baseStore.Name) || !AdoptedStore.IsIdentifier(baseStore.Schema) || !AdoptedStore.IsIdentifier(baseStore.Key)) return (null, [$"{where}: the base table name is not a plain identifier."]);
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
    /// What <paramref name="adopt"/> reads from one table, by the column <paramref name="columnOf"/> finds for a name (it notes a problem when there is none): each field, the constants, the stored
    /// values, the references, the side tables and the model's own columns. With a problem the table is not used.
    /// </summary>
    private static AdoptedTable Mapped(RecordType type, ModelAdoption adopt, IModel model, string where, string tableName, string key, Func<string, string?> columnOf, IReadOnlySet<string>? present,
        List<string> problems)
    {
        var columns = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (slug, name) in adopt.Columns.Concat(adopt.System).Append(new KeyValuePair<string, string>("id", key)))
            if (columnOf(name) is { } column) columns[slug] = column;
        // SCRUM-1250 (P2): a required system column the table lacks reads a constant
        var constants = Required.Where(adopt.Absent.Contains).ToHashSet(StringComparer.Ordinal);
        foreach (var slug in constants) columns[slug] = ConstantSql(slug);
        // SCRUM-1323 (G-WA): a field that keeps the entity's stored values reads as the model's slugs and is written as stored
        var values = new Dictionary<string, AdoptedValues>(StringComparer.Ordinal);
        foreach (var (slug, map) in adopt.Values)
        {
            if (columnOf(map.Column) is not { } valueColumn) continue;
            values[slug] = map with { Column = valueColumn };
            columns[slug] = ValuesReadSql(valueColumn, map.Values, FlowOf(type, slug, columns));
        }
        // SCRUM-1302 (A8): a reference on two columns reads as target/id and is written to both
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
    /// Resolves the table of the adopted model <paramref name="type"/> from the EF metadata (<paramref name="model"/>) of its catalog entity and records it (<see cref="TableOf"/>); the
    /// problems (an entity that is not in the catalog or not mapped, a property that is not a mapped column) are reported and the model is left unresolved (its reads fail closed).
    /// </summary>
    /// <remarks>SCRUM-1418: <paramref name="present"/>: the own columns the database has, as <c>[schema].[table].[x-slug]</c>; null when it was not asked (every one counts as there).</remarks>
    public static IReadOnlyList<string> Register(RecordType type, EntityCatalog catalog, IModel model, IReadOnlySet<string>? present = null)
    {
        var (table, problems) = Resolve(type, catalog, model, present);
        if (table is not null) Set(type.Key, table);
        return problems;
    }

    /// <summary>What <see cref="Register"/> records, without recording it (SCRUM-1418: the schema plans a draft by it); no table when the adoption is refused.</summary>
    public static (AdoptedTable? Table, IReadOnlyList<string> Problems) Resolve(RecordType type, EntityCatalog catalog, IModel model, IReadOnlySet<string>? present = null)
    {
        if (type.Adopt is not { } adopt) return (null, []);
        var where = $"model {type.Key}: adopt";
        if (AdoptedTables.Refused(type.Key, adopt, catalog, model) is { } refused) return (null, [$"{where}: {refused}"]);   // SCRUM-1398
        if (adopt.Store is { } named) return ResolveTable(type, adopt, named, model, where, present);   // SCRUM-1250 (wave 2f): no entity, the definition names the table
        if (catalog.Get(adopt.Entity) is not { } entity || model.FindEntityType(entity.ClrType) is not { } efType || efType.GetTableName() is not { } tableName)
            return (null, [$"{where}: '{adopt.Entity}' is not a mapped entity of the catalog."]);
        var store = StoreObjectIdentifier.Table(tableName, efType.GetSchema());
        var problems = new List<string>();
        // SCRUM-1250 (P1): a table-per-type entity: each property is a column of the child table or of the base table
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
        // SCRUM-1250 (P1): the model reads the view [module].[model]; the writes go to the two real tables
        if (!RecordSql.IsModelKey(type.Key, out var moduleSlug, out var modelSlug)) return (null, [$"{where}: only a model adopts an entity over two tables."]);
        var key = mapped.Columns["id"];
        if (baseType.FindProperty(entity.KeyProperty)?.GetColumnName(baseStore!.Value) is not { } baseKeyName) return (null, [$"{where}: the key of {entity.Name} is not a column of its base table."]);
        baseColumns.Remove(key);
        if (childColumns.FirstOrDefault(c => c != key && baseColumns.Contains(c)) is { } twice)
            return (null, [$"{where}: the column {twice} is mapped in both tables of {entity.Name}; the view cannot carry both under one name."]);
        var table = mapped with
        {
            Table = ModelSql.Table(moduleSlug, modelSlug), BaseColumns = baseColumns, Parts = new AdoptedParts(TableName(efType), TableName(baseType), key, Bracket(baseKeyName)),
        };
        return (table, adopt.Write ? Unfilled(where, adopt, baseType, baseStore!.Value, baseColumns, Bracket(baseKeyName)) : []);
    }

    /// <summary>A base column that takes no null, has no default and is not mapped makes every insert fail: said at start (the model still reads); SCRUM-1418: one a field left got a default</summary>
    private static List<string> Unfilled(string where, ModelAdoption adopt, IEntityType baseType, StoreObjectIdentifier store, HashSet<string> baseColumns, string key)
    {
        var left = adopt.Earlier is not { } earlier ? [] : earlier.Columns.Values.Concat(earlier.Values.Values.Select(v => v.Column)).Concat(earlier.References.Values.SelectMany(r => new[] { r.Id, r.Type ?? r.Id })).ToHashSet(StringComparer.Ordinal);
        return baseType.GetProperties().Where(p => !p.IsNullable && !left.Contains(p.Name) && p.ValueGenerated == ValueGenerated.Never && p.GetDefaultValueSql(store) is null && !p.TryGetDefaultValue(store, out _)
                && p.GetColumnName(store) is { } name && !baseColumns.Contains(Bracket(name)) && Bracket(name) != key)
            .Select(p => $"{where}: base column '{p.GetColumnName(store)}' is required and not mapped.").ToList();
    }
}
