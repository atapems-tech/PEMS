using System.Text.Json.Nodes;

namespace PEMS.Web.Definitions;

// SCRUM-1086 (ERP finish B3): a count of a record grid whose child rows name the row through another record, one lookup further:
//   "counts": [ { "name": "totalCost", "recordType": "shop.payment", "parent": "order.customer", "measure": "sum", "field": "amount" } ]
// is the sum of the payments of all the orders of each customer. parent is lookup.lookup: a lookup of the child to a model, and the lookup of that model that holds the id of the row (or the
// value of its field "on"). For the measures count, sum, min and max. The where and the row access are the child's; of the record between only the two columns are read.
public static class RecordCountThrough
{
    /// <summary>The two lookups of a parent that is a path (order.customer); null for a plain name and for anything else.</summary>
    public static (string Lookup, string Field)? Of(string? parent)
        => parent?.Split('.') is [var lookup, var field] && RecordSql.IsName(lookup) && RecordSql.IsName(field) ? (lookup, field) : null;

    /// <summary>Whether a path may be the parent of a count with this measure.</summary>
    public static bool Fits(string? parent, string? measure) => Of(parent) is not null && measure is ("count" or "sum" or "min" or "max");

    /// <summary>The model between: the one the lookup of <paramref name="child"/> points to; null when the lookup is not one to a model.</summary>
    public static async Task<RecordType?> BetweenAsync(RecordType child, string? parent, Func<string, Task<RecordType?>> type)
        => Of(parent) is { } path && child.Field(path.Lookup) is { Type: "lookup", Target: { } target } && RecordSql.IsModelKey(target, out _, out _) ? await type(target) : null;

    /// <summary>
    /// The read of the count: a row per id of <paramref name="ids"/> (every id without them) with child rows (<c>k</c> the id, <c>v</c> the value). <paramref name="childFilter"/> is the where of the child rows with its
    /// leading word. The two tables are read as sub-selects, so a column of one never answers for a column of the same name of the other.
    /// </summary>
    public static string Sql(RecordType child, RecordType between, string parent, string measure, string? field, string childFilter, IReadOnlyCollection<int>? ids, Func<object?, string> param)
    {
        var (lookup, key) = Of(parent)!.Value;
        var aggregate = measure switch { "count" => "COUNT(*)", "sum" => "COALESCE(SUM(c.[v]), 0)", "min" => "MIN(c.[v])", _ => "MAX(c.[v])" };
        var keyColumn = RecordSql.Column(between, key);
        return $"SELECT m.[k], {aggregate} AS [v] FROM (SELECT {RecordSql.Column(child, lookup)} AS [l], {(field is null ? "1" : RecordSql.Column(child, field))} AS [v] FROM {RecordSql.Quoted(child.Key)}{childFilter}) c"
            + $" JOIN (SELECT {RecordSql.Sys(between, "id")} AS [i], {keyColumn} AS [k] FROM {RecordSql.Quoted(between.Key)} WHERE {keyColumn} {(ids is null ? "IS NOT NULL" : $"IN ({string.Join(", ", ids.Select(id => param(id)))})")}) m ON m.[i] = c.[l] GROUP BY m.[k];";
    }
}
