using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;

namespace PEMS.Persistence.Recovery;

/// <summary>For an update that could not be tried on a copy: the old version counts the rows of every table into a file, the new one counts again when its
/// migrations have run.</summary>
public sealed class UpdateRows(string connectionString, int timeoutMinutes)
{
    private sealed record Counted(IReadOnlyList<string> Migrations, Dictionary<string, TableFingerprints.Table> Tables);

    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };   // a column is a pair

    public async Task KeepAsync(string file, PEMSDbContext db, CancellationToken ct)
        => await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new Counted([.. await db.Database.GetAppliedMigrationsAsync(ct)], await ReadAsync(ct)), Json), ct);

    /// <summary>The tables, columns and rows that are gone although no migration takes them away.</summary>
    public async Task<IReadOnlyList<string>> LostAsync(string file, PEMSDbContext db, CancellationToken ct)
    {
        var before = JsonSerializer.Deserialize<Counted>(await File.ReadAllTextAsync(file, ct), Json)!;
        return TableFingerprints.Lost(before.Tables, await ReadAsync(ct), TableFingerprints.NamedIn(TableFingerprints.Batches(ScriptAfter(db, before.Migrations))), values: false);
    }

    /// <summary>What this program changes in a database where <paramref name="applied"/> ran; empty when nothing.</summary>
    public static string ScriptAfter(PEMSDbContext db, IReadOnlyCollection<string> applied)
    {
        var all = db.Database.GetMigrations().ToList();
        var first = all.FindIndex(m => !applied.Contains(m));
        return first < 0 ? "" : db.GetService<IMigrator>().GenerateScript(first == 0 ? Migration.InitialDatabase : all[first - 1]);
    }

    private async Task<Dictionary<string, TableFingerprints.Table>> ReadAsync(CancellationToken ct)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct);
        return await TableFingerprints.ReadAsync(connection, timeoutMinutes * 60, ct, byRow: false);
    }
}
