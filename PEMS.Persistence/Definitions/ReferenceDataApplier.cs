using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Licensing.Formats;
using PEMS.Persistence.Context;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace PEMS.Persistence.Definitions;

// The applier of shipped reference data. It writes the rows of a reference-data definition into the table its list names, by the rule of
// ReferenceDataSync.Plan: the product's rows are inserted and, while nobody edited them, updated; a row the customer owns or edited is never written (a
// difference is reported); a row the product stopped shipping is retired (inactive), never deleted. What the product wrote is remembered per row in
// ReferenceDataRowStates (stable key and the fingerprint of the values), so "edited" is a fact and not a guess. A lookup row that already exists with exactly
// the shipped values (an install made by the old C# seeder) is adopted: from then on it is the product's row.

public sealed record ReferenceDataApplyResult(int Inserted, int Updated, int Adopted, int Retired, IReadOnlyList<string> UpstreamChanged)
{
    public int Unchanged { get; init; }

    /// <summary>The rows skipped because a code they name is not in its table ("row: value 'code'").</summary>
    public IReadOnlyList<string> Unresolved { get; init; } = [];

    /// <summary>The list only offers rows to what the customer has; one it cannot offer is a note, not an open part of the install.</summary>
    public bool AddOnly { get; init; }
}

/// <param name="decisions">The choices for rows both sides changed, and where the open ones are told.</param>
public sealed class ReferenceDataApplier(PEMSDbContext db, ShipDecisions? decisions = null)
{
    /// <summary>Applies the rows of <paramref name="list"/> to <paramref name="target"/>, all of them or none.</summary>
    public async Task<ReferenceDataApplyResult> ApplyAsync(string list, string payloadJson, ReferenceTable target, CancellationToken ct = default)
    {
        var errors = new ReferenceDataPart().Validate(payloadJson, new DefinitionLimits());
        if (errors.Count > 0) throw new InvalidOperationException($"The reference data list '{list}' is not valid: "
            + string.Join("; ", errors.Select(e => $"{e.Pointer} {e.Message}")));

        var rows = ReferenceDataPart.Rows(payloadJson);
        var names = rows.SelectMany(r => r.Values.Keys).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var table = new ListTable(list, target, await OpenAsync(target.Entity, ct), names);
        return await AdminDb.TogetherAsync(db, () => target.AddOnly ? OfferAsync(rows, table, ct) : KeepAsync(rows, table, ct), ct);
    }

    private async Task<TableRows> OpenAsync(string entity, CancellationToken ct)
        => await db.TableAsync(entity, ct) ?? throw new InvalidOperationException($"'{entity}' is not a table of the database.");

    /// <summary>A list that only adds: the rows the table does not have, then the empty values of the ones it has.</summary>
    private async Task<ReferenceDataApplyResult> OfferAsync(IReadOnlyList<ShippedRow> rows, ListTable table, CancellationToken ct)
    {
        var (shipped, unresolved, _) = await ResolveAsync(rows, table, ct);
        var added = await AddMissingAsync(shipped, table, ct);
        // a row may name another row of the same list, so its codes are read again once every row is there
        var filled = table.Target.FillEmpty.Count == 0 ? 0 : await FillEmptyAsync((await ResolveAsync(rows, table, ct)).Rows, table, ct);
        return new ReferenceDataApplyResult(added, filled, 0, 0, []) { Unresolved = unresolved, AddOnly = true };
    }

    /// <summary>A list whose rows stay the product's while nobody edits them.</summary>
    private async Task<ReferenceDataApplyResult> KeepAsync(IReadOnlyList<ShippedRow> rows, ListTable table, CancellationToken ct)
    {
        var (shippedRaw, unresolved, skipped) = await ResolveAsync(rows, table, ct);
        // the shipped values in the form the table stores them, so a comparison never fails on "1" against "1.0"
        var shipped = shippedRaw.Select(r => new ShippedRow(r.Key, r.Owner,
            table.Names.ToDictionary(n => n, n => Format(table.Rows.Column(n).Fit(r.Values.GetValueOrDefault(n))), StringComparer.Ordinal))).ToList();
        var states = (await db.ReferenceDataRowStates.Where(s => s.ListKey == table.List).ToListAsync(ct))
            .ToDictionary(s => s.RowKey, StringComparer.Ordinal);

        var stored = await StoredByRowAsync(shipped, table, ct);
        var plan = ReferenceDataSync.Plan(shipped, Planned(stored, table, states), states.Keys).Where(s => !skipped.Contains(s.Key));
        var result = await CarryOutAsync(plan, shipped.ToDictionary(r => r.Key, StringComparer.Ordinal), stored, table, states, ct);
        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
        return result with { Unresolved = unresolved };
    }

    private async Task<ReferenceDataApplyResult> CarryOutAsync(IEnumerable<RowPlan> plan, Dictionary<string, ShippedRow> shipped,
        Dictionary<string, Row> stored, ListTable table, Dictionary<string, ReferenceDataRowState> states, CancellationToken ct)
    {
        int inserted = 0, updated = 0, adopted = 0, retired = 0, unchanged = 0;
        var upstream = new List<string>();
        foreach (var step in plan)
        {
            switch (step.Action)
            {
                case RowAction.Insert:
                    await table.InsertAsync(table.New(shipped[step.Key]), ct);
                    Remember(db, states, table.List, shipped[step.Key]);
                    inserted++;
                    break;
                case RowAction.Update:
                    await table.Rows.UpdateAsync(table.Rows.KeyOf(stored[step.Key]), table.Values(shipped[step.Key]), ct);
                    Remember(db, states, table.List, shipped[step.Key]);
                    updated++;
                    break;
                case RowAction.Unchanged when states.ContainsKey(step.Key):
                    unchanged++;
                    break;
                case RowAction.Unchanged:
                    Remember(db, states, table.List, shipped[step.Key]);
                    adopted++;
                    break;
                case RowAction.UpstreamChanged when step.ConflictIn(table.List) is { } conflict && decisions?.For(conflict) is { } decision:
                    if (decision.Choice == ConflictChoice.Product)
                        await table.Rows.UpdateAsync(table.Rows.KeyOf(stored[step.Key]), table.Values(shipped[step.Key]), ct);
                    Settle(db, states, table.List, shipped[step.Key], decision.Choice);
                    updated++;
                    break;
                case RowAction.UpstreamChanged:
                    upstream.Add($"{step.Key}: {string.Join(", ", step.ChangedFields)}");
                    break;
                case RowAction.Retire:
                    if (table.CanRetire) await table.Rows.UpdateAsync(table.Rows.KeyOf(stored[step.Key]), new Row { [ListTable.Active] = false }, ct);
                    retired++;
                    break;
            }
        }
        return new ReferenceDataApplyResult(inserted, updated, adopted, retired, upstream) { Unchanged = unchanged };
    }

    /// <summary>The rows of the table as the plan compares them: each value as text, with the owner and the hash the last run kept.</summary>
    private static List<StoredRow> Planned(Dictionary<string, Row> stored, ListTable table, Dictionary<string, ReferenceDataRowState> states)
        => stored.Select(kv =>
        {
            states.TryGetValue(kv.Key, out var state);
            var values = table.Names.ToDictionary(n => n, n => Format(kv.Value[n]), StringComparer.Ordinal);
            return new StoredRow(kv.Key, state?.Owner ?? DataOwners.Application, values, state?.ShippedHash,
                kv.Value.GetValueOrDefault(ListTable.Active) is not false, state is not null);
        }).ToList();

    /// <summary>The rows of the table by the key of their shipped row; of two rows with one key the first one found wins. A row that is not shipped keeps
    /// its own key, a row matched by its values is left out.</summary>
    private static async Task<Dictionary<string, Row>> StoredByRowAsync(List<ShippedRow> shipped, ListTable table, CancellationToken ct)
    {
        var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in shipped) keys.TryAdd(table.Identity(r), r.Key);
        var stored = new Dictionary<string, Row>(StringComparer.Ordinal);
        foreach (var row in await table.Rows.ReadAsync(ct))
        {
            var own = table.Identity(row);
            if (keys.TryGetValue(own, out var key)) stored.TryAdd(key, row);
            else if (table.HasKey && own.Length > 0) stored.TryAdd(own, row);
        }
        return stored;
    }

    /// <summary>A value that names another table's row by its code becomes that row's key; a row naming a code that is not there is skipped and reported,
    /// never written with a null key.</summary>
    private async Task<(IReadOnlyList<ShippedRow> Rows, List<string> Unresolved, HashSet<string> Skipped)> ResolveAsync(
        IReadOnlyList<ShippedRow> rows, ListTable table, CancellationToken ct)
    {
        var unresolved = new List<string>();
        var skipped = new HashSet<string>(StringComparer.Ordinal);
        var codes = new Dictionary<string, (bool Optional, Dictionary<string, string> Keys)>(StringComparer.Ordinal);
        foreach (var (value, lookup) in table.Target.Lookups)
            codes[table.NameOf(value, "Lookups")] = (lookup.Optional, await KeysAsync(await OpenAsync(lookup.Entity, ct), lookup, ct));
        var resolved = new List<ShippedRow>();
        foreach (var r in rows)
        {
            var missing = codes.Where(c => !c.Value.Optional && r.Values.GetValueOrDefault(c.Key) is { } code && !c.Value.Keys.ContainsKey(code))
                .Select(c => $"{c.Key} '{r.Values[c.Key]}'").ToList();
            if (missing.Count > 0) { unresolved.Add($"{r.Key}: {string.Join(", ", missing)}"); skipped.Add(r.Key); continue; }
            var values = new Dictionary<string, string?>(r.Values, StringComparer.Ordinal);
            foreach (var (name, found) in codes) if (values.GetValueOrDefault(name) is { } code) values[name] = found.Keys.GetValueOrDefault(code);
            resolved.Add(r with { Values = values });
        }
        return (resolved, unresolved, skipped);
    }

    /// <summary>Adds the rows the table does not have and never had; nothing stored is touched. Returns the number added.</summary>
    private async Task<int> AddMissingAsync(IReadOnlyList<ShippedRow> rows, ListTable table, CancellationToken ct)
    {
        var stored = await table.Rows.ReadAsync(ct);
        if (table.Target.OnlyEmpty && stored.Count > 0) return 0;
        var (known, taken, called) = (stored.Select(table.Identity).ToHashSet(StringComparer.OrdinalIgnoreCase),
            stored.Select(table.WhenNone).ToHashSet(), table.Called(stored));
        var links = new Dictionary<string, (TableRows Pairs, string Own, string Other, Dictionary<string, string> Keys)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, link) in table.Target.Links)
        {
            var other = await OpenAsync(link.Entity, ct);
            var through = link.Through ?? throw new InvalidOperationException($"The link '{name}' of the list '{table.List}' names no table (through).");
            links[name] = (await OpenAsync(through, ct), table.Rows.Table.Key!, other.Table.Key!, await KeysAsync(other, link, ct));
        }
        var offered = await OfferedRows.ReadAsync(db, table.List, ct);
        foreach (var made in rows.Select(table.New).Where(r => known.Contains(table.Identity(r)))) offered.Remember([table.Identity(made)]);
        var added = 0;
        foreach (var row in rows)
        {
            var made = table.New(row);
            if (table.IsTaken(made, taken) || table.IsCalled(made, called) || known.Contains(table.Identity(made)) || offered.Had([table.Identity(made)])) continue;
            known.Add(table.Identity(made));
            offered.Remember([table.Identity(made)]);
            var id = await table.InsertAsync(made, ct);
            foreach (var (name, (pairs, own, other, keys)) in links)
                foreach (var key in (row.Links.GetValueOrDefault(name) ?? []).Select(code => keys.GetValueOrDefault(code)).OfType<string>())
                    await pairs.InsertAsync(new Row { [own] = id, [other] = key }, ct);
            added++;
        }
        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
        return added;
    }

    /// <summary>Gives a stored row the values of the list for the columns of <c>fillEmpty</c> that are empty; a value somebody set stays. Returns the number
    /// of rows filled.</summary>
    private static async Task<int> FillEmptyAsync(IReadOnlyList<ShippedRow> rows, ListTable table, CancellationToken ct)
    {
        var stored = await table.Rows.ReadAsync(ct);
        var taken = stored.Select(table.WhenNone).ToHashSet();
        var byIdentity = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in stored) byIdentity.TryAdd(table.Identity(row), row);
        var filled = 0;
        foreach (var shipped in rows.Select(table.New))
        {
            if (table.IsTaken(shipped, taken) || !byIdentity.TryGetValue(table.Identity(shipped), out var row)) continue;
            var empty = table.Target.FillEmpty.Where(n => Format(row[n]) is null or "" && shipped.GetValueOrDefault(n) is not null)
                .ToDictionary(n => n, n => shipped[n]);
            if (empty.Count == 0) continue;
            await table.Rows.UpdateAsync(table.Rows.KeyOf(row), empty, ct);
            filled++;
        }
        return filled;
    }

    /// <summary>The table of a list whose rows have the values <paramref name="names"/>; a name the table does not have stops the install.</summary>
    private sealed class ListTable
    {
        public const string Active = "IsActive";
        private readonly IReadOnlyList<string> _matchBy;

        public ListTable(string list, ReferenceTable target, TableRows rows, IReadOnlyList<string> names)
        {
            (List, Target, Rows, Names) = (list, target, rows, names);
            var natural = target.MatchBy is { Count: > 0 };
            if (natural == target.Key is not null)
                throw new InvalidOperationException($"The list '{list}' has either a key property or the values it is matched by, not both or neither.");
            _matchBy = (target.MatchBy ?? []).Select(m => NameOf(m, "MatchBy")).ToList();
            foreach (var name in names.Concat(target.FillEmpty).Concat(target.Defaults.Keys)
                .Concat(new[] { target.Key, target.WhenNone, target.Name, target.Aliases }.OfType<string>())) rows.Column(name);
        }

        public string List { get; }
        public ReferenceTable Target { get; }
        public TableRows Rows { get; }
        public IReadOnlyList<string> Names { get; }
        public bool HasKey => Target.Key is not null;
        public bool CanRetire => Rows.Columns.ContainsKey(Active);

        /// <summary>The value of the list a word of its table means.</summary>
        public string NameOf(string word, string input) => Names.FirstOrDefault(n => string.Equals(n, word, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"'{word}' is not a value of the list '{List}' ({input}).");

        public Row Values(ShippedRow row)
            => Names.ToDictionary(n => n, n => Rows.Column(n).Fit(row.Values.GetValueOrDefault(n)), StringComparer.OrdinalIgnoreCase);

        public Row New(ShippedRow row)
        {
            var made = Values(row);
            if (Target.Key is { } key) made[key] = row.Key;
            return made;
        }

        /// <summary>Adds a row, as the product's own where the table tells them apart.</summary>
        public Task<int> InsertAsync(Row made, CancellationToken ct)
        {
            const string own = "IsSystemDefault";
            if (Rows.Columns.ContainsKey(own)) made[own] = true;
            foreach (var (name, value) in Target.Defaults) made[name] = value;
            return Rows.InsertAsync(made, ct);
        }

        /// <summary>The value of the key, else the values of MatchBy.</summary>
        public string Identity(Row row) => Target.Key is { } key ? Format(row[key]) ?? "" : NaturalKey(_matchBy.Select(n => Format(row[n])));

        public string Identity(ShippedRow row) => HasKey ? row.Key : NaturalKey(_matchBy.Select(n => row.Values.GetValueOrDefault(n)));

        public string? WhenNone(Row row) => Of(row, Target.WhenNone);
        public bool IsTaken(Row row, HashSet<string?> taken) => Target.WhenNone is not null && taken.Contains(WhenNone(row));

        /// <summary>What the stored rows go by: their keys, their names and their other codes; nothing when the list asks for neither.</summary>
        public HashSet<string> Called(IEnumerable<Row> stored)
            => Target.Name is null && Target.Aliases is null ? [] : stored.SelectMany(r => Codes(Of(r, Target.Aliases)).Append(Identity(r)).Append(Name(r)))
                .Where(c => c.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

        public bool IsCalled(Row row, HashSet<string> called) => called.Contains(Identity(row)) || called.Contains(Name(row));

        private string Name(Row row) => new((Of(row, Target.Name) ?? "").Where(char.IsLetterOrDigit).ToArray());

        private static string? Of(Row row, string? name) => name is null ? null : Format(row.GetValueOrDefault(name));
    }

    /// <summary>The key of each row of a table by its code (codes compared without case; the first row of a code wins), then by its aliases.</summary>
    private static async Task<Dictionary<string, string>> KeysAsync(TableRows table, ReferenceTarget target, CancellationToken ct)
    {
        string?[] asked = [target.Code, target.Aliases, target.Active ? ListTable.Active : null];
        var rows = (await table.ReadAsync(asked.OfType<string>().ToList(), new Row(), ct))
            .Where(r => !target.Active || r[ListTable.Active] is not false).Select(r => (Row: r, Key: Format(table.KeyOf(r))!)).ToList();
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (row, key) in rows) if (row[target.Code] is string code) map.TryAdd(code, key);
        if (target.Aliases is { } aliases)
            foreach (var (row, key) in rows)
                foreach (var alias in Codes(row[aliases] as string)) map.TryAdd(alias, key);
        return map;
    }

    private static string[] Codes(string? text) => (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The natural key of a row as one text (the values in order, null as empty).</summary>
    private static string NaturalKey(IEnumerable<string?> values) => string.Join("\u001f", values.Select(v => v ?? ""));

    /// <summary>Remembers what the product wrote for a row of <paramref name="list"/>. A row that was deleted in its table and is written again is still
    /// remembered: its state is the same one.</summary>
    /// <param name="states">The states of the list by row key.</param>
    public static void Remember(PEMSDbContext db, IDictionary<string, ReferenceDataRowState> states, string list, ShippedRow row)
    {
        if (!states.TryGetValue(row.Key, out var state))
            db.ReferenceDataRowStates.Add(states[row.Key] = state = new ReferenceDataRowState { ListKey = list, RowKey = row.Key });
        (state.Owner, state.ShippedHash, state.UpdatedAtUtc) = (row.Owner, ReferenceDataSync.Fingerprint(row.Values), Clock.UtcNow);
    }

    /// <summary>A choice was made for a row both sides changed: it is not asked again until the product changes the row the next time. A row the customer made
    /// stays the customer's.</summary>
    public static void Settle(PEMSDbContext db, IDictionary<string, ReferenceDataRowState> states, string list, ShippedRow row, ConflictChoice choice)
        => Remember(db, states, list, choice == ConflictChoice.Client && !states.ContainsKey(row.Key) ? row with { Owner = DataOwners.Application } : row);

    internal static string? Format(object? value) => value switch
    {
        null => null,
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };
}
