global using static PEMS.Application.Definitions.EngineWords;
global using static PEMS.Application.Definitions.JsonText;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Runtime.ExceptionServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Definitions;

/// <summary>Plain ADO.NET on the connection (and the running transaction) of the context.</summary>
public static class AdminDb
{
    /// <summary>The name of a value of a statement by its place in the list of values.</summary>
    public static string Name(int at) => "@p" + at.ToString(CultureInfo.InvariantCulture);

    /// <summary>Adds a value and answers its name.</summary>
    public static string Param(List<object?> parameters, object? value)
    {
        parameters.Add(value);
        return Name(parameters.Count - 1);
    }

    /// <param name="wait">The least seconds a statement may take when the context says none.</param>
    public static async Task<T> RunAsync<T>(PEMSDbContext db, string sql, IReadOnlyList<object?> parameters, Func<DbCommand, Task<T>> body,
        CancellationToken ct, int? wait = null)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandTimeout = db.Database.GetCommandTimeout() ?? Math.Max(cmd.CommandTimeout, wait ?? 0);
            cmd.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            for (var i = 0; i < parameters.Count; i++)
            {
                var p = cmd.CreateParameter();
                p.ParameterName = Name(i);
                p.Value = parameters[i] ?? DBNull.Value;
                if (parameters[i] is DateTime) p.DbType = DbType.DateTime2;
                else if (parameters[i] is null or string) p.DbType = DbType.String;
                cmd.Parameters.Add(p);
            }
            return await body(cmd);
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    /// <summary>Runs the statements of <paramref name="body"/> in the running transaction, else in one of their own. The body runs once: a failure that would
    /// pass is given to the caller.</summary>
    public static async Task<T> TogetherAsync<T>(PEMSDbContext db, Func<Task<T>> body, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null || !db.Database.IsRelational()) return await body();
        ExceptionDispatchInfo? failure = null;
        var result = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            try
            {
                await using var own = await db.Database.BeginTransactionAsync(ct);
                var done = await body();
                await own.CommitAsync(ct);
                return done;
            }
            catch (Exception e) { failure = ExceptionDispatchInfo.Capture(e); return default!; }
        });
        failure?.Throw();
        return result;
    }

    public static Task<int> ExecuteAsync(PEMSDbContext db, string sql, IReadOnlyList<object?> parameters, CancellationToken ct)
        => RunAsync(db, sql, parameters, c => c.ExecuteNonQueryAsync(ct), ct);

    public static Task<List<object?[]>> RowsAsync(PEMSDbContext db, string sql, IReadOnlyList<object?> parameters, CancellationToken ct)
        => RunAsync(db, sql, parameters, async c =>
        {
            var rows = new List<object?[]>();
            await using var reader = await c.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var row = new object?[reader.FieldCount];
                for (var i = 0; i < row.Length; i++) row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                rows.Add(row);
            }
            return rows;
        }, ct);
}
