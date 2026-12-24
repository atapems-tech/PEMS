using System.Collections;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Nodes;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>The pieces of a query over a registered entity, whose type is known at run time only: each is built here once, for the grid, the options, the row rules and the writes.</summary>
internal static class EntityExpressions
{
    /// <summary>The type under Nullable.</summary>
    public static Type Plain(Type type) => Nullable.GetUnderlyingType(type) ?? type;

    /// <summary>Whether a property of this type can hold no value.</summary>
    public static bool CanBeEmpty(Type type) => !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;

    /// <summary>Both conditions; <paramref name="left"/> is null for the first one.</summary>
    public static Expression And(Expression? left, Expression right) => left is null ? right : Expression.AndAlso(left, right);

    /// <summary>Either condition; <paramref name="left"/> is null for the first one.</summary>
    public static Expression Or(Expression? left, Expression right) => left is null ? right : Expression.OrElse(left, right);

    /// <summary><c>x.Property == value</c>.</summary>
    public static Expression Same(Expression x, PropertyInfo property, object? value)
        => Expression.Equal(Expression.Property(x, property), Expression.Constant(value, property.PropertyType));

    /// <summary><c>x.Property == value</c> for each entry of a fixed where, all of them; null for no entry.</summary>
    public static Expression? AllSame(Expression x, IEnumerable<KeyValuePair<string, JsonNode?>> entries)
    {
        Expression? all = null;
        foreach (var (name, value) in entries)
        {
            var property = x.Type.GetProperty(name)!;
            all = And(all, Same(x, property, EntityJson.Convert(property.PropertyType, value)));
        }
        return all;
    }

    /// <summary><c>values.Contains(x.Property)</c>; a property that is empty is in no list, and nothing is in an empty one.</summary>
    public static Expression In(Expression x, PropertyInfo property, IEnumerable<object> values)
    {
        var type = Plain(property.PropertyType);
        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
        foreach (var value in values) list.Add(Convert.ChangeType(value, type, CultureInfo.InvariantCulture));
        var member = Expression.Property(x, property);
        if (property.PropertyType == type) return Contains(type, list, member);
        return Expression.AndAlso(Expression.Property(member, "HasValue"), Contains(type, list, Expression.Property(member, "Value")));
    }

    private static Expression Contains(Type type, IList list, Expression member)
        => Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [type], Expression.Constant(list), member);

    /// <summary><c>x =&gt; condition</c>.</summary>
    public static Expression<Func<T, bool>> Where<T>(Expression condition, ParameterExpression x) => Expression.Lambda<Func<T, bool>>(condition, x);

    /// <summary><c>x =&gt; (object)x.Property</c>.</summary>
    public static Expression<Func<T, object?>> Value<T>(string property)
    {
        var x = Expression.Parameter(typeof(T), "x");
        return Expression.Lambda<Func<T, object?>>(Expression.Convert(Expression.Property(x, property), typeof(object)), x);
    }

    /// <summary>The rows by one property, descending with <c>-</c> before its name; <paramref name="then"/>: within the order they have.</summary>
    public static IQueryable<T> Ordered<T>(IQueryable<T> rows, string order, bool then = false)
    {
        var x = Expression.Parameter(typeof(T), "x");
        var by = Expression.Lambda(Expression.Property(x, order.TrimStart('-')), x);
        var method = (then ? nameof(Queryable.ThenBy) : nameof(Queryable.OrderBy)) + (order.StartsWith('-') ? "Descending" : "");
        return rows.Provider.CreateQuery<T>(Expression.Call(typeof(Queryable), method, [typeof(T), by.ReturnType], rows.Expression, Expression.Quote(by)));
    }

    /// <summary>Declares a column of a grid whose type is known at run time only.</summary>
    public static void Add<T>(GridFields<T> columns, string name, LambdaExpression selector, bool searchable = false)
        => typeof(GridFields<T>).GetMethod(nameof(GridFields<T>.Add))!.MakeGenericMethod(selector.ReturnType).Invoke(columns, [name, selector, searchable]);

    /// <summary>Declares a property of the row as a column of a grid, under its camel-cased name.</summary>
    public static void Add<T>(GridFields<T> columns, PropertyInfo property, bool searchable = false)
    {
        var x = Expression.Parameter(typeof(T), "x");
        Add(columns, EntityCatalog.Camel(property.Name), Expression.Lambda(Expression.Property(x, property), x), searchable);
    }

    /// <summary>Calls the static generic method of <paramref name="owner"/> for these types; what the method throws is thrown as it is.</summary>
    public static TResult Call<TResult>(Type owner, string method, Type[] types, params object?[] arguments)
        => (TResult)owner.GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(types)
            .Invoke(null, BindingFlags.DoNotWrapExceptions, null, arguments, null)!;
}
