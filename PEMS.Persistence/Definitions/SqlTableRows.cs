using System.Globalization;
using PEMS.Application.Common;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Definitions;

/// <summary>The rows of a table on SQL Server, in the running transaction of the context.</summary>
public sealed class SqlTableRows : TableRows
{
    private const string ColumnsSql = """
        SELECT CASE WHEN c.[object_id] = OBJECT_ID(@p0) THEN 0 ELSE 1 END, c.[name], y.[name], c.[is_nullable], c.[max_length],
            CAST(CASE WHEN c.[default_object_id] <> 0 THEN 1 ELSE 0 END AS bit),
            CAST(CASE WHEN c.[is_identity] = 1 OR c.[is_computed] = 1 THEN 1 ELSE 0 END AS bit),
            (SELECT TOP (1) k.[key_ordinal] FROM sys.indexes i INNER JOIN sys.index_columns k ON k.[object_id] = i.[object_id] AND k.[index_id] = i.[index_id]
                WHERE i.[object_id] = c.[object_id] AND i.[is_primary_key] = 1 AND k.[column_id] = c.[column_id])
        FROM sys.columns c INNER JOIN sys.types y ON y.[user_type_id] = c.[system_type_id]
        WHERE c.[object_id] IN (OBJECT_ID(@p0), OBJECT_ID(@p1)) ORDER BY c.[name];
        """;

    private const string AuditSql = "INSERT INTO [dbo].[AuditLogs] ([EntityName], [EntityKeyValue], [Action], [ChangedFieldsSummary], [UserId], [UserName], "
        + "[Timestamp], [IsAIAssisted]) SELECT {0}, CAST([id] AS nvarchar(100)), {1}, {2}, {3}, {4}, {5}, 0 FROM @done; SELECT [id] FROM @done;";

    private readonly PEMSDbContext _db;
    private readonly IReadOnlySet<string> _inBase;
    private readonly string _firstKey;

    private SqlTableRows(PEMSDbContext db, NamedTable table, IEnumerable<TableColumn> columns, IReadOnlySet<string> inBase, string firstKey)
        : base(table, columns) => (_db, _inBase, _firstKey) = (db, inBase, firstKey);

    /// <summary>The rows of the table <paramref name="name"/> stands for; null when it stands for none the database has.</summary>
    public static async Task<TableRows?> OfAsync(PEMSDbContext db, string? name, CancellationToken ct)
    {
        if (NamedTable.Of(db.Model, name) is not { } table) return null;
        var inBase = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var columns = new List<TableColumn>();
        string? firstKey = null;
        foreach (var row in await AdminDb.RowsAsync(db, ColumnsSql, [Place(table), table.Base is { } parent ? Place(parent) : null], ct))
        {
            var (first, column) = ((int)row[0]! == 1, (string)row[1]!);
            if (!first && Convert.ToInt32(row[7] ?? 0, CultureInfo.InvariantCulture) == 1) firstKey = column;
            if (first && column == table.Base!.Key) continue;   // the key of the first part is the one of the row
            var part = first ? table.Base! : table;
            if (TypeOf((string)row[2]!) is not { } type || SecretColumns.Contains(db.Model, part.Schema, part.Table, column)) continue;
            var required = !(bool)row[3]!;
            var length = Convert.ToInt32(row[4], CultureInfo.InvariantCulture);
            columns.Add(new(column, required || !type.IsValueType ? type : typeof(Nullable<>).MakeGenericType(type), required,
                type != typeof(string) || length < 0 ? null : ((string)row[2]!).StartsWith('n') ? length / 2 : length, (bool)row[5]!, (bool)row[6]!));
            if (first) inBase.Add(column);
        }
        return firstKey is null ? null : new SqlTableRows(db, table, columns, inBase, firstKey);
    }

    public override async Task<List<Dictionary<string, object?>>> ReadAsync(IReadOnlyCollection<string> names, IReadOnlyDictionary<string, object?> where,
        CancellationToken ct)
    {
        var asked = (names.Count == 0 ? Columns.Values : names.Append(_firstKey).Select(Column)).Distinct().ToList();
        var parameters = new List<object?>();
        var held = where.Select(w => (Column: Column(w.Key), Value: Column(w.Key).Fit(w.Value))).Select(w => w.Value is null ? $"{In(w.Column)} IS NULL"
            : $"{In(w.Column)} = {AdminDb.Param(parameters, w.Value)}").ToList();
        var sql = $"SELECT {string.Join(", ", asked.Select(In))} FROM {Place(Table)} t"
            + (Table.Base is { } b ? $" INNER JOIN {Place(b)} b ON b.{Bracket(b.Key!)} = t.{Bracket(_firstKey)}" : "")
            + (held.Count > 0 ? " WHERE " + string.Join(" AND ", held) : "") + $" ORDER BY t.{Bracket(_firstKey)};";
        return (await AdminDb.RowsAsync(_db, sql, parameters, ct)).Select(row => asked.Select((c, i) => (c.Name, Value: row[i]))
            .ToDictionary(c => c.Name, c => c.Value, StringComparer.OrdinalIgnoreCase)).ToList();
    }

    public override async Task<int> InsertAsync(IReadOnlyDictionary<string, object?> values, CancellationToken ct)
    {
        var row = new Dictionary<TableColumn, object?>();
        var given = new Dictionary<string, object?>(values, StringComparer.OrdinalIgnoreCase);
        foreach (var column in Columns.Values.Where(c => !c.IsMade))
            if (given.TryGetValue(column.Name, out var value)) row[column] = column.Fit(value);
            else if ((Table.Defaults.GetValueOrDefault(column.Name) is { } said ? column.Fit(said) : column.AtFirst) is { } first) row[column] = first;
        if (Columns.GetValueOrDefault("CreatedDate") is { IsRequired: true } created) row[created] = Clock.Now;
        foreach (var stamp in Stamps("CreatedBy", "ModifiedBy")) row[stamp] = Actor;

        var parameters = new List<object?>();
        string Insert(string place, string key, bool first)
        {
            var own = row.Where(c => _inBase.Contains(c.Key.Name) == first && (first || Table.Base is null || c.Key.Name != _firstKey)).ToList();
            var (names, marks) = (own.Select(c => Bracket(c.Key.Name)).ToList(), own.Select(c => AdminDb.Param(parameters, c.Value)).ToList());
            if (!first && Table.Base is not null) (names, marks) = ([Bracket(_firstKey), .. names], ["(SELECT [id] FROM @done)", .. marks]);
            var output = first || Table.Base is null ? $" OUTPUT INSERTED.{Bracket(key)} INTO @done" : "";
            return $"INSERT INTO {place} ({string.Join(", ", names)}){output} VALUES ({string.Join(", ", marks)}); ";
        }
        var sql = (Table.Base is { } b ? Insert(Place(b), b.Key!, first: true) : "") + Insert(Place(Table), _firstKey, first: false);
        return (await WriteAsync(sql, parameters, "Insert",
            PEMSDbContext.IsSensitive(Name) ? string.Join("; ", row.Select(c => $"{c.Key.Name}={c.Value}")) : null, ct))[0];
    }

    public override async Task UpdateAsync(int id, IReadOnlyDictionary<string, object?> values, CancellationToken ct)
    {
        PEMSDbContext.RefuseAppendOnly(Name);
        var stamps = Stamps("ModifiedBy").ToList();
        if ((await ReadAsync(PEMSDbContext.IsSensitive(Name) ? [] : [.. values.Keys, .. stamps.Select(c => c.Name)],
            new Dictionary<string, object?> { [_firstKey] = id }, ct)).FirstOrDefault() is not { } stored) return;
        var changed = values.Select(v => (Column: Column(v.Key), New: Column(v.Key).Fit(v.Value))).Where(c => !Equals(stored[c.Column.Name], c.New)).ToList();
        if (changed.Count == 0) return;
        changed.AddRange(stamps.Where(c => !Equals(stored[c.Name], Actor)).Select(c => (c, (object?)Actor)));
        IEnumerable<string> said = changed.Select(c => $"{c.Column.Name}: {stored[c.Column.Name] ?? "null"} -> {c.New ?? "null"}")
            .Order(StringComparer.Ordinal);
        // whose right it is: the row a sensitive change belongs to
        if (PEMSDbContext.IsSensitive(Name))
            said = [.. said, .. stored.Where(c => c.Key.EndsWith("Id", StringComparison.Ordinal) && !values.ContainsKey(c.Key))
                .Select(c => $"{c.Key}={c.Value}")];

        var parameters = new List<object?> { id };
        var sql = "INSERT INTO @done VALUES (@p0); ";
        foreach (var part in changed.GroupBy(c => _inBase.Contains(c.Column.Name)))
        {
            var (place, key) = part.Key ? (Place(Table.Base!), Table.Base!.Key!) : (Place(Table), _firstKey);
            sql += $"UPDATE {place} SET {string.Join(", ", part.Select(c => $"{Bracket(c.Column.Name)} = {AdminDb.Param(parameters, c.New)}"))} "
                + $"WHERE {Bracket(key)} = @p0; ";
        }
        await WriteAsync(sql, parameters, "Update", string.Join(" | ", said), ct);
    }

    /// <summary>Runs a write that puts its keys in <c>@done</c>, and its audit rows with it.</summary>
    private Task<List<int>> WriteAsync(string sql, List<object?> parameters, string action, string? changes, CancellationToken ct)
        => AdminDb.TogetherAsync(_db, async () =>
        {
            var marks = new object?[] { Name, action, changes, _db.CurrentUserId, Actor, Clock.Now }
                .Select(v => (object)AdminDb.Param(parameters, v)).ToArray();
            var rows = await AdminDb.RowsAsync(_db, "SET NOCOUNT ON; DECLARE @done TABLE ([id] int); " + sql
                + string.Format(CultureInfo.InvariantCulture, AuditSql, marks), parameters, ct);
            return rows.Select(r => (int)r[0]!).ToList();
        }, ct);

    private string Actor => ActorName.Resolve(_db.CurrentUserName);

    // the columns every table of the shared base has
    private IEnumerable<TableColumn> Stamps(params string[] names) => Columns.ContainsKey("TenantId") ? names.Where(Columns.ContainsKey).Select(Column) : [];

    private string In(TableColumn column) => (_inBase.Contains(column.Name) ? "b." : "t.") + Bracket(column.Name);
    private static string Place(NamedTable table) => $"{Bracket(table.Schema)}.{Bracket(table.Table)}";
    private static string Bracket(string name) => $"[{name.Replace("]", "]]", StringComparison.Ordinal)}]";

    private static Type? TypeOf(string sql) => sql switch
    {
        "int" => typeof(int),
        "bigint" => typeof(long),
        "bit" => typeof(bool),
        "decimal" or "numeric" or "money" => typeof(decimal),
        "float" => typeof(double),
        "date" or "datetime" or "datetime2" => typeof(DateTime),
        "time" => typeof(TimeSpan),
        "nvarchar" or "varchar" or "nchar" or "char" => typeof(string),
        _ => null,   // a row version, a file: no definition reads or writes them
    };
}
