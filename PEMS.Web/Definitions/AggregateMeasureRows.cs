using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the one row of totals of the entity aggregate (<see cref="EntityAggregateProvider"/>, no <c>groupBy</c>) as one row per measure, for a short list of counts
/// whose rows the definition names (a fixed set of statuses in a fixed order, a row that is zero included, a row that is not a status at all):
/// <c>"measures": [ { "name": "open", "fn": "count", "where": { "Status": "Open" }, "label": { "en": "Open", "fa": "..." } }, ... ],
/// "measureRows": { "label": "name", "value": "count", "skipZero": true, "largestFirst": true }</c>.
/// Each measure gives the row <c>{ name: its label, count: its value }</c>, in the order of the definition. The <c>label</c> of a measure is a text or a text per language (the reader's
/// language, then English, then the first one); without it the row shows the measure's name. <c>skipZero</c> leaves out a measure that is zero or empty; <c>largestFirst</c> orders by the
/// value, the largest first (equal values keep the order of the definition). The grid's sort, its quick search and its filters on the two columns apply to these rows; its other filters
/// stay filters of the entity, as before.
/// </summary>
public static class AggregateMeasureRows
{
    public const string Key = "measureRows";
    private static readonly Regex ColumnName = new("^[a-z][A-Za-z0-9]{0,40}$", RegexOptions.Compiled);
    private const string ShapeText = "measureRows is { \"label\": column, \"value\": column, \"skipZero\": true or false, \"largestFirst\": true or false }: two different column names that start with a small letter.";

    /// <summary>The shape from the parameters as a request carries them (JSON text); null when the source has none.</summary>
    public static JsonObject? Of(IReadOnlyDictionary<string, string?> parameters)
    {
        try { return parameters.GetValueOrDefault(Key) is { Length: > 0 } json ? JsonNode.Parse(json) as JsonObject : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>The checks of <c>measureRows</c> and of the labels of the measures.</summary>
    public static IEnumerable<DefinitionFieldError> Validate(JsonObject parameters)
    {
        if (parameters["measures"] is JsonArray measures)
            for (var i = 0; i < measures.Count; i++)
                if (measures[i] is JsonObject measure && measure["label"] is { } label && !IsText(label))
                    yield return new($"/measures/{i}/label", "wrong-type", "Def_Err_Type", "The label of a measure is a text, or a text per language ({ \"en\": ..., \"fa\": ... }).");
        if (parameters[Key] is not { } node) yield break;
        if (node is not JsonObject shape || shape.Any(p => p.Key is not ("label" or "value" or "skipZero" or "largestFirst")) || !IsColumnName(shape["label"]) || !IsColumnName(shape["value"])
            || EntityJson.Str(shape["label"]) == EntityJson.Str(shape["value"]) || !IsFlag(shape["skipZero"]) || !IsFlag(shape["largestFirst"]))
            yield return new("/" + Key, "wrong-type", "Def_Err_Type", ShapeText);
        if (parameters["groupBy"] is not null)
            yield return new("/" + Key, "wrong-type", "Def_Err_Type", "measureRows turns the one row of totals into a row per measure: it is not used with groupBy.");
    }

    /// <summary>True when a filter or sort field of the grid names one of the two columns of the rows (any case).</summary>
    public static bool IsColumn(JsonObject shape, string field)
        => string.Equals(field, EntityJson.Str(shape["label"]), StringComparison.OrdinalIgnoreCase) || string.Equals(field, EntityJson.Str(shape["value"]), StringComparison.OrdinalIgnoreCase);

    /// <summary>One row per measure from the row of totals: the label in the language of <paramref name="culture"/> and the value. Pure, so it is tested without a database.</summary>
    public static List<Dictionary<string, object?>> Rows(IReadOnlyDictionary<string, object?> totals, IEnumerable<JsonObject> measures, JsonObject shape, string? culture)
    {
        var labelColumn = EntityJson.Str(shape["label"]) ?? "name";
        var valueColumn = EntityJson.Str(shape["value"]) ?? "value";
        var skipZero = On(shape["skipZero"]);
        var rows = new List<Dictionary<string, object?>>();
        foreach (var measure in measures)
        {
            if (EntityJson.Str(measure["name"]) is not { Length: > 0 } name) continue;
            var value = totals.TryGetValue(name, out var found) ? found : null;
            if (skipZero && (value is null || Number(value) == 0m)) continue;
            rows.Add(new Dictionary<string, object?>(StringComparer.Ordinal) { [labelColumn] = Text(measure["label"], culture) ?? name, [valueColumn] = value });
        }
        return On(shape["largestFirst"]) ? rows.OrderByDescending(r => Number(r[valueColumn]) ?? decimal.MinValue).ToList() : rows;
    }

    /// <summary>The page of the rows the grid asked for: its quick search and its filters on the two columns, its sort (the order of <see cref="Rows"/> when it asks for none) and its page.</summary>
    public static (IReadOnlyList<object> Items, int Total) Page(List<Dictionary<string, object?>> rows, JsonObject shape, GridRequest grid)
    {
        IReadOnlyList<IReadOnlyDictionary<string, object?>> all = rows;
        var own = grid.Filters.Where(f => IsColumn(shape, f.Field)).Select(f => f with { Field = ColumnOf(shape, f.Field) }).ToList();
        var kept = NamedRows.Narrow(all, grid.Search, own).Cast<Dictionary<string, object?>>().ToList();
        if (grid.Sort.Count > 0) return EntityAggregateProvider.Shape(kept, grid);
        return (kept.Skip((Math.Max(1, grid.Page) - 1) * grid.PageSize).Take(grid.PageSize).Cast<object>().ToList(), kept.Count);
    }

    private static string ColumnOf(JsonObject shape, string field)
        => string.Equals(field, EntityJson.Str(shape["label"]), StringComparison.OrdinalIgnoreCase) ? EntityJson.Str(shape["label"])! : EntityJson.Str(shape["value"])!;

    private static bool IsColumnName(JsonNode? node) => EntityJson.Str(node) is { } name && ColumnName.IsMatch(name);

    private static bool IsFlag(JsonNode? node) => node is null || (node is JsonValue v && (v.GetValueKind() == JsonValueKind.True || v.GetValueKind() == JsonValueKind.False));

    private static bool On(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.True;

    private static bool IsText(JsonNode node)
        => EntityJson.Str(node) is { Length: > 0 } || (node is JsonObject { Count: > 0 } texts && texts.All(t => EntityJson.Str(t.Value) is { Length: > 0 }));

    private static string? Text(JsonNode? node, string? culture)
    {
        if (node is JsonObject texts)
        {
            var language = (culture ?? "").Split('-')[0].Trim().ToLowerInvariant();
            return (language.Length > 0 ? EntityJson.Str(texts[language]) : null) ?? EntityJson.Str(texts["en"]) ?? texts.Select(t => EntityJson.Str(t.Value)).FirstOrDefault(t => t is not null);
        }
        return EntityJson.Str(node) is { Length: > 0 } text ? text : null;
    }

    private static decimal? Number(object? value) => value switch
    {
        null => null,
        decimal m => m,
        int i => i,
        long l => l,
        double d => (decimal)d,
        _ => decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : null,
    };
}
