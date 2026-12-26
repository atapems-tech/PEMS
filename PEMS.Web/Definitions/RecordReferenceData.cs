using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Initialization;

namespace PEMS.Web.Definitions;

// SCRUM-1001 (ADR-0017): value lists and sample records of a module as reference data. A reference-data definition with "recordType" writes its rows into that record type's table, by the same rule as the
// platform lists (ReferenceDataSync.Plan, SCRUM-516/803): the product's rows are inserted and, while nobody edited them, updated; a row the customer owns or edited is never written; a row the product stopped
// shipping is made inactive, never deleted. The row key is the record's RecordKey; what the product wrote is remembered in ReferenceDataRowStates. A lookup value may name the RecordKey of the target row
// ("categoryId": "HAND"); it is stored as that row's Id. A list with "sample": true is synthetic demo data and is applied only where Definitions:Samples:Apply is true (demo, UAT, development).
// SCRUM-1303 (G-RD): "recordType" may be a model m.x: the same path writes into [m].[x], keyed by the model's unique field (the definition's "keyField", else the model's only unique field) instead
// of RecordKey (or by its system column record-key when "keyField" names it), with the model's system columns; a lookup value names the key of the target row the same way (RecordKey of a record type, the unique field of a model).

// SCRUM-1250 (wave 2f): the seed inputs of a list that writes into a model (ReferenceDataKind.Options): retire (the field that switches a row off), defaults (insert only), ensure (rows that must exist
// first), legacy (the list key and value names the rows were remembered under, so an unedited row stays the product's), addMissing (rows only added, matched by field values), and per row fill (only
// empty fields) and links (link-list fields, added after every list is applied). A field with sanitize: rich-text is cleaned before it is compared or written. An adopted model is written through
// the record engine's insert (stamps, side rows, links), its side-row fields through RecordSideRows.

public static class RecordReferenceDataApplier
{
    public const string SamplesSetting = "Definitions:Samples:Apply";

    /// <summary>SCRUM-1070: a lookup value written as <c>key:10850</c> is always the key of the target row; without it a number is the row's id.</summary>
    public const string KeyPrefix = "key:";

    /// <summary>
    /// SCRUM-1039: a list that writes into a record type of another module (its key does not start with the record type's module prefix, as <c>erm-risk-indicators</c> writing into
    /// <c>indicators-indicator</c>) is applied after the lists of that module, so the option lists its rows name exist first. Order: shipped before samples, own before foreign, then by key.
    /// </summary>
    public static bool IsForeign(string listKey, string recordTypeKey)
    {
        // SCRUM-1303: a model's module
        if (RecordSql.IsModelKey(recordTypeKey, out var module, out _)) return !listKey.StartsWith(module + "-", StringComparison.Ordinal);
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
        var lists = (await ReferenceDataCatalog.EffectiveAsync(db, published, problems, ct))
            .Select(d => (Definition: d, Target: ReferenceDataKind.Target(d.PayloadJson))).Where(l => l.Target.RecordType is not null && (samplesOn || !l.Target.Sample))
            .OrderBy(l => l.Target.Sample).ThenBy(l => IsForeign(l.Definition.Key, l.Target.RecordType!)).ThenBy(l => l.Definition.Key, StringComparer.Ordinal).ToList();
        int inserted = 0, updated = 0, retired = 0, added = 0, filled = 0;
        var sanitizer = services.GetService<PEMS.Application.Interfaces.IRichTextSanitizerService>();
        var pending = new List<PendingLinks>();
        foreach (var (definition, (recordTypeKey, _)) in lists)
        {
            var type = await registry.GetAsync(recordTypeKey, ct);
            if (type is null) { problems.Add($"reference-data {definition.Key}: the record type '{recordTypeKey}' does not exist."); continue; }
            if (type.Fixed) { problems.Add($"reference-data {definition.Key}: the access of {type.Key} is fixed; no list writes it."); continue; }   // SCRUM-1398
            var options = ReferenceDataKind.Options(definition.PayloadJson);
            var key = KeyName(type, ReferenceDataKind.KeyField(definition.PayloadJson));
            if (key is null && options.AddMissing is null)
            { problems.Add($"reference-data {definition.Key}: {type.Key} has no unique field to key the rows by (name one with keyField)."); continue; }
            if (options.OnlyEmpty && await RecordDb.ScalarAsync(db, $"SELECT TOP (1) 1 FROM {RecordSql.Quoted(type.Key)};", [], ct) is not null) continue;   // SCRUM-1070
            var rows = options.File is { } file ? SeedFiles.Rows(file) : ReferenceDataKind.Rows(definition.PayloadJson);
            if (rows is null) { problems.Add($"reference-data {definition.Key}: the data file '{options.File!.Name}' is not shipped."); continue; }
            if (Unfit(type, key, rows, options) is { } unfit) { problems.Add($"reference-data {definition.Key}: {unfit}"); continue; }
            try
            {
                foreach (var ensure in options.Ensure) await EnsureAsync(db, registry, ensure, problems, definition.Key, ct);
                var shipped = new List<ShippedRow>();
                foreach (var r in rows)
                {
                    var values = Clean(type, sanitizer, await CanonicalAsync(db, registry, type, r, problems, definition.Key, ct));
                    shipped.Add(r with { Values = values, Fill = await CanonicalFillAsync(db, registry, type, r.Fill, r.Key, problems, definition.Key, ct) });
                }
                var defaults = (await CanonicalFillAsync(db, registry, type, options.Defaults, "defaults", problems, definition.Key, ct)).ToDictionary(v => v.Key, v => v.Value);
                if (options.AddMissing is { } identity)
                {
                    added += await AddMissingAsync(db, type, identity, shipped, defaults, ct);
                    continue;
                }
                var names = shipped.SelectMany(r => r.Values.Keys).Distinct(StringComparer.Ordinal).ToList();
                var stored = await StoredAsync(db, registry, type, key!, definition.Key, names, options, shipped.Select(r => r.Key).ToHashSet(StringComparer.Ordinal), ct);
                var states = (await db.ReferenceDataRowStates.Where(s => s.ListKey == definition.Key).ToListAsync(ct)).ToDictionary(s => s.RowKey, StringComparer.Ordinal);
                foreach (var step in ReferenceDataSync.Plan(shipped, stored))
                {
                    var row = shipped.FirstOrDefault(r => r.Key == step.Key);
                    await StepAsync(db, type, key!, definition.Key, step, row, defaults, options, states, problems, ct);
                    if (step.Action == RowAction.Insert) inserted++;
                    if (step.Action == RowAction.Update) updated++;
                    if (step.Action == RowAction.Retire) retired++;
                    // fill: the fields of an existing row that are still empty (a row just inserted got them with its insert)
                    if (row is { Fill.Count: > 0 } && step.Action != RowAction.Insert && await FillAsync(db, type, key!, row, ct) > 0) filled++;
                    if (row is { Links.Count: > 0 }) pending.Add(new PendingLinks(type, key!, row.Key, definition.Key, row.Links));
                }
                if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or GridQueryException or ArgumentException) { problems.Add($"reference-data {definition.Key}: {ex.Message}"); }
        }
        // links go in after every list is applied: a row may link to a row of another list
        var linked = 0;
        foreach (var batch in pending.GroupBy(p => p.Type.Key))
            try { linked += await LinkAsync(db, batch.ToList(), problems, ct); }
            catch (Exception ex) when (ex is System.Data.Common.DbException or GridQueryException or ArgumentException) { problems.Add($"reference-data {batch.Key}: links: {ex.Message}"); }
        log?.LogInformation("Record reference data: {Lists} lists, {Inserted} rows added, {Updated} updated, {Retired} retired, {Added} added by identity, {Filled} filled, {Linked} links added (samples {Samples}).", lists.Count, inserted, updated, retired, added, filled, linked, samplesOn ? "on" : "off");
        foreach (var p in problems) log?.LogWarning("Record reference data: {Problem}", p);
        return problems;
    }

    /// <summary>What keeps the rows of a list from being written to the type: a field it does not have, or a text without its Persian twin; null when nothing does.</summary>
    private static string? Unfit(RecordType type, string? key, IReadOnlyList<ShippedRow> rows, SeedOptions options)
    {
        var isActive = RecordSql.SystemName(type, "isActive");
        var named = rows.SelectMany(r => r.Values.Keys.Concat(r.Fill.Keys)).Concat(options.Defaults.Keys).Concat(options.RetireField is null ? [] : [options.RetireField]);
        if (named.FirstOrDefault(n => (type.Field(n) is null && n != isActive) || (n == key && options.AddMissing is null)) is { } unknown)
            return $"'{unknown}' is not a field of {type.Key}{(unknown == key ? " to set (the row key fills it)" : "")}.";
        if (rows.SelectMany(r => r.Links.Keys).FirstOrDefault(n => type.Adopt?.Links.ContainsKey(n) != true) is { } notLinks)
            return $"'{notLinks}' is not a link-list field of {type.Key}.";
        // SCRUM-1003 (bilingual rule): a row that fills a text field with a Persian twin fills the twin too; a list that breaks it is not written
        foreach (var r in rows)
            foreach (var (name, value) in r.Values)
                if (!string.IsNullOrWhiteSpace(value) && type.Twin(name) is { } twin && string.IsNullOrWhiteSpace(r.Values.GetValueOrDefault(twin.Name)))
                    return $"row {r.Key}: '{name}' has no Persian '{name}Fa' (fa and en are both required).";
        return null;
    }

    /// <summary>One step of the plan for a list whose rows have a key.</summary>
    private static async Task StepAsync(PEMSDbContext db, RecordType type, string key, string list, RowPlan step, ShippedRow? row, IReadOnlyDictionary<string, string?> defaults, SeedOptions options,
        Dictionary<string, PEMS.Domain.Entities.ReferenceDataRowState> states, List<string> problems, CancellationToken ct)
    {
        switch (step.Action)
        {
            case RowAction.Insert:
                await InsertAsync(db, type, key, row!, defaults.Concat(row!.Fill).GroupBy(d => d.Key).ToDictionary(g => g.Key, g => g.Last().Value), ct);
                ReferenceDataApplier.Remember(db, states, list, row!);
                break;
            case RowAction.Update:
                await UpdateAsync(db, type, key, row!.Key, row.Values, ct);
                ReferenceDataApplier.Remember(db, states, list, row);
                break;
            case RowAction.Unchanged:
                if (!states.ContainsKey(step.Key)) ReferenceDataApplier.Remember(db, states, list, row!);
                break;
            case RowAction.UpstreamChanged:
                problems.Add(InstallNote.Kept($"reference-data {list}: row {step.Key} was changed by the customer and is kept ({string.Join(", ", step.ChangedFields)})."));
                break;
            case RowAction.Retire:
                await RetireAsync(db, type, key, step.Key, options, ct);
                break;
        }
    }

    /// <summary>The shipped values as the table stores them (a lookup by row key resolved to the target's Id), so a comparison never fails on "1" against "1.0".</summary>
    private static async Task<IReadOnlyDictionary<string, string?>> CanonicalAsync(PEMSDbContext db, RecordTypeRegistry registry, RecordType type, ShippedRow row, List<string> problems, string list, CancellationToken ct)
    {
        var values = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (name, shipped) in row.Values)
        {
            var field = RecordFields.Of(type, name)!;
            // SCRUM-1070: a key that is a number itself
            var named = field.Type == "lookup" && shipped?.StartsWith(KeyPrefix, StringComparison.Ordinal) == true;
            var text = named ? shipped![KeyPrefix.Length..] : shipped;
            if (field.Type == "lookup" && text is not null && (named || RecordLookups.Id(text) is null))
            {
                var target = await registry.GetAsync(field.Target, ct);
                // a model with no unique field: its record-key
                var targetKey = target is null ? null : KeyName(target, null) ?? KeyName(target, RecordSql.SystemName(target, "recordKey"));
                var id = targetKey is null ? null : await RecordDb.ScalarAsync(db, $"SELECT {RecordSql.Sys(target!, "id")} FROM {RecordSql.Quoted(target!.Key)} WHERE {RecordSql.Column(target!, targetKey)} = @p0;", [KeyValue(target!, targetKey, text)], ct);
                if (id is null) problems.Add($"reference-data {list}: row {row.Key}: '{text}' is not a row key of {field.Target}.");
                values[name] = id is null ? null : Canon(id);
                continue;
            }
            if (!RecordValues.TryConvert(field, text, "system", out var value))
                throw new ArgumentException($"row {row.Key}: the value of '{name}' does not fit its field.");
            values[name] = Canon(value);
        }
        return values;
    }

    /// <summary>A shipped row cleaned the way a write of the model cleans it: the fields with sanitize: rich-text go through the sanitizer (so an unchanged row compares equal to what was stored).</summary>
    private static IReadOnlyDictionary<string, string?> Clean(RecordType type, PEMS.Application.Interfaces.IRichTextSanitizerService? sanitizer, IReadOnlyDictionary<string, string?> values)
    {
        if (sanitizer is null || !type.Fields.Any(f => f.Sanitize == "rich-text")) return values;
        var bag = values.AsRoot();
        FieldNormalize.Sanitize(sanitizer, type, bag);
        return new SortedDictionary<string, string?>(bag.ToDictionary(v => v.Key, v => v.Value as string, StringComparer.Ordinal), StringComparer.Ordinal);
    }

    private static async Task<IReadOnlyDictionary<string, string?>> CanonicalFillAsync(PEMSDbContext db, RecordTypeRegistry registry, RecordType type, IReadOnlyDictionary<string, string?> fill, string key, List<string> problems, string list, CancellationToken ct)
        => fill.Count == 0 ? fill : await CanonicalAsync(db, registry, type, new ShippedRow(key, DataOwners.Platform, fill), problems, list, ct);

    private static async Task<List<StoredRow>> StoredAsync(PEMSDbContext db, RecordTypeRegistry registry, RecordType type, string keyName, string list, IReadOnlyList<string> names, SeedOptions options, IReadOnlySet<string> shippedKeys, CancellationToken ct)
    {
        var flag = options.RetireField ?? RecordSql.SystemName(type, "isActive");
        var columns = names.Concat(options.Legacy?.Names.Keys ?? []).Append(keyName).Append(flag).Distinct(StringComparer.Ordinal).ToList();
        var rows = await RecordDb.RowsAsync(db, $"SELECT {string.Join(", ", columns.Select(c => RecordSql.Column(type, c)))} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, keyName)} IS NOT NULL;", [], columns, ct);
        var states = (await db.ReferenceDataRowStates.Where(s => s.ListKey == list).ToListAsync(ct)).ToDictionary(s => s.RowKey, StringComparer.Ordinal);
        if (options.Legacy is { } legacy) await RebaseAsync(db, registry, type, list, legacy, names, rows, keyName, shippedKeys, states, ct);
        return rows.Select(r =>
        {
            var key = Canon(r[keyName])!;
            states.TryGetValue(key, out var state);
            var active = options.RetireField is null ? r[flag] is not false : Canon(r[flag]) != options.RetireValue;
            var values = names.ToDictionary(n => n, n => Canon(r[n]), StringComparer.Ordinal);
            // SCRUM-1420: a converted record type kept its rows and got slugs
            if (state is not null) state.ShippedHash = ReferenceDataSync.Renamed(values, type.OldNames, state.ShippedHash);
            return new StoredRow(key, state?.Owner ?? DataOwners.Application, values, state?.ShippedHash, active, state is not null);
        }).ToList();
    }

    /// <summary>
    /// The rows the list moved from <c>legacy.list</c>: for each shipped row that has a state there and none here, the stored row is put in the shape the old list fingerprinted (<c>legacy.names</c>: slug to old
    /// name; <c>legacy.keys</c>: lookups as the key of their target; an empty text as nothing). Equal to the old fingerprint: nobody edited it, so it is remembered under this list with the fingerprint of its
    /// values here (the next change of the product reaches it). Not equal: remembered as edited. The old state is removed either way.
    /// </summary>
    private static async Task RebaseAsync(PEMSDbContext db, RecordTypeRegistry registry, RecordType type, string list, SeedLegacy legacy, IReadOnlyList<string> names, List<Dictionary<string, object?>> rows, string keyName,
        IReadOnlySet<string> shippedKeys, Dictionary<string, ReferenceDataRowState> states, CancellationToken ct)
    {
        var held = await db.ReferenceDataRowStates.Where(s => s.ListKey == legacy.List && shippedKeys.Contains(s.RowKey)).ToListAsync(ct);
        var old = held.Where(s => !states.ContainsKey(s.RowKey)).ToList();
        if (old.Count == 0) return;
        var keyOf = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var lookup in legacy.Keys)
        {
            var target = type.Field(lookup)?.Target is { } t ? await registry.GetAsync(t, ct) : null;
            var targetKey = target is null ? null : KeyName(target, null);
            if (target is null || targetKey is null) continue;
            var pairs = await RecordDb.RowsAsync(db, $"SELECT {RecordSql.Sys(target, "id")}, {RecordSql.Column(target, targetKey)} FROM {RecordSql.Quoted(target.Key)};", [], ["id", "key"], ct);
            keyOf[lookup] = pairs.Where(p => p["key"] is not null).ToDictionary(p => Canon(p["id"])!, p => Canon(p["key"])!, StringComparer.Ordinal);
        }
        var byKey = rows.ToDictionary(r => Canon(r[keyName])!, StringComparer.Ordinal);
        foreach (var o in old)
        {
            if (!byKey.TryGetValue(o.RowKey, out var row)) continue;   // the row is not stored: it is inserted by this run
            var shape = LegacyShape(legacy, slug => Canon(row[slug]), keyOf);
            var unedited = ReferenceDataSync.Fingerprint(shape) == o.ShippedHash;
            var now = names.ToDictionary(n => n, n => Canon(row[n]), StringComparer.Ordinal);
            var moved = new ReferenceDataRowState
            {
                ListKey = list,
                RowKey = o.RowKey,
                Owner = o.Owner,
                ShippedHash = unedited ? ReferenceDataSync.Fingerprint(now) : o.ShippedHash,
                UpdatedAtUtc = DateTime.UtcNow,
            };
            db.ReferenceDataRowStates.Add(moved);
            db.ReferenceDataRowStates.Remove(o);
            states[o.RowKey] = moved;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The values of a stored row in the shape the old list fingerprinted: each slug of <c>legacy.names</c> under its old name, a lookup of <c>legacy.keys</c> as the key of its target (<paramref name="keyOf"/>: slug to id to key), an empty text as nothing. Pure.</summary>
    public static SortedDictionary<string, string?> LegacyShape(SeedLegacy legacy, Func<string, string?> stored, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> keyOf)
    {
        var shape = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (slug, oldName) in legacy.Names)
        {
            var value = stored(slug);
            if (value is not null && keyOf.TryGetValue(slug, out var map)) value = map.GetValueOrDefault(value);
            shape[oldName!] = string.IsNullOrEmpty(value) ? null : value;
        }
        return shape;
    }

    /// <summary>A row of <paramref name="ensure"/>'s model that must exist: added with its values when no row has its key; an existing one is never changed.</summary>
    private static async Task EnsureAsync(PEMSDbContext db, RecordTypeRegistry registry, SeedEnsure ensure, List<string> problems, string list, CancellationToken ct)
    {
        var target = await registry.GetAsync(ensure.RecordType, ct);
        if (target is null || KeyName(target, null) is not { } targetKey) { problems.Add($"reference-data {list}: ensure {ensure.RecordType}: no such model or no unique field to key it by."); return; }
        if (ensure.Values.Keys.FirstOrDefault(n => target.Field(n) is null || n == targetKey) is { } unknown) { problems.Add($"reference-data {list}: ensure {ensure.RecordType}: '{unknown}' is not a field to set."); return; }
        if (await RecordDb.ScalarAsync(db, $"SELECT TOP (1) {RecordSql.Sys(target, "id")} FROM {RecordSql.Quoted(target.Key)} WHERE {RecordSql.Column(target, targetKey)} = @p0;", [KeyValue(target, targetKey, ensure.Key)], ct) is not null) return;
        var row = new ShippedRow(ensure.Key, DataOwners.Platform, ensure.Values);
        await InsertAsync(db, target, targetKey, row with { Values = await CanonicalAsync(db, registry, target, row, problems, list, ct) }, null, ct);
    }

    /// <summary>
    /// The shipped rows an addMissing list adds: those whose values of the <paramref name="identity"/> fields match no stored row (a stored value is compared by <see cref="Canon"/>) and no shipped row before them,
    /// in the order shipped. Pure.
    /// </summary>
    public static IReadOnlyList<ShippedRow> MissingRows(IReadOnlyList<string> identity, IEnumerable<IReadOnlyDictionary<string, object?>> stored, IReadOnlyList<ShippedRow> shipped)
    {
        var known = stored.Select(r => string.Join('\u001f', identity.Select(c => Canon(r[c])))).ToHashSet(StringComparer.Ordinal);
        return shipped.Where(row => known.Add(string.Join('\u001f', identity.Select(c => row.Values.GetValueOrDefault(c))))).ToList();
    }

    /// <summary>The rows of an addMissing list: one is added when no stored row has the same values of the identifying fields; nothing is changed or remembered. Returns the number added.</summary>
    private static async Task<int> AddMissingAsync(PEMSDbContext db, RecordType type, IReadOnlyList<string> identity, IReadOnlyList<ShippedRow> shipped, IReadOnlyDictionary<string, string?> defaults, CancellationToken ct)
    {
        var stored = await RecordDb.RowsAsync(db, $"SELECT {string.Join(", ", identity.Select(c => RecordSql.Column(type, c)))} FROM {RecordSql.Quoted(type.Key)};", [], identity, ct);
        var added = 0;
        foreach (var row in MissingRows(identity, stored, shipped))
        {
            await InsertAsync(db, type, null, row, defaults.Concat(row.Fill).GroupBy(d => d.Key).ToDictionary(g => g.Key, g => g.Last().Value), ct);
            added++;
        }
        return added;
    }

    /// <summary>The fields of <paramref name="row"/>.Fill that are empty in the stored row are written; the number of rows changed (0 or 1).</summary>
    private static async Task<int> FillAsync(PEMSDbContext db, RecordType type, string keyName, ShippedRow row, CancellationToken ct)
    {
        var names = row.Fill.Keys.ToList();
        var stored = await RecordDb.RowsAsync(db, $"SELECT {string.Join(", ", names.Select(c => RecordSql.Column(type, c)))} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, keyName)} = @p0;", [KeyValue(type, keyName, row.Key)], names, ct);
        if (stored.Count == 0) return 0;
        var empty = row.Fill.Where(f => f.Value is not null && string.IsNullOrEmpty(Canon(stored[0][f.Key]))).ToDictionary(f => f.Key, f => f.Value);
        if (empty.Count == 0) return 0;
        await UpdateAsync(db, type, keyName, row.Key, empty, ct);
        return 1;
    }

    private sealed record PendingLinks(RecordType Type, string KeyName, string Key, string List, IReadOnlyDictionary<string, IReadOnlyList<string>> Links);

    /// <summary>The links of the shipped rows: each missing link is added (the stored ones are kept, an administrator may have linked more). The keys are the row keys of the same model; an unknown one is reported. Returns the number of rows whose links grew.</summary>
    private static async Task<int> LinkAsync(PEMSDbContext db, IReadOnlyList<PendingLinks> pending, List<string> problems, CancellationToken ct)
    {
        var type = pending[0].Type;
        if (ModelAdoptions.TableOf(type.Key) is not { } table) return 0;
        var ids = (await RecordDb.RowsAsync(db, $"SELECT {RecordSql.Sys(type, "id")}, {RecordSql.Column(type, pending[0].KeyName)} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, pending[0].KeyName)} IS NOT NULL;", [], ["id", "key"], ct))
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
                    if (ids.TryGetValue(k, out var to)) wanted.Add(to); else problems.Add($"reference-data {item.List}: row {item.Key}: the linked row '{k}' of {slug} does not exist.");
                var current = (await RecordDb.RowsAsync(db, $"SELECT {links.Value} FROM {links.Links} WHERE {links.Key} = @p0;", [id], ["v"], ct)).Select(r => Convert.ToInt32(r["v"], CultureInfo.InvariantCulture)).ToHashSet();
                var union = current.Union(links.Ids(string.Join(',', wanted), id)).Order().ToList();
                if (union.Count == current.Count) continue;
                await RecordSideRows.WriteAsync(db, type, id, new Dictionary<string, object?> { [slug] = string.Join(',', union) }, "system", ct);
                changed++;
            }
        }
        return changed;
    }

    /// <summary>A row the product stopped shipping is switched off: the retire field set to the retire value, else the system column is-active cleared. Never deleted.</summary>
    private static Task RetireAsync(PEMSDbContext db, RecordType type, string keyName, string key, SeedOptions options, CancellationToken ct)
    {
        if (options.RetireField is { } field)
            return UpdateAsync(db, type, keyName, key, new Dictionary<string, string?> { [field] = options.RetireValue }, ct);
        return RecordAudit.UpdateAsync(db, type, $"{RecordSql.Sys(type, "isActive")} = 0{ModelAdoptions.Stamp(type, "N'system'")}", $"{RecordSql.Column(type, keyName)} = @p0", [KeyValue(type, keyName, key)],
            new Dictionary<string, object?>(StringComparer.Ordinal) { [RecordSql.SystemName(type, "isActive")] = false }, "system", ct);
    }

    private static async Task InsertAsync(PEMSDbContext db, RecordType type, string? keyName, ShippedRow row, IReadOnlyDictionary<string, string?>? extra, CancellationToken ct)
    {
        var all = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        foreach (var v in extra ?? new Dictionary<string, string?>()) all[v.Key] = v.Value;
        foreach (var v in row.Values) all[v.Key] = v.Value;
        if (type.Adopt is not null)   // SCRUM-1250 (wave 2f): an adopted model is written as the record engine writes it (stamps, side rows, links)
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
        if (ModelAdoptions.HasSystem(type, "createdBy")) { columns.Add(RecordSql.Sys(type, "createdBy")); values.Add("N'system'"); }   // SCRUM-1323 (G-WA)
        foreach (var (name, text) in all)
        {
            parameters.Add(Value(type, name, text));
            columns.Add(RecordSql.Column(type, name));
            values.Add("@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture));
        }
        await RecordAudit.InsertAsync(db, type, $"INSERT INTO {RecordSql.Quoted(type.Key)} ({string.Join(", ", columns)}) OUTPUT INSERTED.{RecordSql.Sys(type, "id")} VALUES ({string.Join(", ", values)});",
            parameters, ["id"], "system", ct);
    }

    private static async Task UpdateAsync(PEMSDbContext db, RecordType type, string keyName, string key, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var parameters = new List<object?> { KeyValue(type, keyName, key) };
        var sets = new List<string>();
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        var side = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (Audit(type) is { Length: > 0 } audit) sets.Add(audit);   // SCRUM-1323 (G-WA): an adopted table may have no stamp columns
        foreach (var (name, text) in values)
        {
            // SCRUM-1250 (P3, P4): written after the record's own row
            if (type.Adopt?.IsSide(name) == true) { side[name] = Value(type, name, text); continue; }
            if (ModelAdoptions.Waits(type, name)) continue;   // SCRUM-1418: its column is not there yet
            parameters.Add(Value(type, name, text));
            sets.Add($"{RecordSql.Column(type, name)} = @p{(parameters.Count - 1).ToString(CultureInfo.InvariantCulture)}");
            changes[name] = parameters[^1];
        }
        if (sets.Count > 0) await RecordAudit.UpdateAsync(db, type, string.Join(", ", sets), $"{RecordSql.Column(type, keyName)} = @p0", parameters, changes, "system", ct);
        if (side.Count > 0 && await RecordDb.ScalarAsync(db, $"SELECT TOP (1) {RecordSql.Sys(type, "id")} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, keyName)} = @p0;", [KeyValue(type, keyName, key)], ct) is { } id)
            await RecordSideRows.WriteAsync(db, type, Convert.ToInt32(id, CultureInfo.InvariantCulture), side, "system", ct);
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
        var alone = (type.UniqueRules ?? []).Select(r => r["fields"] is JsonArray { Count: 1 } one ? (string?)one[0] : null).ToList();
        var unique = type.Fields.Where(f => f.Unique || alone.Contains(f.Name)).Select(f => f.Name).ToList();
        if (keyField is not null) return unique.Contains(keyField, StringComparer.Ordinal) ? keyField : null;
        return unique.Count == 1 ? unique[0] : null;
    }

    /// <summary>A row key as its column stores it: the text itself for RecordKey and record-key, the converted value for a model's key field (a number key of a number field).</summary>
    private static object? KeyValue(RecordType type, string keyName, string key) => type.Field(keyName) is not null ? Value(type, keyName, key) : key;

    // SCRUM-1323 (G-WA): only the stamp columns the table has
    private static string Audit(RecordType type) => ModelAdoptions.Stamp(type, "N'system'").TrimStart(',', ' ');

    private static object? Value(RecordType type, string name, string? canonical)
        => RecordValues.TryConvert(RecordFields.Of(type, name)!, canonical, "system", out var v) ? v : null;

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
