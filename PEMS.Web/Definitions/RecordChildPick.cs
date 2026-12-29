using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// One value of a child row inside a read of its parent, as a sub-select.
public static class RecordChildPick
{
    private static readonly CatalogInputs Properties = CatalogInputs.Of("pick");

    /// <summary>The picks of a read, alias to definition (JSON text in the request); empty for none.</summary>
    public static IReadOnlyDictionary<string, JsonObject> Read(string? text)
        => JsonNode.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text) is JsonObject o
            ? o.Where(p => p.Value is JsonObject).ToDictionary(p => p.Key, p => (JsonObject)p.Value!, StringComparer.Ordinal)
            : new Dictionary<string, JsonObject>(StringComparer.Ordinal);

    /// <summary>The problems of the shape of the picks (empty when it fits).</summary>
    public static IEnumerable<string> Check(JsonNode? with)
    {
        if (with is null) yield break;
        if (with is not JsonObject picks || picks.Count > 6)
            { yield return "with is an object of up to 6 aliases, each a pick of one child value."; yield break; }
        foreach (var (alias, node) in picks)
        {
            if (!RecordSql.IsName(alias)) yield return $"The alias '{alias}' is not a name.";
            if (Properties.Fit(node) is not { } pick) { yield return $"The pick '{alias}' has the properties model, match, pick, order and field."; continue; }
            if (!IsModelName(pick["model"]) || pick["match"] is not JsonObject { Count: 1 } match
                || match.Any(m => !Slug.IsValid(m.Key) || !RecordSql.IsName(Str(m.Value)))
                || Str(pick["pick"]) is not ("min" or "max") || !Slug.IsValid(Str(pick["order"])) || !Slug.IsValid(Str(pick["field"])))
                yield return $"The pick '{alias}' names a model, one match (child field to own field), pick min or max, an order field and a value field.";
        }
    }

    /// <summary>The own fields the picks tie to (for the start-up check against the model).</summary>
    public static IEnumerable<string> OwnFields(IReadOnlyDictionary<string, JsonObject> picks)
        => picks.Values.SelectMany(p => (p["match"] as JsonObject ?? []).Select(m => Str(m.Value))).OfType<string>();

    /// <summary>The sub-select of one pick for rows of <paramref name="type"/> read from its own table; null when the child is not set up.</summary>
    public static string? Sql(RecordModel type, JsonObject pick)
    {
        if (Str(pick["model"]) is not { } modelKey || !RecordSql.IsModel(modelKey)) return null;
        var adopted = ModelAdoptions.TableOf(modelKey);
        string? Column(string? n) => !Slug.IsValid(n) ? null : adopted is not null ? adopted.Columns.GetValueOrDefault(n!) : ModelSql.Name(n!);
        if (pick["match"] is not JsonObject { Count: 1 } match) return null;
        var (childField, own) = match.First();
        if (Column(childField) is not { } childColumn || Str(own) is not { } ownName || RecordFields.Of(type, ownName) is null) return null;
        if (Column(Str(pick["order"])) is not { } orderColumn || Column(Str(pick["field"])) is not { } valueColumn) return null;
        var ownColumn = RecordSql.Column(type, ownName);
        var outer = (ownColumn.StartsWith('[') ? RecordSql.Quoted(type.Key) + "." : "") + ownColumn;
        return $"(SELECT TOP (1) w_c.{valueColumn} FROM {RecordSql.Quoted(modelKey)} w_c WHERE w_c.{childColumn} = {outer} ORDER BY w_c.{orderColumn} "
            + $"{(Str(pick["pick"]) == "max" ? "DESC" : "ASC")})";
    }
}
