using System.Globalization;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Definitions;

// SCRUM-803: the applier of shipped reference data. It writes the rows of a reference-data definition into the lookup table of its list, by the rule of ReferenceDataSync.Plan (SCRUM-516): the product's rows are
// inserted and, while nobody edited them, updated; a row the customer owns or edited is never written (a difference is reported); a row the product stopped shipping is retired (inactive), never deleted.
// What the product wrote is remembered per row in ReferenceDataRowStates (stable key and the fingerprint of the values), so "edited" is a fact and not a guess. A lookup row that already exists with exactly the
// shipped values (an install made by the old C# seeder) is adopted: from then on it is the product's row.

/// <summary>
/// Where a list lives: the lookup entity, the property that holds the stable row key, the active flag (retire) and what a new row gets besides its values.
/// SCRUM-1147: a table with no key column gives <paramref name="MatchBy"/> instead of a key property: the values (one or more, such as Name and LetterType) that find a row's table row, compared without case.
/// The stable key then lives only in ReferenceDataRowStates. Such a list only adds: a row whose table row is gone or no longer matches (the customer deleted it or edited its natural key) is not
/// brought back once the product wrote or adopted it, and a row the product stops shipping is left as it is.
/// </summary>
/// <remarks>SCRUM-1192: <paramref name="Lookups"/> lets a value name a row of another table by its code (<c>"disciplineId": "MECH"</c>); it is written as that row's key.</remarks>
public sealed record ReferenceListBinding<T>(string ListKey, string? KeyProperty, string? ActiveProperty = null, Action<T>? OnCreate = null, IReadOnlyList<string>? MatchBy = null,
    IReadOnlyList<ReferenceLookup>? Lookups = null) where T : class, new();

/// <summary>
/// SCRUM-1192: the value <paramref name="Value"/> of a list holds the <paramref name="CodeProperty"/> of a row of <paramref name="Entity"/> (compared without case) and is written as its
/// <paramref name="KeyProperty"/>. A row whose code resolves to nothing is skipped and reported (<see cref="ReferenceDataApplyResult.Unresolved"/>): never written with a null key, never retired.
/// </summary>
public sealed record ReferenceLookup(string Value, Type Entity, string CodeProperty, string KeyProperty);

public sealed record ReferenceDataApplyResult(int Inserted, int Updated, int Adopted, int Retired, IReadOnlyList<string> UpstreamChanged)
{
    public int Unchanged { get; init; }

    /// <summary>SCRUM-1192: the rows skipped because a code they name is not in its table ("row: value 'code'").</summary>
    public IReadOnlyList<string> Unresolved { get; init; } = [];
}

public sealed class ReferenceDataApplier(PEMSDbContext db)
{
    public async Task<ReferenceDataApplyResult> ApplyAsync<T>(string payloadJson, ReferenceListBinding<T> binding, CancellationToken ct = default) where T : class, new()
    {
        var errors = new ReferenceDataKind().Validate(payloadJson, new DefinitionLimits());
        if (errors.Count > 0) throw new InvalidOperationException($"The reference data list '{binding.ListKey}' is not valid: " + string.Join("; ", errors.Select(e => $"{e.Pointer} {e.Message}")));

        IReadOnlyList<ShippedRow> shippedRaw = ReferenceDataKind.Rows(payloadJson);
        var names = shippedRaw.SelectMany(r => r.Values.Keys).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase;
        var props = names.ToDictionary(n => n, n => typeof(T).GetProperty(n, Flags) ?? throw new InvalidOperationException($"'{n}' is not a property of {typeof(T).Name} (list '{binding.ListKey}')."), StringComparer.Ordinal);
        var natural = binding.MatchBy is { Count: > 0 };   // SCRUM-1147
        if (natural == binding.KeyProperty is not null) throw new InvalidOperationException($"The list '{binding.ListKey}' has either a key property or the values it is matched by, not both or neither.");
        var keyProp = natural ? null : typeof(T).GetProperty(binding.KeyProperty!, Flags) ?? throw new InvalidOperationException($"{binding.KeyProperty} is not a property of {typeof(T).Name}.");
        var matchBy = natural ? binding.MatchBy!.Select(m => names.FirstOrDefault(n => string.Equals(n, m, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException($"'{m}' is not a value of the list '{binding.ListKey}' (MatchBy).")).ToList() : new List<string>();
        var activeProp = binding.ActiveProperty is null ? null : typeof(T).GetProperty(binding.ActiveProperty, Flags) ?? throw new InvalidOperationException($"{binding.ActiveProperty} is not a property of {typeof(T).Name}.");

        // SCRUM-1192: a value that names another table's row by its code becomes that row's key; a row naming a code that is not there is skipped and reported, never written with a null key
        var unresolved = new List<string>();
        var skipped = new HashSet<string>(StringComparer.Ordinal);
        if (binding.Lookups is { Count: > 0 })
        {
            var codes = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            foreach (var lookup in binding.Lookups)
            {
                var name = names.FirstOrDefault(n => string.Equals(n, lookup.Value, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException($"'{lookup.Value}' is not a value of the list '{binding.ListKey}' (Lookups).");
                codes[name] = await (Task<Dictionary<string, string>>)typeof(ReferenceDataApplier).GetMethod(nameof(CodesAsync), BindingFlags.NonPublic | BindingFlags.Instance)!
                    .MakeGenericMethod(lookup.Entity).Invoke(this, [lookup.CodeProperty, lookup.KeyProperty, ct])!;
            }
            var resolved = new List<ShippedRow>();
            foreach (var r in shippedRaw)
            {
                var missing = codes.Where(c => r.Values.GetValueOrDefault(c.Key) is { } code && !c.Value.ContainsKey(code)).Select(c => $"{c.Key} '{r.Values[c.Key]}'").ToList();
                if (missing.Count > 0) { unresolved.Add($"{r.Key}: {string.Join(", ", missing)}"); skipped.Add(r.Key); continue; }
                var values = new Dictionary<string, string?>(r.Values, StringComparer.Ordinal);
                foreach (var (name, map) in codes) if (values.GetValueOrDefault(name) is { } code) values[name] = map[code];
                resolved.Add(new ShippedRow(r.Key, r.Owner, values));
            }
            shippedRaw = resolved;
        }

        // the shipped values in the form the table stores them, so a comparison never fails on "1" against "1.0"
        var shipped = shippedRaw.Select(r => new ShippedRow(r.Key, r.Owner, names.ToDictionary(n => n, n => Canonical(r.Values.GetValueOrDefault(n), props[n].PropertyType), StringComparer.Ordinal))).ToList();
        var shippedByKey = shipped.ToDictionary(r => r.Key, StringComparer.OrdinalIgnoreCase);
        var states = (await db.ReferenceDataRowStates.Where(s => s.ListKey == binding.ListKey).ToListAsync(ct)).ToDictionary(s => s.RowKey, StringComparer.Ordinal);

        var entities = new Dictionary<string, T>(StringComparer.Ordinal);
        if (natural)
        {
            // SCRUM-1147: a table row belongs to the shipped row with the same natural key; the first one found wins, as the key property does
            var byNatural = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in shipped) byNatural.TryAdd(NaturalKey(matchBy.Select(n => r.Values.GetValueOrDefault(n))), r.Key);
            foreach (var e in await db.Set<T>().ToListAsync(ct))
                if (byNatural.TryGetValue(NaturalKey(matchBy.Select(n => Format(props[n].GetValue(e)))), out var rowKey)) entities.TryAdd(rowKey, e);
            // a row the product wrote or adopted whose table row is gone or renamed is the customer's decision: it is neither inserted again nor planned
            shipped = shipped.Where(r => entities.ContainsKey(r.Key) || !states.ContainsKey(r.Key)).ToList();
        }
        else
            foreach (var e in await db.Set<T>().ToListAsync(ct))
            {
                var key = keyProp!.GetValue(e) as string;
                if (key is null) continue;
                entities.TryAdd(shippedByKey.TryGetValue(key, out var s) ? s.Key : key, e);
            }

        var stored = entities.Select(kv =>
        {
            states.TryGetValue(kv.Key, out var state);
            var values = names.ToDictionary(n => n, n => Format(props[n].GetValue(kv.Value)), StringComparer.Ordinal);
            var active = activeProp is null || activeProp.GetValue(kv.Value) is not bool b || b;
            return new StoredRow(kv.Key, state?.Owner ?? DataOwners.Application, values, state?.ShippedHash, active, state is not null);
        }).ToList();

        int inserted = 0, updated = 0, adopted = 0, retired = 0, unchanged = 0;
        var upstream = new List<string>();
        var byKey = shipped.ToDictionary(r => r.Key, StringComparer.Ordinal);
        foreach (var step in ReferenceDataSync.Plan(shipped, stored))
        {
            if (skipped.Contains(step.Key)) continue;   // SCRUM-1192: an unresolved row is left as it is (not retired)
            switch (step.Action)
            {
                case RowAction.Insert:
                {
                    var row = byKey[step.Key];
                    var entity = new T();
                    keyProp?.SetValue(entity, step.Key);
                    Write(entity, row, props);
                    binding.OnCreate?.Invoke(entity);
                    db.Set<T>().Add(entity);
                    db.ReferenceDataRowStates.Add(State(binding.ListKey, row));
                    inserted++;
                    break;
                }
                case RowAction.Update:
                {
                    var row = byKey[step.Key];
                    Write(entities[step.Key], row, props);
                    var state = states[step.Key];
                    state.ShippedHash = ReferenceDataSync.Fingerprint(row.Values);
                    state.Owner = row.Owner;
                    state.UpdatedAtUtc = DateTime.UtcNow;
                    updated++;
                    break;
                }
                case RowAction.Unchanged:
                    if (!states.ContainsKey(step.Key)) { db.ReferenceDataRowStates.Add(State(binding.ListKey, byKey[step.Key])); adopted++; }
                    else unchanged++;
                    break;
                case RowAction.UpstreamChanged:
                    upstream.Add($"{step.Key}: {string.Join(", ", step.ChangedFields)}");
                    break;
                case RowAction.Retire:
                    activeProp?.SetValue(entities[step.Key], false);
                    retired++;
                    break;
            }
        }

        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
        return new ReferenceDataApplyResult(inserted, updated, adopted, retired, upstream) { Unchanged = unchanged, Unresolved = unresolved };
    }

    /// <summary>SCRUM-1192: the key of each row of <typeparamref name="TTarget"/> by its code (codes compared without case; the first row of a code wins).</summary>
    private async Task<Dictionary<string, string>> CodesAsync<TTarget>(string codeProperty, string keyProperty, CancellationToken ct) where TTarget : class
    {
        var code = typeof(TTarget).GetProperty(codeProperty) ?? throw new InvalidOperationException($"{codeProperty} is not a property of {typeof(TTarget).Name}.");
        var key = typeof(TTarget).GetProperty(keyProperty) ?? throw new InvalidOperationException($"{keyProperty} is not a property of {typeof(TTarget).Name}.");
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in await db.Set<TTarget>().AsNoTracking().ToListAsync(ct))
            if (code.GetValue(row) is string c && Format(key.GetValue(row)) is { } k) map.TryAdd(c, k);
        return map;
    }

    /// <summary>SCRUM-1147: the natural key of a row as one text (the values in order, null as empty).</summary>
    private static string NaturalKey(IEnumerable<string?> values) => string.Join("\u001f", values.Select(v => v ?? ""));

    private static ReferenceDataRowState State(string list, ShippedRow row)
        => new() { ListKey = list, RowKey = row.Key, Owner = row.Owner, ShippedHash = ReferenceDataSync.Fingerprint(row.Values), UpdatedAtUtc = DateTime.UtcNow };

    private static void Write<T>(T entity, ShippedRow row, Dictionary<string, PropertyInfo> props) where T : class
    {
        foreach (var (name, prop) in props) prop.SetValue(entity, Parse(row.Values.GetValueOrDefault(name), prop.PropertyType));
    }

    /// <summary>Text as the property's type; missing is null (or the default of a value type).</summary>
    internal static object? Parse(string? text, Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (text is null) return underlying.IsValueType && Nullable.GetUnderlyingType(type) is null ? Activator.CreateInstance(type) : null;
        if (underlying == typeof(string)) return text;
        return Convert.ChangeType(text, underlying, CultureInfo.InvariantCulture);
    }

    /// <summary>A value as the text the comparison uses: booleans in lower case, numbers and dates in the invariant culture.</summary>
    internal static string? Format(object? value) => value switch
    {
        null => null,
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    private static string? Canonical(string? text, Type type) => Format(Parse(text, type));
}

/// <summary>SCRUM-803: the lists that ship as reference data and where their rows live. SCRUM-1250: the running application reads them from the definition store (<see cref="ApplyStoredAsync(IServiceProvider, string, CancellationToken)"/>).</summary>
public static class ReferenceDataCatalog
{
    public const string Folder = "reference-data";
    private static readonly string[] Lists = ["material-uom", "maintenance-type", "qc-discipline", "failure-mechanism", "numbering-scheme", "standard-reference", "letter-template"];

    public static IReadOnlyList<string> ListKeys => Lists;

    /// <summary>
    /// The payload of a shipped list: definitions-system/reference-data/core/{list}.json, or (SCRUM-1230) the inner list of that key in a bundle file of the folder (platform.json).
    /// SCRUM-1313: or the same definition held in the <c>seed</c> section of a container (<see cref="ShippedDefinitionFiles"/>).
    /// </summary>
    public static string LoadPayload(string list, string? folder = null)
    {
        var root = folder ?? Path.Combine(AppContext.BaseDirectory, "definitions-system");
        var path = Path.Combine(root, Folder, "core", list + ".json");
        var shipped = ShippedDefinitionFiles.OfKind(root, Folder).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
        if (shipped.FirstOrDefault(d => d.Key == list) is { } own && !ReferenceDataKind.IsBundle(own.PayloadJson)) return own.PayloadJson;
        foreach (var definition in shipped)
            if (ReferenceDataKind.IsBundle(definition.PayloadJson) && ReferenceDataKind.Lists(definition.Key, definition.PayloadJson).FirstOrDefault(l => l.Key == list) is { PayloadJson: { } found })
                return found;
        throw new FileNotFoundException($"The reference data definition '{list}' is not shipped.", path);
    }

    /// <summary>
    /// SCRUM-1230: the published lists, one entry per list key. A bundle gives one entry per inner list under the inner key (the ListKey its rows are remembered under), so moving lists into a bundle
    /// changes no stored state. A stored single-list definition whose key a bundle also carries is an old copy (the shipper does not retire a definition whose file is gone): an untouched system copy is
    /// skipped, a customized or customer copy wins over the bundle's list, as any customized definition does, and is reported.
    /// </summary>
    public static async Task<IReadOnlyList<PublishedDefinition>> EffectiveAsync(PEMSDbContext db, IReadOnlyList<PublishedDefinition> published, List<string> problems, CancellationToken ct = default)
    {
        var bundled = published.Where(d => ReferenceDataKind.IsBundle(d.PayloadJson))
            .SelectMany(d => ReferenceDataKind.Lists(d.Key, d.PayloadJson).Select(l => new PublishedDefinition(d.Kind, l.Key, d.AppKey, d.VersionNumber, l.PayloadJson, d.ContentHash, d.TitleJson))).ToList();
        var bundledKeys = bundled.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        var singles = published.Where(d => !ReferenceDataKind.IsBundle(d.PayloadJson)).ToList();
        var overlap = singles.Where(d => bundledKeys.Contains(d.Key)).Select(d => d.Key).ToList();
        HashSet<string> kept = overlap.Count == 0 ? [] : (await db.Definitions.AsNoTracking()
            .Where(d => d.Kind == Folder && overlap.Contains(d.Key) && (d.Origin != PEMS.Domain.Entities.Definitions.DefinitionOrigin.System || d.IsCustomized)).Select(d => d.Key).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        foreach (var key in kept) problems.Add($"reference-data {key}: the stored list was customized and is applied instead of the shipped list of the same key in a bundle.");
        return singles.Where(d => !bundledKeys.Contains(d.Key) || kept.Contains(d.Key)).Concat(bundled.Where(l => !kept.Contains(l.Key))).ToList();
    }

    /// <summary>
    /// SCRUM-1250 (N9): applies the list the definition store publishes to its table: what a list's seeder runs at start (the shipped definitions are stored before the seeders run) and what follows a
    /// publish or an undo. The rules of the rows are the same whoever changed the list. A list the store does not hold is read from the shipped file, as before. A stored list that cannot be
    /// applied is reported and leaves its table as it is; it never stops the start. Returns what was not applied.
    /// </summary>
    public static async Task<IReadOnlyList<string>> ApplyStoredAsync(IServiceProvider services, string list, CancellationToken ct = default)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        var published = services.GetService<IDefinitionStore>() is { } store ? (await EffectiveAsync(db, await store.ListPublishedAsync(Folder, "core", ct), [], ct)).FirstOrDefault(d => d.Key == list) : null;
        if (published is null) return Kept(list, await ApplyAsync(db, list, null, ct));
        try { return Kept(list, await ApplyPayloadAsync(db, list, published.PayloadJson, ct)); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException or InvalidCastException or OverflowException or DbUpdateException)
        {
            db.ChangeTracker.Clear();   // nothing of the failed list is saved with what follows
            services.GetService<ILoggerFactory>()?.CreateLogger("ReferenceDataCatalog").LogError(ex, "The published reference data list {List} cannot be applied; its table is left as it is.", list);
            return [$"reference-data {list}: not applied, {ex.Message}"];
        }
    }

    /// <summary>SCRUM-1250 (N9): every list of the catalog, after a publish or an undo of reference data.</summary>
    public static async Task<IReadOnlyList<string>> ApplyStoredAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var problems = new List<string>();
        foreach (var list in Lists) problems.AddRange(await ApplyStoredAsync(services, list, ct));
        return problems;
    }

    private static IReadOnlyList<string> Kept(string list, ReferenceDataApplyResult result)
        => result.UpstreamChanged.Select(row => $"reference-data {list}: a row of the customer is kept ({row}).").Concat(result.Unresolved.Select(row => $"reference-data {list}: a row is skipped ({row}).")).ToList();

    /// <summary>Applies the shipped file of a list to its table.</summary>
    public static Task<ReferenceDataApplyResult> ApplyAsync(PEMSDbContext db, string list, string? folder = null, CancellationToken ct = default)
        => ApplyPayloadAsync(db, list, LoadPayload(list, folder), ct);

    private static Task<ReferenceDataApplyResult> ApplyPayloadAsync(PEMSDbContext db, string list, string payload, CancellationToken ct)
    {
        var applier = new ReferenceDataApplier(db);
        return list switch
        {
            "material-uom" => applier.ApplyAsync(payload, new ReferenceListBinding<MaterialUOM>(list, nameof(MaterialUOM.Code), nameof(MaterialUOM.IsActive), e => e.CreatedDate = DateTime.Now), ct),
            "maintenance-type" => applier.ApplyAsync(payload, new ReferenceListBinding<MaintenanceType>(list, nameof(MaintenanceType.Code), nameof(MaintenanceType.IsActive), e => { e.IsSystemDefault = true; e.CreatedDate = DateTime.Now; }), ct),
            "qc-discipline" => applier.ApplyAsync(payload, new ReferenceListBinding<QCDiscipline>(list, nameof(QCDiscipline.Code), nameof(QCDiscipline.IsActive), e => e.CreatedDate = DateTime.Now), ct),
            "failure-mechanism" => applier.ApplyAsync(payload, new ReferenceListBinding<FailureMechanism>(list, nameof(FailureMechanism.Code), nameof(FailureMechanism.IsActive), e => { e.IsSystemDefault = true; e.CreatedDate = DateTime.Now; }), ct),
            // SCRUM-1136: owner application; only a missing scheme is added, an edited or switched-off one is the customer's
            "numbering-scheme" => applier.ApplyAsync(payload, new ReferenceListBinding<NumberingScheme>(list, nameof(NumberingScheme.DocumentType), nameof(NumberingScheme.IsActive), e => { e.CreatedBy = "system"; e.CreatedDate = DateTime.Now; }), ct),
            // SCRUM-1183 (Robust DEC B6): the public standards the product ships (owner platform, REFERENCE_DATA_OWNERS); the seeder only applies the list
            "standard-reference" => applier.ApplyAsync(payload, new ReferenceListBinding<StandardReference>(list, nameof(StandardReference.Code), nameof(StandardReference.IsActive), e => { e.IsSystemDefault = true; e.CreatedDate = DateTime.Now; }), ct),
            // SCRUM-1147: the internal letter templates (owner application); a template has no key column, so it is matched by its name and letter type
            "letter-template" => applier.ApplyAsync(payload, new ReferenceListBinding<LetterTemplate>(list, null, nameof(LetterTemplate.IsActive), e => e.CreatedDate = DateTime.Now, [nameof(LetterTemplate.Name), nameof(LetterTemplate.LetterType)]), ct),
            _ => throw new ArgumentException($"'{list}' is not a shipped reference data list.", nameof(list)),
        };
    }
}
