namespace PEMS.Web.Definitions;

// A count of a record grid whose child rows name the row through another record, one lookup further: "counts".
public static class RecordCountThrough
{
    /// <summary>The two lookups of a parent that is a path (order.customer); null for a plain name and for anything else.</summary>
    public static (string Lookup, string Field)? Of(string? parent)
        => parent?.Split('.') is [var lookup, var field] && RecordSql.IsName(lookup) && RecordSql.IsName(field) ? (lookup, field) : null;

    /// <summary>Whether a path may be the parent of a count with this measure.</summary>
    public static bool Fits(string? parent, string? measure) => Of(parent) is not null && measure is ("count" or "sum" or "min" or "max");

    /// <summary>The model between: the one the lookup of <paramref name="child"/> points to; null when the lookup is not one to a model.</summary>
    public static async Task<RecordModel?> BetweenAsync(RecordModel child, string? parent, Func<string, Task<RecordModel?>> type)
        => Of(parent) is { } path && child.Field(path.Lookup) is { Type: "lookup", Target: { } target } && RecordSql.IsModel(target) ? await type(target)
            : null;

    /// <summary>The read of the count: a row per id of <paramref name="ids"/> (every id without them) with child rows (<c>k</c> the id, <c>v</c> the value).
    /// The two tables are read as sub-selects, so a column of one never answers for a column of the same name of the other.</summary>
    public static string Sql(RecordModel child, RecordModel between, string parent, string measure, string? field, string childFilter,
        IReadOnlyCollection<int>? ids, Func<object?, string> param)
    {
        var (lookup, key) = Of(parent)!.Value;
        var aggregate = measure switch { "count" => "COUNT(*)", "sum" => "COALESCE(SUM(c.[v]), 0)", "min" => "MIN(c.[v])", _ => "MAX(c.[v])" };
        var keyColumn = RecordSql.Column(between, key);
        return $"SELECT m.[k], {aggregate} AS [v] FROM (SELECT {RecordSql.Column(child, lookup)} AS [l], "
            + $"{(field is null ? "1" : RecordSql.Column(child, field))} AS [v] FROM {RecordSql.Quoted(child.Key)}{childFilter}) c"
            + $" JOIN (SELECT {RecordSql.Column(between, "id")} AS [i], {keyColumn} AS [k] FROM {RecordSql.Quoted(between.Key)} WHERE {keyColumn} "
                + $"{(ids is null ? "IS NOT NULL" : $"IN ({string.Join(", ", ids.Select(id => param(id)))})")}) m ON m.[i] = c.[l] GROUP BY m.[k];";
    }
}
