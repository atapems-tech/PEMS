using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): values.compute (a step): works out named values by expressions, so a later step reads step:{as}.{name} (a date a number of days after a posted date, a text
// built from the row an earlier record.read loaded, a choice between two texts). It reads and writes nothing.
//   { "as": "v", "handler": "values.compute",
//     "values": { "interval": "step:parent.interval-days", "actor": "context:employeeId" },
//     "parameters": {
//       "refuse": [ { "when": "isEmpty(values.actor)", "message": { "fa": "...", "en": "..." } } ],
//       "values": { "due": "isEmpty(values.interval) ? '' : addDays(values.date, number(values.interval))", "title": "'Check - ' + values.tag" } } }
// The one root is values: the posted values and the step's own values (so the result of an earlier step is read through the step's values). refuse (at most 8) is asked first: the first
// rule that holds refuses the action with its message ({name} in the message shows a value of the step). A value that cannot be worked out refuses the action (never a silent empty value). Every result is returned as text (a date as ISO
// text, a number without grouping, an empty result as an empty text). The step has no right of its own: the rights are those of the write steps of the action.

public sealed class ValuesComputeStep : IActionHandler, IStepResultKeys
{
    public const string HandlerKey = "values.compute";
    public const int MaxValues = 20, MaxRefusals = 8, MaxExpression = 2000;
    public static readonly IReadOnlyCollection<string> Roots = ["values"];
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:values.compute");

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static JsonObject Values(JsonObject? parameters) => parameters?["values"] as JsonObject ?? [];

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => Values(parameters).Select(v => v.Key).ToList();

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var p in parameters ?? [])
            if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of values.compute."));
        if (parameters?["values"] is not JsonObject { Count: > 0 } values || values.Count > MaxValues)
            errors.Add(new("/values", "required", "Def_Err_Required", $"values is an object of 1 to {MaxValues} names, each with an expression over values."));
        else
            foreach (var (name, node) in values)
            {
                if (!RecordSql.IsName(name)) errors.Add(new($"/values/{name}", "invalid-name", "Def_Err_Key", "A value has a name of letters and digits."));
                Expression(node, $"/values/{name}", errors);
            }
        if (parameters?["refuse"] is { } refuseNode)
        {
            if (refuseNode is not JsonArray { Count: > 0 } refuse || refuse.Count > MaxRefusals || refuse.Any(r => r is not JsonObject))
                errors.Add(new("/refuse", "wrong-type", "Def_Err_Type", $"refuse is a list of 1 to {MaxRefusals} objects with when and message."));
            else
                for (var i = 0; i < refuse.Count; i++)
                {
                    var rule = (JsonObject)refuse[i]!;
                    Expression(rule["when"], $"/refuse/{i}/when", errors);
                    if (rule["message"] is null) errors.Add(new($"/refuse/{i}/message", "required", "Def_Err_Required", "A refusal has a message."));
                    else DataSourceDefinitionKind.CheckLabel(rule["message"], $"/refuse/{i}/message", errors);
                }
        }
        return errors;
    }

    private static void Expression(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (EntityJson.Str(node) is not { Length: > 0 and <= MaxExpression } source) errors.Add(new(at, "wrong-type", "Def_Err_Type", "An expression over values is expected."));
        else if (!ExpressionCompiler.TryCompile(source, out _, out var problem, Roots)) errors.Add(new(at, problem!.Code, "Def_Err_Expression", problem.Message));
    }

    public Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var notWorkedOut = ActionOutcome.Refused(TranslatableText.Of(("en", "The value could not be worked out."), ("fa", "مقدار محاسبه نشد.")));
        var context = new ExpressionContext(new Dictionary<string, object?>
            { ["values"] = invocation.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal) }, DateTime.Now);
        try
        {
            foreach (var rule in (invocation.Parameters?["refuse"] as JsonArray ?? []).OfType<JsonObject>())
                if (ExpressionCompiler.Compile(EntityJson.Str(rule["when"]) ?? "", Roots).EvaluateCondition(context))
                    // SCRUM-1250 (ERP round 1): the message may show a value of the step: {name} (a name of small letters and digits), as the refusal of a save rule shows a field (RecordWrites.Fill)
                    return Task.FromResult(ActionOutcome.Refused(RecordWrites.Fill(rule["message"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? TranslatableText.Of(("en", "You may not do this."), ("fa", "اجازه‌ی انجام این کار را ندارید.")),
                        invocation.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal))));

            var returned = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var (name, node) in Values(invocation.Parameters))
            {
                var result = ExpressionCompiler.Compile(EntityJson.Str(node) ?? "", Roots).Evaluate(context);
                if (result is System.Collections.IEnumerable and not string) return Task.FromResult(notWorkedOut);
                returned[name] = EntityJson.Show(result);
            }
            return Task.FromResult(ActionOutcome.Done(null, null, returned));
        }
        catch (ExpressionException) { return Task.FromResult(notWorkedOut); }
    }
}
