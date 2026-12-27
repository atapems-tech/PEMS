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
        var text = AsText(effect.Value);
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
        => EffectHolds(when, row, step, await FlowUser.ForAsync(db, invocation.UserName, invocation.Roles, [when], ct), invocation.Values, Clock.Now);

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
        }, Clock.Now);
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
