using System.Security.Cryptography;
using System.Text.Json;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>The version of one row of a model, for a caller that changes only the row it has read.</summary>
public interface IRowVersions
{
    /// <summary>The version of the row; null when there is none the user may see.</summary>
    Task<byte[]?> OfAsync(string model, int id, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct);

    /// <summary>Runs <paramref name="write"/> while no other write can change the row. <paramref name="refuse"/> is asked first, with the version the row has
    /// then; its answer ends the call and nothing is written. What a refused write did is undone.</summary>
    Task<T> HoldAsync<T>(string model, int id, IReadOnlyCollection<string> roles, string? userName, Func<byte[]?, T?> refuse,
        Func<Task<(ActionOutcome Outcome, T Answer)>> write, CancellationToken ct) where T : class;
}

/// <summary>The version is the row version column of the table; for a table without one it is the hash of the stored row, so every model has a version.</summary>
public sealed class RowVersions(IServiceScopeFactory scopes, IActionTransaction transaction) : IRowVersions
{
    public async Task<byte[]?> OfAsync(string model, int id, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return await ReadAsync(scope.ServiceProvider, model, id, roles, userName, ct);
    }

    public async Task<T> HoldAsync<T>(string model, int id, IReadOnlyCollection<string> roles, string? userName, Func<byte[]?, T?> refuse,
        Func<Task<(ActionOutcome Outcome, T Answer)>> write, CancellationToken ct) where T : class
    {
        T? answer = null;
        await transaction.RunAsync(async () =>
        {
            using (var scope = ActionScope.Open(scopes))   // the scope of the transaction, which the write works in too
                answer = refuse(await ReadAsync(scope.ServiceProvider, model, id, roles, userName, ct));
            if (answer is not null) return ActionOutcome.NotPermitted;
            (var outcome, answer) = await write();
            return outcome;
        }, ct);
        return answer!;
    }

    private static async Task<byte[]?> ReadAsync(IServiceProvider services, string model, int id, IReadOnlyCollection<string> roles, string? userName,
        CancellationToken ct)
    {
        if (await services.GetRequiredService<RecordModelRegistry>().GetAsync(model, ct) is not { } found) return null;
        var type = await RecordRowAccess.BindAsync(services, found, roles, ct);
        var db = services.GetRequiredService<PEMSDbContext>();
        await RecordLocks.RowAsync(db, type, id, ct);   // in a transaction only
        if (await RecordFields.RowAsync(db, type, id, ct) is not { } row || !await RecordRowAccess.CanSeeAsync(db, type, id, roles, userName, ct)) return null;
        return await ColumnAsync(db, type, id, ct) ?? SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(row));
    }

    private static async Task<byte[]?> ColumnAsync(PEMSDbContext db, RecordModel type, int id, CancellationToken ct)
        => ModelViews.VersionColumnOf(type) is not { } column ? null
            : await RecordDb.ScalarAsync(db, $"SELECT {column} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, "id")} = @p0;", [id], ct) as byte[];
}
