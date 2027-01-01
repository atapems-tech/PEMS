using System.Globalization;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>What a write holds until its transaction ends, so two people who save at the same moment come one after the other. Without a transaction there is
/// nothing to hold it, and nothing is asked.</summary>
internal static class RecordLocks
{
    private const int WaitMs = 15000, NameLength = 255;

    /// <summary>The row of a change: another change of it waits, a reader does not.</summary>
    public static Task RowAsync(PEMSDbContext db, RecordModel type, int id, CancellationToken ct)
        => db.Database.CurrentTransaction is null ? Task.CompletedTask
            : RecordDb.ScalarAsync(db, $"SELECT {RecordSql.Column(type, "id")} FROM {RecordSql.Quoted(type.Key)} WITH (UPDLOCK, ROWLOCK) "
                + $"WHERE {RecordSql.Column(type, "id")} = @p0;", [id], ct);

    /// <summary>The values a unique rule compares: another write of the same values waits, every other write goes on.</summary>
    public static Task ValuesAsync(PEMSDbContext db, RecordModel type, IReadOnlyList<string> fields, IReadOnlyList<object?> values, CancellationToken ct)
        => db.Database.CurrentTransaction is null ? Task.CompletedTask
            : RecordDb.ScalarAsync(db, "DECLARE @r int; EXEC @r = sp_getapplock @Resource = @p0, @LockMode = 'Exclusive', @LockOwner = 'Transaction', "
                + "@LockTimeout = @p1; IF @r < 0 THROW 51000, 'Another write of the same values did not end in time.', 1; SELECT @r;",
                [Name(type.Key, fields, values), WaitMs], ct);

    /// <summary>The name of the lock: case and the spaces around a value do not tell two values apart, and neither does their order.</summary>
    internal static string Name(string model, IReadOnlyList<string> fields, IReadOnlyList<object?> values)
    {
        var said = string.Join('\u001f', values.Select(v => (Convert.ToString(v, CultureInfo.InvariantCulture) ?? "").Trim().ToUpperInvariant())
            .Order(StringComparer.Ordinal));
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(said)));
        var place = $"{model}:{string.Join(',', fields)}";
        return $"{(place.Length > NameLength - hash.Length - 1 ? place[..(NameLength - hash.Length - 1)] : place)}:{hash}";
    }
}
