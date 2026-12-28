using System.Linq.Expressions;
using System.Reflection;

namespace PEMS.Web.Definitions;

/// <summary>The pieces of a query over a registered entity, whose type is known at run time only: each is built here once.</summary>
internal static class EntityExpressions
{
    public static Type Plain(Type type) => Nullable.GetUnderlyingType(type) ?? type;

    /// <summary>Whether a property of this type can hold no value.</summary>
    public static bool CanBeEmpty(Type type) => !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;

    public static Expression Same(Expression x, PropertyInfo property, object? value)
        => Expression.Equal(Expression.Property(x, property), Expression.Constant(value, property.PropertyType));

    public static Expression<Func<T, bool>> Where<T>(Expression condition, ParameterExpression x) => Expression.Lambda<Func<T, bool>>(condition, x);

    /// <summary>Calls the static generic method of <paramref name="owner"/> for these types; what the method throws is thrown as it is.</summary>
    public static TResult Call<TResult>(Type owner, string method, Type[] types, params object?[] arguments)
        => (TResult)owner.GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(types)
            .Invoke(null, BindingFlags.DoNotWrapExceptions, null, arguments, null)!;
}
