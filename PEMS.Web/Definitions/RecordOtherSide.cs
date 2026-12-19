using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2, batch B; P22): a row that links two records of one model (source, target) shown from either side. A record grid takes
//   "other": { "name": "other", "of": ["source", "target"], "self": "param:id" }
// and gives each row the id of the side that is not self in the column "other" and "direction": "out" (self is the first field) or "in" (self is the second). The column reads as a
// lookup of the first field's target, so one entry of "lookups" ({ "name": "otherTitle", "field": "other", "label": "title", "visibleAs": "otherVisible" }) labels the other record.
// A row neither side of which is self reads other and direction empty. Without the input the grid is unchanged.

public static class RecordOtherSide
{
    public const string Parameter = "other";
    public const string Direction = "direction";

    public static string? Name(JsonObject? parameters) => parameters?[Parameter] is JsonObject o ? EntityJson.Str(o["name"]) : null;

    /// <summary>The columns the input adds to the rows.</summary>
    public static IEnumerable<string> Added(JsonObject? parameters) => Name(parameters) is { } name ? [name, Direction] : [];

    public static void Check(JsonObject? parameters, IReadOnlyList<string> fields, List<DefinitionFieldError> errors)
    {
        if (parameters?[Parameter] is not { } node) return;
        var of = node is JsonObject o ? EntityJson.Names(o["of"]) : [];
        if (node is not JsonObject other || other.Count != 3 || EntityJson.Str(other["name"]) is not { } name || !RecordLookups.ColumnName.IsMatch(name) || fields.Contains(name) || name == Direction
            || of.Count != 2 || of[0] == of[1] || of.Any(f => !fields.Contains(f)) || EntityJson.Str(other["self"]) is not { } self || !self.StartsWith("param:", StringComparison.Ordinal) || self.Length <= 6)
            errors.Add(new("/" + Parameter, "wrong-type", "Def_Err_Type", "other is { name (a new column), of (two lookup fields among the fields, to the same model), self (\"param:name\": the id of this side) }."));
    }

    /// <summary>The side of a row that is not <paramref name="self"/> and its direction; (null, null) when neither side is self.</summary>
    public static (int? Other, string? Direction) Of(int? first, int? second, int? self)
        => self is null ? (null, null) : first == self ? (second, "out") : second == self ? (first, "in") : (null, null);

    /// <summary>
    /// Fills the two columns of <paramref name="rows"/> and returns the type the lookups read with: <paramref name="type"/> with the other column as a lookup of the first field's
    /// target. Without the input, or when the two fields are not lookups to one target, the type comes back as it is.
    /// </summary>
    public static RecordType Apply(RecordType type, IReadOnlyList<Dictionary<string, object?>> rows, string? otherJson, Func<string, string?> parameter)
    {
        if (otherJson is null || JsonNode.Parse(otherJson) is not JsonObject other || EntityJson.Str(other["name"]) is not { } name) return type;
        var of = EntityJson.Names(other["of"]);
        if (of.Count != 2 || type.Field(of[0]) is not { Type: "lookup" } first || type.Field(of[1]) is not { Type: "lookup" } second || first.Target != second.Target) return type;
        var self = int.TryParse(parameter((EntityJson.Str(other["self"]) ?? "")[Math.Min(6, (EntityJson.Str(other["self"]) ?? "").Length)..]), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : (int?)null;
        foreach (var row in rows)
        {
            var (otherId, direction) = Of(RecordLookups.Id(row.GetValueOrDefault(of[0])), RecordLookups.Id(row.GetValueOrDefault(of[1])), self);
            row[name] = otherId;
            row[Direction] = direction;
        }
        return type with { Fields = [.. type.Fields, first with { Name = name }] };
    }
}
