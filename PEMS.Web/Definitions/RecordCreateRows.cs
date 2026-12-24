using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1090 (batch B5): record.create-rows, a step that writes one new record for every row of a grid data source, or for every line of a text an earlier step returned; each through the
// create pipeline (rules, unique, numbering, audit, stamps), all of them or none.
//   { "handler": "record.create-rows", "as": "made", "values": { "days": "literal:90", "actor": "context:userName" }, "parameters": {
//       "recordType": "shop.notice", "gate": "create",
//       "source": "late-orders", "args": { "days": "param:days" }, "maxRows": 500,        the rows (the args of rows-pipeline over the step's values), or
//       "lines": { "of": "text", "limit": 5 },                                             the lines of the step value text: row.text, row.index (from 1); blank lines are left out
//       "where": "row.count >= 3",                                                         keeps the rows it holds for
//       "values": { "order": "row.id", "note": "'Late: ' + row.title", "by": "values.actor" },   field to an expression over row and values
//       "start": { "workflow": "shop-notice", "objectType": "Notice" },                    each new record starts this workflow: the parameters of workflow.start without recordType (SCRUM-1350)
//       "empty": { fa, en } } }                                                            no row refuses with it (left out: no row is a success, count 0)
// It returns count. A field that is not named takes its default.
public sealed class RecordCreateRowsAction(IServiceScopeFactory scopes) : IActionHandler, IStepResultKeys, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "record.create-rows";
    public const string Start = "start";
    public const int DefaultRows = 500, MaxRows = 2000;
    public static readonly IReadOnlyCollection<string> Roots = ["row", "values"];
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:record.create-rows"), LineProperties = CatalogInputs.Of("action:record.create-rows.lines"),
        StartProperties = CatalogInputs.Of("action:record.create-rows.start");
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    private static readonly TranslatableText Denied = Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید.");

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => ["count"];

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null || !RecordSql.IsTypeKey(EntityJson.Str(parameters["recordType"]))) { errors.Add(new("/recordType", "required", "Def_Err_Required", "recordType is the key of a record type or model.")); if (parameters is null) return errors; }
        foreach (var name in Properties.Unknown(parameters)) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of record.create-rows."));
        RecordGates.CheckParameter(parameters, errors);
        if ((parameters["source"] is null) == (parameters["lines"] is null)) errors.Add(new("/source", "required", "Def_Err_Required", "The rows come from source or from lines, one of the two."));
        else if (parameters["source"] is not null) RowsReadStep.CheckSource(parameters, MaxRows, errors);
        else if (parameters["lines"] is not JsonObject lines || LineProperties.Unknown(lines).Any() || EntityJson.Str(lines["of"]) is not { Length: > 0 }
            || lines["limit"] is { } limit && !(limit is JsonValue lv && lv.TryGetValue<int>(out var most) && most is >= 1 and <= MaxRows))
            errors.Add(new("/lines", "wrong-type", "Def_Err_Type", "lines is { of, limit }: the step value whose lines are the rows, and the most lines taken."));
        void Expression(JsonNode? node, string at)
        {
            if (EntityJson.Str(node) is not { Length: > 0 and <= 4000 } source) errors.Add(new(at, "wrong-type", "Def_Err_Type", "An expression over row and values is expected."));
            else if (!ExpressionCompiler.TryCompile(source, out _, out var problem, Roots)) errors.Add(new(at, problem!.Code, "Def_Err_Expression", problem.Message));
        }
        if (parameters["where"] is { } where) Expression(where, "/where");
        if (parameters["values"] is not JsonObject { Count: > 0 } values) errors.Add(new("/values", "required", "Def_Err_Required", "values maps a field of the record to an expression over row and values."));
        else foreach (var (field, node) in values)
        {
            if (!RecordSql.IsName(field)) errors.Add(new("/values/" + field, "invalid-name", "Def_Err_Key", "values names fields of the record."));
            Expression(node, "/values/" + field);
        }
        if (parameters["empty"] is { } empty) DataSourceDefinitionKind.CheckLabel(empty, "/empty", errors);
        if (parameters[Start] is JsonObject start)
        {
            foreach (var name in StartProperties.Unknown(start)) errors.Add(new("/start/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a part of start."));
            errors.AddRange(new WorkflowStartAction(scopes).ValidateParameters(StartOf(parameters)).Select(e => e with { Pointer = "/" + Start + e.Pointer }));
        }
        else if (parameters[Start] is not null) errors.Add(new("/start", "wrong-type", "Def_Err_Type", "start is the workflow each new record starts: the parameters of workflow.start without recordType."));
        return errors;
    }

    /// <summary>The parameters of <c>workflow.start</c> for a record this step wrote: those of <c>start</c> with the record type of the step. Pure.</summary>
    public static JsonObject StartOf(JsonObject parameters)
    {
        var start = (JsonObject)parameters[Start]!.DeepClone();
        start["recordType"] = EntityJson.Str(parameters["recordType"]);
        return start;
    }

    /// <summary>The lines of a text as rows: <c>text</c> trimmed and <c>index</c> from 1; blank lines left out, at most <paramref name="limit"/>.</summary>
    public static List<Dictionary<string, object?>> Lines(string? text, int limit)
        => (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(limit)
            .Select((line, i) => new Dictionary<string, object?>(StringComparer.Ordinal) { ["text"] = line, ["index"] = i + 1 }).ToList();

    /// <summary>The rows that are written: the values of the record for each row <c>where</c> holds for, or the reason when an expression fails or a value does not fit its field. Pure.</summary>
    public static (List<Dictionary<string, object?>>? Records, TranslatableText? Problem) Records(RecordType type, JsonObject parameters, IEnumerable<IReadOnlyDictionary<string, object?>> rows,
        IReadOnlyDictionary<string, string?> values, string? userName, DateTime now)
    {
        var records = new List<Dictionary<string, object?>>();
        var given = values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var context = new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal) { ["row"] = row.ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal), ["values"] = given }, now);
            try
            {
                if (EntityJson.Str(parameters["where"]) is { } where && !ExpressionCompiler.Compile(where, Roots).EvaluateCondition(context)) continue;
                var record = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var (name, node) in (JsonObject)parameters["values"]!)
                {
                    if (type.Field(name) is not { Rollup: null } field) return (null, Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
                    var value = RecordValues.Convert(field, ExpressionCompiler.Compile(EntityJson.Str(node)!, Roots).Evaluate(context) is { } result ? EntityJson.Show(result) : null, userName);
                    if (value is EntityJson.NotConvertible) return (null, Msg($"The value of '{name}' does not fit its field.", $"مقدار «{name}» با فیلد خود جور نیست."));
                    record[name] = value;
                }
                records.Add(record);
            }
            catch (ExpressionException) { return (null, Msg("The value could not be worked out.", "مقدار محاسبه نشد.")); }
        }
        return (records, null);
    }

    private static async Task<RecordType?> TypeAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
        => await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(invocation.Parameters?["recordType"]), ct);

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        if (await TypeAsync(services, invocation, ct) is not { } type) return true;   // refused by the run as not set up
        if (!await RecordAccess.CanWriteAsync(services, type, type.CreatePermission, invocation.Roles, ct)) return false;
        if (EntityJson.Str(invocation.Parameters?["gate"]) is { } named && !RecordGates.Possible(await RecordRowAccess.BindAsync(services, type, invocation.Roles, ct), named)) return false;
        return EntityJson.Str(invocation.Parameters?["source"]) is not { } source
            || await services.GetRequiredService<DataSourceExecutor>().AccessAsync(source, invocation.Culture, invocation.Roles, invocation.UserName, "core", ct) == DataStatus.Ok;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var p = invocation.Parameters;
        if (p?["values"] is not JsonObject || await TypeAsync(services, invocation, ct) is not { } type) return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
        if (ModelSystemTables.Refuse(type) is { } kept) return kept;
        if (!await RecordAccess.CanWriteAsync(services, type, type.CreatePermission, invocation.Roles, ct)) return ActionOutcome.Refused(Denied);
        type = await RecordRowAccess.BindAsync(services, type, invocation.Roles, ct);

        IReadOnlyList<Dictionary<string, object?>> rows;
        if (p["lines"] is JsonObject lines) rows = Lines(invocation.Values.GetValueOrDefault(EntityJson.Str(lines["of"]) ?? ""), lines["limit"] is JsonValue lv && lv.TryGetValue<int>(out var most) ? most : DefaultRows);
        else
        {
            var read = await RowsReadStep.RowsAsync(services, invocation, DefaultRows, ct);
            if (read.Refused is { } refusedRead) return refusedRead;
            rows = read.Rows;
        }
        var (records, problem) = Records(type, p, rows, invocation.Values, invocation.UserName, DateTime.Now);
        if (records is null) return ActionOutcome.Refused(problem!);
        if (records.Count == 0 && p["empty"]?.Deserialize<TranslatableText>(PemsJson.Options) is { } empty) return ActionOutcome.Refused(empty);

        var db = services.GetRequiredService<PEMSDbContext>();
        var starts = p[Start] is JsonObject ? StartOf(p) : null;
        using var _ = ActionScope.Enter(services);   // SCRUM-1350: the start of a workflow works on the same connection and transaction as the new row
        var refused = await RecordTransaction.RunAsync<ActionOutcome?>(db, async () =>
        {
            foreach (var record in records)
            {
                if (await RecordGates.RefusalAsync(services, db, type, p, record, invocation, ct) is { } gated) return gated;
                if (await RecordWrites.CreateAsync(services, db, type, record, invocation.UserName, invocation.Roles, null, ct) is { } stopped) return stopped;
                if (starts is null) continue;
                var started = await new WorkflowStartAction(scopes).ExecuteAsync(invocation with
                {
                    Parameters = starts, Values = new Dictionary<string, string?>(StringComparer.Ordinal) { ["recordId"] = Convert.ToString(record["id"], CultureInfo.InvariantCulture) },
                }, ct);
                if (!started.Ok) return started;
            }
            return null;
        }, stopped => stopped is null, ct);
        return refused ?? ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal) { ["count"] = records.Count.ToString(CultureInfo.InvariantCulture) });
    }
}
