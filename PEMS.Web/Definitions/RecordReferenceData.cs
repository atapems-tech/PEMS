using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Domain.Entities;
using PEMS.Licensing.Formats;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Initialization;

namespace PEMS.Web.Definitions;

// Value lists and sample records of a module as reference data. A reference-data definition with "model" writes its rows into that model's table, by the
// same rule as the platform lists (ReferenceDataSync.Plan): the product's rows are inserted and, while nobody edited them, updated.

// The seed inputs of a list that writes into a model (ReferenceDataPart.Options).

public static partial class RecordReferenceDataApplier
{
    public const string SamplesSetting = "Definitions:Samples:Apply";

    /// <summary>A lookup value written as <c>key:10850</c> is always the key of the target row; without it a number is the row's id.</summary>
    public const string KeyPrefix = "key:";

    /// <summary>A list that writes into a model of another module (its key does not start with the model's module prefix, as <c>erm-risk-indicators</c> writing
    /// into <c>indicators.indicator</c>) is applied after the lists of that module, so the option lists its rows name exist first.</summary>
    public static bool IsForeign(string listKey, string recordModelKey)
        => RecordSql.IsModelKey(recordModelKey, out var module, out _) && !listKey.StartsWith(module + "-", StringComparison.Ordinal);

    private static string? Unfit(RecordModel type, string? key, IReadOnlyList<ShippedRow> rows, SeedOptions options)
    {
        var named = rows.SelectMany(r => r.Values.Keys.Concat(r.Fill.Keys)).Concat(options.Defaults.Keys)
            .Concat(options.RetireField is null ? [] : [options.RetireField]);
        if (named.FirstOrDefault(n => (type.Field(n) is null && n != "is-active") || (n == key && options.AddMissing is null)) is { } unknown)
            return $"'{unknown}' is not a field of {type.Key}{(unknown == key ? " to set (the row key fills it)" : "")}.";
        if (rows.SelectMany(r => r.Links.Keys).FirstOrDefault(n => type.Adopt?.Links.ContainsKey(n) != true) is { } notLinks)
            return $"'{notLinks}' is not a link-list field of {type.Key}.";
        // a row that fills a text field with a Persian twin fills the twin too; a list that breaks it is not written
        foreach (var r in rows)
            foreach (var (name, value) in r.Values)
                if (!string.IsNullOrWhiteSpace(value) && type.Twin(name) is { } twin && string.IsNullOrWhiteSpace(r.Values.GetValueOrDefault(twin.Name)))
                    return $"row {r.Key}: '{name}' has no Persian '{name}Fa' (fa and en are both required).";
        return null;
    }

    private static async Task StepAsync(PEMSDbContext db, RecordModel type, string key, string list, RowPlan step, ShippedRow? row,
        IReadOnlyDictionary<string, string?> defaults, SeedOptions options,
        Dictionary<string, PEMS.Domain.Entities.ReferenceDataRowState> states, List<string> problems, ShipDecisions? decisions, CancellationToken ct)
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
            case RowAction.UpstreamChanged when step.ConflictIn(list) is { } conflict && decisions?.For(conflict) is { } decision:
                if (decision.Choice == ConflictChoice.Product) await UpdateAsync(db, type, key, row!.Key, row.Values, ct);
                ReferenceDataApplier.Settle(db, states, list, row!, decision.Choice);
                break;
            case RowAction.UpstreamChanged:
                problems.Add(InstallNote.Kept($"reference-data {list}: row {step.Key} was changed by the customer and is kept "
                    + $"({string.Join(", ", step.ChangedFields)})."));
                break;
            case RowAction.Retire:
                await RetireAsync(db, type, key, step.Key, options, ct);
                break;
        }
    }

    /// <summary>The shipped values as the table stores them (a lookup by row key resolved to the target's Id), so a comparison never fails on "1" against
    /// "1.0".</summary>
    private static async Task<IReadOnlyDictionary<string, string?>> CanonicalAsync(PEMSDbContext db, RecordModelRegistry registry, RecordModel type,
        ShippedRow row, List<string> problems, string list, CancellationToken ct)
    {
        var values = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (name, shipped) in row.Values)
        {
            var field = RecordFields.Of(type, name)!;
            // a key that is a number itself
            var named = field.Type == "lookup" && shipped?.StartsWith(KeyPrefix, StringComparison.Ordinal) == true;
            var text = named ? shipped![KeyPrefix.Length..] : shipped;
            if (field.Type == "lookup" && text is not null && (named || RecordLookups.Id(text) is null))
            {
                var target = await registry.GetAsync(field.Target, ct);
                // a model with no unique field: its record-key
                var targetKey = target is null ? null : KeyName(target, null) ?? KeyName(target, "record-key");
                var id = targetKey is null ? null
                    : await RecordDb.ScalarAsync(db,
                    $"SELECT {RecordSql.Column(target!, "id")} FROM {RecordSql.Quoted(target!.Key)} WHERE {RecordSql.Column(target!, targetKey)} = @p0;",
                    [KeyValue(target!, targetKey, text)], ct);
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

    private static IReadOnlyDictionary<string, string?> Clean(RecordModel type, PEMS.Application.Interfaces.IRichTextSanitizerService? sanitizer,
        IReadOnlyDictionary<string, string?> values)
    {
        if (sanitizer is null || !type.Fields.Any(f => f.Sanitize == "rich-text")) return values;
        var bag = values.AsRoot();
        FieldNormalize.Sanitize(sanitizer, type, bag);
        return new SortedDictionary<string, string?>(bag.ToDictionary(v => v.Key, v => v.Value as string, StringComparer.Ordinal), StringComparer.Ordinal);
    }

    private static async Task<IReadOnlyDictionary<string, string?>> CanonicalFillAsync(PEMSDbContext db, RecordModelRegistry registry, RecordModel type,
        IReadOnlyDictionary<string, string?> fill, string key, List<string> problems, string list, CancellationToken ct)
        => fill.Count == 0 ? fill : await CanonicalAsync(db, registry, type, new ShippedRow(key, DataOwners.Platform, fill), problems, list, ct);

    private static async Task<List<StoredRow>> StoredAsync(PEMSDbContext db, RecordModelRegistry registry, RecordModel type, string keyName, string list,
        IReadOnlyList<string> names, SeedOptions options, CancellationToken ct)
    {
        var flag = options.RetireField ?? "is-active";
        var columns = names.Append(keyName).Append(flag).Distinct(StringComparer.Ordinal).ToList();
        var rows = await RecordDb.RowsAsync(db,
            $"SELECT {string.Join(", ", columns.Select(c => RecordSql.Column(type, c)))} FROM {RecordSql.Quoted(type.Key)} WHERE "
            + $"{RecordSql.Column(type, keyName)} IS NOT NULL;", [], columns, ct);
        var states = (await db.ReferenceDataRowStates.Where(s => s.ListKey == list).ToListAsync(ct)).ToDictionary(s => s.RowKey, StringComparer.Ordinal);
        return rows.Select(r =>
        {
            var key = Canon(r[keyName])!;
            states.TryGetValue(key, out var state);
            var active = options.RetireField is null ? r[flag] is not false : Canon(r[flag]) != options.RetireValue;
            var values = names.ToDictionary(n => n, n => Canon(r[n]), StringComparer.Ordinal);
            return new StoredRow(key, state?.Owner ?? DataOwners.Application, values, state?.ShippedHash, active, state is not null);
        }).ToList();
    }

    /// <summary>A row of <paramref name="ensure"/>'s model that must exist: added with its values when no row has its key; an existing one is never
    /// changed.</summary>
    private static async Task EnsureAsync(PEMSDbContext db, RecordModelRegistry registry, SeedEnsure ensure, List<string> problems, string list,
        CancellationToken ct)
    {
        var target = await registry.GetAsync(ensure.RecordModel, ct);
        if (target is null || KeyName(target, null) is not { } targetKey)
            { problems.Add($"reference-data {list}: ensure {ensure.RecordModel}: no such model or no unique field to key it by."); return; }
        if (ensure.Values.Keys.FirstOrDefault(n => target.Field(n) is null || n == targetKey) is { } unknown)
            { problems.Add($"reference-data {list}: ensure {ensure.RecordModel}: '{unknown}' is not a field to set."); return; }
        if (await RecordDb.ScalarAsync(db,
            $"SELECT TOP (1) {RecordSql.Column(target, "id")} FROM {RecordSql.Quoted(target.Key)} WHERE {RecordSql.Column(target, targetKey)} = @p0;",
            [KeyValue(target, targetKey, ensure.Key)], ct) is not null) return;
        var row = new ShippedRow(ensure.Key, DataOwners.Platform, ensure.Values);
        await InsertAsync(db, target, targetKey, row with { Values = await CanonicalAsync(db, registry, target, row, problems, list, ct) }, null, ct);
    }

    /// <summary>The shipped rows an addMissing list adds: those whose values of the <paramref name="identity"/> fields match no stored row (a stored value is
    /// compared by <see cref="Canon"/>) and no shipped row before them, in the order shipped. Pure.</summary>
    public static IReadOnlyList<ShippedRow> MissingRows(IReadOnlyList<string> identity, IEnumerable<IReadOnlyDictionary<string, object?>> stored,
        IReadOnlyList<ShippedRow> shipped)
    {
        var known = stored.Select(r => string.Join('\u001f', identity.Select(c => Canon(r[c])))).ToHashSet(StringComparer.Ordinal);
        return shipped.Where(row => known.Add(string.Join('\u001f', identity.Select(c => row.Values.GetValueOrDefault(c))))).ToList();
    }

    private static async Task<int> AddMissingAsync(PEMSDbContext db, RecordModel type, string list, IReadOnlyList<string> identity, IReadOnlyList<ShippedRow> shipped,
        IReadOnlyDictionary<string, string?> defaults, CancellationToken ct)
    {
        IEnumerable<string?> Identity(ShippedRow row) => identity.Select(f => row.Values.GetValueOrDefault(f));
        var offered = await OfferedRows.ReadAsync(db, list, ct);
        var stored = await RecordDb.RowsAsync(db,
            $"SELECT {string.Join(", ", identity.Select(c => RecordSql.Column(type, c)))} FROM {RecordSql.Quoted(type.Key)};", [], identity, ct);
        var added = 0;
        foreach (var row in MissingRows(identity, stored, shipped).Where(r => !offered.Had(Identity(r))))
        {
            await InsertAsync(db, type, null, row, defaults.Concat(row.Fill).GroupBy(d => d.Key).ToDictionary(g => g.Key, g => g.Last().Value), ct);
            added++;
        }
        foreach (var row in shipped) offered.Remember(Identity(row));
        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
        return added;
    }

    private static async Task<int> FillAsync(PEMSDbContext db, RecordModel type, string keyName, ShippedRow row, CancellationToken ct)
    {
        var names = row.Fill.Keys.ToList();
        var stored = await RecordDb.RowsAsync(db,
            $"SELECT {string.Join(", ", names.Select(c => RecordSql.Column(type, c)))} FROM {RecordSql.Quoted(type.Key)} WHERE "
            + $"{RecordSql.Column(type, keyName)} = @p0;", [KeyValue(type, keyName, row.Key)], names, ct);
        if (stored.Count == 0) return 0;
        var empty = row.Fill.Where(f => f.Value is not null && string.IsNullOrEmpty(Canon(stored[0][f.Key]))).ToDictionary(f => f.Key, f => f.Value);
        if (empty.Count == 0) return 0;
        await UpdateAsync(db, type, keyName, row.Key, empty, ct);
        return 1;
    }

    /// <summary>The name of the column that holds a row's key: <c>recordKey</c> for a model; for a model the unique field <paramref name="keyField"/> names,
    /// else its only unique field.</summary>
    public static string? KeyName(RecordModel type, string? keyField)
    {
        if (keyField == "record-key") return keyField;
        var alone = type.AlwaysUnique.Select(r => r["fields"] is JsonArray { Count: 1 } one ? (string?)one[0] : null).ToList();
        var unique = type.Fields.Where(f => f.Unique || alone.Contains(f.Name)).Select(f => f.Name).ToList();
        if (keyField is not null) return unique.Contains(keyField, StringComparer.Ordinal) ? keyField : null;
        return unique.Count == 1 ? unique[0] : null;
    }

    private static object? KeyValue(RecordModel type, string keyName, string key) => type.Field(keyName) is not null ? Value(type, keyName, key) : key;

    // only the stamp columns the table has
    private static string Audit(RecordModel type) => ModelAdoptions.Stamp(type, "N'system'").TrimStart(',', ' ');

    private static object? Value(RecordModel type, string name, string? canonical)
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
