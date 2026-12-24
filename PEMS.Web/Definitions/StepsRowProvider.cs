using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): steps-row, a data source of ONE row that read steps work out (the values a form starts with, the head of a page), in the words of action.steps:
//   { "kind": "grid", "provider": "steps-row", "permission": "Module.Action",
//     "parameters": {
//       "steps": [ { "as": "a", "handler": "entity.read", "parameters": { "entity": "Example" } },
//                  { "as": "p", "handler": "entity.read", "parameters": { "entity": "Parent", "match": { "ParentId": "parentId" }, "optional": true }, "values": { "parentId": "step:a.ParentId" } },
//                  { "as": "v", "handler": "values.compute", "parameters": { "values": { "title": "values.code + ' - ' + values.parent" } }, "values": { "code": "step:a.Code", "parent": "step:p.Name" } } ],
//       "row": { "id": "field:id", "code": "step:a.Code", "title": "step:v.title", "mode": "literal:Fixed" } } }
// The values of the request (the grid filters: /d/key?f.id=5, or the args of a form's load) are what the steps see as posted values. Only steps that read are allowed (ReadHandlers): the
// source never writes, so it runs without a transaction. Each step keeps its own gate (the entity's or the model's read right, or the permission the step names), asked before the run; a
// step that refuses (no such row, a refuse rule of values.compute) gives no row, so a form answers "not found". The row has the named columns: a value of the request (field:), of a step
// (step:as.key) or a fixed text (literal:).

public sealed class StepsRowProvider(IServiceProvider services) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    public const string ProviderKey = "steps-row";
    public const int MaxColumns = 40;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:steps-row");
    /// <summary>The step handlers that only read: the only ones a data source may run.</summary>
    public static readonly IReadOnlySet<string> ReadHandlers = new HashSet<string>(StringComparer.Ordinal) { RecordReadAction.HandlerKey, EntityReadAction.HandlerKey, ValuesComputeStep.HandlerKey, RowsReadStep.HandlerKey, AiTextStep.HandlerKey };
    private static readonly AsyncLocal<int> Depth = new();   // rows.read may read another source, one that reads itself ends here
    private static readonly Regex ColumnName = new("^[a-z][A-Za-z0-9]{0,60}$", RegexOptions.Compiled);

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private StepsAction Steps() => new(services, services.GetService<IActionTransaction>()!);   // never used: the steps run with "transaction": false

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var p in parameters ?? []) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of steps-row."));
        var steps = parameters?["steps"] as JsonArray;
        errors.AddRange(Steps().ValidateParameters(new JsonObject { ["steps"] = steps?.DeepClone() }));
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < (steps?.Count ?? 0); i++)
        {
            if (steps![i] is not JsonObject step) continue;
            if (DataSourceDefinitionKind.Str(step["handler"]) is { } handler && !ReadHandlers.Contains(handler))
                errors.Add(new($"/steps/{i}/handler", "not-allowed", "Def_Err_Type", $"A step of steps-row only reads: {string.Join(", ", ReadHandlers.Order(StringComparer.Ordinal))}."));
            if (DataSourceDefinitionKind.Str(step["as"]) is { } alias) names.Add(alias);
        }
        if (parameters?["row"] is not JsonObject row || row.Count is 0 or > MaxColumns)
        {
            errors.Add(new("/row", "required", "Def_Err_Required", $"row is an object of 1 to {MaxColumns} columns, each with a source: field:name, step:name.key or literal:text."));
            return errors;
        }
        foreach (var (name, source) in row)
        {
            if (!ColumnName.IsMatch(name)) errors.Add(new($"/row/{name}", "invalid-name", "Def_Err_Key", "A column name starts with a small letter and has letters and digits only."));
            var text = DataSourceDefinitionKind.Str(source) ?? "";
            if (text.StartsWith("step:", StringComparison.Ordinal))
            {
                var dot = text.IndexOf('.');
                if (dot < 6 || dot == text.Length - 1 || !names.Contains(text[5..dot])) errors.Add(new($"/row/{name}", "unknown-step", "Def_Err_UnknownField", "A step source is step:name.key, the name of one of the steps."));
            }
            else if (!(text.StartsWith("field:", StringComparison.Ordinal) && text.Length > 6) && !text.StartsWith("literal:", StringComparison.Ordinal))
                errors.Add(new($"/row/{name}", "wrong-source", "Def_Err_Type", "A source is field:name, step:name.key or literal:text."));
        }
        return errors;
    }

    /// <summary>The request as the steps see it: the grid filters are the posted values (a later filter of one name wins).</summary>
    public static ActionInvocation Invocation(GridDataRequest request)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var filter in request.Grid.Filters) values[filter.Field] = filter.Value;
        var steps = JsonNode.Parse(request.Parameters.GetValueOrDefault("steps") ?? "[]") as JsonArray ?? [];
        return new ActionInvocation(values, request.Culture, request.Roles, request.UserName, new JsonObject { ["steps"] = steps, ["transaction"] = false });
    }

    /// <summary>The row from what the steps returned (<c>as.key</c>) and the request's values.</summary>
    public static Dictionary<string, object?> Row(JsonObject columns, IReadOnlyDictionary<string, string?> posted, IReadOnlyDictionary<string, string?> returned)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, source) in columns)
        {
            var text = DataSourceDefinitionKind.Str(source) ?? "";
            row[name] = text.StartsWith("literal:", StringComparison.Ordinal) ? text[8..]
                : text.StartsWith("step:", StringComparison.Ordinal) ? returned.GetValueOrDefault(text[5..])
                : text.StartsWith("field:", StringComparison.Ordinal) ? posted.GetValueOrDefault(text[6..]) : null;
        }
        return row;
    }

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        if (Depth.Value >= RowsPipelineProvider.MaxDepth) return false;
        Depth.Value++;
        try { return await Steps().MayAsync(Invocation(request), ct); }
        finally { Depth.Value--; }
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        if (JsonNode.Parse(request.Parameters.GetValueOrDefault("row") ?? "{}") is not JsonObject { Count: > 0 } columns) return ([], 0);
        var invocation = Invocation(request);
        var steps = Steps();
        if (!await steps.MayAsync(invocation, ct)) return ([], 0);
        ActionOutcome outcome;
        Depth.Value++;
        try { outcome = await steps.ExecuteAsync(invocation, ct); }
        finally { Depth.Value--; }
        if (!outcome.Ok) return ([], 0);
        return ([Row(columns, invocation.Values, outcome.Returned ?? new Dictionary<string, string?>())], 1);
    }
}
