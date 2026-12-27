using System.Collections;
using System.Globalization;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Definitions;

// SCRUM-803: the applier of shipped reference data. It writes the rows of a reference-data definition into the lookup table of its list, by the rule of
// ReferenceDataSync.Plan (SCRUM-516): the product's rows are inserted and, while nobody edited them, updated; a row the customer owns or edited is never
// written (a difference is reported); a row the product stopped shipping is retired (inactive), never deleted. What the product wrote is remembered per row
// in ReferenceDataRowStates (stable key and the fingerprint of the values), so "edited" is a fact and not a guess. A lookup row that already exists with
// exactly the shipped values (an install made by the old C# seeder) is adopted: from then on it is the product's row.

/// <summary>
/// Where a list lives: the lookup entity, the property that holds the stable row key, the active flag (retire) and what a new row gets besides its values.
/// SCRUM-1147: a table with no key column gives <paramref name="MatchBy"/> instead of a key property: the values (one or more, such as Name and LetterType)
/// that find a row's table row, compared without case. The stable key then lives only in ReferenceDataRowStates. Such a list only adds: a row whose table
/// row is gone or no longer matches (the customer deleted it or edited its natural key) is not brought back once the product wrote or adopted it, and a row
/// the product stops shipping is left as it is.
/// </summary>
/// <remarks>SCRUM-1192: <paramref name="Lookups"/> lets a value name a row of another table by its code (<c>"disciplineId": "MECH"</c>); it is written as
/// that row's key.</remarks>
public sealed record ReferenceListBinding<T>(string ListKey, string? KeyProperty, string? ActiveProperty = null, Action<T>? OnCreate = null,
    IReadOnlyList<string>? MatchBy = null,
    IReadOnlyList<ReferenceLookup>? Lookups = null) where T : class, new()
{
    /// <summary>SCRUM-1348: a missing row is added; a stored one is never compared, changed, retired or remembered.</summary>
    public bool AddOnly { get; init; }

    /// <summary>SCRUM-1348: with <see cref="AddOnly"/>, a row is added only while the table had no row with its value of this property.</summary>
    public string? WhenNone { get; init; }

    /// <summary>SCRUM-766: with <see cref="AddOnly"/>, rows are added only while the table has no row at all.</summary>
    public bool OnlyEmpty { get; init; }

    /// <summary>SCRUM-766: with <see cref="AddOnly"/>, the properties a stored row gets from the list while they are empty (a parent in the same
    /// table).</summary>
    public IReadOnlyList<string> FillEmpty { get; init; } = [];

    /// <summary>SCRUM-766: with <see cref="AddOnly"/>, the property with the name of a row and the one with its other codes: a row whose key or name a
    /// stored row already goes by is there already.</summary>
    public string? Name { get; init; }

    /// <inheritdoc cref="Name"/>
    public string? Aliases { get; init; }

    /// <summary>SCRUM-1348: the collections the links of a new row fill, by the codes of their targets (an unknown code is left out).</summary>
    public IReadOnlyList<ReferenceLookup> Links { get; init; } = [];
}

/// <summary>
/// SCRUM-1192: the value <paramref name="Value"/> of a list holds the <paramref name="CodeProperty"/> of a row of <paramref name="Entity"/> (compared
/// without case) and is written as its <paramref name="KeyProperty"/>. A row whose code resolves to nothing is skipped and reported
/// (<see cref="ReferenceDataApplyResult.Unresolved"/>): never written with a null key, never retired.
/// </summary>
public sealed record ReferenceLookup(string Value, Type Entity, string CodeProperty, string KeyProperty)
{
    /// <summary>SCRUM-1348: a property with more codes of the row, separated by commas; a row's own code goes first.</summary>
    public string? Aliases { get; init; }

    /// <summary>SCRUM-1348: active rows only.</summary>
    public bool Active { get; init; }

    /// <summary>SCRUM-1348: a code that resolves to nothing is written as nothing instead of leaving the row out.</summary>
    public bool Optional { get; init; }
}

public sealed record ReferenceDataApplyResult(int Inserted, int Updated, int Adopted, int Retired, IReadOnlyList<string> UpstreamChanged)
{
    public int Unchanged { get; init; }

    /// <summary>SCRUM-1192: the rows skipped because a code they name is not in its table ("row: value 'code'").</summary>
    public IReadOnlyList<string> Unresolved { get; init; } = [];

    /// <summary>SCRUM-1420: the list only offers rows to what the customer has; one it cannot offer is a note, not an open part of the install.</summary>
    public bool AddOnly { get; init; }
}

public sealed class ReferenceDataApplier(PEMSDbContext db)
{
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase;

    public async Task<ReferenceDataApplyResult> ApplyAsync<T>(string payloadJson, ReferenceListBinding<T> binding, CancellationToken ct = default) where T
        : class, new()
    {
        var errors = new ReferenceDataKind().Validate(payloadJson, new DefinitionLimits());
        if (errors.Count > 0) throw new InvalidOperationException($"The reference data list '{binding.ListKey}' is not valid: "
            + string.Join("; ", errors.Select(e => $"{e.Pointer} {e.Message}")));

        var rows = ReferenceDataKind.Rows(payloadJson);
        var names = rows.SelectMany(r => r.Values.Keys).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var table = ListTable<T>.Of(binding, names);
        var (shippedRaw, unresolved, skipped) = await ResolveAsync(rows, names, binding.ListKey, binding.Lookups ?? [], ct);
        if (binding.AddOnly)
        {
            var added = await AddMissingAsync(shippedRaw, table, ct);
            // a row may name another row of the same list, so its codes are read again once every row is there
            var filled = binding.FillEmpty.Count == 0 ? 0
                : await FillEmptyAsync((await ResolveAsync(rows, names, binding.ListKey, binding.Lookups ?? [], ct)).Rows, table, ct);
            return new ReferenceDataApplyResult(added, filled, 0, 0, []) { Unresolved = unresolved, AddOnly = true };
        }

        // the shipped values in the form the table stores them, so a comparison never fails on "1" against "1.0"
        var shipped = shippedRaw.Select(r => new ShippedRow(r.Key, r.Owner,
            names.ToDictionary(n => n, n => Canonical(r.Values.GetValueOrDefault(n), table.Props[n].PropertyType), StringComparer.Ordinal))).ToList();
        var states = (await db.ReferenceDataRowStates.Where(s => s.ListKey == binding.ListKey).ToListAsync(ct))
            .ToDictionary(s => s.RowKey, StringComparer.Ordinal);

        var entities = await EntitiesByRowAsync(shipped, table, ct);
        // SCRUM-1147: a row the product wrote or adopted whose table row is gone or renamed is the customer's decision: it is neither inserted again nor
        // planned
        if (!table.HasKey) shipped = shipped.Where(r => entities.ContainsKey(r.Key) || !states.ContainsKey(r.Key)).ToList();

        // an unresolved row is left as it is, not retired
        var plan = ReferenceDataSync.Plan(shipped, Stored(entities, names, table, states)).Where(s => !skipped.Contains(s.Key));
        var result = CarryOut(plan, shipped.ToDictionary(r => r.Key, StringComparer.Ordinal), entities, table, states);
        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
        return result with { Unresolved = unresolved };
    }

    /// <summary>Carries the plan out on the tracked rows; the caller saves.</summary>
    private ReferenceDataApplyResult CarryOut<T>(IEnumerable<RowPlan> plan, Dictionary<string, ShippedRow> shipped, Dictionary<string, T> entities,
        ListTable<T> table,
        Dictionary<string, ReferenceDataRowState> states) where T : class, new()
    {
        int inserted = 0, updated = 0, adopted = 0, retired = 0, unchanged = 0;
        var upstream = new List<string>();
        foreach (var step in plan)
        {
            switch (step.Action)
            {
                case RowAction.Insert:
                    var entity = table.New(shipped[step.Key]);
                    table.Binding.OnCreate?.Invoke(entity);
                    db.Set<T>().Add(entity);
                    Remember(db, states, table.Binding.ListKey, shipped[step.Key]);
                    inserted++;
                    break;
                case RowAction.Update:
                    Write(entities[step.Key], shipped[step.Key], table.Props);
                    Remember(db, states, table.Binding.ListKey, shipped[step.Key]);
                    updated++;
                    break;
                case RowAction.Unchanged when states.ContainsKey(step.Key):
                    unchanged++;
                    break;
                case RowAction.Unchanged:
                    Remember(db, states, table.Binding.ListKey, shipped[step.Key]);
                    adopted++;
                    break;
                case RowAction.UpstreamChanged:
                    upstream.Add($"{step.Key}: {string.Join(", ", step.ChangedFields)}");
                    break;
                case RowAction.Retire:
                    table.Active?.SetValue(entities[step.Key], false);
                    retired++;
                    break;
            }
        }
        return new ReferenceDataApplyResult(inserted, updated, adopted, retired, upstream) { Unchanged = unchanged };
    }

    /// <summary>The rows of the table as the plan compares them: each value as text, with the owner and the hash the last run kept.</summary>
    private static List<StoredRow> Stored<T>(Dictionary<string, T> entities, List<string> names, ListTable<T> table,
        Dictionary<string, ReferenceDataRowState> states) where T : class, new()
    {
        return entities.Select(kv =>
        {
            states.TryGetValue(kv.Key, out var state);
            var values = names.ToDictionary(n => n, n => Format(table.Props[n].GetValue(kv.Value)), StringComparer.Ordinal);
            var active = table.Active is null || table.Active.GetValue(kv.Value) is not bool b || b;
            return new StoredRow(kv.Key, state?.Owner ?? DataOwners.Application, values, state?.ShippedHash, active, state is not null);
        }).ToList();
    }

    /// <summary>The rows of the table by the key of their shipped row; of two rows with one key the first one found wins. A row that is not shipped keeps
    /// its own key, a row matched by its values is left out.</summary>
    private async Task<Dictionary<string, T>> EntitiesByRowAsync<T>(List<ShippedRow> shipped, ListTable<T> table, CancellationToken ct) where T : class, new()
    {
        var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in shipped) keys.TryAdd(table.Identity(r), r.Key);
        var entities = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var e in await db.Set<T>().ToListAsync(ct))
        {
            var own = table.Identity(e);
            if (keys.TryGetValue(own, out var row)) entities.TryAdd(row, e);
            else if (table.HasKey && own.Length > 0) entities.TryAdd(own, e);
        }
        return entities;
    }

    /// <summary>SCRUM-1192: a value that names another table's row by its code becomes that row's key; a row naming a code that is not there is skipped and
    /// reported, never written with a null key.</summary>
    private async Task<(IReadOnlyList<ShippedRow> Rows, List<string> Unresolved, HashSet<string> Skipped)> ResolveAsync(
        IReadOnlyList<ShippedRow> rows, List<string> names, string list, IReadOnlyList<ReferenceLookup> lookups, CancellationToken ct)
    {
        var unresolved = new List<string>();
        var skipped = new HashSet<string>(StringComparer.Ordinal);
        var codes = new Dictionary<string, (bool Optional, Dictionary<string, string> Keys)>(StringComparer.Ordinal);
        foreach (var lookup in lookups)
        {
            var name = names.FirstOrDefault(n => string.Equals(n, lookup.Value, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"'{lookup.Value}' is not a value of the list '{list}' (Lookups).");
            codes[name] = (lookup.Optional, await KeysAsync(lookup, ct));
        }
        var resolved = new List<ShippedRow>();
        foreach (var r in rows)
        {
            var missing = codes.Where(c => !c.Value.Optional && r.Values.GetValueOrDefault(c.Key) is { } code && !c.Value.Keys.ContainsKey(code))
                .Select(c => $"{c.Key} '{r.Values[c.Key]}'").ToList();
            if (missing.Count > 0) { unresolved.Add($"{r.Key}: {string.Join(", ", missing)}"); skipped.Add(r.Key); continue; }
            var values = new Dictionary<string, string?>(r.Values, StringComparer.Ordinal);
            foreach (var (name, target) in codes) if (values.GetValueOrDefault(name) is { } code) values[name] = target.Keys.GetValueOrDefault(code);
            resolved.Add(r with { Values = values });
        }
        return (resolved, unresolved, skipped);
    }

    /// <summary>SCRUM-1348: adds the rows the table does not have; nothing stored is touched or remembered. Returns the number added.</summary>
    private async Task<int> AddMissingAsync<T>(IReadOnlyList<ShippedRow> rows, ListTable<T> table, CancellationToken ct) where T : class, new()
    {
        var stored = await db.Set<T>().AsNoTracking().ToListAsync(ct);
        if (table.Binding.OnlyEmpty && stored.Count > 0) return 0;
        var (known, taken, called) = (stored.Select(table.Identity).ToHashSet(StringComparer.OrdinalIgnoreCase),
            stored.Select(table.WhenNone).ToHashSet(), table.Called(stored));
        var targets = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in table.Binding.Links) targets[link.Value] = await KeysAsync(link, ct);
        var added = 0;
        foreach (var row in rows)
        {
            var entity = table.New(row);
            if (table.IsTaken(entity, taken) || table.IsCalled(entity, called) || !known.Add(table.Identity(entity))) continue;
            table.Binding.OnCreate?.Invoke(entity);
            foreach (var link in table.Binding.Links) Link(entity, link, row.Links.GetValueOrDefault(link.Value) ?? [], targets[link.Value]);
            db.Set<T>().Add(entity);
            added++;
        }
        if (added > 0) await db.SaveChangesAsync(ct);
        return added;
    }

    /// <summary>SCRUM-766: gives a stored row the values of the list for the properties of <c>FillEmpty</c> that are empty; a value somebody set stays.
    /// Returns the number of rows filled.</summary>
    private async Task<int> FillEmptyAsync<T>(IReadOnlyList<ShippedRow> rows, ListTable<T> table, CancellationToken ct) where T : class, new()
    {
        var stored = await db.Set<T>().ToListAsync(ct);
        var taken = stored.Select(table.WhenNone).ToHashSet();
        var byIdentity = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        foreach (var entity in stored) byIdentity.TryAdd(table.Identity(entity), entity);
        var properties = table.Binding.FillEmpty.Select(PropertyOf<T>).ToList();
        var filled = 0;
        foreach (var shipped in rows.Select(table.New))
        {
            if (table.IsTaken(shipped, taken) || !byIdentity.TryGetValue(table.Identity(shipped), out var entity)) continue;
            var empty = properties.Where(p => Format(p.GetValue(entity)) is null or "" && p.GetValue(shipped) is not null).ToList();
            foreach (var property in empty) property.SetValue(entity, property.GetValue(shipped));
            if (empty.Count > 0) filled++;
        }
        if (filled > 0) await db.SaveChangesAsync(ct);
        return filled;
    }

    /// <summary>The table of a list: how a row is made, and by what a stored row is recognized.</summary>
    private sealed class ListTable<T>(ReferenceListBinding<T> binding, Dictionary<string, PropertyInfo> props, PropertyInfo? keyProp,
        IReadOnlyList<string> matchBy) where T : class, new()
    {
        private readonly PropertyInfo? _whenNone = binding.WhenNone is null ? null : PropertyOf<T>(binding.WhenNone);
        private readonly PropertyInfo? _name = binding.Name is null ? null : PropertyOf<T>(binding.Name);
        private readonly PropertyInfo? _aliases = binding.Aliases is null ? null : PropertyOf<T>(binding.Aliases);

        public ReferenceListBinding<T> Binding => binding;
        public Dictionary<string, PropertyInfo> Props => props;
        public PropertyInfo? Active { get; } = binding.ActiveProperty is null ? null : PropertyOf<T>(binding.ActiveProperty);
        public bool HasKey => keyProp is not null;

        /// <summary>The table of a binding whose list has the values <paramref name="names"/>; a name the entity does not have stops the install.</summary>
        public static ListTable<T> Of(ReferenceListBinding<T> binding, List<string> names)
        {
            var natural = binding.MatchBy is { Count: > 0 };
            if (natural == binding.KeyProperty is not null)
                throw new InvalidOperationException($"The list '{binding.ListKey}' has either a key property or the values it is matched by, "
                    + "not both or neither.");
            var matchBy = (binding.MatchBy ?? []).Select(m => names.FirstOrDefault(n => string.Equals(n, m, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"'{m}' is not a value of the list '{binding.ListKey}' (MatchBy).")).ToList();
            return new(binding, names.ToDictionary(n => n, n => PropertyOf<T>(n), StringComparer.Ordinal),
                natural ? null : PropertyOf<T>(binding.KeyProperty!), matchBy);
        }

        public T New(ShippedRow row)
        {
            var entity = new T();
            keyProp?.SetValue(entity, row.Key);
            Write(entity, row, props);
            return entity;
        }

        /// <summary>The key property, else the values of MatchBy.</summary>
        public string Identity(T e) => keyProp is not null ? Format(keyProp.GetValue(e)) ?? "" : NaturalKey(matchBy.Select(n => Format(props[n].GetValue(e))));

        public string Identity(ShippedRow row) => HasKey ? row.Key : NaturalKey(matchBy.Select(n => row.Values.GetValueOrDefault(n)));

        public string? WhenNone(T e) => Format(_whenNone?.GetValue(e));
        public bool IsTaken(T e, HashSet<string?> taken) => _whenNone is not null && taken.Contains(WhenNone(e));

        /// <summary>What the stored rows go by: their keys, their names and their other codes; nothing when the list asks for neither.</summary>
        public HashSet<string> Called(IEnumerable<T> stored)
            => _name is null && _aliases is null ? [] : stored.SelectMany(e => Codes(_aliases?.GetValue(e)).Append(Identity(e)).Append(Name(e)))
                .Where(c => c.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

        public bool IsCalled(T e, HashSet<string> called) => called.Contains(Identity(e)) || called.Contains(Name(e));

        /// <summary>The name by its letters and digits, so "Fire &amp; Gas" is "Fire/Gas".</summary>
        private string Name(T e) => new((Format(_name?.GetValue(e)) ?? "").Where(char.IsLetterOrDigit).ToArray());
    }

    /// <summary>Adds one link row per known code to the collection <paramref name="link"/> names; the link row's foreign key to the target comes from the
    /// EF model.</summary>
    private void Link(object entity, ReferenceLookup link, IReadOnlyList<string> codes, Dictionary<string, string> keys)
    {
        var collection = entity.GetType().GetProperty(link.Value, Flags)
            ?? throw new InvalidOperationException($"{link.Value} is not a property of {entity.GetType().Name}.");
        var type = collection.PropertyType.GetGenericArguments().Single();
        var target = db.Model.FindEntityType(type)!.GetForeignKeys()
            .Single(k => k.PrincipalEntityType.ClrType == link.Entity).Properties.Single().PropertyInfo!;
        foreach (var code in codes)
        {
            if (!keys.TryGetValue(code, out var key)) continue;
            var row = Activator.CreateInstance(type)!;
            target.SetValue(row, Parse(key, target.PropertyType));
            ((IList)collection.GetValue(entity)!).Add(row);
        }
    }

    private Task<Dictionary<string, string>> KeysAsync(ReferenceLookup lookup, CancellationToken ct)
        => (Task<Dictionary<string, string>>)typeof(ReferenceDataApplier)
            .GetMethod(nameof(CodesAsync), BindingFlags.NonPublic | BindingFlags.Instance)!.MakeGenericMethod(lookup.Entity).Invoke(this, [lookup, ct])!;

    /// <summary>SCRUM-1192: the key of each row of <typeparamref name="TTarget"/> by its code (codes compared without case; the first row of a code wins),
    /// then by its aliases.</summary>
    private async Task<Dictionary<string, string>> CodesAsync<TTarget>(ReferenceLookup lookup, CancellationToken ct) where TTarget : class
    {
        var (code, key) = (PropertyOf<TTarget>(lookup.CodeProperty), PropertyOf<TTarget>(lookup.KeyProperty));
        var (aliases, active) = (lookup.Aliases is null ? null : PropertyOf<TTarget>(lookup.Aliases), lookup.Active ? PropertyOf<TTarget>("IsActive") : null);
        var rows = (await db.Set<TTarget>().AsNoTracking().ToListAsync(ct)).Where(r => active?.GetValue(r) is not false).ToList();
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
            if (code.GetValue(row) is string c && Format(key.GetValue(row)) is { } k) map.TryAdd(c, k);
        if (aliases is not null)
            foreach (var row in rows)
                foreach (var alias in Codes(aliases.GetValue(row))) map.TryAdd(alias, Format(key.GetValue(row))!);
        return map;
    }

    private static PropertyInfo PropertyOf<T>(string name) => typeof(T).GetProperty(name, Flags)
        ?? throw new InvalidOperationException($"{name} is not a property of {typeof(T).Name}.");

    /// <summary>The codes of a text that holds several, separated by commas.</summary>
    private static string[] Codes(object? text) => (text as string ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>SCRUM-1147: the natural key of a row as one text (the values in order, null as empty).</summary>
    private static string NaturalKey(IEnumerable<string?> values) => string.Join("\u001f", values.Select(v => v ?? ""));

    /// <summary>Remembers what the product wrote for a row of <paramref name="list"/>. A row that was deleted in its table and is written again is still
    /// remembered: its state is the same one.</summary>
    /// <param name="states">The states of the list by row key.</param>
    public static void Remember(PEMSDbContext db, IDictionary<string, ReferenceDataRowState> states, string list, ShippedRow row)
    {
        if (!states.TryGetValue(row.Key, out var state))
            db.ReferenceDataRowStates.Add(states[row.Key] = state = new ReferenceDataRowState { ListKey = list, RowKey = row.Key });
        (state.Owner, state.ShippedHash, state.UpdatedAtUtc) = (row.Owner, ReferenceDataSync.Fingerprint(row.Values), DateTime.UtcNow);
    }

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
