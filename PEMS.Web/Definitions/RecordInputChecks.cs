using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

/// <summary>What the parts that read records check in the same way, beside <see cref="DefinitionChecks"/>: the names of an object, a condition, and the refusal of a wrong name.</summary>
internal static class RecordInputChecks
{
    public static void InvalidName(this List<DefinitionFieldError> errors, string at, string message) => errors.Add(new(at, "invalid-name", "Def_Err_Key", message));

    public static void UnknownField(this List<DefinitionFieldError> errors, string at, string message) => errors.Add(new(at, "unknown-field", "Def_Err_UnknownField", message));

    /// <summary>Refuses each name of <paramref name="node"/> the catalog does not declare; <paramref name="what"/> says what it should be: "a property of a gate".</summary>
    public static void ExpectKnown(this List<DefinitionFieldError> errors, JsonObject? node, CatalogInputs inputs, string at, string what)
    {
        foreach (var name in inputs.Unknown(node ?? [])) errors.Unknown($"{at}/{name}", $"'{name}' is not {what}.");
    }

    /// <summary>The value as an object that has only the names the catalog declares; null for any other value.</summary>
    public static JsonObject? Fit(this CatalogInputs inputs, JsonNode? node) => node is JsonObject o && !inputs.Unknown(o).Any() ? o : null;

    /// <summary>The value is an expression over <paramref name="roots"/> of at most <paramref name="most"/> characters; <paramref name="message"/> refuses any other value. True when it is one.</summary>
    public static bool ExpectExpression(this List<DefinitionFieldError> errors, JsonNode? node, string at, IReadOnlyCollection<string> roots, string message, int most = 2000)
    {
        if (EntityJson.Str(node) is not { Length: > 0 } source || source.Length > most) { errors.WrongType(at, message); return false; }
        if (ExpressionCompiler.TryCompile(source, out _, out var problem, roots)) return true;
        errors.Add(new(at, problem!.Code, "Def_Err_Expression", problem.Message));
        return false;
    }

    /// <summary>The value is a condition on the fields of a record, when it is given.</summary>
    public static void ExpectWhere(this List<DefinitionFieldError> errors, JsonNode? node, string at)
    {
        if (node is not null && !RecordFilter.IsWhere(node)) errors.WrongType(at, RecordFilter.WhereShape);
    }
}
