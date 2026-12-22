using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2f): the "takes" input of record.create and record.update: a posted value that only some users may send.
//   "takes": { "letterNumber": { "when": "values.useManualNumber == 'true'", "permission": "Correspondence.ManualNumber" } }
// The entry names a posted value (the form field, as map does). It is taken only when its permission is held by the user and its when (over values and user, as deny) holds; otherwise the value is
// left out of the posted ones, as if the form had not sent it, so the write goes on without it (a numbered field the form left empty is numbered by the engine, a default applies). Nothing is
// refused: the user who may not choose the value simply gets what the system gives. Without the input every posted value is taken, as before.

public static class RecordTakes
{
    public const string Parameter = "takes";
    public const int MaxEntries = 10;
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal) { "when", "permission" };

    public static void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?[Parameter] is not { } node) return;
        if (node is not JsonObject entries || entries.Count is 0 or > MaxEntries)
        {
            errors.Add(new("/" + Parameter, "wrong-type", "Def_Err_Type", $"takes is an object of 1 to {MaxEntries} entries: posted name to {{ when, permission }}."));
            return;
        }
        foreach (var (name, value) in entries)
        {
            var at = $"/{Parameter}/{name}";
            if (!RecordSql.IsName(name) || value is not JsonObject o || o.Any(p => !Properties.Contains(p.Key)) || o.Count == 0)
            {
                errors.Add(new(at, "wrong-type", "Def_Err_Type", "A takes entry is { when, permission } for a posted name; it names at least one of them."));
                continue;
            }
            if (o["permission"] is { } permission && !(EntityJson.Str(permission) is { } text && PermissionName.IsMatch(text)))
                errors.Add(new(at + "/permission", "invalid-name", "Def_Err_Key", "permission is Module.Action."));
            if (o["when"] is { } when && (EntityJson.Str(when) is not { Length: > 0 } expression || !ExpressionCompiler.TryCompile(expression, out _, out var ex, EntityJson.RuleRoots)))
                errors.Add(new(at + "/when", "invalid-expression", "Def_Err_Expression", "when is an expression over values and user."));
        }
    }

    private static readonly System.Text.RegularExpressions.Regex PermissionName = new("^[A-Z][A-Za-z0-9]*\\.[A-Za-z][A-Za-z0-9]*$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The invocation without the posted values the user may not send (see above); the same one when the action has no <c>takes</c>.</summary>
    public static async Task<ActionInvocation> ApplyAsync(IServiceProvider services, JsonObject p, ActionInvocation invocation)
    {
        if (p[Parameter] is not JsonObject entries) return invocation;
        var values = new Dictionary<string, string?>(invocation.Values, StringComparer.Ordinal);
        foreach (var (name, node) in entries)
        {
            if (node is not JsonObject o || !values.ContainsKey(name)) continue;
            var holds = EntityJson.Str(o["when"]) is not { } when || ExpressionCompiler.Compile(when, EntityJson.RuleRoots).EvaluateCondition(EntityJson.RuleContext(null, invocation.Values, invocation.UserName, invocation.Roles));
            if (holds && EntityJson.Str(o["permission"]) is { } permission)
            {
                var parts = permission.Split('.');
                holds = await services.GetRequiredService<IPermissionService>().HasPermissionAsync(invocation.Roles, parts[0], parts[1]);
            }
            if (!holds) values.Remove(name);
        }
        return invocation with { Values = values };
    }
}
