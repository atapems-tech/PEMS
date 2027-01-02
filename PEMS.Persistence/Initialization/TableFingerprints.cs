using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace PEMS.Persistence.Initialization;

/// <summary>What the tables of a database held at one moment: the rows of each table and a checksum of each column. Two moments are compared to prove that an
/// update kept the data (docs/guidelines/01 section 3). The checksum of a column is the sum of the hashes of value and row key, so the order of the rows does
/// not count, and a value that moved to another row does. It reads every row once.</summary>
public static class TableFingerprints
{
    /// <param name="Rows">How many rows the table has.</param>
    /// <param name="Columns">Name to type and checksum; the checksum is null when no row has a value.</param>
    public sealed record Table(long Rows, IReadOnlyDictionary<string, (string Type, long? Checksum)> Columns);

    // what the server works out itself, and what has no bytes to hash
    private static readonly HashSet<string> NotRead = new(StringComparer.Ordinal) { "timestamp", "text", "ntext", "image", "geography", "geometry", "hierarchyid" };

    /// <summary>Every table by <c>schema.table</c>. Without <paramref name="byRow"/> a checksum does not know the row of a value, so two databases that gave their
    /// rows other numbers can be compared.</summary>
    public static async Task<Dictionary<string, Table>> ReadAsync(SqlConnection connection, int commandTimeoutSeconds = 600, CancellationToken ct = default, bool byRow = true)
    {
        var found = new Dictionary<string, Table>(StringComparer.Ordinal);
        foreach (var table in (await ColumnsAsync(connection, ct)).GroupBy(c => c.Table))
            found[table.Key] = await ReadAsync(connection, [.. table.Select(c => c with { InKey = c.InKey && byRow })], commandTimeoutSeconds, ct);
        return found;
    }

    /// <summary>What is missing or different afterwards, one line each: a table, rows, a column, or the values of a column that kept its type. A table with more
    /// rows than before is compared by its number only, and rows that lie in the archive now (<see cref="Definitions.Archive"/>) are not lost. <paramref
    /// name="meant"/> names what may differ (table, column; no column: the whole table); without <paramref name="values"/> other values do not count.</summary>
    public static IReadOnlyList<string> Lost(IReadOnlyDictionary<string, Table> before, IReadOnlyDictionary<string, Table> after, Func<string, string?, bool>? meant = null,
        bool values = true)
    {
        var lost = new List<string>();
        static long Archived(IReadOnlyDictionary<string, Table> at, string table) => at.TryGetValue("archive." + table, out var kept) ? kept.Rows : 0;
        foreach (var (name, old) in before.Where(t => meant?.Invoke(t.Key, null) != true).OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            var archived = Archived(after, name) - Archived(before, name);
            if (!after.TryGetValue(name, out var now))
            {
                if (!after.ContainsKey("archive." + name) || archived < old.Rows) lost.Add($"{name}: the table is gone");
            }
            else if (now.Rows + archived < old.Rows) lost.Add($"{name}: {old.Rows} rows before, {now.Rows} now");
            else lost.AddRange(old.Columns.Where(c => meant?.Invoke(name, c.Key) != true).Select(c => Lost(c.Value, now, c.Key, values ? old.Rows : -1)).OfType<string>().Select(why => $"{name}.{why}"));
        }
        return lost;
    }

    /// <summary>What the texts of migrations may change: a table one of them drops or takes rows from, a column one names together with its table, and the records
    /// of the updates themselves.</summary>
    public static Func<string, string?, bool> NamedIn(IReadOnlyList<string> texts) => (table, column) =>
    {
        var name = table.Split('.', 2)[1];
        if (name is "__EFMigrationsHistory" or "DatabaseUpdateRuns") return true;
        return texts.Any(text => Names(text, name) && (column is null ? Takes.Any(word => text.Contains(word, StringComparison.Ordinal)) : Names(text, column)));
    };

    /// <summary>The statements of a script, each with what it declares.</summary>
    public static IReadOnlyList<string> Batches(string script) => script.ReplaceLineEndings("\n").Split("\nGO\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static readonly string[] Takes = ["DropTable", "DROP TABLE", "DeleteData", "DELETE FROM"];

    private static bool Names(string text, string name) => Regex.IsMatch(text, $@"\b{Regex.Escape(name)}\b");

    private static string? Lost((string Type, long? Checksum) old, Table now, string column, long rows)
        => !now.Columns.TryGetValue(column, out var here) ? $"{column}: the column is gone"
            : now.Rows == rows && here.Type == old.Type && here.Checksum != old.Checksum ? $"{column}: other values" : null;

    private static async Task<List<(string Table, string Column, string Type, bool InKey)>> ColumnsAsync(SqlConnection connection, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT s.name, t.name, c.name, TYPE_NAME(c.system_type_id), c.precision, c.scale,
                   (SELECT COUNT(*) FROM sys.index_columns k JOIN sys.indexes i ON i.object_id = k.object_id AND i.index_id = k.index_id
                    WHERE i.is_primary_key = 1 AND k.object_id = c.object_id AND k.column_id = c.column_id)
            FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id JOIN sys.columns c ON c.object_id = t.object_id
            WHERE t.is_ms_shipped = 0 AND c.is_computed = 0 ORDER BY s.name, t.name, c.column_id
            """;
        var columns = new List<(string, string, string, bool)>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            if (!reader.IsDBNull(3) && !NotRead.Contains(reader.GetString(3)))
                columns.Add(($"{reader.GetString(0)}.{reader.GetString(1)}", reader.GetString(2), $"{reader.GetString(3)}({reader.GetByte(4)},{reader.GetByte(5)})", reader.GetInt32(6) > 0));
        return columns;
    }

    private static async Task<Table> ReadAsync(SqlConnection connection, IReadOnlyList<(string Table, string Column, string Type, bool InKey)> columns, int timeout, CancellationToken ct)
    {
        static string Quoted(string name) => $"[{name.Replace("]", "]]")}]";
        static string Bytes(string column) => $"CONVERT(varbinary(max), t.{Quoted(column)})";
        var key = string.Join(" + 0x1F + ", columns.Where(c => c.InKey).Select(c => Bytes(c.Column)).DefaultIfEmpty("0x"));
        var name = columns[0].Table.Split('.', 2);
        await using var command = connection.CreateCommand();
        command.CommandTimeout = timeout;
        command.CommandText = $"SELECT COUNT_BIG(*), {string.Join(", ", columns.Select(c => $"SUM(CONVERT(bigint, CONVERT(binary(4), HASHBYTES('SHA2_256', {Bytes(c.Column)} + r.[Key]))))"))} "
            + $"FROM {Quoted(name[0])}.{Quoted(name[1])} t CROSS APPLY (SELECT {key} AS [Key]) r";
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new(reader.GetInt64(0), columns.Select((c, i) => (c.Column, c.Type, Sum: reader.IsDBNull(i + 1) ? null : (long?)Convert.ToInt64(reader.GetValue(i + 1), CultureInfo.InvariantCulture)))
            .ToDictionary(c => c.Column, c => (c.Type, c.Sum), StringComparer.Ordinal));
    }
}
