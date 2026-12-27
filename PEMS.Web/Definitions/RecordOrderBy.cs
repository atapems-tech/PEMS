using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// the default order of a record grid by an expression, before its sort:
//   "orderBy": [ { "expression": "row.urgent and row.status != 'closed'", "desc": true }, { "expression": "coalesce(row['sent-date'], row['created-at'])",
//   "desc": true } ]
// 1 to 3 entries, each an expression over the columns of the row that has a database form (the one "$expr" of a where has; a condition counts 1 or 0), so the
// page is cut in the database. As sort, it is the order of a list the user has not sorted, and with limit the order the kept rows are the first of. An
// expression that reads a field hidden from the reader is left out (its order would show the values).
public static class RecordOrderBy
{
    public const string Parameter = "orderBy";
    public const int Max = 3, MaxExpression = 600;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("orderBy");

    private static (string Sql, List<string> Names) Translate(string expression, Func<string, (string Sql, bool IsBool)?> column)
    {
        var names = new List<string>();
        var (sql, isCondition) = ExpressionCompiler.Compile(expression, ["row"]).ToSql(n => { names.Add(n); return column(n); }, Clock.Now);
        return (isCondition ? $"(CASE WHEN {sql} THEN 1 ELSE 0 END)" : sql, names);
    }

    public static void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?[Parameter] is not { } node) return;
        if (node is not JsonArray { Count: > 0 and <= Max } list || list.Any(e => e is not JsonObject))
            { errors.WrongType("/" + Parameter, $"orderBy is a list of 1 to {Max} objects with expression and desc."); return; }
        for (var i = 0; i < list.Count; i++)
        {
            var entry = (JsonObject)list[i]!; var at = $"/{Parameter}/{i}";
            errors.ExpectOnly(entry, Properties, at, "a property of orderBy");
            errors.Expect(entry["desc"], IsYesNo, $"{at}/desc", "desc is true or false.");
            if (Str(entry["expression"]) is not { Length: > 0 and <= MaxExpression } expression)
                { errors.Required($"{at}/expression", "An entry of orderBy has an expression over row."); continue; }
            try { Translate(expression, _ => ("[c]", false)); }
            catch (ExpressionException ex) when (ex.Code == "not-translatable") { try { Translate(expression, _ => ("[c]", true));
                } catch (ExpressionException second) { errors.Add(new($"{at}/expression", second.Code, "Def_Err_Expression", second.Message)); } }
            catch (ExpressionException ex) { errors.Add(new($"{at}/expression", ex.Code, "Def_Err_Expression", ex.Message)); }
        }
    }

    /// <summary>The ORDER BY parts of the entries, in their order.</summary>
    public static List<string> Sql(RecordType type, string? parameter, IReadOnlySet<string> hidden)
    {
        var order = new List<string>();
        foreach (var entry in (JsonNode.Parse(parameter ?? "[]") as JsonArray ?? []).OfType<JsonObject>())
        {
            if (Value(type, Str(entry["expression"]) ?? "", hidden) is { } sql) order.Add(sql + (On(entry["desc"]) ? " DESC" : " ASC"));
        }
        return order;
    }

    /// <summary>Whether one expression reads fields of the type and has a database form; asks no column, so a draft of an adopted model passes before its table
    /// is known.</summary>
    internal static void Check(RecordType type, string expression) => Translate(expression, n => ("[c]", Field(type, n).Type == "bool"));

    private static RecordField Field(RecordType type, string name) => RecordFields.Of(type, name)
        ?? throw new GridQueryException($"'{name}' is not a field of {type.Key}.");

    /// <summary>The SQL of one expression over the columns of the row (a condition is 1 or 0); null when it reads a field hidden from the reader.</summary>
    internal static string? Value(RecordType type, string expression, IReadOnlySet<string> hidden)
    {
        var (sql, names) = Translate(expression, n => { var field = Field(type, n); return (RecordSql.Column(type, n), field.Type == "bool"); });
        return names.Any(hidden.Contains) ? null : sql;
    }
}
