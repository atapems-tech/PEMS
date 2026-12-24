using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1350 (ERP round 1): two optional inputs of record.update-where, for a change that needs a row of another list for each matched row (link each line to the registered item its
// code names) and may refuse by what it found.
//   "find":   { "source": "items-by-code", "params": { "code": "row['part-number']", "request": "row['catalogue-request']" } }
//   "refuse": [ { "when": "isEmpty(found.id)", "message": { "fa": "...", "en": "Line {= row['line-no']}: {= coalesce(row['part-number'], row.description)} ..." } } ],
//   "set":    { "item": "found.id" }
// find: for each matched row, the first row of the grid data source asked with the named request parameters (each an expression over values and row; an empty one is not sent), read as
// the signed-in user (the source's own permission and row access hold); it is the root "found" (empty when nothing is found or the source may not be read). refuse: asked for each matched
// row before its change, over values, row and found; the first rule that holds refuses the whole step (the action's transaction undoes the rows changed before it). The message takes
// {= expression} over the same roots. set may read found too. Without the two inputs the step works as before.

public static class RecordRowFind
{
    public const string Find = "find", Refuse = "refuse", Found = "found";
    public const int MaxParams = 6, MaxRefusals = 8;
    public static readonly IReadOnlyCollection<string> Roots = ["values", "row", Found];
    private static readonly IReadOnlyCollection<string> ParamRoots = ["values", "row"];

    private static bool Expression(JsonNode? node, IReadOnlyCollection<string> roots, string at, List<DefinitionFieldError> errors)
    {
        if (EntityJson.Str(node) is not { Length: > 0 and <= 2000 } source) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "An expression is expected.")); return false; }
        if (ExpressionCompiler.TryCompile(source, out _, out var problem, roots)) return true;
        errors.Add(new(at, problem!.Code, "Def_Err_Expression", problem.Message));
        return false;
    }

    /// <summary>The definition check of <c>find</c> and <c>refuse</c>.</summary>
    public static void Check(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        if (parameters[Find] is { } findNode)
        {
            if (findNode is not JsonObject find || find.Any(p => !CatalogInputs.Of("update-where.find").Contains(p.Key)) || !Slug.IsValid(EntityJson.Str(find["source"]))
                || find["params"] is not JsonObject { Count: > 0 and <= MaxParams } asked || asked.Any(p => !RecordSql.IsName(p.Key)))
                errors.Add(new("/" + Find, "wrong-type", "Def_Err_Type", $"find is {{ source: a grid data source key, params: 1 to {MaxParams} request parameters, each an expression over values and row }}."));
            else foreach (var (name, node) in asked) Expression(node, ParamRoots, $"/{Find}/params/{name}", errors);
        }
        if (parameters[Refuse] is not { } refuseNode) return;
        if (refuseNode is not JsonArray { Count: > 0 and <= MaxRefusals } refuse || refuse.Any(r => r is not JsonObject))
        {
            errors.Add(new("/" + Refuse, "wrong-type", "Def_Err_Type", $"refuse is a list of 1 to {MaxRefusals} objects with when and message."));
            return;
        }
        for (var i = 0; i < refuse.Count; i++)
        {
            var rule = (JsonObject)refuse[i]!;
            Expression(rule["when"], Roots, $"/{Refuse}/{i}/when", errors);
            if (rule["message"] is null) errors.Add(new($"/{Refuse}/{i}/message", "required", "Def_Err_Required", "A refusal has a message."));
            else RefusalTexts.Check(rule["message"], $"/{Refuse}/{i}/message", Roots, errors);
        }
    }

    /// <summary>The request parameters of the find for one matched row: each expression worked out as a text, the empty ones left out; null when one cannot be worked out. Pure.</summary>
    public static List<KeyValuePair<string, string?>>? Asked(JsonObject find, IReadOnlyDictionary<string, object?> values, IReadOnlyDictionary<string, object?> row, DateTime now)
    {
        var context = new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal) { ["values"] = values, ["row"] = row }, now);
        var asked = new List<KeyValuePair<string, string?>>();
        foreach (var (name, node) in find["params"] as JsonObject ?? [])
        {
            object? result;
            try { result = ExpressionCompiler.Compile(EntityJson.Str(node) ?? "", ParamRoots).Evaluate(context); }
            catch (ExpressionException) { return null; }
            if (RecordPosting.Text(result) is { Length: > 0 } text) asked.Add(new(name, text));
        }
        return asked;
    }

    /// <summary>The refusal of one matched row, or null: the first rule of <c>refuse</c> that holds over values, row and found. Pure.</summary>
    public static TranslatableText? Refused(JsonObject parameters, IReadOnlyDictionary<string, object?> values, IReadOnlyDictionary<string, object?> row, IReadOnlyDictionary<string, object?> found, DateTime now,
        IReadOnlySet<string>? hidden = null)
        => parameters[Refuse] is null ? null : RecordPosting.Refused(parameters[Refuse], new Dictionary<string, object?>(StringComparer.Ordinal) { ["values"] = values, ["row"] = row, [Found] = found }, now,
            hidden is null ? null : new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal) { ["row"] = hidden });

    /// <summary>The row the find gives for one matched row (empty when there is no find, nothing is found, or the source may not be read); null when a parameter cannot be worked out.</summary>
    public static async Task<IReadOnlyDictionary<string, object?>?> FoundAsync(IServiceProvider services, JsonObject parameters, IReadOnlyDictionary<string, object?> values, IReadOnlyDictionary<string, object?> row,
        ActionInvocation invocation, CancellationToken ct)
    {
        IReadOnlyDictionary<string, object?> none = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (parameters[Find] is not JsonObject find) return none;
        if (Asked(find, values, row, DateTime.Now) is not { } asked) return null;
        if (asked.Count == 0) return none;
        asked.Add(new("pageSize", "1"));
        var result = await services.GetRequiredService<DataSourceExecutor>().QueryAsync(EntityJson.Str(find["source"]) ?? "", asked, invocation.Culture, invocation.Roles, invocation.UserName, "core", ct);
        return result.Status == DataStatus.Ok && result.Items?.FirstOrDefault() is IReadOnlyDictionary<string, object?> first ? first : none;
    }
}
