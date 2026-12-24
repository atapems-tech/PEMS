using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): a measure of the entity aggregate (<see cref="EntityAggregateProvider"/>) worked out from the measures before it, as the record aggregate has it:
/// <c>{ "name": "lateShare", "fn": "expr", "expr": "measures.total == 0 ? null : round(measures.late * 100 / measures.total, 1)" }</c>. The one root is <c>measures</c>: the values of
/// the row (the group key and the measures before this one, a count as a number). The result is a number, a text or true/false; an expression that does not work out (a division by
/// zero, a value of the wrong kind) gives null. It reads no property of the entity, so it takes no <c>property</c>, <c>days</c> or <c>where</c> and needs no right of its own.
/// </summary>
public static class AggregateExpressions
{
    public const string Function = "expr";
    public static readonly IReadOnlyCollection<string> Roots = ["measures"];

    /// <summary>True for a measure whose <c>fn</c> is <c>expr</c>.</summary>
    public static bool Is(JsonObject measure) => EntityJson.Str(measure["fn"]) == Function;

    /// <summary>What is wrong with an expr measure, or null: it has an expression over <c>measures</c> that compiles, and nothing a plain measure reads.</summary>
    public static DefinitionFieldError? Check(JsonObject measure, int index)
    {
        if (measure["property"] is not null || measure["days"] is not null || measure["where"] is not null)
            return new DefinitionFieldError($"/measures/{index}", "wrong-type", "Def_Err_Type", "An expr measure reads the measures before it: it takes no property, days or where.");
        if (EntityJson.Str(measure["expr"]) is { Length: > 0 } source && ExpressionCompiler.TryCompile(source, out _, out _, Roots)) return null;
        return new DefinitionFieldError($"/measures/{index}/expr", "invalid-expression", "Def_Err_Type", "expr is an expression over measures (the group key and the measures before it).");
    }

    /// <summary>Adds the value of each expr measure to each row, in the order of the definition (a later one reads an earlier one).</summary>
    public static void Apply(IReadOnlyCollection<Dictionary<string, object?>> rows, IEnumerable<JsonObject> measures, DateTime today)
    {
        foreach (var measure in measures.Where(Is))
        {
            if (EntityJson.Str(measure["name"]) is not { Length: > 0 } name) continue;
            var compiled = ExpressionCompiler.TryCompile(EntityJson.Str(measure["expr"]) ?? "", out var ready, out _, Roots) ? ready : null;
            foreach (var row in rows) row[name] = compiled is null ? null : Value(compiled, row, today);
        }
    }

    private static object? Value(CompiledExpression compiled, Dictionary<string, object?> row, DateTime today)
    {
        try
        {
            var roots = new Dictionary<string, object?>(StringComparer.Ordinal) { ["measures"] = new Dictionary<string, object?>(row, StringComparer.Ordinal) };
            return compiled.Evaluate(new ExpressionContext(roots, today)) switch
            {
                double n when double.IsFinite(n) => Math.Round((decimal)n, 6),
                bool b => b,
                string t => t,
                _ => null,
            };
        }
        catch (ExpressionException) { return null; }
        catch (OverflowException) { return null; }
    }
}
