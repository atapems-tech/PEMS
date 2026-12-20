using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2c): one value of a child row inside a read of its parent, as a sub-select. A read names these picks once, by an alias, and an aggregate measure may read an alias like a date field
// of its own row:  "with": { "firstIssued": { "model": "m.child", "match": { "parent-lookup": "id" }, "pick": "min", "order": "revision-no", "field": "issued-date" } }
// `match` ties a field of the child to a field of the row (as an exists), `pick` is the child row that comes first (`min`) or last (`max`) by `order`, `field` is the value it gives (null for no child).
// The child is read as an exists reads its member: its own rows, not under the child's row access.
public static class RecordChildPick
{
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal) { "model", "match", "pick", "order", "field" };

    /// <summary>The picks of a read, alias to definition (JSON text in the request); empty for none.</summary>
    public static IReadOnlyDictionary<string, JsonObject> Read(string? text)
        => JsonNode.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text) is JsonObject o
            ? o.Where(p => p.Value is JsonObject).ToDictionary(p => p.Key, p => (JsonObject)p.Value!, StringComparer.Ordinal)
            : new Dictionary<string, JsonObject>(StringComparer.Ordinal);

    /// <summary>The problems of the shape of the picks (empty when it fits).</summary>
    public static IEnumerable<string> Check(JsonNode? with)
    {
        if (with is null) yield break;
        if (with is not JsonObject picks || picks.Count > 6) { yield return "with is an object of up to 6 aliases, each a pick of one child value."; yield break; }
        foreach (var (alias, node) in picks)
        {
            if (!RecordSql.IsName(alias)) yield return $"The alias '{alias}' is not a name.";
            if (node is not JsonObject pick || pick.Any(p => !Properties.Contains(p.Key))) { yield return $"The pick '{alias}' has the properties model, match, pick, order and field."; continue; }
            if (!RecordSql.IsModelKey(EntityJson.Str(pick["model"]), out _, out _) || pick["match"] is not JsonObject { Count: 1 } match || match.Any(m => !Slug.IsValid(m.Key) || !RecordSql.IsName(EntityJson.Str(m.Value)))
                || EntityJson.Str(pick["pick"]) is not ("min" or "max") || !Slug.IsValid(EntityJson.Str(pick["order"])) || !Slug.IsValid(EntityJson.Str(pick["field"])))
                yield return $"The pick '{alias}' names a model, one match (child field to own field), pick min or max, an order field and a value field.";
        }
    }

    /// <summary>The own fields the picks tie to (for the start-up check against the record type).</summary>
    public static IEnumerable<string> OwnFields(IReadOnlyDictionary<string, JsonObject> picks)
        => picks.Values.SelectMany(p => (p["match"] as JsonObject ?? []).Select(m => EntityJson.Str(m.Value))).OfType<string>();

    /// <summary>The sub-select of one pick for rows of <paramref name="type"/> read from its own table; null when the child is not set up.</summary>
    public static string? Sql(RecordType type, JsonObject pick)
    {
        if (EntityJson.Str(pick["model"]) is not { } modelKey || !RecordSql.IsModelKey(modelKey, out _, out _)) return null;
        var adopted = ModelAdoptions.TableOf(modelKey);
        string? Column(string? n) => !Slug.IsValid(n) ? null : adopted is not null ? adopted.Columns.GetValueOrDefault(n!) : ModelSql.Name(n!);
        if (pick["match"] is not JsonObject { Count: 1 } match) return null;
        var (childField, own) = match.First();
        if (Column(childField) is not { } childColumn || EntityJson.Str(own) is not { } ownName || RecordFields.Of(type, ownName) is null) return null;
        if (Column(EntityJson.Str(pick["order"])) is not { } orderColumn || Column(EntityJson.Str(pick["field"])) is not { } valueColumn) return null;
        var ownColumn = RecordSql.Column(type, ownName);
        var outer = (ownColumn.StartsWith('[') ? RecordSql.Quoted(type.Key) + "." : "") + ownColumn;
        return $"(SELECT TOP (1) w_c.{valueColumn} FROM {RecordSql.Quoted(modelKey)} w_c WHERE w_c.{childColumn} = {outer} ORDER BY w_c.{orderColumn} {(EntityJson.Str(pick["pick"]) == "max" ? "DESC" : "ASC")})";
    }
}
