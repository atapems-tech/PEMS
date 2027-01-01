using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Definitions;

/// <summary>What a list that only adds rows gave this database before, by what tells two of its rows apart. The rows are the customer's from the first day, so
/// one that was there and is gone is their decision: it is not added again.</summary>
public sealed class OfferedRows
{
    private readonly PEMSDbContext _db;
    private readonly string _list;
    private readonly Dictionary<string, ReferenceDataRowState> _states;

    private OfferedRows(PEMSDbContext db, string list, Dictionary<string, ReferenceDataRowState> states) => (_db, _list, _states) = (db, list, states);

    public static async Task<OfferedRows> ReadAsync(PEMSDbContext db, string list, CancellationToken ct = default)
        => new(db, list, (await db.ReferenceDataRowStates.Where(s => s.ListKey == list).ToListAsync(ct)).ToDictionary(s => s.RowKey, StringComparer.Ordinal));

    public bool Had(IEnumerable<string?> identity) => _states.ContainsKey(RowOf(identity).Key);

    /// <summary>Remembers a row that is there now; the caller saves.</summary>
    public void Remember(IEnumerable<string?> identity)
    {
        if (RowOf(identity) is var row && !_states.ContainsKey(row.Key)) ReferenceDataApplier.Remember(_db, _states, _list, row);
    }

    private static ShippedRow RowOf(IEnumerable<string?> identity)
    {
        var values = identity.Select((v, i) => (Name: $"{i}", Value: v?.ToUpperInvariant())).ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal);
        return new(ReferenceDataSync.Fingerprint(values), DataOwners.Application, values);
    }
}
