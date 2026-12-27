using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The effects that write other records: create, clone, update.</summary>
public static partial class ModelFlows
{
    /// <summary>
    /// create-record: a new record of the model <c>m.y</c> the effect names (<see cref="NewRow"/>), written through the create pipeline (SCRUM-1304, E1-B4: compute, required, rules, unique,
    /// numbering, its own initial status and start, rollups; <see cref="RecordWrites.CreateAsync"/>) in the step's transaction, so a refusal undoes the whole step.
    /// </summary>
    private static async Task<ActionOutcome?> CreateRecordAsync(FlowRecord on, FlowEffect effect, IReadOnlyDictionary<string, object?> step, IReadOnlyDictionary<string, object?>? matched, CancellationToken ct)
    {
        var (services, db, type, id, _, _, invocation) = on;
        IReadOnlyDictionary<string, object?> record = on.Row;
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        if (await registry.GetAsync(effect.Model, ct) is not { IsModel: true } target) return NotSetUp();
        if (effect.Each is { } each)   // SCRUM-1080: one new record for each matched row of a model
        {
            if (await registry.GetAsync(Str(each["model"]), ct) is not { IsModel: true } source) return NotSetUp();
            var found = new List<object?>();
            var of = UpdateRecordsFilter(type, id, record, source, effect with { Where = each["where"] as JsonObject, Match = each["match"] as JsonObject }, invocation.UserName, found, invocation.Values);
            var key = RecordSql.Sys(source, "id");
            var rows = await RecordDb.RowsAsync(db, $"SELECT TOP ({MaxUpdatedRecords + 1}) {key} FROM {RecordSql.Quoted(source.Key)}{of} ORDER BY {key};", found, ["id"], ct);
            if (TooManyRecords(rows.Count) is { } many) return many;
            foreach (var one in rows)
                if (await RecordFields.RowAsync(db, source, Convert.ToInt32(one["id"], CultureInfo.InvariantCulture), ct) is { } sourceRow
                    && await CreateRecordAsync(on, effect with { Each = null }, step, sourceRow, ct) is { } refusedRow) return refusedRow;
            return null;
        }
        if (effect.Lookups is { Count: > 0 } lookups)   // SCRUM-1250 (wave 2d): the labels of the rows this record's lookups point to, readable in values as record.name
        {
            var labelled = new List<Dictionary<string, object?>> { new(record, StringComparer.Ordinal) };
            await RecordLookups.ApplyAsync(services, db, type, labelled, lookups.ToJsonString(), invocation.Roles, invocation.UserName, invocation.Culture, ct);
            record = labelled[0];
        }
        var (row, problem) = NewRow(type, id, record, target, effect, invocation.UserName, invocation.Roles, await EffectUserAsync(db, effect, invocation, ct), invocation.Values, step, matched);
        if (row is null) return ActionOutcome.Refused(problem ?? NotSetUpText);
        if (effect.Key.Count > 0 && await KeyedRowAsync(db, target, effect, row, ct) is { } held)   // SCRUM-1069
        {
            if (effect.KeepExisting) return null;
            var values = row.Where(v => v.Key != "id" && target.Field(v.Key) is not null).ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
            return await RecordWrites.UpdateAsync(services, db, target, Convert.ToInt32(held["id"], CultureInfo.InvariantCulture), held, values, invocation.UserName, ct);
        }
        if (await RecordWrites.CreateAsync(services, db, target, row, invocation.UserName, invocation.Roles, null, ct) is { } uncreated) return uncreated;
        return effect.After is null ? null : await RecordEffects.AfterAsync(services, db, target, effect.After, RecordLookups.Id(row.GetValueOrDefault("id")) ?? 0, null, row, invocation, ct);   // SCRUM-1080
    }

    /// <summary>SCRUM-1069: the first row of <paramref name="target"/> with the link and the key values of <paramref name="row"/>, or null.</summary>
    private static async Task<Dictionary<string, object?>?> KeyedRowAsync(PEMSDbContext db, RecordType target, FlowEffect effect, IReadOnlyDictionary<string, object?> row, CancellationToken ct)
    {
        var parameters = new List<object?>();
        var same = new List<string>();
        foreach (var name in (effect.Field is { } link ? new[] { link } : []).Concat(effect.Key))
        {
            if (target.Field(name) is null || row.GetValueOrDefault(name) is not { } value) return null;
            same.Add($"{RecordSql.Column(target, name)} = {RecordDb.Param(parameters, value)}");
        }
        var id = RecordSql.Sys(target, "id");
        var found = await RecordDb.ScalarAsync(db, $"SELECT TOP (1) {id} FROM {RecordSql.Quoted(target.Key)} WHERE {string.Join(" AND ", same)} ORDER BY {id};", parameters, ct);
        return found is null or DBNull ? null : await RecordFields.RowAsync(db, target, Convert.ToInt32(found, CultureInfo.InvariantCulture), ct);
    }

    /// <summary>
    /// SCRUM-1304 (E1-B9): the values of <paramref name="source"/> a copy keeps: the fields of <paramref name="type"/> only (no id, stamps or other system column), without its numbered fields (a
    /// copy gets its own number), its status (a copy starts in the initial status) and the fields the engine works out (formula, rollup). Pure.
    /// </summary>
    public static Dictionary<string, object?> Copied(RecordType type, IReadOnlyDictionary<string, object?> source)
    {
        var status = ModelFlow.StatusField(type)?.Name;
        return type.Fields.Where(f => f.Name != status && f.Numbering is null && f.Rollup is null && f.Compute is null && source.ContainsKey(f.Name))
            .ToDictionary(f => f.Name, f => source[f.Name] is DBNull ? null : source[f.Name], StringComparer.Ordinal);
    }

    /// <summary>
    /// SCRUM-1304 (E1-B9): the copy of a clone-record effect: <see cref="Copied"/>, its <c>link</c> to the source, then <c>set</c> worked out over the source and the user. Null with the reason
    /// when a value of <c>set</c> cannot be worked out or does not fit. Pure.
    /// </summary>
    public static (Dictionary<string, object?>? Row, TranslatableText? Problem) CloneOf(RecordType type, int id, IReadOnlyDictionary<string, object?> source, FlowEffect effect, string? userName,
        IReadOnlyCollection<string> roles, FlowUser? user = null)
    {
        var row = Copied(type, source);
        if (effect.Link is { } link) row[link] = id;
        return Worked(effect.Set, source, type, row, userName, roles, user) is { } problem ? (null, problem) : (row, null);
    }

    /// <summary>
    /// SCRUM-1304 (E1-B9): clone-record. The copy (<see cref="CloneOf"/>) is written through the create pipeline (its own number, initial status and start), then each child model's rows of the
    /// source (at most <see cref="MaxUpdatedRecords"/> a model) are copied (<see cref="Copied"/>) under the copy, all in the step's transaction.
    /// </summary>
    private static async Task<ActionOutcome?> CloneRecordAsync(FlowRecord on, FlowEffect effect, CancellationToken ct)
    {
        var (services, db, type, id, row, _, invocation) = on;
        var (copy, problem) = CloneOf(type, id, row, effect, invocation.UserName, invocation.Roles, await EffectUserAsync(db, effect, invocation, ct));
        if (copy is null) return ActionOutcome.Refused(problem!);
        if (await RecordWrites.CreateAsync(services, db, type, copy, invocation.UserName, invocation.Roles, null, ct) is { } refused) return refused;
        var copyId = Convert.ToInt32(copy["id"], CultureInfo.InvariantCulture);
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        foreach (var (model, parent, skip) in effect.Children)
        {
            if (await registry.GetAsync(model, ct) is not { IsModel: true } child || child.Field(parent) is not { Type: "lookup" }) return NotSetUp();
            var where = $" WHERE {RecordSql.Column(child, parent)} = @p0";
            var count = Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT COUNT(*) FROM {RecordSql.Quoted(child.Key)}{where};", [id], ct), CultureInfo.InvariantCulture);
            if (TooManyRecords(count) is { } tooMany) return tooMany;
            var names = RecordFields.All(child);
            var columns = string.Join(", ", names.Select(n => RecordSql.Column(child, n)));
            foreach (var source in await RecordDb.RowsAsync(db, $"SELECT {columns} FROM {RecordSql.Quoted(child.Key)}{where} ORDER BY {RecordSql.Sys(child, "id")};", [id], names, ct))
            {
                var childCopy = Copied(child, source);
                foreach (var name in skip) childCopy.Remove(name);   // a copy does not carry what the child names in skip (a transmittal recipient's acknowledgement)
                childCopy[parent] = copyId;
                if (await RecordWrites.CreateAsync(services, db, child, childCopy, invocation.UserName, invocation.Roles, null, ct) is { } childRefused) return childRefused;
            }
        }
        return null;
    }

    /// <summary>
    /// SCRUM-1250 (wave 2d): the <c>TOP (1) </c> prefix and the ORDER BY of an update-records effect: with <c>first: { order, desc }</c> only the first matched row in that order (the id breaks ties the
    /// same way), without it every matched row by id. Pure.
    /// </summary>
    public static (string Top, string Order) FirstOrder(RecordType target, FlowEffect effect)
    {
        var id = RecordSql.Sys(target, "id");
        if (effect.First is not { } first || RecordFields.Of(target, Str(first["order"])) is not { } field) return ("", id);
        var down = On(first["desc"]) ? " DESC" : "";
        return ("TOP (1) ", $"{RecordSql.Column(target, field.Name)}{down}, {id}{down}");
    }

    /// <summary>SCRUM-1304 (E1-B8): the most rows one update-records effect changes; more refuses the step.</summary>
    public const int MaxUpdatedRecords = 500;

    /// <summary>SCRUM-1250 (G4): the prefix of a match value that is read from the posted values of the request.</summary>
    public const string PostedPrefix = "param:";

    /// <summary>
    /// SCRUM-1304 (E1-B8): the filter of the rows an update-records effect changes: its <c>where</c>, each <c>match</c> (their field equal to this record's, or empty when this record's is), and
    /// this record left out (<c>exceptSelf</c>, when the model is this record's own). Pure SQL text over <paramref name="parameters"/>.
    /// </summary>
    public static string UpdateRecordsFilter(RecordType type, int id, IReadOnlyDictionary<string, object?> record, RecordType target, FlowEffect effect, string? userName,
        List<object?> parameters, IReadOnlyDictionary<string, string?>? posted = null)
    {
        var filter = new RecordFilter(target, parameters);
        filter.Fixed(effect.Where, userName);
        foreach (var (theirs, mine) in effect.Match ?? [])
        {
            // SCRUM-1250 (G4): "param:name" is the value the step's request posted under that name (the row of the matched model is named by the caller); none, or one that does not fit, matches no row
            if (Str(mine) is { } named && named.StartsWith(PostedPrefix, StringComparison.Ordinal))
            {
                var text = posted?.GetValueOrDefault(named[PostedPrefix.Length..]);
                var converted = text is null || RecordFields.Of(target, theirs) is not { } field ? null : RecordValues.Convert(field, text, userName);
                filter.Add(converted is null or EntityJson.NotConvertible ? "1 = 0" : RecordSql.Column(target, theirs) + " = " + filter.Param(converted));
                continue;
            }
            var value = record.GetValueOrDefault(Str(mine) ?? "");
            var column = RecordSql.Column(target, theirs);
            filter.Add(value is null or DBNull ? column + " IS NULL" : column + " = " + filter.Param(value));
        }
        if (effect.ExceptSelf && target.Key == type.Key) filter.Add(RecordSql.Sys(target, "id") + " <> " + filter.Param(id));
        return filter.Sql;
    }

    /// <summary>SCRUM-1304 (E1-B8): the refusal when <paramref name="count"/> rows would change, more than <see cref="MaxUpdatedRecords"/>; null otherwise.</summary>
    public static ActionOutcome? TooManyRecords(int count)
        => count > MaxUpdatedRecords
            ? ActionOutcome.Refused(Msg($"This step would change {count} records, more than {MaxUpdatedRecords}; it is refused.", $"این گام {count} رکورد را تغییر می‌داد، بیش از {MaxUpdatedRecords}؛ پذیرفته نشد."))
            : null;

    /// <summary>
    /// SCRUM-1304 (E1-B8): update-records. Each matched row (at most <see cref="MaxUpdatedRecords"/>) is changed through the update pipeline (<see cref="RecordWrites.UpdateAsync"/>) with
    /// <c>set</c> worked out over this record and the user, or moved by its own flow's <c>transition</c> (<see cref="MoveAsync"/>, with the user's rights), in this step's transaction: a refusal
    /// of any row undoes the whole step.
    /// </summary>
    private static async Task<ActionOutcome?> UpdateRecordsAsync(FlowRecord on, FlowEffect effect, IReadOnlyDictionary<string, object?> step, CancellationToken ct)
    {
        var (services, db, type, id, row, _, invocation) = on;
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(effect.Model, ct) is not { IsModel: true } target) return NotSetUp();
        var parameters = new List<object?>();
        var where = UpdateRecordsFilter(type, id, row, target, effect, invocation.UserName, parameters, invocation.Values);
        var count = Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT COUNT(*) FROM {RecordSql.Quoted(target.Key)}{where};", parameters, ct), CultureInfo.InvariantCulture);
        if (TooManyRecords(count) is { } tooMany) return tooMany;
        var (top, order) = FirstOrder(target, effect);   // SCRUM-1250 (wave 2d): first: { order, desc } keeps one row, the first in that order
        var ids = (await RecordDb.RowsAsync(db, $"SELECT {top}{RecordSql.Sys(target, "id")} FROM {RecordSql.Quoted(target.Key)}{where} ORDER BY {order};", parameters, ["id"], ct))
            .Select(r => Convert.ToInt32(r["id"], CultureInfo.InvariantCulture)).ToList();
        foreach (var matched in ids)
        {
            if (effect.Transition is { } transition)
            {
                var moved = await MoveAsync(services, target, matched, transition, null, invocation, ct);
                if (!moved.Ok) return moved;
                continue;
            }
            if (await RecordFields.RowAsync(db, target, matched, ct) is not { } current) continue;
            var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
            var user = await EffectUserAsync(db, effect, invocation, ct);
            if (Worked(effect.Set, row, target, changes, invocation.UserName, invocation.Roles, user, invocation.Values, step, current) is { } problem) return ActionOutcome.Refused(problem);
            if (await RecordWrites.UpdateAsync(services, db, target, matched, current, changes, invocation.UserName, ct) is { } refused) return refused;
        }
        return null;
    }
}
