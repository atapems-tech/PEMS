using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.ExceptionServices;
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
/// SCRUM-1051 (E1): <c>"none"</c> on a list navigation keeps the rows that have no related rows (<c>"Submissions": { "none": true }</c>), or none that match conditions on the related rows
/// (<c>"Submissions": { "none": { "ReviewCategory": "A" } }</c>). The related entity must be registered, and its conditions use the same grammar over <b>its</b> readable properties only.
/// It comes only from a definition's fixed <c>where</c> (the grid's address grammar has no such operator).
/// </summary>
public static class EntityFilters
{
    /// <summary>The operators of the object form of a fixed <c>where</c>. <c>in</c> and <c>notIn</c> take a list; the others one value.</summary>
    public static readonly IReadOnlySet<string> Operators = new HashSet<string>(StringComparer.Ordinal) { "eq", "ne", "gt", "gte", "lt", "lte", "in", "notIn", None };

    /// <summary>SCRUM-1051: the "has no related rows" test on a list navigation; it stands alone in its object.</summary>
    public const string None = "none";

    // the catalog the related entity of a "none" test is looked up in when the caller passes none: the product's (the one the providers are built with)
    private static readonly Lazy<EntityCatalog> ProductCatalog = new(EntityCatalog.Default);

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

    /// <summary>
    /// The rows that pass every filter. A filter on a property that is not readable, an unknown operator or a value that does not fit the property's type throws <see cref="GridQueryException"/>;
    /// so does a <c>"none"</c> test on anything but a list navigation to an entity of <paramref name="catalog"/> (the product's when omitted).
    /// </summary>
    public static IQueryable<T> Apply<T>(IQueryable<T> query, EntityRegistration entity, IReadOnlyList<GridFilter> filters, EntityCatalog? catalog = null) where T : class
    {
        if (filters.Count == 0) return query;
        var grid = filters.Where(f => f.Op != None).ToList();
        if (grid.Count > 0) query = query.ApplyGridFilters(new GridRequest(1, 1, [], grid, null), Fields<T>(entity));
        foreach (var f in filters.Where(f => f.Op == None)) query = query.Where(NoRelated<T>(entity, f, catalog));
        return query;
    }

    /// <summary>
    /// The same filters as one predicate (for a filtered measure, a count over a subset of the rows): <c>x =&gt; f1 &amp;&amp; f2 ...</c>; <c>null</c> when there is no filter. Refuses what
    /// <see cref="Apply{T}"/> refuses.
    /// </summary>
    public static Expression<Func<T, bool>>? Predicate<T>(EntityRegistration entity, IReadOnlyList<GridFilter> filters, EntityCatalog? catalog = null) where T : class
    {
        if (filters.Count == 0) return null;
        // the grid code builds one Where per filter; read them back from the query it builds over an empty source and join them under one parameter
        var expression = Apply(Enumerable.Empty<T>().AsQueryable(), entity, filters, catalog).Expression;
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
                    case None: filters.Add(new GridFilter(name, None, value is JsonObject conditions ? conditions.ToJsonString() : "")); break;   // the conditions on the related rows, read by NoRelated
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
    public static IReadOnlyList<DefinitionFieldError> Validate(EntityRegistration entity, JsonObject? where, string pointer, EntityCatalog? catalog = null)
    {
        var errors = new List<DefinitionFieldError>();
        if (where is null) return errors;
        foreach (var (name, node) in where)
        {
            var at = $"{pointer}/{name}";
            if (node is JsonObject test && test.ContainsKey(None)) { errors.AddRange(ValidateNone(entity, name, test, at, catalog)); continue; }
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

    /// <summary>
    /// Checks a <c>"none"</c> test: alone in its object, on a list navigation of the entity to a registered entity, with <c>true</c> or conditions that are a valid fixed <c>where</c> of the
    /// related entity (its readable properties only).
    /// </summary>
    private static IEnumerable<DefinitionFieldError> ValidateNone(EntityRegistration entity, string name, JsonObject test, string at, EntityCatalog? catalog)
    {
        if (test.Count != 1) return [new(at, "wrong-type", "Def_Err_Type", "'none' stands alone in its object.")];
        var related = Related(entity.ClrType, name, catalog, out _);
        if (related is null) return [new(at, "not-readable", "Def_Err_NotReadable", $"'{name}' is not a list of related rows of {entity.Name} whose entity is registered.")];
        return test[None] switch
        {
            JsonValue v when v.GetValueKind() == JsonValueKind.True => [],
            JsonObject conditions when conditions.Count > 0 => Validate(related, conditions, $"{at}/{None}", catalog),
            _ => [new($"{at}/{None}", "wrong-type", "Def_Err_Type", "'none' is true or the conditions on the related rows.")],
        };
    }

    /// <summary>The registration of the rows a list navigation of <paramref name="type"/> holds (<c>ICollection&lt;VDRSubmission&gt; Submissions</c>), or null when it is not one or not registered.</summary>
    private static EntityRegistration? Related(Type type, string name, EntityCatalog? catalog, out PropertyInfo? navigation)
    {
        navigation = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        var element = navigation is null || navigation.PropertyType == typeof(string) ? null
            : navigation.PropertyType.IsGenericType && navigation.PropertyType.GetGenericTypeDefinition() == typeof(IEnumerable<>) ? navigation.PropertyType.GetGenericArguments()[0]
            : navigation.PropertyType.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];
        if (element is null || !element.IsClass || element == typeof(string)) return null;
        var entities = catalog ?? ProductCatalog.Value;
        return entities.Names.Select(entities.Get).FirstOrDefault(e => e!.ClrType == element);
    }

    /// <summary><c>x =&gt; !x.Navigation.Any()</c>, or <c>!x.Navigation.Any(conditions)</c> with the conditions over the related entity's readable properties.</summary>
    private static Expression<Func<T, bool>> NoRelated<T>(EntityRegistration entity, GridFilter test, EntityCatalog? catalog) where T : class
    {
        var related = Related(typeof(T), test.Field, catalog, out var navigation)
            ?? throw new GridQueryException($"\"{test.Field}\" is not a list of related rows of {entity.Name} whose entity is registered.");
        var x = Expression.Parameter(typeof(T), "x");
        Expression rows = Expression.Property(x, navigation!);
        LambdaExpression? condition = null;
        if (!string.IsNullOrEmpty(test.Value))
        {
            var conditions = JsonNode.Parse(test.Value) as JsonObject ?? throw new GridQueryException("The conditions of 'none' are an object.");
            var filters = FromWhere(conditions).Concat(conditions.Where(c => !IsOperatorForm(c.Value)).Select(c => new GridFilter(c.Key, "eq", Text(c.Value)))).ToList();
            try { condition = (LambdaExpression?)typeof(EntityFilters).GetMethod(nameof(Predicate))!.MakeGenericMethod(related.ClrType).Invoke(null, [related, filters, catalog]); }
            catch (TargetInvocationException e) when (e.InnerException is not null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }   // a refused condition stays a GridQueryException
        }
        var any = condition is null
            ? Expression.Call(typeof(Enumerable), nameof(Enumerable.Any), [related.ClrType], rows)
            : Expression.Call(typeof(Enumerable), nameof(Enumerable.Any), [related.ClrType], rows, condition);
        return Expression.Lambda<Func<T, bool>>(Expression.Not(any), x);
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
