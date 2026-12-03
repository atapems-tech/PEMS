using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1104: the filter grammar of the generic entity providers, shared by every provider that reads a registered entity. It is the grammar the data grid already speaks
/// (<see cref="GridFilter"/>, <c>?f.status=in:Open,Closed&amp;f.createdDate=gte:2026-01-01</c>), applied over the <b>readable</b> properties of the entity only: a filter on any other
/// property is refused (<see cref="GridQueryException"/>), never ignored and never applied to a hidden column. A fixed <c>where</c> of a definition may use the same operators as an object:
/// <c>"where": { "IsActive": true, "Status": { "notIn": ["Closed", "Completed"] }, "Priority": { "ne": "Low" }, "CreatedDate": { "gte": "2026-01-01" } }</c>;
/// <c>"$now"</c> as the value of an operator is the time of the read (<c>"DueDate": { "lt": "$now" }</c>). A plain value stays equality, exactly as before.
/// </summary>
public static class EntityFilters
{
    /// <summary>The operators of the object form of a fixed <c>where</c>. <c>in</c> and <c>notIn</c> take a list; the others one value.</summary>
    public static readonly IReadOnlySet<string> Operators = new HashSet<string>(StringComparer.Ordinal) { "eq", "ne", "gt", "gte", "lt", "lte", "in", "notIn" };

    /// <summary>The fields a filter may name: every readable property of the entity (the key included) under its camel-cased name; names are matched without regard to case, so a definition's PascalCase name works too.</summary>
    public static GridFields<T> Fields<T>(EntityRegistration entity) where T : class
    {
        var fields = new GridFields<T>();
        var add = typeof(GridFields<T>).GetMethod(nameof(GridFields<T>.Add))!;
        foreach (var name in entity.Readable.OrderBy(n => n, StringComparer.Ordinal))
        {
            var pi = typeof(T).GetProperty(name);
            if (pi is null) continue;
            var p = Expression.Parameter(typeof(T), "x");
            add.MakeGenericMethod(pi.PropertyType).Invoke(fields, [EntityCatalog.Camel(name), Expression.Lambda(Expression.Property(p, pi), p), false]);
        }
        fields.TieBreak(EntityCatalog.Camel(entity.KeyProperty));
        return fields;
    }

    /// <summary>The rows that pass every filter. A filter on a property that is not readable, an unknown operator or a value that does not fit the property's type throws <see cref="GridQueryException"/>.</summary>
    public static IQueryable<T> Apply<T>(IQueryable<T> query, EntityRegistration entity, IReadOnlyList<GridFilter> filters) where T : class
        => filters.Count == 0 ? query : query.ApplyGridFilters(new GridRequest(1, 1, [], filters, null), Fields<T>(entity));

    /// <summary>
    /// The same filters as one predicate (for a filtered measure, a count over a subset of the rows): <c>x =&gt; f1 &amp;&amp; f2 ...</c>; <c>null</c> when there is no filter. Refuses what
    /// <see cref="Apply{T}"/> refuses.
    /// </summary>
    public static Expression<Func<T, bool>>? Predicate<T>(EntityRegistration entity, IReadOnlyList<GridFilter> filters) where T : class
    {
        if (filters.Count == 0) return null;
        // the grid code builds one Where per filter; read them back from the query it builds over an empty source and join them under one parameter
        var expression = Apply(Enumerable.Empty<T>().AsQueryable(), entity, filters).Expression;
        var x = Expression.Parameter(typeof(T), "x");
        Expression? body = null;
        while (expression is MethodCallExpression { Method.Name: nameof(Queryable.Where) } call)
        {
            var lambda = (LambdaExpression)((UnaryExpression)call.Arguments[1]).Operand;
            var part = new Rebind(lambda.Parameters[0], x).Visit(lambda.Body);
            body = body is null ? part : Expression.AndAlso(part, body);
            expression = call.Arguments[0];
        }
        return body is null ? null : Expression.Lambda<Func<T, bool>>(body, x);
    }

    /// <summary>The body of <paramref name="predicate"/> over the parameter <paramref name="x"/> of another expression (to project it as a column, a filtered measure).</summary>
    public static Expression Inline<T>(Expression<Func<T, bool>> predicate, ParameterExpression x) => new Rebind(predicate.Parameters[0], x).Visit(predicate.Body);

    /// <summary>
    /// The object-form conditions of a fixed <c>where</c> as filters (<c>{ "Status": { "notIn": ["Closed", "Completed"] } }</c> becomes two <c>ne</c> filters); plain values are left to the caller's
    /// equality, exactly as before. Call <see cref="Validate"/> first: this assumes a valid object.
    /// </summary>
    public static IReadOnlyList<GridFilter> FromWhere(JsonObject? where)
    {
        var filters = new List<GridFilter>();
        if (where is null) return filters;
        foreach (var (name, node) in where)
        {
            if (node is not JsonObject ops) continue;
            foreach (var (op, value) in ops)
                switch (op)
                {
                    case "in": filters.Add(new GridFilter(name, "in", string.Join(',', Values(value)))); break;
                    case "notIn": filters.AddRange(Values(value).Select(v => new GridFilter(name, "ne", v))); break;
                    default: filters.Add(new GridFilter(name, op, Text(value) is "$now" ? DateTime.Now.ToString("o", CultureInfo.InvariantCulture) : Text(value))); break;
                }
        }
        return filters;
    }

    /// <summary>True when the value of a fixed <c>where</c> entry is the object form (operators) rather than a plain value.</summary>
    public static bool IsOperatorForm(JsonNode? node) => node is JsonObject;

    /// <summary>
    /// Checks a fixed <c>where</c>: every name a readable property, a plain value that fits its type, an object form with known operators, a list for <c>in</c>/<c>notIn</c> (1 to 100 values without a comma),
    /// and no ordering operator on a text or yes/no property.
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> Validate(EntityRegistration entity, JsonObject? where, string pointer)
    {
        var errors = new List<DefinitionFieldError>();
        if (where is null) return errors;
        foreach (var (name, node) in where)
        {
            var at = $"{pointer}/{name}";
            var pi = entity.Readable.Contains(name) ? entity.ClrType.GetProperty(name) : null;
            if (pi is null) { errors.Add(new(at, "not-readable", "Def_Err_NotReadable", $"'{name}' is not a readable property of {entity.Name}.")); continue; }
            var under = Nullable.GetUnderlyingType(pi.PropertyType) ?? pi.PropertyType;
            if (node is not JsonObject ops)
            {
                if (EntityJson.Convert(pi.PropertyType, node) is EntityJson.NotConvertible) errors.Add(new(at, "not-readable", "Def_Err_NotReadable", $"The value of '{name}' does not fit its type."));
                continue;
            }
            if (ops.Count == 0) errors.Add(new(at, "required", "Def_Err_Required", "An operator object needs at least one operator."));
            foreach (var (op, value) in ops)
            {
                var opAt = $"{at}/{op}";
                if (!Operators.Contains(op)) { errors.Add(new(opAt, "unknown-operator", "Def_Err_Type", $"The operator is one of: {string.Join(", ", Operators)}.")); continue; }
                if (op is "gt" or "gte" or "lt" or "lte" && (under == typeof(string) || under == typeof(bool)))
                    errors.Add(new(opAt, "wrong-type", "Def_Err_Type", $"'{op}' compares numbers and dates, not '{name}'."));
                if (op is "in" or "notIn")
                {
                    var list = value as JsonArray;
                    if (list is null || list.Count is 0 or > 100 || Values(list).Any(v => v.Contains(',')))
                        errors.Add(new(opAt, "wrong-type", "Def_Err_Type", $"'{op}' takes a list of 1 to 100 values without a comma."));
                    else if (Values(list).Any(v => EntityJson.Convert(pi.PropertyType, v) is EntityJson.NotConvertible or null))
                        errors.Add(new(opAt, "not-readable", "Def_Err_NotReadable", $"A value of '{op}' does not fit the type of '{name}'."));
                }
                else if (value is not JsonValue || EntityJson.Convert(pi.PropertyType, value) is EntityJson.NotConvertible or null)
                    errors.Add(new(opAt, "not-readable", "Def_Err_NotReadable", $"The value of '{op}' does not fit the type of '{name}'."));
            }
        }
        return errors;
    }

    private static IEnumerable<string> Values(JsonNode? node) => node is JsonArray a ? a.Select(Text) : [];

    private static string Text(JsonNode? node) => node switch
    {
        null => "",
        JsonValue v when v.GetValueKind() == JsonValueKind.String => (string)v!,
        _ => node.ToJsonString(),
    };

    private sealed class Rebind(ParameterExpression from, Expression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
