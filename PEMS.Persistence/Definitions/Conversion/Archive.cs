using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Definitions;

/// <summary>The schema <c>[archive]</c>: what an installation still holds and no version reads any more. Nothing is deleted. Rows go into a table with the name of
/// theirs (<c>[archive].[dbo.Permissions]</c>), a table moves as it is. The statement that brings it back is kept with those of the conversions
/// (<see cref="ConversionStep"/>); tools/definitions/archive-undo.sql runs them.</summary>
public static class Archive
{
    private const string Schema = "IF SCHEMA_ID(N'archive') IS NULL EXEC(N'CREATE SCHEMA [archive]');";

    /// <summary>False on a database whose login may not make the schema: then nothing is moved.</summary>
    public static async Task<bool> IsOpenAsync(PEMSDbContext db, CancellationToken ct)
        => db.Database.IsSqlServer() && Convert.ToInt32(await AdminDb.RunAsync(db,
            "SELECT CASE WHEN SCHEMA_ID(N'archive') IS NOT NULL OR HAS_PERMS_BY_NAME(NULL, N'DATABASE', N'CREATE SCHEMA') = 1 THEN 1 ELSE 0 END;", [],
            command => command.ExecuteScalarAsync(ct), ct), System.Globalization.CultureInfo.InvariantCulture) == 1;

    /// <summary>Moves the rows of <typeparamref name="T"/> that meet <paramref name="where"/>; how many.</summary>
    public static async Task<int> RowsAsync<T>(PEMSDbContext db, string step, string where, CancellationToken ct) where T : class
    {
        var entity = db.Model.FindEntityType(typeof(T))!;
        var (schema, name) = (entity.GetSchema() ?? "dbo", entity.GetTableName()!);
        var (from, to) = ($"[{schema}].[{name}]", $"[archive].[{schema}.{name}]");
        var held = string.Join(", ", entity.GetProperties().Where(p => p.GetComputedColumnSql() is null)
            .Select(p => p.GetColumnName(StoreObjectIdentifier.Table(name, entity.GetSchema()))).OfType<string>().Select(c => $"[{c}]"));
        // over UNION ALL the copy has no identity of its own
        await AdminDb.ExecuteAsync(db, $"{Schema} IF OBJECT_ID(N'{to}', N'U') IS NULL "
            + $"SELECT {held} INTO {to} FROM {from} WHERE 1 = 0 UNION ALL SELECT {held} FROM {from} WHERE 1 = 0;", [], ct);
        var moved = await AdminDb.ExecuteAsync(db, $"INSERT INTO {to} ({held}) SELECT {held} FROM {from} WHERE {where};", [], ct);
        if (moved <= 0) return 0;
        await AdminDb.ExecuteAsync(db, $"DELETE FROM {from} WHERE {where};", [], ct);
        string Numbered(string on) => $"IF OBJECTPROPERTY(OBJECT_ID(N'{from}'), 'TableHasIdentity') = 1 SET IDENTITY_INSERT {from} {on};";
        await ConversionStep.KeepAsync(db, step, $"{Numbered("ON")} INSERT INTO {from} ({held}) SELECT {held} FROM {to}; {Numbered("OFF")} DELETE FROM {to};", null, ct);
        return moved;
    }

    /// <summary>Moves a table with its rows, unless it is not there or another table, view or routine reads it.</summary>
    public static async Task<bool> TableAsync(PEMSDbContext db, string step, string schema, string name, CancellationToken ct)
    {
        var table = $"[{schema}].[{name}]";
        var free = await AdminDb.RunAsync(db, $"""
            SELECT CASE WHEN OBJECT_ID(N'{table}', N'U') IS NOT NULL AND OBJECT_ID(N'[archive].[{schema}.{name}]') IS NULL
              AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE [referenced_object_id] = OBJECT_ID(N'{table}') AND [parent_object_id] <> [referenced_object_id])
              AND NOT EXISTS (SELECT 1 FROM sys.sql_expression_dependencies d JOIN sys.objects o ON o.[object_id] = d.[referencing_id]
                WHERE d.[referenced_id] = OBJECT_ID(N'{table}') AND o.[type] IN ('V', 'P', 'FN', 'IF', 'TF', 'TR')) THEN 1 ELSE 0 END;
            """, [], command => command.ExecuteScalarAsync(ct), ct);
        if (free is not 1) return false;
        await AdminDb.ExecuteAsync(db, $"{Schema} ALTER SCHEMA [archive] TRANSFER {table}; EXEC sp_rename N'[archive].[{name}]', N'{schema}.{name}';", [], ct);
        await ConversionStep.KeepAsync(db, step, $"EXEC sp_rename N'[archive].[{schema}.{name}]', N'{name}'; ALTER SCHEMA [{schema}] TRANSFER [archive].[{name}];", null, ct);
        return true;
    }
}
