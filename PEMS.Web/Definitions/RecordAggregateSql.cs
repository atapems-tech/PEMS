using System.Globalization;

namespace PEMS.Web.Definitions;

/// <summary>
/// the grouped read of <see cref="RecordAggregateProvider"/>. The database groups the rows the filter keeps (row access, where and page filters) and works out
/// the measures, so a total is over every row, however many there are; what is read is one row per group: the group values, then a value per measure.
/// <c>@p0</c> is the most groups to read.
/// </summary>
public static class RecordAggregateSql
{
    /// <summary>One measure: its function, the column it reads (null for a count) and the yes/no column of the rows it is over (null: all), both indexes of the
    /// inner columns.</summary>
    public sealed record Asked(string Function, int? Value, int? When);

    /// <summary>How a group value is read: as it is, a date and time as its text to the second (as it is shown), or a date by month as the first day of the
    /// month.</summary>
    public enum GroupKey { Plain, Second, Month }

    /// <param name="columns">The expressions the rows are read as, the group values first. They stand in an inner query, so a measure may be over a column that
    /// reads another table.</param>
    /// <param name="from">The table with the where of the rows.</param>
    public static string Of(IReadOnlyList<string> columns, string from, IReadOnlyList<GroupKey> groups, IReadOnlyList<Asked> measures)
    {
        var inner = columns.Count == 0 ? "1 AS c0" : string.Join(", ", columns.Select((c, i) => $"{c} AS {Name(i)}"));
        var keys = groups.Select((g, i) => Key(g, Name(i))).ToList();
        var by = keys.Count == 0 ? "" : " GROUP BY " + string.Join(", ", keys);
        return $"SELECT TOP (@p0) {string.Join(", ", keys.Concat(measures.Select(Measure)))} FROM (SELECT {inner} FROM {from}) AS r{by};";
    }

    private static string Name(int index) => "c" + index.ToString(CultureInfo.InvariantCulture);

    private static string Key(GroupKey key, string column) => key switch
    {
        GroupKey.Month => $"DATEFROMPARTS(YEAR({column}), MONTH({column}), 1)",
        GroupKey.Second => $"CONVERT(varchar(19), CAST({column} AS datetime2), 126)",
        _ => $"CASE WHEN DATALENGTH({column}) > 0 THEN {column} END",   // the empty text and no text are one group
    };

    private static string Measure(Asked measure)
    {
        if (measure.Value is not { } value) return measure.When is { } only ? $"COUNT(CASE WHEN {Name(only)} = 1 THEN 1 END)" : "COUNT(*)";
        var read = measure.When is { } when ? $"CASE WHEN {Name(when)} = 1 THEN {Name(value)} END" : Name(value);
        return measure.Function switch
        {
            "countDistinct" => $"COUNT(DISTINCT {read})",
            "avg" => $"AVG(CAST({read} AS float))",
            "min" => $"MIN({read})",
            "max" => $"MAX({read})",
            _ => $"SUM({read} * CAST(1 AS decimal(1, 0)))",   // the product is a decimal, so a large total of whole numbers does not overflow
        };
    }
}
