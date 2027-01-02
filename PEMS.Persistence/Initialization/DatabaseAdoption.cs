using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;

namespace PEMS.Persistence.Initialization;

/// <summary>Takes up a database that lost its migration history (restored without the table of it). It must equal the state this version leaves: its own record
/// of the last update names the newest migration of this version, and every table and column of this version is there with its type. Then the history is
/// written; nothing else is changed. A database of another version is taken up by that version of the program.</summary>
internal static partial class DatabaseAdoption
{
    [GeneratedRegex(@"^float\((\d+)\)$")]
    private static partial Regex FloatOf();

    /// <summary>Why it cannot be taken up, a text and its values; null when it can.</summary>
    public static async Task<(string Text, object[] Values)?> RefusalAsync(PEMSDbContext db, CancellationToken ct)
    {
        var runs = await AdminDb.RowsAsync(db, """
            IF OBJECT_ID(N'[dbo].[DatabaseUpdateRuns]', N'U') IS NOT NULL
              SELECT TOP (1) [ToMigration] FROM [dbo].[DatabaseUpdateRuns] WHERE [Succeeded] = 1 ORDER BY [StartedAtUtc] DESC;
            """, [], ct);
        if (runs is not [[string last]]) return ("database.adopt.noRecord", []);
        var newest = db.Database.GetMigrations().Last();
        if (last != newest) return ("database.adopt.otherVersion", [last, newest]);
        var missing = Missing(Expected(db.GetService<IDesignTimeModel>().Model), await ColumnsAsync(db, ct));
        return missing.Count == 0 ? null : ("database.adopt.differs", [missing.Count, string.Join(", ", missing.Take(5))]);
    }

    /// <summary>Writes the history of this version; returns how many migrations.</summary>
    public static async Task<int> WriteAsync(PEMSDbContext db, CancellationToken ct)
    {
        var history = db.Database.GetService<IHistoryRepository>();
        var migrations = db.Database.GetMigrations().ToList();
        var rows = string.Join('\n', migrations.Select(id => history.GetInsertScript(new HistoryRow(id, ProductInfo.GetVersion()))));
        await AdminDb.TogetherAsync(db, async () =>
        {
            await AdminDb.ExecuteAsync(db, history.GetCreateIfNotExistsScript(), [], ct);
            return await AdminDb.ExecuteAsync(db, rows, [], ct);
        }, ct);
        return migrations.Count;
    }

    /// <summary>The columns that are not there, or of another type. What a database has beside them does not count.</summary>
    public static IReadOnlyList<string> Missing(IEnumerable<(string Column, string Type)> expected, IReadOnlyDictionary<string, string> actual)
        => expected.Where(e => !actual.TryGetValue(e.Column, out var type) || type != Plain(e.Type)).Select(e => e.Column).ToList();

    private static IEnumerable<(string Column, string Type)> Expected(IModel model)
        => model.GetRelationalModel().Tables.Where(t => !t.IsExcludedFromMigrations)
            .SelectMany(t => t.Columns.Select(c => ($"{t.Schema ?? "dbo"}.{t.Name}.{c.Name}", c.StoreType)));

    /// <summary>A type as the server tells it.</summary>
    private static string Plain(string type)
    {
        var plain = type.ToLowerInvariant().Replace(" ", "", StringComparison.Ordinal)
            .Replace("rowversion", "timestamp", StringComparison.Ordinal);
        if (plain.Contains("time", StringComparison.Ordinal)) return plain.Replace("(7)", "", StringComparison.Ordinal);   // the precision of a time that names none
        return FloatOf().Match(plain) is { Success: true } bits ? int.Parse(bits.Groups[1].Value, CultureInfo.InvariantCulture) <= 24 ? "real" : "float" : plain;
    }

    private static async Task<Dictionary<string, string>> ColumnsAsync(PEMSDbContext db, CancellationToken ct)
    {
        var rows = await AdminDb.RowsAsync(db, """
            SELECT CONCAT(SCHEMA_NAME(t.[schema_id]), N'.', t.[name], N'.', c.[name]), CASE
              WHEN n.[name] IN (N'nvarchar', N'nchar') THEN CONCAT(n.[name], N'(',
                CASE c.[max_length] WHEN -1 THEN N'max' ELSE CONVERT(nvarchar(10), c.[max_length] / 2) END, N')')
              WHEN n.[name] IN (N'varchar', N'char', N'varbinary', N'binary') THEN CONCAT(n.[name], N'(',
                CASE c.[max_length] WHEN -1 THEN N'max' ELSE CONVERT(nvarchar(10), c.[max_length]) END, N')')
              WHEN n.[name] IN (N'decimal', N'numeric') THEN CONCAT(n.[name], N'(', c.[precision], N',', c.[scale], N')')
              WHEN n.[name] IN (N'datetime2', N'datetimeoffset', N'time') AND c.[scale] <> 7 THEN CONCAT(n.[name], N'(', c.[scale], N')')
              ELSE n.[name] END
            FROM sys.tables t JOIN sys.columns c ON c.[object_id] = t.[object_id] JOIN sys.types n ON n.[user_type_id] = c.[system_type_id];
            """, [], ct);
        return rows.ToDictionary(r => (string)r[0]!, r => (string)r[1]!, StringComparer.OrdinalIgnoreCase);
    }
}
