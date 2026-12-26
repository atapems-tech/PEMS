using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>What a step does besides the move: its effects, each in the transaction of the move; the refusal of one undoes the step.</summary>
public static partial class ModelFlows
{
    /// <summary>SCRUM-1250 (E5): the value of a set-field effect on a number or lookup field that stores the actor's employee id.</summary>
    public const string ActorEmployee = "employee";

    /// <summary>SCRUM-1250 (E5): the user the expressions of an effect (values, set) read: with the employee and discipline when one of them names them.</summary>
    private static Task<FlowUser> EffectUserAsync(PEMSDbContext db, FlowEffect effect, ActionInvocation invocation, CancellationToken ct)
        => FlowUser.ForAsync(db, invocation.UserName, invocation.Roles,
            new[] { effect.Values, effect.Set }.OfType<JsonObject>().SelectMany(o => o.Select(p => Str(p.Value))), ct);

    /// <summary>The effects of <paramref name="transition"/> in their order, inside the move's transaction; the first refusal stops them.</summary>
    internal static async Task<ActionOutcome?> RunEffectsAsync(FlowRecord on, FlowTransition transition, string? from, IEnumerable<FlowEffect> effects, CancellationToken ct)
    {
        foreach (var effect in effects)
            if (await RunEffectAsync(on, transition, from, effect, ct) is { } refused) return refused;
        return null;
    }

    /// <summary>One effect of <paramref name="transition"/>, inside the move's transaction.</summary>
    public static Task<ActionOutcome?> RunEffectAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, Dictionary<string, object?> row, RecordField statusField,
        FlowTransition transition, string? from, FlowEffect effect, ActionInvocation invocation, CancellationToken ct)
        => RunEffectAsync(new FlowRecord(services, db, type, id, row, statusField, invocation), transition, from, effect, ct);

    private static async Task<ActionOutcome?> RunEffectAsync(FlowRecord on, FlowTransition transition, string? from, FlowEffect effect, CancellationToken ct, IReadOnlyDictionary<string, object?>? matched = null)
    {
        var (services, db, type, id, row, statusField, invocation) = on;
        var texts = EffectTexts.Of(await EffectTexts.FilledAsync(services, effect.Texts, ct), invocation.Culture);
        Dictionary<string, object?> Step() => new(StepRoot(type, statusField, transition, from, row, invocation), StringComparer.Ordinal) { ["texts"] = texts };
        try { if (effect.When is { } when && !await EffectHoldsAsync(db, when, row, Step(), invocation, ct)) return null; }   // SCRUM-1080
        catch (ExpressionException e) { return BrokenConditions.Refused(services, e, $"the effect {effect.Kind} of the step {transition.Slug} of the flow {type.FlowKey}", id); }   // SCRUM-1417
        switch (effect.Kind)
        {
            case RecordPersonalRules.Kind:   // SCRUM-1080
                if (effect.Rules is not { } personal) return NotSetUp();
                await RecordPersonalRules.RunAsync(services, db, type, id, new Dictionary<string, object?>(row, StringComparer.Ordinal), personal, invocation,
                    (then, rule, owner) => ModelFlow.EffectsOf(new JsonArray(then)) is [var one]
                        ? RunEffectAsync(on with { Invocation = owner }, transition, from, one, ct, rule) : Task.FromResult<ActionOutcome?>(NotSetUp()), ct);
                return null;
            case "set-field":
                return await SetFieldAsync(on, effect, ct);
            case "create-record":
                return await CreateRecordAsync(on, effect, Step(), matched, ct);
            case "update-records":
                return await UpdateRecordsAsync(on, effect, Step(), ct);
            case "clone-record":
                return await CloneRecordAsync(on, effect, ct);
            case RecordPosting.Kind:   // SCRUM-1250 (ERP round 1): in the step's transaction, a refusal undoes the step
                return effect.Post is { } post ? await RecordPosting.RunAsync(services, db, post, type, id, row, invocation, ct) : NotSetUp();
            case "resolve-notifications":
                await RecordNotify.ResolveAsync(services, id, effect.Types);
                return null;
            case "notify":
                return await NotifyAsync(on, transition, effect, ct);
            default:
                // SCRUM-1250 (ERP round 1): allocate, consume, release and settle (RecordAllocations)
                return effect.Raw is { } raw ? await RecordAllocations.RunAsync(services, db, type, id, row, statusField, raw, invocation, ct) : NotSetUp();
        }
    }

    /// <summary>Writes a value of the record itself through the update pipeline (computed fields, rules, unique, rollups), as a form's save, and keeps what changed in its row.</summary>
    internal static async Task<ActionOutcome?> WriteAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, Dictionary<string, object?> row, string field, object? value,
        string? userName, CancellationToken ct)
    {
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal) { [field] = value };
        if (await RecordWrites.UpdateAsync(services, db, type, id, new Dictionary<string, object?>(row, StringComparer.Ordinal), changes, userName, ct) is { } refused) return refused;
        foreach (var (name, changed) in changes) row[name] = changed;
        return null;
    }

    /// <summary>set-field: a value of the record itself.</summary>
    private static async Task<ActionOutcome?> SetFieldAsync(FlowRecord on, FlowEffect effect, CancellationToken ct)
    {
        var (db, invocation) = (on.Db, on.Invocation);
        // a field of the model (never the status, which is the transition's); "now" for a date, "user" for a user field; no value clears it
        if (on.Type.Field(effect.Field) is not { } field || field.Name == on.StatusField.Name || field.Rollup is not null) return NotSetUp();
        var text = effect.Value is null ? null : Str(effect.Value) ?? effect.Value.ToJsonString();
        if (text is { } posted && posted.StartsWith(PostedPrefix, StringComparison.Ordinal))   // SCRUM-1250 (Tasks): the value the step's request posted under that name; blank leaves the field as it is
        {
            text = invocation.Values.GetValueOrDefault(posted[PostedPrefix.Length..]);
            if (string.IsNullOrWhiteSpace(text)) return null;
            text = text.Trim();
        }
        // SCRUM-1250 (E5): "employee" for a number or lookup field is the actor's employee id (none clears it, as the old services stored a missing actor)
        if (text == ActorEmployee && field.Type is "number" or "lookup")
            text = (await ModelFlowActors.EmployeeOfAsync(db, invocation.UserName, ct))?.ToString(CultureInfo.InvariantCulture);
        var value = RecordValues.Convert(field, SetText(field, text), invocation.UserName);
        if (value is EntityJson.NotConvertible) return NotSetUp();
        return await WriteAsync(on.Services, db, on.Type, on.Id, on.Row, field.Name, value, invocation.UserName, ct);   // SCRUM-1304 (E1-B4)
    }

    /// <summary>The text a set-field effect writes into <paramref name="field"/>: "now" for a date and "user" for a user or text field are the moment and the actor.</summary>
    internal static string? SetText(RecordField field, string? text) => (text, field.Type) switch
    {
        ("now", "date" or "datetime") => "$now",
        ("user", "user" or "text") => "$user",
        _ => text,
    };

    /// <summary>SCRUM-1080: whether the condition of an effect holds over the record, the user, the posted values and the step. SCRUM-1417: one that cannot be worked out throws.</summary>
    private static async Task<bool> EffectHoldsAsync(PEMSDbContext db, string when, IReadOnlyDictionary<string, object?> row, IReadOnlyDictionary<string, object?> step, ActionInvocation invocation, CancellationToken ct)
        => EffectHolds(when, row, step, await FlowUser.ForAsync(db, invocation.UserName, invocation.Roles, [when], ct), invocation.Values, DateTime.Now);

    public static bool EffectHolds(string when, IReadOnlyDictionary<string, object?> row, IReadOnlyDictionary<string, object?> step, FlowUser user, IReadOnlyDictionary<string, string?> posted, DateTime now)
        => ExpressionCompiler.Compile(when, SlugWorkflowShape.WhenRoots).EvaluateCondition(new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["record"] = row.ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal), ["user"] = user.Root(),
            ["posted"] = posted.ToDictionary(p => p.Key, p => (object?)p.Value, StringComparer.Ordinal), ["step"] = step.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
        }, now));

    /// <summary>
    /// SCRUM-1250 (ERP round 1): the <c>step</c> root of an effect's values: the step (<c>slug</c>), where the record was (<c>from</c>) and where it is now (<c>to</c>: the step's target, or the
    /// status a settle effect before this one landed it in), both also as the status column stores them (<c>fromValue</c>, <c>toValue</c>), and the posted <c>comment</c>.
    /// </summary>
    public static Dictionary<string, object?> StepRoot(RecordType type, RecordField statusField, FlowTransition transition, string? from, IReadOnlyDictionary<string, object?> row, ActionInvocation invocation)
    {
        var to = row.GetValueOrDefault(statusField.Name) as string ?? transition.To;
        return new(StringComparer.Ordinal)
        {
            ["slug"] = transition.Slug, ["from"] = from, ["to"] = to,
            ["fromValue"] = from is null ? null : ModelAdoptions.WriteColumn(type, statusField.Name, from).Value,
            ["toValue"] = ModelAdoptions.WriteColumn(type, statusField.Name, to).Value,
            ["comment"] = invocation.Values.GetValueOrDefault("comment"),
        };
    }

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
            same.Add($"{RecordSql.Column(target, name)} = @p{parameters.Count}");
            parameters.Add(value);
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

    /// <summary>
    /// SCRUM-1304 (E1-B4, B8): works out <paramref name="values"/> (a field of <paramref name="target"/> to an expression over <paramref name="record"/> and the user) into <paramref name="into"/>;
    /// the reason when one cannot be worked out or does not fit its field, null when all fit.
    /// </summary>
    public static TranslatableText? Worked(JsonObject? values, IReadOnlyDictionary<string, object?> record, RecordType target, Dictionary<string, object?> into, string? userName,
        IReadOnlyCollection<string> roles, FlowUser? user = null, IReadOnlyDictionary<string, string?>? posted = null, IReadOnlyDictionary<string, object?>? step = null,
        IReadOnlyDictionary<string, object?>? matched = null)
    {
        if (values is null) return null;
        var context = new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["record"] = record.ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal),
            ["user"] = (user ?? FlowUser.Of(userName, roles)).Root(),   // SCRUM-1250 (E5): one user root for every flow expression
            ["posted"] = (posted ?? new Dictionary<string, string?>()).ToDictionary(p => p.Key, p => (object?)p.Value, StringComparer.Ordinal),   // SCRUM-1250 (wave 2d): the values the step's request posted
            // SCRUM-1250 (ERP round 1): the step itself (StepRoot) and, for update-records, the matched row being changed (its own values, a DBNull read as nothing)
            ["step"] = step?.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
            ["row"] = matched?.ToDictionary(p => p.Key, p => p.Value is DBNull ? null : p.Value, StringComparer.Ordinal),
        }, DateTime.Now);
        foreach (var (slug, node) in values)
        {
            if (target.Field(slug) is not { } field || Str(node) is not { } expression) return NotSetUpText;
            string? text;
            if (expression.StartsWith(PostedPrefix, StringComparison.Ordinal))   // SCRUM-1250 (wave 2b): "param:name" = the value the step's request posted under that name (blank = none)
            {
                text = posted?.GetValueOrDefault(expression[PostedPrefix.Length..]);
                if (string.IsNullOrWhiteSpace(text)) { into[slug] = null; continue; }
            }
            else
            {
                try { text = Written(ExpressionCompiler.Compile(expression, SlugWorkflowShape.ValueRoots).Evaluate(context)); }
                catch (ExpressionException) { return Msg($"The value of '{slug}' could not be worked out.", $"مقدار «{slug}» قابل محاسبه نبود."); }
            }
            var value = RecordValues.Convert(field, text, userName);
            if (value is EntityJson.NotConvertible) return Msg($"The value of '{slug}' does not fit its field.", $"مقدار «{slug}» با فیلد خود جور نیست.");
            into[slug] = value;
        }
        return null;
    }

    /// <summary>The result of an expression as the text a field's value is read from.</summary>
    private static string? Written(object? result) => result switch
    {
        null => null,
        DateTime moment => moment.ToString("s", CultureInfo.InvariantCulture),
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => result.ToString(),
    };

    /// <summary>
    /// SCRUM-1304 (E1-B4): the new row of a create-record effect: the target's defaults, its lookup back to this record (the effect's <c>field</c>, else its first lookup to this model) with this
    /// record's id, then the effect's <c>values</c> worked out over <paramref name="record"/> and the user. Null with the reason when the back link is no lookup (not set up) or a value cannot be
    /// worked out or does not fit its field. Pure, so it is tested without a database.
    /// </summary>
    public static (Dictionary<string, object?>? Row, TranslatableText? Problem) NewRow(RecordType type, int id, IReadOnlyDictionary<string, object?> record, RecordType target, FlowEffect effect,
        string? userName, IReadOnlyCollection<string> roles, FlowUser? user = null, IReadOnlyDictionary<string, string?>? posted = null, IReadOnlyDictionary<string, object?>? step = null,
        IReadOnlyDictionary<string, object?>? matched = null)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var f in target.Fields.Where(f => f.Default is not null))
        {
            var value = RecordValues.Default(f, f.Default, userName);
            if (value is not EntityJson.NotConvertible) row[f.Name] = value;
        }
        var back = effect.Field is not null ? target.Field(effect.Field) : target.Fields.FirstOrDefault(f => f.Type == "lookup" && f.Target == type.Key);
        if (effect.Field is not null && back is not { Type: "lookup" }) return (null, null);
        if (back is not null) row[back.Name] = id;
        return Worked(effect.Values, record, target, row, userName, roles, user, posted, step, matched) is { } problem ? (null, problem) : (row, null);
    }

    /// <summary>notify: an in-app notification to every active user in one of the effect's roles, with a link to the record, in the language of the request.</summary>
    private static async Task<ActionOutcome?> NotifyAsync(FlowRecord on, FlowTransition transition, FlowEffect effect, CancellationToken ct)
    {
        var (services, db, type, id, _, _, invocation) = on;
        if (effect.Notify is { } extended)   // SCRUM-1250 (wave 2, P21): targets from the record's values, a title, a link; the record as it is after the step
        {
            var record = await RecordFields.RowAsync(db, type, id, ct) ?? new Dictionary<string, object?>();
            return await RecordNotify.SendAsync(services, db, type, id, record, record, extended, transition.Title(invocation.Culture), invocation, ct);
        }
        if (effect.Roles.Count == 0) return null;
        var users = await RecordNotify.InRolesAsync(db, effect.Roles, ct);
        if (users.Count == 0) return null;
        var fa = invocation.Culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase);
        RecordSql.IsModelKey(type.Key, out var module, out var model);
        var title = transition.Title(invocation.Culture);
        var message = (effect.Text is { } text ? Str(text[fa ? "fa" : "en"]) ?? Str(text[fa ? "en" : "fa"]) : null)
            ?? (fa ? $"رکورد {id} از {type.Key}: {title}" : $"{type.Key} record {id}: {title}");
        var notifications = services.GetRequiredService<INotificationService>();
        await notifications.CreateManyAsync(users.Select(u => u.Id).ToList(), title, message, $"/{module}/{model}/{id.ToString(CultureInfo.InvariantCulture)}", "model:" + type.Key, id);
        return null;
    }
}
