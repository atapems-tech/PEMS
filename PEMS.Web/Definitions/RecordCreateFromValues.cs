using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1350 (ERP round 1): optional inputs of record.createFrom, for child rows that are worked out from the source rows rather than copied field by field (the lines of an order from
// the items of a request: a cut text, a flag from two fields, a value of the step on every row, a field of the row a lookup of the source points to).
//   "source": { "recordType": "m.item", "match": { "request": "requestId" },
//               "where": { "notExists": { "model": "m.line", "match": { "item": "id" } }, "kind": "param:kind?" },
//               "lookups": [ { "name": "store", "field": "demand", "label": "store" } ] },
//   "map": { "unit": "unit" },
//   "values": { "description": "left(source.description, 500)", "stocked": "source.item != null", "needed": "values.needed", "store": "source.store" },
//   "empty": { "fa": "...", "en": "..." }
// source.where is the whole record where (P8): "param:name" is a value of the step, exists / notExists, $or, paths. source.lookups is the lookups list of a record grid, read over the
// source rows (the labels are columns of the root source). values: a field of the child to an expression over source (the source row as shown, with its lookup columns) and values (the
// step's values, texts); it is applied after map, so it may replace a mapped field. empty: the refusal when no source row is left (without it no row is a success with count 0).
// Without the inputs the step works as before.

public static class RecordCreateFromValues
{
    public const string Values = "values", Empty = "empty", Lookups = "lookups";
    public const int MaxValues = 30;
    public static readonly IReadOnlyCollection<string> Roots = ["source", "values"];

    /// <summary>The definition check of <c>values</c>, <c>empty</c> and <c>source.lookups</c>.</summary>
    public static void Check(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        if (parameters[Values] is { } node)
        {
            if (node is not JsonObject { Count: > 0 and <= MaxValues } values) errors.Add(new("/" + Values, "wrong-type", "Def_Err_Type", $"values is an object of 1 to {MaxValues} child fields, each with an expression over source and values."));
            else foreach (var (name, expression) in values)
            {
                if (!RecordSql.IsName(name)) errors.Add(new($"/{Values}/{name}", "invalid-name", "Def_Err_Key", "values names fields of the child record."));
                if (EntityJson.Str(expression) is not { Length: > 0 and <= 2000 } text) errors.Add(new($"/{Values}/{name}", "wrong-type", "Def_Err_Type", "A value is an expression over source and values."));
                else if (!ExpressionCompiler.TryCompile(text, out _, out var problem, Roots)) errors.Add(new($"/{Values}/{name}", problem!.Code, "Def_Err_Expression", problem.Message));
            }
        }
        if (parameters[Empty] is { } empty) DataSourceDefinitionKind.CheckLabel(empty, "/" + Empty, errors);
        if (parameters["source"] is JsonObject source && source[Lookups] is { } lookups && lookups is not JsonArray { Count: > 0 and <= 10 })
            errors.Add(new("/source/" + Lookups, "wrong-type", "Def_Err_Type", "source.lookups is a list of 1 to 10 lookups of the source rows, as a record grid has them."));
    }

    /// <summary>Whether the step works its rows out (then every field of the source is read, not only the mapped ones).</summary>
    public static bool Has(JsonObject parameters) => parameters[Values] is JsonObject { Count: > 0 };

    /// <summary>The refusal of a step whose source gave no row, or null (no row is then a success).</summary>
    public static TranslatableText? EmptyText(JsonObject parameters)
        => parameters[Empty] is JsonObject text ? text.Deserialize<TranslatableText>(PemsJson.Options) : null;

    private static string? Text(object? result) => result switch
    {
        null => null,
        DateTime d => d.ToString("s", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => result.ToString(),
    };

    /// <summary>
    /// Writes the worked-out fields of one child row into <paramref name="row"/>: each expression of <c>values</c> over the source row and the step's values, converted as a posted text is.
    /// Null when all fit; else the name of the field whose value is unknown to the child, cannot be worked out or does not fit. Pure.
    /// </summary>
    public static string? Work(RecordType child, JsonObject parameters, IReadOnlyDictionary<string, object?> source, IReadOnlyDictionary<string, string?> values, string? userName, Dictionary<string, object?> row, DateTime now)
    {
        if (parameters[Values] is not JsonObject worked) return null;
        var context = new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["source"] = source.ToDictionary(s => s.Key, s => RecordValues.Shown(s.Value), StringComparer.Ordinal),
            ["values"] = values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal),
        }, now);
        foreach (var (name, expression) in worked)
        {
            if (RecordFields.Of(child, name) is not { } field) return name;
            object? result;
            try { result = ExpressionCompiler.Compile(EntityJson.Str(expression) ?? "", Roots).Evaluate(context); }
            catch (ExpressionException) { return name; }
            var value = RecordValues.Convert(field, Text(result) is { Length: > 0 } text ? text : null, userName);
            if (value is EntityJson.NotConvertible) return name;
            row[field.Name] = value;
        }
        return null;
    }
}
