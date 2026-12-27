using System.Linq.Expressions;
using System.Reflection;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>The pieces of a query over a registered entity, whose type is known at run time only: each is built here once, for the grid, the options and the
/// writes.</summary>
internal static class EntityExpressions
{
    /// <summary>The type under Nullable.</summary>
    public static Type Plain(Type type) => Nullable.GetUnderlyingType(type) ?? type;

    /// <summary>Whether a property of this type can hold no value.</summary>
    public static bool CanBeEmpty(Type type) => !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;

    /// <summary><c>x.Property == value</c>.</summary>
    public static Expression Same(Expression x, PropertyInfo property, object? value)
        => Expression.Equal(Expression.Property(x, property), Expression.Constant(value, property.PropertyType));

    /// <summary><c>x =&gt; condition</c>.</summary>
    public static Expression<Func<T, bool>> Where<T>(Expression condition, ParameterExpression x) => Expression.Lambda<Func<T, bool>>(condition, x);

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
