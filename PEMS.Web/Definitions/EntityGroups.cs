using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1384: the grouped read of <see cref="EntityAggregateProvider"/>. The database groups and works out the measures, so a total is over every row the query keeps, however many there are; what is
/// read is one row per group: the key (a date by month as the first day of the month, 1 for the totals), then a value per measure.
/// </summary>
public static class EntityGroups
{
    /// <summary>One measure: its function, the property it reads (null for a count), the date the days are counted from (null for a plain measure) and the rows of the group it is over (null: all).</summary>
    public sealed record Asked(string Function, string? Property, string? From, LambdaExpression? When);

    public static async Task<List<object?[]>> ReadAsync<T>(IQueryable<T> rows, string? groupBy, bool month, IReadOnlyList<Asked> measures, int mostGroups, CancellationToken ct)
    {
        var read = await Query(rows, groupBy, month, measures).Take(mostGroups + 1).ToListAsync(ct);
        Refuse(read.Count, mostGroups);
        if (month) foreach (var row in read) row[0] = new DateTime((int)row[0]! / 12, (int)row[0]! % 12 + 1, 1);
        return read;
    }

    /// <summary>The query of the groups; a month key is the number of months since the year 0.</summary>
    public static IQueryable<object?[]> Query<T>(IQueryable<T> rows, string? groupBy, bool month, IReadOnlyList<Asked> measures)
    {
        var x = Expression.Parameter(typeof(T), "x");
        var by = groupBy is null ? null : Expression.Property(x, groupBy);
        if (month && Nullable.GetUnderlyingType(by!.Type) is not null)
            rows = rows.Where(Expression.Lambda<Func<T, bool>>(Expression.NotEqual(by, Expression.Constant(null, by.Type)), x));   // a row without a date has no month
        var key = Key(by, month);
        var group = Expression.Parameter(typeof(IGrouping<,>).MakeGenericType(key.Type, typeof(T)), "g");
        var columns = measures.Select(m => Value<T>(group, x, m)).Prepend(Expression.Property(group, "Key")).Select(c => Expression.Convert(c, typeof(object)));
        var grouped = Expression.Call(typeof(Queryable), nameof(Queryable.GroupBy), [typeof(T), key.Type], rows.Expression, Expression.Quote(Expression.Lambda(key, x)));
        var select = Expression.Call(typeof(Queryable), nameof(Queryable.Select), [group.Type, typeof(object[])], grouped, Expression.Quote(Expression.Lambda(Expression.NewArrayInit(typeof(object), columns), group)));
        return rows.Provider.CreateQuery<object?[]>(select);
    }

    /// <summary>More groups than <c>maxRows</c> are refused, never cut: a share, a sort or a total over a part of the groups would be wrong.</summary>
    public static void Refuse(int groups, int most)
    {
        if (groups > most) throw new GridQueryException($"The aggregate has more than {most} groups (maxRows): group by a field with fewer values, or filter the rows.");
    }

    // the empty text and no text are one group
    private static Expression Key(MemberExpression? by, bool month)
    {
        if (by is null) return Expression.Constant(1);
        if (!month) return by.Type == typeof(string) ? Expression.Coalesce(by, Expression.Constant("")) : by;
        var date = Nullable.GetUnderlyingType(by.Type) is null ? by : Expression.Property(by, "Value");
        return Expression.Add(Expression.Multiply(Expression.Property(date, "Year"), Expression.Constant(12)), Expression.Subtract(Expression.Property(date, "Month"), Expression.Constant(1)));
    }

    private static Expression Value<T>(ParameterExpression group, ParameterExpression x, Asked measure)
    {
        Expression Over(string function, Expression each) => Expression.Call(typeof(Enumerable), function, [typeof(T)], group, Expression.Lambda(each, x));
        var when = measure.When is null ? null : EntityFilters.Inline((Expression<Func<T, bool>>)measure.When, x);
        if (measure.Function == "count") return when is null ? Expression.Call(typeof(Enumerable), nameof(Enumerable.Count), [typeof(T)], group) : Over(nameof(Enumerable.Count), when);
        var value = measure.From is null ? Number(Expression.Property(x, measure.Property!), measure.Function == "avg") : Days(Expression.Property(x, measure.From), Expression.Property(x, measure.Property!));
        var none = Expression.Constant(null, value.Type);
        if (when is not null) value = Expression.Condition(when, value, none);
        return measure.Function switch
        {
            "avg" => Over(nameof(Enumerable.Average), value),
            "min" => Over(nameof(Enumerable.Min), value),
            "max" => Over(nameof(Enumerable.Max), value),
            // the sum of no value is no value, not 0
            _ => Expression.Condition(Expression.Equal(Over(nameof(Enumerable.Count), Expression.NotEqual(value, none)), Expression.Constant(0)), none, Over(nameof(Enumerable.Sum), value)),
        };
    }

    // whole numbers are totalled as long, so a large total does not overflow; an average is a double, its fraction kept
    private static Expression Number(MemberExpression property, bool average)
    {
        var type = Nullable.GetUnderlyingType(property.Type) ?? property.Type;
        return Expression.Convert(property, average || type == typeof(double) || type == typeof(float) ? typeof(double?) : type == typeof(decimal) ? typeof(decimal?) : typeof(long?));
    }

    /// <summary>The days between two dates of one type, to the minute; whole days for dates without a time.</summary>
    private static Expression Days(MemberExpression from, MemberExpression to)
    {
        var type = typeof(Nullable<>).MakeGenericType(Nullable.GetUnderlyingType(from.Type) ?? from.Type);
        var whole = type == typeof(DateOnly?);
        var between = Expression.Call(typeof(SqlServerDbFunctionsExtensions), whole ? nameof(SqlServerDbFunctionsExtensions.DateDiffDay) : nameof(SqlServerDbFunctionsExtensions.DateDiffMinute), null,
            Expression.Constant(EF.Functions), Expression.Convert(from, type), Expression.Convert(to, type));
        return Expression.Divide(Expression.Convert(between, typeof(double?)), Expression.Constant(whole ? 1d : 1440d, typeof(double?)));
    }
}
