using System.Collections;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1350: the record steps record.read, record.measure, record.create, record.create-rows, record.save, record.update, record.update-where, record.post, view.move, workflow.start, workflow.cancel and
/// workflow.transition over an in-memory database, for tests that run a shipped action.steps where the record engine's SQL cannot run. The
/// rows are the entities of the tables the shipped models adopt; the calculation and the refusals are the engine's own (<see cref="RecordPosting.Change"/>, <see cref="RecordPosting.Refused"/>).
/// It stands in for the SQL only: row access, locks and the write pipeline are tested with the engine. With an <see cref="InMemoryFlowBook"/> among the services a move also reads and writes the flow
/// history: the step of a shared stored status, the lifecycle a record belongs to, the steps the user has taken and who started it.
/// </summary>
public sealed partial class InMemoryRecordSteps(IServiceScopeFactory scopes, string handler) : IActionHandler
{
    public string Key => handler;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters) => [];

    public static IReadOnlyList<IActionHandler> All(IServiceScopeFactory scopes)
        => [new InMemoryRecordSteps(scopes, "record.read"), new InMemoryRecordSteps(scopes, "record.create"), new InMemoryRecordSteps(scopes, "record.post"),
            new InMemoryRecordSteps(scopes, "record.update"), new InMemoryRecordSteps(scopes, "record.update-where"), new InMemoryRecordSteps(scopes, "view.move"), new InMemoryRecordSteps(scopes, "workflow.start"),
            new InMemoryRecordSteps(scopes, "workflow.transition"), new InMemoryRecordSteps(scopes, "record.measure"), new InMemoryRecordSteps(scopes, "record.save"),
            new InMemoryRecordSteps(scopes, "record.create-rows"), new InMemoryRecordSteps(scopes, "workflow.cancel"), new InMemoryRecordSteps(scopes, "workflow.execute"), new InMemoryRecordSteps(scopes, "rows.read"),
            new InMemoryRecordSteps(scopes, "record.delete")];

    /// <summary>A shipped model and the entity type of its table.</summary>
    private sealed class Model
    {
        private readonly JsonObject _columns;
        private readonly string? _active, _created, _maker;
        /// <summary>The property that holds the row version (<c>adopt.system.row-version</c>), or null.</summary>
        public System.Reflection.PropertyInfo? Version { get; }
        private readonly string _id;
        public Type Clr { get; }
        public RecordType Kind { get; }

        public Model(PEMSDbContext db, string key)
        {
            var payload = ShippedDefinitions.Payload("model", key);
            var adopt = (JsonObject)payload["adopt"]!;
            var table = (string?)adopt["table"]?["name"];
            Clr = (table is not null
                ? typeof(PEMSDbContext).GetProperty(table)?.PropertyType.GetGenericArguments()[0]
                : db.Model.GetEntityTypes().Single(t => t.ClrType.Name == (string)adopt["entity"]!).ClrType) ?? throw new InvalidOperationException($"No table for {key}.");
            _id = db.Model.FindEntityType(Clr)!.FindPrimaryKey()!.Properties.Single().Name;
            _columns = (JsonObject)adopt["columns"]!.DeepClone();
            foreach (var links in _columns.Where(c => c.Value is JsonObject map && map["column"] is null).Select(c => c.Key).ToList()) _columns.Remove(links);   // a list of links has no column
            _active = (string?)adopt["system"]?["is-active"];
            _created = (string?)adopt["system"]?["created-at"];
            _maker = (string?)adopt["system"]?["created-by"];
            Version = (string?)adopt["system"]?["row-version"] is { } version ? Clr.GetProperty(version) : null;
            var own = (JsonObject)payload.DeepClone();
            own.Remove("adopt");
            var dot = key.IndexOf('.');
            Kind = ModelRecords.Parse(key[..dot], key[(dot + 1)..], own);
        }

        private System.Reflection.PropertyInfo Property(string slug)
            => Clr.GetProperty(slug == "id" ? _id : slug == "is-active" ? _active! : (string)(_columns[slug] is JsonObject map ? map["column"] : _columns[slug])!) ?? throw new InvalidOperationException($"{slug} has no column.");

        public Dictionary<string, object?> Row(object entity)
        {
            var row = _columns.ToDictionary(c => c.Key, c => Shown(c.Key, Property(c.Key).GetValue(entity)), StringComparer.Ordinal);
            row["id"] = Property("id").GetValue(entity);
            if (_active is not null) row["is-active"] = Property("is-active").GetValue(entity);
            if (_created is not null) row["created-at"] = Clr.GetProperty(_created)?.GetValue(entity);
            if (_maker is not null) row["created-by"] = Clr.GetProperty(_maker)!.GetValue(entity);
            return row;
        }

        /// <summary>The value as the table stores it: the text a column map names for no value (<c>empty</c>), else the value itself.</summary>
        private JsonObject? Words(string slug) => (_columns.TryGetPropertyValue(slug, out var c) ? c as JsonObject : null)?["values"] as JsonObject;

        /// <summary>The fields whose stored words differ from the model's.</summary>
        public IEnumerable<string> Worded => _columns.Select(c => c.Key).Where(slug => Words(slug) is not null);

        /// <summary>A stored word as the model's slug, and back (columns with <c>values</c>).</summary>
        private object? Shown(string slug, object? stored) => Words(slug)?.FirstOrDefault(v => (string?)v.Value == stored as string).Key ?? stored;
        public object? Stored(string slug, object? value) => value is string s && Words(slug)?[s] is { } word ? (string?)word : value;

        public void Set(object entity, string slug, object? value)
            => Property(slug).SetValue(entity, To(Property(slug).PropertyType, Stored(slug, value)) ?? (_columns.ContainsKey(slug) && _columns[slug] is JsonObject map ? (string?)map["empty"] : null));

        public object New() => Activator.CreateInstance(Clr)!;

        public List<object> Rows(PEMSDbContext db)
            => ((IEnumerable)typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!.MakeGenericMethod(Clr).Invoke(db, null)!).Cast<object>().OrderBy(e => Convert.ToInt32(Row(e)["id"], CultureInfo.InvariantCulture)).ToList();
    }

    private static object? To(Type type, object? value)
    {
        var plain = Nullable.GetUnderlyingType(type) ?? type;
        var text = RecordPosting.Text(value);
        if (string.IsNullOrEmpty(text)) return plain == typeof(string) || plain != type ? null : throw new InvalidOperationException("A value is required.");
        if (plain == typeof(DateTime)) return text == "$now" ? DateTime.Now : DateTime.Parse(text, CultureInfo.InvariantCulture);
        if (plain == typeof(Guid)) return Guid.Parse(text);
        if (plain == typeof(int)) return (int)decimal.Parse(text, CultureInfo.InvariantCulture);
        return Convert.ChangeType(text, plain, CultureInfo.InvariantCulture);
    }

    private static bool Same(object? held, object? asked)
    {
        var (a, b) = (RecordPosting.Text(held) ?? "", RecordPosting.Text(asked) ?? "");
        return decimal.TryParse(a, NumberStyles.Number, CultureInfo.InvariantCulture, out var x) && decimal.TryParse(b, NumberStyles.Number, CultureInfo.InvariantCulture, out var y)
            ? x == y : string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Which of two values is first: numbers as numbers, anything else (a date is ISO text) as text; null when one is empty.</summary>
    private static int? Order(object? held, object? asked)
    {
        var (a, b) = (RecordPosting.Text(held), RecordPosting.Text(asked));
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return null;
        return decimal.TryParse(a, NumberStyles.Number, CultureInfo.InvariantCulture, out var x) && decimal.TryParse(b, NumberStyles.Number, CultureInfo.InvariantCulture, out var y)
            ? x.CompareTo(y) : string.CompareOrdinal(a, b);
    }

    private static bool Flag(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var on) && on;

    private static ActionOutcome Refuse(JsonNode? message, IReadOnlyDictionary<string, string?> values)
    {
        string Fill(string text) => values.Aggregate(text, (t, v) => t.Replace("{" + v.Key + "}", v.Value ?? ""));
        return ActionOutcome.Refused(TranslatableText.Of(("en", Fill((string)message!["en"]!)), ("fa", Fill((string)message["fa"]!))));
    }

    private static Dictionary<string, string?> Texts(Dictionary<string, object?> row) => row.ToDictionary(r => r.Key, r => RecordPosting.Text(r.Value), StringComparer.Ordinal);

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var p = invocation.Parameters!;
        if ((string?)p["permission"] is { } permission && !await scope.ServiceProvider.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, invocation.Roles, ct))
            return ActionOutcome.Refused(TranslatableText.Of(("en", "You may not do this."), ("fa", "اجازه‌ی انجام این کار را ندارید.")));
        if (handler is "workflow.start" or "workflow.execute" && scope.ServiceProvider.GetService<IWorkflowRuntime>() is { } runtime) return await OnRuntimeAsync(runtime, db, p, invocation, handler == "workflow.start");
        if (handler == "workflow.start") return await StartAsync(db, p, invocation);
        if (handler == "rows.read")
            return ActionOutcome.Done(null, null, RowsReadStep.Returned(p, p["lines"] is JsonObject lines ? RowsOfLines.Read(lines, invocation.Values, RowsReadStep.DefaultRows) : RowsPipelineProvider.Filters(p["args"] as JsonObject, invocation.Values) is { } filters
                ? Rows(db, (string)p["source"]!, filters.ToDictionary(f => f.Key[2..], f => f.Value, StringComparer.OrdinalIgnoreCase)) : [], invocation.Values));
        if (handler == "record.create-rows") return await CreateRowsAsync(db, p, invocation, ct);
        if (handler == "workflow.transition") return await MoveAsync(scope.ServiceProvider, db, p, invocation, ct);
        if (handler == "workflow.cancel") return await CancelAsync(db, p, invocation, ct);
        if (handler == "record.delete") return await DeleteAsync(db, p, invocation, ct);
        return handler switch { "record.read" => Read(db, p, invocation), "record.measure" => Measure(db, p, invocation), "record.save" => await SaveAsync(db, p, invocation, ct),
            "record.create" => await CreateAsync(scope.ServiceProvider, db, p, invocation, ct),
            "record.update" or "view.move" => await ChangeAsync(scope.ServiceProvider, db, p, invocation, ct), "record.update-where" => await ChangeWhereAsync(db, p, invocation, ct), _ => await PostAsync(db, p, invocation, ct) };
    }

    private static ActionOutcome Read(PEMSDbContext db, JsonObject p, ActionInvocation invocation)
    {
        var model = new Model(db, (string)p["recordType"]!);
        var rows = model.Rows(db).Select(model.Row)
            .Where(r => p["match"] is JsonObject match ? match.All(m => Same(r[m.Key], invocation.Values.GetValueOrDefault((string)m.Value!))) : Same(r["id"], invocation.Values.GetValueOrDefault("id")))
            .Where(r => Fits(db, r, p["where"] as JsonObject, name => invocation.Values.GetValueOrDefault(name)))
            .ToList();
        if ((string?)p["order"] is { } by) rows = (Flag(p["desc"]) ? rows.OrderByDescending(r => r[by], Comparer<object?>.Default) : rows.OrderBy(r => r[by], Comparer<object?>.Default)).ToList();
        if ((string?)p["orderExpr"] is { } source)
        {
            var order = ExpressionCompiler.Compile(source, ["row"]);
            decimal Of(Dictionary<string, object?> r) => RecordPosting.Number(order.Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["row"] = r }, DateTime.Now))) ?? 0m;
            rows = (Flag(p["desc"]) ? rows.OrderByDescending(Of) : rows.OrderBy(Of)).ToList();   // stable: rows that give the same keep the order of their ids
        }
        if (rows.Count == 0 && Flag(p["optional"])) return ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal) { ["found"] = "false" });
        if (rows.Count == 0) return p["missing"] is { } missing ? Refuse(missing, invocation.Values) : ActionOutcome.Refused(TranslatableText.Of(("en", "The record no longer exists."), ("fa", "رکورد دیگر وجود ندارد.")));
        if (p["agree"] is JsonObject agree && rows.Any(r => agree["fields"]!.AsArray().Any(f => !Same(r[(string)f!], rows[0][(string)f!])))) return Refuse(agree["message"], invocation.Values);
        var returned = new Dictionary<string, string?>(Texts(rows[0]), StringComparer.Ordinal) { ["found"] = "true" };
        foreach (var slug in model.Worded) returned[slug + ".stored"] = RecordPosting.Text(model.Stored(slug, rows[0][slug]));   // as the engine returns it (SCRUM-1120)
        return ActionOutcome.Done(null, null, returned);
    }

    /// <summary>record.measure: the count of the rows of each where, or the sum of an expression over them (a row with an empty value adds nothing, as in SQL).</summary>
    private static ActionOutcome Measure(PEMSDbContext db, JsonObject p, ActionInvocation invocation)
    {
        var returned = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var measure in p["measures"]!.AsArray().OfType<JsonObject>())
        {
            var model = new Model(db, (string)measure["recordType"]!);
            var rows = model.Rows(db).Select(model.Row).Where(r => Fits(db, r, measure["where"] as JsonObject, name => invocation.Values.GetValueOrDefault(name))).ToList();
            var name = (string)measure["name"]!;
            if ((string?)measure["measure"] != RecordMeasureAction.Sum) { returned[name] = rows.Count.ToString(CultureInfo.InvariantCulture); continue; }
            var source = (string)measure["expr"]!;
            var reads = RecordMeasureAction.SumNames(source) ?? throw new InvalidOperationException($"{source} has no database form.");
            var expression = ExpressionCompiler.Compile(source, ["row"]);
            decimal Of(Dictionary<string, object?> row) => RecordPosting.Number(expression.Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["row"] = row }, DateTime.Now))) ?? 0m;
            returned[name] = rows.Where(r => reads.All(n => r[n] is not null)).Sum(Of).ToString("0.######", CultureInfo.InvariantCulture);
        }
        return ActionOutcome.Done(null, null, returned);
    }

    /// <summary>workflow.start on the platform's own runtime: the record's right to be seen is the engine's.</summary>
    private static async Task<ActionOutcome> StartAsync(PEMSDbContext db, JsonObject p, ActionInvocation invocation)
    {
        var employee = await db.Users.Where(u => u.UserName == invocation.UserName).Select(u => u.EmployeeId).FirstOrDefaultAsync();
        var (module, context) = (string?)p["workflow"] is { } definition ? WorkflowDefinitionKind.Identity(ShippedDefinitions.Payload("workflow", definition).ToJsonString()) : ((string?)p["module"], (string?)p["context"]);
        try
        {
            if (await WorkflowStartAction.UnboundAsync(new PEMS.WorkflowPlatform.Services.WorkflowBindingService(db), p, WorkflowStartAction.ObjectTypeOf(p, (string)p["recordType"]!), CancellationToken.None) is { } unbound) return unbound;
            var id = await new PEMS.WorkflowPlatform.Services.WorkflowRuntimeService(db).StartInstanceAsync(module!, WorkflowStartAction.ObjectTypeOf(p, (string)p["recordType"]!),
                int.Parse(invocation.Values["recordId"]!, CultureInfo.InvariantCulture), context!, null, employee, WorkflowStartAction.ParticipantsOf(invocation.Values.GetValueOrDefault(WorkflowStartAction.Participants)));
            return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["instanceId"] = id.ToString(CultureInfo.InvariantCulture) });
        }
        catch (InvalidOperationException e) { return ActionOutcome.Refused(TranslatableText.Literal(e.Message)); }
    }

    /// <summary>workflow.cancel on the platform's own runtime; a record without a running instance is left as it is.</summary>
    private static async Task<ActionOutcome> CancelAsync(PEMSDbContext db, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var employee = await db.Users.Where(u => u.UserName == invocation.UserName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct);
        var runtime = new PEMS.WorkflowPlatform.Services.WorkflowRuntimeService(db);
        var instance = await runtime.GetInstanceAsync(WorkflowStartAction.ObjectTypeOf(p, (string)p["recordType"]!), int.Parse(invocation.Values["recordId"]!, CultureInfo.InvariantCulture));
        var cancelled = instance is { Status: "Running" } && await runtime.CancelInstanceAsync(instance.WorkflowInstanceId, employee, invocation.Values.GetValueOrDefault("reason"), ct);
        return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["cancelled"] = cancelled ? "true" : "false" });
    }

    private static ModelFlow Flow(string key) => InMemoryFlowBook.Flow(key);

    /// <summary>The counts the guards of a step read: the rows of another model that point to the record.</summary>
    private static Dictionary<RecordRule, IReadOnlyDictionary<string, object?>> Counted(PEMSDbContext db, IEnumerable<RecordRule> guards, int id, IReadOnlyDictionary<string, string?> values)
    {
        var counts = new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>();
        foreach (var guard in guards)
        {
            var counted = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var count in guard.Counts)
            {
                if (count.Parent is not { } parent) throw new NotSupportedException($"The count {count.Name} has no stand-in.");
                var other = new Model(db, count.RecordType);
                counted[count.Name] = other.Rows(db).Select(other.Row).Count(r => Same(r[parent], id) && Fits(db, r, count.Where, name => values.GetValueOrDefault(name)));
            }
            counts[guard] = counted;
        }
        return counts;
    }

    /// <summary>
    /// workflow.transition over the shipped flow, in the engine's order: the action's deny, the step of the current status, its lifecycle, its gate, its deny rules, the initiator, its guards, the comment; then the status, the effects
    /// set-field and create-record, and the log of an override. The rules, the values and the log are the engine's own code; the SQL of the move and the history of the engine are not run here.
    /// </summary>
    private static async Task<ActionOutcome> MoveAsync(IServiceProvider services, PEMSDbContext db, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var key = (string)p["recordType"]!;
        var model = new Model(db, key);
        if (model.Rows(db).SingleOrDefault(e => Same(model.Row(e)["id"], invocation.Values.GetValueOrDefault("id"))) is not { } entity)
            return ActionOutcome.Refused(TranslatableText.Of(("en", "The record no longer exists."), ("fa", "رکورد دیگر وجود ندارد.")));
        var row = model.Row(entity);
        var id = Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);
        if (await FlowUser.DeniedAsync(db, p["deny"], RecordPosting.Shown(row), invocation.Values, invocation.UserName, invocation.Roles, ct) is { } denied) return ActionOutcome.Refused(denied);
        var book = services.GetService<InMemoryFlowBook>();
        var status = ModelFlow.StatusField(model.Kind)?.Name ?? "status";
        var from = (string?)row[status];
        if (book?.Status(key, id) is { } held && Same(model.Stored(status, held), model.Stored(status, from))) from = held;   // several steps may share one stored status
        if (Flow(key).Leaving(from, invocation.Values.GetValueOrDefault("transition") ?? invocation.Values.GetValueOrDefault("actionType")) is not { } step)
            return ActionOutcome.Refused(TranslatableText.Of(("en", "This step is not available at the record's current status."), ("fa", "این گام در وضعیت فعلی رکورد در دسترس نیست.")));
        if (book is not null && !ModelFlowActors.OfLifecycle(step.Lifecycle, book.Started(key, id)))
            return ActionOutcome.Refused(TranslatableText.Of(("en", "This step belongs to the other lifecycle of the record."), ("fa", "این گام به چرخه‌ی دیگرِ این رکورد تعلق دارد.")));
        if (step.Gate is { } name && ShippedDefinitions.Payload("model", key)["gates"]![name] is JsonObject gate
            && !await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync((string)gate["permission"]!, invocation.Roles, ct)) return Refuse(gate["message"], invocation.Values);
        var user = await FlowUser.ForAsync(db, invocation.UserName, invocation.Roles, FlowUser.Whens(step.Deny).Append("user.employee"), ct);
        if (book is not null) user = user with { Steps = book.Steps(key, id, user.Employee) };
        if (step.Denied(row, user) is { } own) return ActionOutcome.Refused(own);
        if (ModelFlowActors.Refusal(step, new FlowParties(user.Employee, book?.Initiator(key, id))) is { Reason: { } duty }) return ActionOutcome.Refused(duty);
        if (step.Guards.Count > 0 && RecordRules.Broken(step.Guards, RecordRules.Shown(row), new Dictionary<string, IReadOnlyDictionary<string, object?>>(),
            Counted(db, step.Guards, id, invocation.Values), DateTime.Now) is { } guard) return ActionOutcome.Refused(RecordRules.MessageOf(guard));
        var comment = invocation.Values.GetValueOrDefault("comment") is { } said && !string.IsNullOrWhiteSpace(said) ? said.Trim() : null;
        if (step.CommentRequired && comment is null) return ActionOutcome.Refused("comment", ModelFlowRouting.CommentNeeded);
        var overridden = step.Overridden(row, user);
        var root = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["slug"] = step.Slug, ["from"] = from, ["to"] = step.To, ["fromValue"] = model.Stored(status, from), ["toValue"] = model.Stored(status, step.To), ["comment"] = comment,
        };
        model.Set(entity, status, step.To);
        foreach (var effect in step.Effects)
            switch (effect.Kind)
            {
                case "set-field":
                    var value = (string?)effect.Value;
                    if (value?.StartsWith("param:", StringComparison.Ordinal) == true)
                    {
                        if (invocation.Values.GetValueOrDefault(value[6..]) is not { } posted || string.IsNullOrWhiteSpace(posted)) break;
                        model.Set(entity, effect.Field!, posted.Trim());
                    }
                    else model.Set(entity, effect.Field!, value switch { "employee" => user.Employee, "now" => DateTime.Now.ToString("s", CultureInfo.InvariantCulture), _ => value });
                    break;
                case "create-record":
                    var target = new Model(db, effect.Model!);
                    var (made, problem) = ModelFlows.NewRow(model.Kind, id, model.Row(entity), target.Kind, effect, invocation.UserName, invocation.Roles, user, invocation.Values, root);
                    if (made is null) return ActionOutcome.Refused(problem ?? TranslatableText.Literal("The effect is not set up."));
                    var child = target.New();
                    foreach (var (slug, one) in made) target.Set(child, slug, one);
                    db.Add(child);
                    break;
                default: throw new NotSupportedException($"The effect {effect.Kind} has no stand-in.");
            }
        await db.SaveChangesAsync(ct);
        book?.Take(key, id, step.Slug, from, step.To, user.Employee, comment);
        if (overridden is not null) await FlowStepOverride.LogAsync(db, model.Kind, id, step, overridden, comment, invocation, ct);
        return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["id"] = id.ToString(CultureInfo.InvariantCulture), ["status"] = step.To });
    }

    private static async Task<ActionOutcome> CreateAsync(IServiceProvider services, PEMSDbContext db, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var key = (string)p["recordType"]!;
        var model = new Model(db, key);
        if ((string?)p["gate"] is { } name && ShippedDefinitions.Payload("model", key)["gates"]![name] is JsonObject gate
            && !await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync((string)gate["permission"]!, invocation.Roles, ct)) return Refuse(gate["message"], invocation.Values);
        if (await FlowUser.DeniedAsync(db, p["deny"], null, invocation.Values, invocation.UserName, invocation.Roles, ct) is { } denied) return ActionOutcome.Refused(denied);
        var entity = model.New();
        var employee = await db.Users.Where(u => u.UserName == invocation.UserName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct);
        foreach (var field in model.Kind.Fields)
            if (field.Numbering is not null) model.Set(entity, field.Name, $"N-{model.Rows(db).Count + 1:D4}");
            else if (field.Type == "status" && Flow(key).Initial is { } first) model.Set(entity, field.Name, first.Slug);
            else if (field.Default is not null) model.Set(entity, field.Name, RecordValues.Default(field, field.Default, invocation.UserName, employee));
        foreach (var (slug, fixedValue) in p["defaults"] as JsonObject ?? []) model.Set(entity, slug, (string?)fixedValue == "$employee" ? employee : (string?)fixedValue);
        foreach (var (value, slug) in (JsonObject)p["map"]!)   // as the engine: an empty value leaves the default of its field
            if (invocation.Values.GetValueOrDefault(value) is not (null or "") || model.Kind.Fields.All(f => f.Name != (string?)slug || f.Default is null)) model.Set(entity, (string)slug!, invocation.Values.GetValueOrDefault(value));
        if (Checked(db, model, p, model.Row(entity), null) is { } refused) return refused;
        db.Add(entity);
        await db.SaveChangesAsync(ct);
        if (services.GetService<InMemoryFlowBook>() is { } book && ModelFlow.StatusField(model.Kind) is not null && Flow(key).Initial is { } initial)
            book.Start(key, Convert.ToInt32(model.Row(entity)["id"], CultureInfo.InvariantCulture), initial.Slug, employee);
        var returned = Texts(model.Row(entity));
        if ((string?)p["changes"]?["against"] is { } against && model.Rows(db).Select(model.Row).SingleOrDefault(r => Same(r["id"], invocation.Values.GetValueOrDefault(against))) is { } other)
            returned["changes"] = RecordChanges.Text(p, other, model.Row(entity));
        return ActionOutcome.Done(null, null, returned);
    }

    /// <summary>record.save by its key (and keyWhere): the row that holds the key values is changed, or only named with onExisting keep; else a new one is written.</summary>
    private static async Task<ActionOutcome> SaveAsync(PEMSDbContext db, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var model = new Model(db, (string)p["recordType"]!);
        var map = (JsonObject)p["map"]!;
        string? Posted(string slug) => invocation.Values.GetValueOrDefault(map.Single(m => (string?)m.Value == slug).Key);
        var entity = model.Rows(db).FirstOrDefault(e => p["key"]!.AsArray().All(k => Same(model.Row(e)[(string)k!], Posted((string)k!)))
            && Fits(db, model.Row(e), p["keyWhere"] as JsonObject, name => invocation.Values.GetValueOrDefault(name)));
        if (entity is not null && (string?)p["onExisting"] == "keep") return ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal) { ["id"] = Texts(model.Row(entity))["id"] });
        if (entity is null) db.Add(entity = model.New());
        foreach (var (value, slug) in map) model.Set(entity, (string)slug!, invocation.Values.GetValueOrDefault(value));
        await db.SaveChangesAsync(ct);
        return ActionOutcome.Done(null, null, Texts(model.Row(entity)));
    }

    /// <summary>record.update, and view.move with its new start and end: the named gate's permission, the deny rules (the engine's own, with the user's discipline and domain), then the fields.</summary>
    private static async Task<ActionOutcome> ChangeAsync(IServiceProvider services, PEMSDbContext db, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var key = (string)p["recordType"]!;
        var model = new Model(db, key);
        var entity = model.Rows(db).SingleOrDefault(e => Same(model.Row(e)["id"], invocation.Values.GetValueOrDefault("id")));
        if (entity is null) return ActionOutcome.Refused(TranslatableText.Of(("en", "The record no longer exists."), ("fa", "رکورد دیگر وجود ندارد.")));
        var row = model.Row(entity);
        if ((string?)p["gate"] is { } name && ShippedDefinitions.Payload("model", key)["gates"]![name] is JsonObject gate
            && !await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync((string)gate["permission"]!, invocation.Roles, ct)) return Refuse(gate["message"], invocation.Values);
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (p["mode"] is { } mode)
        {
            var (start, end) = ((string)p["start"]!, (string)p["end"]!);
            var moved = (string)mode! == "day"
                ? ModelViews.DayMove(ModelViews.Time(row[start]), ModelViews.Time(row[end]), ModelViews.Time(invocation.Values["date"])!.Value)
                : ModelViews.SpanMove(ModelViews.Time(invocation.Values["start"]), ModelViews.Time(invocation.Values["end"]));
            if (moved.Refusal is { } span) return ActionOutcome.Refused(span);
            (changes[start], changes[end]) = (moved.Start!.Value.ToString("s", CultureInfo.InvariantCulture), moved.End!.Value.ToString("s", CultureInfo.InvariantCulture));
        }
        if (await FlowUser.DeniedAsync(db, p["deny"], RecordPosting.Shown(row), invocation.Values, invocation.UserName, invocation.Roles, ct) is { } denied) return ActionOutcome.Refused(denied);
        foreach (var (value, slug) in p["map"] as JsonObject ?? []) changes[(string)slug!] = invocation.Values.GetValueOrDefault(value);
        if ((string?)p["version"] is { } held && model.Version is { } version && Word(invocation.Values.GetValueOrDefault(held)) is { } read
            && !string.Equals(read, Convert.ToHexString(version.GetValue(entity) as byte[] ?? []), StringComparison.OrdinalIgnoreCase)) return Refuse(p["stale"], invocation.Values);
        foreach (var (slug, value) in changes) model.Set(entity, slug, value);
        if (Checked(db, model, p, model.Row(entity), row) is { } refused)
        {
            db.Entry(entity).CurrentValues.SetValues(db.Entry(entity).OriginalValues);
            return refused;
        }
        await db.SaveChangesAsync(ct);
        var returned = Texts(model.Row(entity));
        if (RecordChanges.Has(p)) returned["changes"] = RecordChanges.Text(p, row, model.Row(entity));
        return ActionOutcome.Done(null, null, returned);
    }

    /// <summary>record.update-where: the rows the where keeps (with <c>first</c> only the first of them); <c>delete</c> removes them, else the engine's own <see cref="RecordUpdateWhereAction.Changes"/> runs on every one; gives the count.</summary>
    private static async Task<ActionOutcome> DeleteAsync(PEMSDbContext db, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var model = new Model(db, (string)p["recordType"]!);
        if (model.Rows(db).SingleOrDefault(e => Same(model.Row(e)["id"], invocation.Values.GetValueOrDefault("id"))) is not { } entity)
            return ActionOutcome.Refused(TranslatableText.Of(("en", "The record no longer exists."), ("fa", "رکورد دیگر وجود ندارد.")));
        if (await FlowUser.DeniedAsync(db, p["deny"], RecordPosting.Shown(model.Row(entity)), invocation.Values, invocation.UserName, invocation.Roles, ct) is { } denied) return ActionOutcome.Refused(denied);
        db.Remove(entity);
        await db.SaveChangesAsync(ct);
        return ActionOutcome.Done();
    }

    private static async Task<ActionOutcome> ChangeWhereAsync(PEMSDbContext db, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var model = new Model(db, (string)p["recordType"]!);
        var rows = model.Rows(db).Where(e => Fits(db, model.Row(e), (JsonObject)p["where"]!, name => invocation.Values.GetValueOrDefault(name))).ToList();
        if (p["first"] is JsonObject first)
        {
            var by = (string)first["order"]!;
            rows = (Flag(first["desc"]) ? rows.OrderByDescending(e => model.Row(e)[by]) : rows.OrderBy(e => model.Row(e)[by])).Take(1).ToList();
        }
        if (Flag(p["delete"])) db.RemoveRange(rows);
        else foreach (var entity in rows)
        {
            var (changes, problem) = RecordUpdateWhereAction.Changes(model.Kind, (JsonObject)p["set"]!, invocation.Values, model.Row(entity), invocation.UserName);
            if (changes is null) return ActionOutcome.Refused(problem!);
            foreach (var (slug, value) in changes) model.Set(entity, slug, value);
        }
        await db.SaveChangesAsync(ct);
        return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["count"] = rows.Count.ToString(CultureInfo.InvariantCulture) });
    }

    private static async Task<ActionOutcome> PostAsync(PEMSDbContext db, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var now = DateTime.Now;
        var employee = await db.Users.Where(u => u.UserName == invocation.UserName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct);
        var roots = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["record"] = new Dictionary<string, object?>(StringComparer.Ordinal),
            ["posted"] = invocation.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal),
            ["user"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = invocation.UserName, ["employee"] = employee },
        };
        object? Worked(JsonNode? expression, IReadOnlyDictionary<string, object?> over) => ExpressionCompiler.Compile((string)expression!, over.Keys.ToList()).Evaluate(new ExpressionContext(over, now));
        ActionOutcome Undo(TranslatableText why) { db.ChangeTracker.Clear(); return ActionOutcome.Refused(why); }

        if (RecordPosting.Refused(p["refuse"], roots, now) is { } head) return Undo(head);
        foreach (var leg in p["legs"]!.AsArray().OfType<JsonObject>())
        {
            var model = new Model(db, (string)leg["balance"]!);
            var key = ((JsonObject)leg["key"]!).ToDictionary(k => k.Key, k => Worked(k.Value, roots), StringComparer.Ordinal);
            var found = model.Rows(db).Where(e => model.Row(e) is var r && key.All(k => Same(r[k.Key], k.Value)) && (!Flag(leg["activeOnly"]) || r["is-active"] is true)).ToList();
            if (found.Count > 1) return Undo(RecordPosting.Ambiguous(model.Kind, found.Select(e => Convert.ToInt32(model.Row(e)["id"], CultureInfo.InvariantCulture))));
            var entity = found.SingleOrDefault();
            if (entity is null && Flag(leg["create"]))
            {
                entity = model.New();
                foreach (var (slug, value) in key) model.Set(entity, slug, value);
                db.Add(entity);
            }
            var before = entity is null ? new Dictionary<string, object?>(StringComparer.Ordinal) : model.Row(entity);
            var (changes, delta, problem) = RecordPosting.Change(leg, model.Kind, before, roots, invocation.UserName, now);
            Assert.True(changes is not null, $"'{problem}' of {model.Kind.Key} could not be worked out");
            var after = new Dictionary<string, object?>(before, StringComparer.Ordinal);
            foreach (var (slug, value) in changes!) after[slug] = value;
            var over = new Dictionary<string, object?>(roots, StringComparer.Ordinal) { ["balance"] = RecordPosting.Shown(before), ["after"] = RecordPosting.Shown(after), ["delta"] = delta };
            if (RecordPosting.Refused(leg["refuse"], over, now) is { } refused) return Undo(refused);
            if (entity is null) return Undo(RecordPosting.Message(leg["missing"], over));
            foreach (var (slug, value) in changes) model.Set(entity, slug, value);
            if ((string?)leg["stamp"] is { } stamp) model.Set(entity, stamp, now.ToString("s", CultureInfo.InvariantCulture));
            if (leg["ledger"] is not JsonObject ledger) continue;
            var book = new Model(db, (string)ledger["model"]!);
            var entry = book.New();
            foreach (var (slug, expression) in (JsonObject)ledger["values"]!) book.Set(entry, slug, Worked(expression, over));
            db.Add(entry);
        }
        await db.SaveChangesAsync(ct);
        return ActionOutcome.Done();
    }
}
