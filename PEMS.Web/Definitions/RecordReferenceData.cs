using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1001 (ADR-0017): value lists and sample records of a module as reference data. A reference-data definition with "recordType" writes its rows into that record type's table, by the same rule as the
// platform lists (ReferenceDataSync.Plan, SCRUM-516/803): the product's rows are inserted and, while nobody edited them, updated; a row the customer owns or edited is never written; a row the product stopped
// shipping is made inactive, never deleted. The row key is the record's RecordKey; what the product wrote is remembered in ReferenceDataRowStates. A lookup value may name the RecordKey of the target row
// ("categoryId": "HAND"); it is stored as that row's Id. A list with "sample": true is synthetic demo data and is applied only where Definitions:Samples:Apply is true (demo, UAT, development).
// SCRUM-1303 (G-RD): "recordType" may be a model m.x: the same path writes into [m].[x], keyed by the model's unique field (the definition's "keyField", else the model's only unique field) instead
// of RecordKey (or by its system column record-key when "keyField" names it), with the model's system columns; a lookup value names the key of the target row the same way (RecordKey of a record type, the unique field of a model).

public static class RecordReferenceDataApplier
{
    public const string SamplesSetting = "Definitions:Samples:Apply";

    /// <summary>
    /// SCRUM-1039: a list that writes into a record type of another module (its key does not start with the record type's module prefix, as <c>erm-risk-indicators</c> writing into
    /// <c>indicators-indicator</c>) is applied after the lists of that module, so the option lists its rows name exist first. Order: shipped before samples, own before foreign, then by key.
    /// </summary>
    public static bool IsForeign(string listKey, string recordTypeKey)
    {
        if (RecordSql.IsModelKey(recordTypeKey, out var module, out _)) return !listKey.StartsWith(module + "-", StringComparison.Ordinal);   // SCRUM-1303: a model's module
        var dash = recordTypeKey.IndexOf('-');
        var prefix = dash > 0 ? recordTypeKey[..(dash + 1)] : recordTypeKey + "-";
        return !listKey.StartsWith(prefix, StringComparison.Ordinal);
    }

    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("RecordReferenceDataApplier");
        var db = services.GetRequiredService<PEMSDbContext>();
        var problems = new List<string>();
        if (!db.Database.IsSqlServer()) return problems;
        var samplesOn = string.Equals(services.GetService<IConfiguration>()?[SamplesSetting], "true", StringComparison.OrdinalIgnoreCase);
        var registry = new RecordTypeRegistry(services.GetRequiredService<IDefinitionStore>());
        var published = await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync("reference-data", "core", ct);
        var lists = (await Effective(db, published, problems, ct))
            .Select(d => (Definition: d, Target: ReferenceDataKind.Target(d.PayloadJson))).Where(l => l.Target.RecordType is not null && (samplesOn || !l.Target.Sample))
            .OrderBy(l => l.Target.Sample).ThenBy(l => IsForeign(l.Definition.Key, l.Target.RecordType!)).ThenBy(l => l.Definition.Key, StringComparer.Ordinal).ToList();
        int inserted = 0, updated = 0, retired = 0;
        foreach (var (definition, (recordTypeKey, _)) in lists)
        {
            var type = await registry.GetAsync(recordTypeKey, ct);
            if (type is null) { problems.Add($"reference-data {definition.Key}: the record type '{recordTypeKey}' does not exist."); continue; }
            if (KeyName(type, ReferenceDataKind.KeyField(definition.PayloadJson)) is not { } key)
            { problems.Add($"reference-data {definition.Key}: {type.Key} has no unique field to key the rows by (name one with keyField)."); continue; }
            var rows = ReferenceDataKind.Rows(definition.PayloadJson);
            var isActive = RecordSql.SystemName(type, "isActive");
            if (rows.SelectMany(r => r.Values.Keys).FirstOrDefault(n => (type.Field(n) is null && n != isActive) || n == key) is { } unknown)
            { problems.Add($"reference-data {definition.Key}: '{unknown}' is not a field of {type.Key}{(unknown == key ? " to set (the row key fills it)" : "")}."); continue; }
            // SCRUM-1003 (bilingual rule): a row that fills a text field with a Persian twin fills the twin too; a list that breaks it is not written
            if (rows.SelectMany(r => r.Values.Where(v => !string.IsNullOrWhiteSpace(v.Value) && type.Twin(v.Key) is { } twin && string.IsNullOrWhiteSpace(r.Values.GetValueOrDefault(twin.Name))).Select(v => $"row {r.Key}: '{v.Key}' has no Persian '{v.Key}Fa'")).FirstOrDefault() is { } untranslated)
            { problems.Add($"reference-data {definition.Key}: {untranslated} (fa and en are both required)."); continue; }
            try
            {
                var shipped = new List<ShippedRow>();
                foreach (var r in rows) shipped.Add(r with { Values = await CanonicalAsync(db, registry, type, r, problems, definition.Key, ct) });
                var names = shipped.SelectMany(r => r.Values.Keys).Distinct(StringComparer.Ordinal).ToList();
                var stored = await StoredAsync(db, type, key, definition.Key, names, ct);
                foreach (var step in ReferenceDataSync.Plan(shipped, stored))
                {
                    var row = shipped.FirstOrDefault(r => r.Key == step.Key);
                    switch (step.Action)
                    {
                        case RowAction.Insert:
                            await InsertAsync(db, type, key, row!, ct);
                            db.ReferenceDataRowStates.Add(State(definition.Key, row!));
                            inserted++;
                            break;
                        case RowAction.Update:
                            await UpdateAsync(db, type, key, row!, ct);
                            var state = await db.ReferenceDataRowStates.FirstAsync(s => s.ListKey == definition.Key && s.RowKey == step.Key, ct);
                            state.ShippedHash = ReferenceDataSync.Fingerprint(row!.Values);
                            state.Owner = row.Owner;
                            state.UpdatedAtUtc = DateTime.UtcNow;
                            updated++;
                            break;
                        case RowAction.Unchanged:
                            if (!await db.ReferenceDataRowStates.AnyAsync(s => s.ListKey == definition.Key && s.RowKey == step.Key, ct)) db.ReferenceDataRowStates.Add(State(definition.Key, row!));
                            break;
                        case RowAction.UpstreamChanged:
                            problems.Add($"reference-data {definition.Key}: row {step.Key} was changed by the customer and is kept ({string.Join(", ", step.ChangedFields)}).");
                            break;
                        case RowAction.Retire:
                            await RecordAudit.UpdateAsync(db, type, $"{RecordSql.Sys(type, "isActive")} = 0{ModelAdoptions.Stamp(type, "N'system'")}", $"{RecordSql.Column(type, key)} = @p0", [KeyValue(type, key, step.Key)],
                                new Dictionary<string, object?>(StringComparer.Ordinal) { [RecordSql.SystemName(type, "isActive")] = false }, "system", ct);
                            retired++;
                            break;
                    }
                }
                if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or GridQueryException or ArgumentException) { problems.Add($"reference-data {definition.Key}: {ex.Message}"); }
        }
        log?.LogInformation("Record reference data: {Lists} lists, {Inserted} rows added, {Updated} updated, {Retired} retired (samples {Samples}).", lists.Count, inserted, updated, retired, samplesOn ? "on" : "off");
        foreach (var p in problems) log?.LogWarning("Record reference data: {Problem}", p);
        return problems;
    }

    /// <summary>
    /// SCRUM-1230: the lists to apply, one entry per list key. A bundle gives one entry per inner list under the inner key (the ListKey its rows are remembered under), so moving lists into a bundle
    /// changes no stored state. A stored single-list definition whose key a bundle also carries is an old copy (the shipper does not retire a definition whose file is gone): an untouched system copy is
    /// skipped, a customized or customer copy wins over the bundle's list, as any customized definition does, and is reported.
    /// </summary>
    public static async Task<IReadOnlyList<PublishedDefinition>> Effective(PEMSDbContext db, IReadOnlyList<PublishedDefinition> published, List<string> problems, CancellationToken ct = default)
    {
        var bundled = published.Where(d => ReferenceDataKind.IsBundle(d.PayloadJson))
            .SelectMany(d => ReferenceDataKind.Lists(d.Key, d.PayloadJson).Select(l => new PublishedDefinition(d.Kind, l.Key, d.AppKey, d.VersionNumber, l.PayloadJson, d.ContentHash, d.TitleJson))).ToList();
        var bundledKeys = bundled.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        var singles = published.Where(d => !ReferenceDataKind.IsBundle(d.PayloadJson)).ToList();
        var overlap = singles.Where(d => bundledKeys.Contains(d.Key)).Select(d => d.Key).ToList();
        HashSet<string> kept = overlap.Count == 0 ? [] : (await db.Definitions.AsNoTracking()
            .Where(d => d.Kind == "reference-data" && overlap.Contains(d.Key) && (d.Origin != PEMS.Domain.Entities.Definitions.DefinitionOrigin.System || d.IsCustomized)).Select(d => d.Key).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        foreach (var key in kept) problems.Add($"reference-data {key}: the stored list was customized and is applied instead of the shipped list of the same key in a bundle.");
        return singles.Where(d => !bundledKeys.Contains(d.Key) || kept.Contains(d.Key)).Concat(bundled.Where(l => !kept.Contains(l.Key))).ToList();
    }

    /// <summary>The shipped values as the table stores them (a lookup by row key resolved to the target's Id), so a comparison never fails on "1" against "1.0".</summary>
    private static async Task<IReadOnlyDictionary<string, string?>> CanonicalAsync(PEMSDbContext db, RecordTypeRegistry registry, RecordType type, ShippedRow row, List<string> problems, string list, CancellationToken ct)
    {
        var values = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (name, text) in row.Values)
        {
            var field = RecordFields.Of(type, name)!;
            if (field.Type == "lookup" && text is not null && !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                var target = await registry.GetAsync(field.Target, ct);
                var targetKey = target is null ? null : KeyName(target, null) ?? KeyName(target, RecordSql.SystemName(target, "recordKey"));   // a model with no unique field: its record-key
                var id = targetKey is null ? null : await RecordDb.ScalarAsync(db, $"SELECT {RecordSql.Sys(target!, "id")} FROM {RecordSql.Quoted(target!.Key)} WHERE {RecordSql.Column(target!, targetKey)} = @p0;", [KeyValue(target!, targetKey, text)], ct);
                if (id is null) problems.Add($"reference-data {list}: row {row.Key}: '{text}' is not a row key of {field.Target}.");
                values[name] = id is null ? null : Canon(id);
                continue;
            }
            if (!RecordValues.TryConvert(field, text, "system", out var value)) throw new ArgumentException($"row {row.Key}: the value of '{name}' does not fit its field.");
            values[name] = Canon(value);
        }
        return values;
    }

    private static async Task<List<StoredRow>> StoredAsync(PEMSDbContext db, RecordType type, string keyName, string list, IReadOnlyList<string> names, CancellationToken ct)
    {
        var isActive = RecordSql.SystemName(type, "isActive");
        var columns = names.Append(keyName).Append(isActive).Distinct(StringComparer.Ordinal).ToList();
        var rows = await RecordDb.RowsAsync(db, $"SELECT {string.Join(", ", columns.Select(c => RecordSql.Column(type, c)))} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, keyName)} IS NOT NULL;", [], columns, ct);
        var states = (await db.ReferenceDataRowStates.Where(s => s.ListKey == list).ToListAsync(ct)).ToDictionary(s => s.RowKey, StringComparer.Ordinal);
        return rows.Select(r =>
        {
            var key = Canon(r[keyName])!;
            states.TryGetValue(key, out var state);
            return new StoredRow(key, state?.Owner ?? DataOwners.Application, names.ToDictionary(n => n, n => Canon(r[n]), StringComparer.Ordinal), state?.ShippedHash, r[isActive] is not false, state is not null);
        }).ToList();
    }

    private static async Task InsertAsync(PEMSDbContext db, RecordType type, string keyName, ShippedRow row, CancellationToken ct)
    {
        var parameters = new List<object?> { KeyValue(type, keyName, row.Key) };
        var columns = new List<string> { RecordSql.Column(type, keyName) };
        var values = new List<string> { "@p0" };
        if (ModelAdoptions.HasSystem(type, "createdBy")) { columns.Add(RecordSql.Sys(type, "createdBy")); values.Add("N'system'"); }   // SCRUM-1323 (G-WA)
        foreach (var (name, text) in row.Values)
        {
            parameters.Add(Value(type, name, text));
            columns.Add(RecordSql.Column(type, name));
            values.Add("@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture));
        }
        await RecordAudit.InsertAsync(db, type, $"INSERT INTO {RecordSql.Quoted(type.Key)} ({string.Join(", ", columns)}) OUTPUT INSERTED.{RecordSql.Sys(type, "id")} VALUES ({string.Join(", ", values)});",
            parameters, ["id"], "system", ct);
    }

    private static async Task UpdateAsync(PEMSDbContext db, RecordType type, string keyName, ShippedRow row, CancellationToken ct)
    {
        var parameters = new List<object?> { KeyValue(type, keyName, row.Key) };
        var sets = new List<string>();
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (Audit(type) is { Length: > 0 } audit) sets.Add(audit);   // SCRUM-1323 (G-WA): an adopted table may have no stamp columns
        foreach (var (name, text) in row.Values)
        {
            parameters.Add(Value(type, name, text));
            sets.Add($"{RecordSql.Column(type, name)} = @p{(parameters.Count - 1).ToString(CultureInfo.InvariantCulture)}");
            changes[name] = parameters[^1];
        }
        await RecordAudit.UpdateAsync(db, type, string.Join(", ", sets), $"{RecordSql.Column(type, keyName)} = @p0", parameters, changes, "system", ct);
    }

    /// <summary>
    /// SCRUM-1303 (G-RD): the name of the column that holds a row's key: <c>recordKey</c> for a record type; for a model the unique field <paramref name="keyField"/> names, else its only unique
    /// field; null when there is none (a model whose rows cannot be keyed). A unique field is one marked <c>unique</c> or the only field of a unique rule (SCRUM-1284). <paramref name="keyField"/> may
    /// name the system column <c>record-key</c> (unique where set), which keys the rows of a model with no unique field as a record type's are keyed.
    /// </summary>
    public static string? KeyName(RecordType type, string? keyField)
    {
        if (!type.IsModel) return "recordKey";
        if (keyField == RecordSql.SystemName(type, "recordKey")) return keyField;
        var unique = type.Fields.Where(f => f.Unique || (type.UniqueRules ?? []).Any(r => r["fields"] is JsonArray { Count: 1 } one && (string?)one[0] == f.Name)).Select(f => f.Name).ToList();
        if (keyField is not null) return unique.Contains(keyField, StringComparer.Ordinal) ? keyField : null;
        return unique.Count == 1 ? unique[0] : null;
    }

    /// <summary>A row key as its column stores it: the text itself for RecordKey and record-key, the converted value for a model's key field (a number key of a number field).</summary>
    private static object? KeyValue(RecordType type, string keyName, string key) => type.Field(keyName) is not null ? Value(type, keyName, key) : key;

    private static string Audit(RecordType type) => ModelAdoptions.Stamp(type, "N'system'").TrimStart(',', ' ');   // SCRUM-1323 (G-WA): only the stamp columns the table has

    private static object? Value(RecordType type, string name, string? canonical)
        => RecordValues.TryConvert(RecordFields.Of(type, name)!, canonical, "system", out var v) ? v : null;

    private static ReferenceDataRowState State(string list, ShippedRow row)
        => new() { ListKey = list, RowKey = row.Key, Owner = row.Owner, ShippedHash = ReferenceDataSync.Fingerprint(row.Values), UpdatedAtUtc = DateTime.UtcNow };

    /// <summary>A value as the text the comparison uses: dates as ISO text, numbers without trailing zeros, booleans in lower case.</summary>
    public static string? Canon(object? value) => value switch
    {
        null or DBNull => null,
        bool b => b ? "true" : "false",
        DateTime d => d.ToString("s", CultureInfo.InvariantCulture),
        decimal m => m.ToString("G29", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };
}
