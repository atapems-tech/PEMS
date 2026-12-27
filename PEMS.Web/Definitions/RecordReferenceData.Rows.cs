using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Initialization;

namespace PEMS.Web.Definitions;

/// <summary>Writing a shipped row: added, changed, retired, and the links of it to other rows.</summary>
public static partial class RecordReferenceDataApplier
{
    private sealed record PendingLinks(RecordType Type, string KeyName, string Key, string List, IReadOnlyDictionary<string, IReadOnlyList<string>> Links);

    /// <summary>The links of the shipped rows: each missing link is added (the stored ones are kept, an administrator may have linked more). The keys are the
    /// row keys of the same model; an unknown one is reported. Returns the number of rows whose links grew.</summary>
    private static async Task<int> LinkAsync(PEMSDbContext db, IReadOnlyList<PendingLinks> pending, List<string> problems, CancellationToken ct)
    {
        var type = pending[0].Type;
        if (ModelAdoptions.TableOf(type.Key) is not { } table) return 0;
        var ids = (await RecordDb.RowsAsync(db,
            $"SELECT {RecordSql.Sys(type, "id")}, {RecordSql.Column(type, pending[0].KeyName)} FROM {RecordSql.Quoted(type.Key)} WHERE "
            + $"{RecordSql.Column(type, pending[0].KeyName)} IS NOT NULL;", [], ["id", "key"], ct))
            .ToDictionary(r => Canon(r["key"])!, r => RecordDb.IdOf(r), StringComparer.Ordinal);
        var changed = 0;
        foreach (var item in pending)
        {
            if (!ids.TryGetValue(item.Key, out var id)) continue;
            foreach (var (slug, keys) in item.Links)
            {
                var links = table.Links[slug];
                var wanted = new List<int>();
                foreach (var k in keys)
                    if (ids.TryGetValue(k, out var to))
                        wanted.Add(to); else problems.Add($"reference-data {item.List}: row {item.Key}: the linked row '{k}' of {slug} does not exist.");
                var current = (await RecordDb.RowsAsync(db, $"SELECT {links.Value} FROM {links.Links} WHERE {links.Key} = @p0;", [id], ["v"], ct))
                    .Select(r => Convert.ToInt32(r["v"], CultureInfo.InvariantCulture)).ToHashSet();
                var union = current.Union(links.Ids(string.Join(',', wanted), id)).Order().ToList();
                if (union.Count == current.Count) continue;
                await RecordSideRows.WriteAsync(db, type, id, new Dictionary<string, object?> { [slug] = string.Join(',', union) }, "system", ct);
                changed++;
            }
        }
        return changed;
    }

    /// <summary>A row the product stopped shipping is switched off: the retire field set to the retire value, else the system column is-active cleared. Never
    /// deleted.</summary>
    private static Task RetireAsync(PEMSDbContext db, RecordType type, string keyName, string key, SeedOptions options, CancellationToken ct)
    {
        if (options.RetireField is { } field)
            return UpdateAsync(db, type, keyName, key, new Dictionary<string, string?> { [field] = options.RetireValue }, ct);
        return RecordAudit.UpdateAsync(db, type, $"{RecordSql.Sys(type, "isActive")} = 0{ModelAdoptions.Stamp(type, "N'system'")}",
            $"{RecordSql.Column(type, keyName)} = @p0", [KeyValue(type, keyName, key)],
            new Dictionary<string, object?>(StringComparer.Ordinal) { [RecordSql.SystemName(type, "isActive")] = false }, "system", ct);
    }

    private static async Task InsertAsync(PEMSDbContext db, RecordType type, string? keyName, ShippedRow row, IReadOnlyDictionary<string, string?>? extra,
        CancellationToken ct)
    {
        var all = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        foreach (var v in extra ?? new Dictionary<string, string?>()) all[v.Key] = v.Value;
        foreach (var v in row.Values) all[v.Key] = v.Value;
        if (type.Adopt is not null)   // an adopted model is written as the record engine writes it (stamps, side rows, links)
        {
            var data = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (keyName is not null) data[keyName] = KeyValue(type, keyName, row.Key);
            foreach (var (name, text) in all) data[name] = Value(type, name, text);
            if (await RecordWrites.InsertAsync(db, type, data, "system", ct) is { } refused)
                throw new ArgumentException($"row {row.Key}: {refused.Message?.Resolve(CultureInfo.InvariantCulture, "en") ?? "refused"}");
            return;
        }
        var parameters = new List<object?> { KeyValue(type, keyName!, row.Key) };
        var columns = new List<string> { RecordSql.Column(type, keyName!) };
        var values = new List<string> { "@p0" };
        if (ModelAdoptions.HasSystem(type, "createdBy")) { columns.Add(RecordSql.Sys(type, "createdBy")); values.Add("N'system'"); }
        foreach (var (name, text) in all)
        {
            columns.Add(RecordSql.Column(type, name));
            values.Add(RecordDb.Param(parameters, Value(type, name, text)));
        }
        await RecordAudit.InsertAsync(db, type,
            $"INSERT INTO {RecordSql.Quoted(type.Key)} ({string.Join(", ", columns)}) OUTPUT INSERTED.{RecordSql.Sys(type, "id")} VALUES "
            + $"({string.Join(", ", values)});",
            parameters, ["id"], "system", ct);
    }

    private static async Task UpdateAsync(PEMSDbContext db, RecordType type, string keyName, string key, IReadOnlyDictionary<string, string?> values,
        CancellationToken ct)
    {
        var parameters = new List<object?> { KeyValue(type, keyName, key) };
        var sets = new List<string>();
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        var side = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (Audit(type) is { Length: > 0 } audit) sets.Add(audit);   // an adopted table may have no stamp columns
        foreach (var (name, text) in values)
        {
            // written after the record's own row
            if (type.Adopt?.IsSide(name) == true) { side[name] = Value(type, name, text); continue; }
            if (ModelAdoptions.Waits(type, name)) continue;   // its column is not there yet
            sets.Add($"{RecordSql.Column(type, name)} = {RecordDb.Param(parameters, Value(type, name, text))}");
            changes[name] = parameters[^1];
        }
        if (sets.Count > 0)
            await RecordAudit.UpdateAsync(db, type, string.Join(", ", sets), $"{RecordSql.Column(type, keyName)} = @p0", parameters, changes, "system", ct);
        if (side.Count > 0 && await RecordDb.ScalarAsync(db,
            $"SELECT TOP (1) {RecordSql.Sys(type, "id")} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, keyName)} = @p0;",
            [KeyValue(type, keyName, key)], ct) is { } id)
            await RecordSideRows.WriteAsync(db, type, Convert.ToInt32(id, CultureInfo.InvariantCulture), side, "system", ct);
    }
}
