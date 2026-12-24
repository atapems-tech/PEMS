using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1066: the action handler <c>record.merge</c>: brings the rows of a model in line with a row set (<see cref="RecordSets"/>), in one transaction under one application lock.
/// <code>
/// { "recordType": "shop.reorder",                       the model that is written
///   "sets": { ... }, "rows": "result",                  the row sets, and the one whose rows are merged (read inside the lock)
///   "lock": "'reorder'",                                the name of the lock, an expression over posted and user
///   "refuse": [ { "when": "sets.result.size == 0", "message": {...} } ],
///   "match": { "item": "itemId" },                      a field of the model to a column of the rows: the stored row a row belongs to (left out: every row is a new one)
///   "current": { "state": { "in": [ "open" ] } },       which stored rows take part
///   "cases": [ { "when": "isEmpty(current)", "write": "create", "count": "created", "note": "...", "set": { "quantity": "row.quantity" }, "step": "close",
///                "children": [ { "model": "shop.reorder-line", "link": "reorder", "from": "parts", "match": { "itemId": "row.itemId" }, "values": { "quantity": "child.quantity" } } ] } ],
///   "missing": [ ... ],                                 the cases for a stored row that no row of the set names (row is empty)
///   "log": { "model": "shop.run", "key": { "request-key": "posted.requestKey" }, "start": {...}, "done": {...}, "failed": {...}, "replayed": "log.status == 'Completed'", "refused": {...} },
///   "returns": { "left": "sets.open.size" } }
/// </code>
/// The first case that holds is taken; a row no case takes is left. <c>write</c> is create, update or none; <c>step</c> takes a transition of the model's flow as the system after the write. A child
/// row is written per matching row of <c>from</c> (one row without it). The log row is committed before the merge, so a failed run leaves its trace; a second call with its key answers with the first.
/// Expressions read row, current, posted, user, sets, counts, notes, run, and in a child saved and child. Every write goes through the model's own write steps.
/// </summary>
public sealed class RecordMergeAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "record.merge";
    private const int MaxCases = 20;
    private const int MaxNotes = 50;
    private const int Attempts = 3;
    private const int LockTimeoutMs = 30_000;
    private static readonly string[] Writes = ["create", "update", "none"];
    private static readonly string[] HeadRoots = ["posted", "user", "sets"];
    private static readonly string[] CaseRoots = ["row", "current", "posted", "user", "sets", "counts", "notes", "run"];
    private static readonly string[] ChildRoots = [.. CaseRoots, "saved", "child"];
    private static readonly string[] EndRoots = ["posted", "user", "sets", "counts", "notes", "run", "saved"];

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>The text a log row keeps: every language of it ("fa / en"), because whoever reads the row later may use another language than whoever ran it.</summary>
    public static string? EveryLanguage(TranslatableText? text) => text is null || text.IsEmpty ? null : string.Join(" / ", text.Texts.OrderByDescending(t => t.Key, StringComparer.Ordinal).Select(t => t.Value).Distinct());

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    private static ActionOutcome NotSetUp() => ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));

    // ---- the check of the definition

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) { errors.Add(new("", "required", "Def_Err_Required", "record.merge needs parameters.")); return errors; }
        foreach (var key in CatalogInputs.Of("action:record.merge").Unknown(parameters)) errors.Add(new("/" + key, "unknown-property", "Def_Err_UnknownProperty", $"'{key}' is not a parameter of record.merge."));
        if (!RecordSql.IsTypeKey(EntityJson.Str(parameters["recordType"]))) errors.Add(new("/recordType", "required", "Def_Err_Required", "recordType is the model that is written."));
        var known = RecordSets.Check(parameters["sets"], "/sets", errors);
        if (!known.Contains(EntityJson.Str(parameters["rows"]) ?? "")) errors.Add(new("/rows", "required", "Def_Err_Required", "rows names the row set that is merged."));
        RecordSets.CheckExpression(parameters["lock"], "/lock", ["posted", "user"], errors);
        if (parameters["match"] is { } match && (match is not JsonObject m || m.Count == 0 || m.Any(p => !RecordSql.IsName(p.Key) || !RecordSets.IsColumn(EntityJson.Str(p.Value)))))
            errors.Add(new("/match", "wrong-type", "Def_Err_Type", "match is an object: a field of the model to a column of the rows."));
        if (parameters["current"] is { } current && !RecordFilter.IsWhere(current)) errors.Add(new("/current", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
        if (parameters["refuse"] is { } refuse)
        {
            if (refuse is not JsonArray rules) errors.Add(new("/refuse", "wrong-type", "Def_Err_Type", "refuse is a list of { when, message }."));
            else for (var i = 0; i < rules.Count; i++) CheckRefusal(rules[i], $"/refuse/{i}", HeadRoots, errors);
        }
        CheckCases(parameters["cases"], "/cases", known, errors, required: true);
        CheckCases(parameters["missing"], "/missing", known, errors, required: false);
        if (parameters["missing"] is not null && parameters["match"] is null) errors.Add(new("/missing", "required", "Def_Err_Required", "missing needs match."));
        if (parameters["log"] is { } log) CheckLog(log, errors);
        RecordSets.CheckColumns(parameters["returns"], "/returns", EndRoots, errors);
        return errors;
    }

    private static void CheckRefusal(JsonNode? node, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject rule || rule["message"] is not { } message) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A refusal is { when, message }.")); return; }
        RecordSets.CheckExpression(rule["when"], at + "/when", roots, errors);
        DataSourceDefinitionKind.CheckLabel(message, at + "/message", errors);
    }

    private static void CheckCases(JsonNode? node, string at, IReadOnlyList<string> known, List<DefinitionFieldError> errors, bool required)
    {
        if (node is null && !required) return;
        if (node is not JsonArray { Count: > 0 and <= MaxCases } cases) { errors.Add(new(at, "required", "Def_Err_Required", $"A list of 1 to {MaxCases} cases.")); return; }
        for (var i = 0; i < cases.Count; i++)
        {
            var c = $"{at}/{i}";
            if (cases[i] is not JsonObject one) { errors.Add(new(c, "wrong-type", "Def_Err_Type", "A case is an object.")); continue; }
            foreach (var key in CatalogInputs.Of("merge.case").Unknown(one)) errors.Add(new($"{c}/{key}", "unknown-property", "Def_Err_UnknownProperty", $"'{key}' is not a property of a case."));
            if (one["when"] is { } when) RecordSets.CheckExpression(when, c + "/when", CaseRoots, errors);
            if (one["note"] is { } note) RecordSets.CheckExpression(note, c + "/note", CaseRoots, errors);
            if (one["write"] is { } write && !Writes.Contains(EntityJson.Str(write))) errors.Add(new(c + "/write", "wrong-type", "Def_Err_Type", "write is create, update or none."));
            if (one["count"] is { } && Counts(one) is not { Count: > 0 } ) errors.Add(new(c + "/count", "wrong-type", "Def_Err_Type", "count is the name of a counter, or a list of them."));
            if (one["step"] is { } step && !RecordSql.IsName(EntityJson.Str(step))) errors.Add(new(c + "/step", "invalid-name", "Def_Err_Key", "step is a transition of the model's flow."));
            RecordSets.CheckColumns(one["set"], c + "/set", CaseRoots, errors);
            if (one["children"] is not { } childNode) continue;
            if (childNode is not JsonArray children) { errors.Add(new(c + "/children", "wrong-type", "Def_Err_Type", "children is a list.")); continue; }
            for (var j = 0; j < children.Count; j++)
            {
                var h = $"{c}/children/{j}";
                if (children[j] is not JsonObject child || CatalogInputs.Of("merge.child").Unknown(child).Any() || !RecordSql.IsTypeKey(EntityJson.Str(child["model"])) || !RecordSql.IsName(EntityJson.Str(child["link"]))
                    || child["from"] is { } from && !known.Contains(EntityJson.Str(from) ?? ""))
                { errors.Add(new(h, "wrong-type", "Def_Err_Type", "A child is { model, link, from, match, values }.")); continue; }
                RecordSets.CheckColumns(child["match"], h + "/match", CaseRoots, errors);
                RecordSets.CheckColumns(child["values"], h + "/values", ChildRoots, errors);
            }
        }
    }

    private static void CheckLog(JsonNode node, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject log || CatalogInputs.Of("merge.log").Unknown(log).Any() || !RecordSql.IsTypeKey(EntityJson.Str(log["model"]))) { errors.Add(new("/log", "wrong-type", "Def_Err_Type", "log is { model, key, start, done, failed, replayed, refused }.")); return; }
        if (log["key"] is not JsonObject { Count: 1 }) errors.Add(new("/log/key", "required", "Def_Err_Required", "key is the one field that holds the key of the request, to an expression."));
        RecordSets.CheckColumns(log["key"], "/log/key", ["posted", "user"], errors);
        RecordSets.CheckColumns(log["start"], "/log/start", ["posted", "user"], errors);
        RecordSets.CheckColumns(log["done"], "/log/done", EndRoots, errors);
        RecordSets.CheckColumns(log["failed"], "/log/failed", ["posted", "user", "run", "error"], errors);
        if (log["replayed"] is { } replayed) RecordSets.CheckExpression(replayed, "/log/replayed", ["log"], errors);
        foreach (var name in new[] { "refused", "conflict" }) if (log[name] is { } text) DataSourceDefinitionKind.CheckLabel(text, "/log/" + name, errors);
    }

    private static IReadOnlyList<string> Counts(JsonObject one) => EntityJson.Str(one["count"]) is { Length: > 0 } name ? [name] : EntityJson.Names(one["count"]);

    // ---- the run

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (EntityJson.Str(invocation.Parameters?["recordType"]) is not { } key) return true;
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct);
        return type is not null && await RecordAccess.CanReadAsync(scope.ServiceProvider, type, invocation.Roles, ct);
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        if (invocation.Parameters is not { } spec || await registry.GetAsync(EntityJson.Str(spec["recordType"]), ct) is not { IsModel: true } type) return NotSetUp();
        if (!await RecordAccess.CanReadAsync(services, type, invocation.Roles, ct)) return ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."));
        var db = services.GetRequiredService<PEMSDbContext>();
        var user = await FlowUser.ForAsync(db, invocation.UserName, invocation.Roles, RecordSets.Texts(spec), ct);
        var posted = invocation.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal);
        var head = new Dictionary<string, object?>(StringComparer.Ordinal) { ["posted"] = posted, ["user"] = user.Root() };
        var permissions = await RecordSets.PermissionsAsync(services, spec, invocation.Roles, ct);
        var run = new Run(services, db, type, spec, invocation, head, permissions, ct);

        if (spec["log"] is not JsonObject log) return await run.MergeAsync(null);
        if (await registry.GetAsync(EntityJson.Str(log["model"]), ct) is not { IsModel: true } logType) return NotSetUp();
        return await run.LoggedAsync(log, logType, Attempts);
    }

    private sealed class Run(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject spec, ActionInvocation invocation, Dictionary<string, object?> head, IReadOnlyCollection<string> permissions, CancellationToken ct)
    {
        private readonly RecordRows _reader = new(services);
        private readonly Dictionary<string, object?> _counts = new(StringComparer.Ordinal);
        private readonly List<string> _notes = [];
        private DateTime _now = DateTime.Now;

        private ExpressionContext Context(IReadOnlyDictionary<string, object?> roots) => new(roots, _now) { Permissions = permissions };
        private object? Evaluate(JsonNode? expression, IReadOnlyCollection<string> allowed, ExpressionContext context) => RecordSets.Value(ExpressionCompiler.Compile(EntityJson.Str(expression)!, allowed.ToList()).Evaluate(context));

        /// <summary>The fields of <paramref name="target"/> worked out from <paramref name="values"/>; the refusal when one is unknown or does not fit.</summary>
        private ActionOutcome? Fill(JsonNode? values, RecordType target, IReadOnlyDictionary<string, object?> roots, Dictionary<string, object?> into, bool cut = true)
        {
            if (values is not JsonObject map || map.Count == 0) return null;
            var context = Context(roots);
            var allowed = roots.Keys.ToList();
            foreach (var (slug, expression) in map)
            {
                if (target.Field(slug) is not { } field) return NotSetUp();
                object? result;
                try { result = Evaluate(expression, allowed, context); }
                catch (ExpressionException) { return ActionOutcome.Refused(Msg($"The value of '{slug}' could not be worked out.", $"مقدار «{slug}» قابل محاسبه نبود.")); }
                var text = result is System.Collections.IEnumerable and not string ? RecordSets.TextOf(result) : RecordPosting.Text(result);
                if (cut && field.Type == "text" && text is not null && field.MaxLength is { } max && text.Length > max) text = text[..max];
                var value = RecordValues.Convert(field, text, invocation.UserName);
                if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(Msg($"The value of '{slug}' does not fit its field.", $"مقدار «{slug}» با فیلد خود جور نیست."));
                into[slug] = value;
            }
            return null;
        }

        // ---- the log row

        public async Task<ActionOutcome> LoggedAsync(JsonObject log, RecordType logType, int attempts)
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (Fill(log["key"], logType, head, row, cut: false) is { } keyRefused) return keyRefused;
            var (keyField, key) = row.First();
            if (key is null) { key = Guid.NewGuid().ToString("N"); row[keyField] = key; }
            if (await FirstAsync(log, logType, keyField, key) is { } first) return first;
            if (Fill(log["start"], logType, head, row) is { } startRefused) return startRefused;
            try { if (await RecordWrites.CreateAsync(services, db, logType, row, invocation.UserName, invocation.Roles, null, ct) is { } uncreated) return uncreated; }
            catch (SqlException e) when (e.Number is 2601 or 2627) { return await FirstAsync(log, logType, keyField, key) ?? NotSetUp(); }   // the same request at the same moment
            if (RecordLookups.Id(row.GetValueOrDefault("id")) is not { } id) return NotSetUp();
            var started = new Dictionary<string, object?>(RecordPosting.Shown(row), StringComparer.Ordinal) { ["id"] = id };

            var ambient = db.Database.CurrentTransaction is not null;   // a step of action.steps: the caller's transaction decides, nothing is repeated here
            ActionOutcome? outcome = null;
            for (var attempt = 1; outcome is null; attempt++)
            {
                try { outcome = await MergeAsync(new LogRow(log, logType, id, started)); }
                catch (SqlException e) when (!ambient && e.Number is 1205 or 2601 or 2627)
                {
                    db.ChangeTracker.Clear();
                    if (attempt >= attempts) outcome = ActionOutcome.Refused(log["conflict"] is { } text ? RecordPosting.Message(text, head) : Msg("Other changes were made at the same time; nothing was changed.", "تغییر هم‌زمان رخ داد؛ چیزی تغییر نکرد."));
                }
            }
            if (outcome.Ok || ambient) return outcome;
            var error = EveryLanguage(outcome.FormError ?? outcome.FieldErrors?.Values.FirstOrDefault() ?? outcome.Message);
            var roots = new Dictionary<string, object?>(head, StringComparer.Ordinal) { ["run"] = started, ["error"] = error };
            await WriteLogAsync(logType, id, log["failed"], roots);
            return outcome;
        }

        private async Task<ActionOutcome?> FirstAsync(JsonObject log, RecordType logType, string keyField, object key)
        {
            var rows = await _reader.RowsAsync(logType.Key, logType.Fields.Select(f => f.Name).ToList(), new JsonObject { [keyField] = JsonValue.Create(RecordSets.TextOf(key)) }, null, 1, null, ct);
            if (rows.Count == 0) return null;
            var roots = new Dictionary<string, object?>(StringComparer.Ordinal) { ["log"] = RecordPosting.Shown(rows[0]) };
            var replayed = EntityJson.Str(log["replayed"]) is not { } when || ExpressionCompiler.Compile(when, ["log"]).EvaluateCondition(Context(roots));
            return replayed ? ActionOutcome.Done() : ActionOutcome.Refused(log["refused"] is { } text ? RecordPosting.Message(text, roots) : Msg("The earlier request with this key did not finish.", "درخواست قبلی با همین کلید کامل نشده است."));
        }

        private async Task<ActionOutcome?> WriteLogAsync(RecordType logType, int id, JsonNode? values, IReadOnlyDictionary<string, object?> roots)
        {
            var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (Fill(values, logType, roots, changes) is { } refused) return refused;
            if (changes.Count == 0 || await RecordFields.RowAsync(db, logType, id, ct) is not { } current) return null;
            return await RecordWrites.UpdateAsync(services, db, logType, id, current, changes, invocation.UserName, ct);
        }

        // ---- the merge

        public sealed record LogRow(JsonObject Spec, RecordType Type, int Id, Dictionary<string, object?> Shown);

        public Task<ActionOutcome> MergeAsync(LogRow? log) => RecordTransaction.RunAsync(db, async () =>
        {
            _counts.Clear();
            _notes.Clear();
            _now = DateTime.Now;
            foreach (var name in new[] { "cases", "missing" }.SelectMany(n => spec[n] as JsonArray ?? []).OfType<JsonObject>().SelectMany(Counts)) _counts[name] = 0m;
            var resource = RecordSets.TextOf(Evaluate(spec["lock"], ["posted", "user"], Context(head)));
            var granted = await RecordDb.ScalarAsync(db, "DECLARE @r int; EXEC @r = sp_getapplock @Resource = @p0, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = @p1; SELECT @r;",
                [resource.Length > 255 ? resource[..255] : resource, LockTimeoutMs], ct);
            if (granted is not int and not long || Convert.ToInt32(granted, CultureInfo.InvariantCulture) < 0) return ActionOutcome.Refused(Msg("Another user is doing the same; try again shortly.", "کاربر دیگری در حال انجام همین کار است؛ چند لحظه بعد دوباره تلاش کنید."));

            var sets = new RecordSets(services, db, (IReadOnlyDictionary<string, object?>)head["posted"]!, (IReadOnlyDictionary<string, object?>)head["user"]!, _now, permissions);
            await sets.RunAsync((JsonObject)spec["sets"]!, ct);
            var roots = new Dictionary<string, object?>(head, StringComparer.Ordinal) { ["sets"] = sets.Root() };
            foreach (var rule in (spec["refuse"] as JsonArray ?? []).OfType<JsonObject>())
                if (ExpressionCompiler.Compile(EntityJson.Str(rule["when"])!, HeadRoots).EvaluateCondition(Context(roots))) return ActionOutcome.Refused(RecordPosting.Message(rule["message"], roots));

            roots["run"] = log?.Shown;
            Dictionary<string, object?>? saved = null;
            var stored = await StoredAsync();
            var match = (spec["match"] as JsonObject)?.Select(m => EntityJson.Str(m.Value)!).ToList();
            foreach (var row in sets[EntityJson.Str(spec["rows"])!])
            {
                Dictionary<string, object?>? current = null;
                if (match is not null && RecordSets.Key(match.Select(m => row.GetValueOrDefault(m))) is { } key) stored.Remove(key, out current);
                var (refused, written) = await CaseAsync(spec["cases"], row, current, roots, sets);
                if (refused is not null) return refused;
                saved = written ?? saved;
            }
            if (spec["missing"] is { } missing)
                foreach (var current in stored.Values)
                    if (await CaseAsync(missing, null, current, roots, sets) is { Refused: { } refused }) return refused;

            var end = new Dictionary<string, object?>(roots, StringComparer.Ordinal) { ["counts"] = _counts, ["notes"] = string.Join(" ; ", _notes), ["saved"] = saved is null ? null : RecordPosting.Shown(saved) };
            if (log is not null && await WriteLogAsync(log.Type, log.Id, log.Spec["done"], end) is { } unlogged) return unlogged;
            var returned = new Dictionary<string, string?>(StringComparer.Ordinal);
            if (saved is not null) returned["id"] = RecordSets.TextOf(saved.GetValueOrDefault("id"));
            foreach (var (name, expression) in spec["returns"] as JsonObject ?? []) returned[name] = RecordSets.TextOf(Evaluate(expression, EndRoots, Context(end)));
            return ActionOutcome.Done(null, null, returned);
        }, ct);

        /// <summary>The stored rows that take part, by the values of their match fields, oldest first.</summary>
        private async Task<Dictionary<string, Dictionary<string, object?>>> StoredAsync()
        {
            var result = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
            if (spec["match"] is not JsonObject match) return result;
            var fields = type.Fields.Select(f => f.Name).ToList();
            for (var last = 0; ;)
            {
                var where = (spec["current"] as JsonObject)?.DeepClone() as JsonObject ?? [];
                where["id"] = new JsonObject { ["gt"] = last };
                var page = await _reader.RowsAsync(type.Key, fields, where, null, 5000, null, ct);
                foreach (var row in page)
                    if (RecordSets.Key(match.Select(m => RecordValues.Shown(row.GetValueOrDefault(m.Key)))) is { } key) result.TryAdd(key, new Dictionary<string, object?>(row, StringComparer.Ordinal));
                if (page.Count < 5000) return result;
                last = RecordLookups.Id(page[^1]["id"]) ?? throw new InvalidOperationException($"A row of {type.Key} has no id.");
            }
        }

        private async Task<(ActionOutcome? Refused, Dictionary<string, object?>? Saved)> CaseAsync(JsonNode? cases, Dictionary<string, object?>? row, Dictionary<string, object?>? current, Dictionary<string, object?> head, RecordSets sets)
        {
            var roots = new Dictionary<string, object?>(head, StringComparer.Ordinal)
            {
                ["row"] = row, ["current"] = current is null ? null : RecordPosting.Shown(current), ["counts"] = _counts, ["notes"] = "",
            };
            var context = Context(roots);
            if ((cases as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(c => EntityJson.Str(c["when"]) is not { } when || ExpressionCompiler.Compile(when, CaseRoots).EvaluateCondition(context)) is not { } one) return (null, null);
            foreach (var name in Counts(one)) _counts[name] = (decimal)_counts[name]! + 1m;
            if (one["note"] is { } note && _notes.Count < MaxNotes && RecordSets.TextOf(Evaluate(note, CaseRoots, context)) is { Length: > 0 } text) _notes.Add(text);

            var saved = current is null ? null : new Dictionary<string, object?>(current, StringComparer.Ordinal);
            var write = EntityJson.Str(one["write"]) ?? "none";
            if (write != "none")
            {
                var values = new Dictionary<string, object?>(StringComparer.Ordinal);
                if (Fill(one["set"], type, roots, values) is { } unfit) return (unfit, null);
                if (write == "create")
                {
                    if (await RecordWrites.CreateAsync(services, db, type, values, invocation.UserName, invocation.Roles, null, ct) is { } uncreated) return (uncreated, null);
                    saved = values;
                }
                else
                {
                    if (current is null || RecordLookups.Id(current.GetValueOrDefault("id")) is not { } id) return (NotSetUp(), null);
                    foreach (var (name, value) in values) saved![name] = value;
                    var changes = values.Where(v => !RecordWriteAction.Same(v.Value, current.GetValueOrDefault(v.Key))).ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
                    if (changes.Count > 0 && await RecordWrites.UpdateAsync(services, db, type, id, current, changes, invocation.UserName, ct) is { } unwritten) return (unwritten, null);
                }
            }
            if (EntityJson.Str(one["step"]) is { } step)
            {
                if (RecordLookups.Id(saved?.GetValueOrDefault("id")) is not { } id) return (NotSetUp(), null);
                var moved = await ModelFlows.TakeAsSystemAsync(services, type, id, step, ct);
                if (!moved.Ok) return (moved, null);
            }
            foreach (var child in (one["children"] as JsonArray ?? []).OfType<JsonObject>())
                if (await ChildAsync(child, roots, saved, sets) is { } refused) return (refused, null);
            return (null, saved);
        }

        private async Task<ActionOutcome?> ChildAsync(JsonObject child, Dictionary<string, object?> roots, Dictionary<string, object?>? saved, RecordSets sets)
        {
            if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(child["model"]), ct) is not { IsModel: true } target || saved?.GetValueOrDefault("id") is not { } parent) return NotSetUp();
            IEnumerable<Dictionary<string, object?>?> rows = [null];
            if (EntityJson.Str(child["from"]) is { } from)
            {
                var on = (child["match"] as JsonObject ?? []).Select(m => (Column: m.Key, Value: RecordSets.TextOf(Evaluate(m.Value, CaseRoots, Context(roots))))).ToList();
                rows = sets[from].Where(r => on.All(o => RecordSets.TextOf(r.GetValueOrDefault(o.Column)) == o.Value)).ToList();
            }
            foreach (var row in rows)
            {
                var values = new Dictionary<string, object?>(StringComparer.Ordinal) { [EntityJson.Str(child["link"])!] = RecordLookups.Id(parent) };
                var at = new Dictionary<string, object?>(roots, StringComparer.Ordinal) { ["saved"] = RecordPosting.Shown(saved), ["child"] = row };
                if (Fill(child["values"], target, at, values) is { } unfit) return unfit;
                if (await RecordWrites.CreateAsync(services, db, target, values, invocation.UserName, invocation.Roles, null, ct) is { } uncreated) return uncreated;
            }
            return null;
        }
    }
}
