using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;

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
/// SCRUM-1177 (B9): a name may be a path through a reference navigation to a registered entity, <c>"Crew.IsActive": true</c> on CrewMember; it is allowed only when the navigation's key
/// (<c>CrewId</c>) is readable on this entity and the field is readable on the related one, and the rest of the path speaks this grammar over the related entity. The signed-in user's
/// values <c>"$user.employeeId"</c>, <c>"$user.name"</c> and (SCRUM-1054) <c>"$user.id"</c>, the application user id, are allowed as the value of a fixed <c>where</c> (plain, <c>eq</c> or <c>ne</c>): they are resolved on the server
/// (<see cref="SignedInUser"/>), never read from the address, and a user without the value matches nothing (<c>eq</c>) or everything (<c>ne</c>).
/// A computed comparison of fields of the same row is the entry <c>"$expr"</c>: an expression of the expression language over the readable properties
/// (<c>"$expr": "OnHandQuantity - ReservedQuantity &lt;= ReorderPoint"</c>), run by the database through <see cref="CompiledExpression.ToLinq"/>; a part the database cannot run the way
/// the expression engine does is refused when the definition is checked (<c>not-translatable</c>). It comes only from a definition's fixed <c>where</c>.
/// </summary>
public static class EntityFilters
{
    /// <summary>The operators of the object form of a fixed <c>where</c>. <c>in</c> and <c>notIn</c> take a list; the others one value.</summary>
    public static readonly IReadOnlySet<string> Operators = new HashSet<string>(StringComparer.Ordinal) { "eq", "ne", "gt", "gte", "lt", "lte", "in", "notIn", None, IsNull, EntityFilterDays.BeforeDayEnd, EntityFilterDays.AfterDayStart };   // SCRUM-1250 (ERP round 1): the two day operators, see EntityFilterDays

    /// <summary>SCRUM-1194: the null test of a fixed <c>where</c>: <c>"RelatedDocumentId": { "null": true }</c> keeps the rows without a value, <c>false</c> the rows with one (a property that can be empty).</summary>
    public const string IsNull = "null";

    /// <summary>
    /// SCRUM-1194: the OR group of a fixed <c>where</c>: <c>"$or": [ { "RelatedDocumentId": { "null": true } }, { "RelatedDocumentId": "param:id" } ]</c> keeps the rows that pass one of 2 to 10
    /// branches; each branch is a fixed <c>where</c> of the same grammar (its entries ANDed, no <c>"$or"</c> inside). The rest of the where is ANDed with the group as before.
    /// </summary>
    public const string OrKey = "$or";

    // SCRUM-1194: the filter FromWhere makes of an OR group; its value is the branches as JSON. It is not an operator a definition or the address can name
    internal const string Or = "or";

    /// <summary>
    /// SCRUM-1194: a value read through another registered entity, as the value of <c>eq</c> or <c>ne</c> in the where of an entity grid or options list:
    /// <c>"ProjectId": { "eq": { "entity": "MasterDocumentRegister", "key": "param:mdbId", "property": "ProjectId" } }</c> is the ProjectId of the MDB whose key the request gives. The row is read
    /// with that entity's own read right (or a read grant that covers the key and the property) and its row scope; no row, no right or no value reads no row (fail closed).
    /// </summary>
    public static bool IsLookup(JsonNode? node) => node is JsonObject o && o.Count == 3 && o.ContainsKey("entity") && o.ContainsKey("key") && o.ContainsKey("property");

    /// <summary>SCRUM-1194: the entry names of a fixed where, with the entries of the branches of an OR group in place of <c>"$or"</c> (the properties a where reads, for a rights check).</summary>
    public static IEnumerable<string> EntryNames(JsonObject? where)
        => where?.SelectMany(w => w.Key == OrKey && w.Value is JsonArray branches ? branches.OfType<JsonObject>().SelectMany(b => b.Select(c => c.Key)) : new[] { w.Key }) ?? [];

    /// <summary>SCRUM-1194: true when a lookup (<see cref="IsLookup"/>) appears anywhere in <paramref name="node"/>.</summary>
    public static bool HasLookup(JsonNode? node) => node switch
    {
        JsonObject o => IsLookup(o) || o.Any(e => HasLookup(e.Value)),
        JsonArray a => a.Any(HasLookup),
        _ => false,
    };

    /// <summary>
    /// SCRUM-1194: <paramref name="where"/> with every lookup replaced by the value <paramref name="read"/> gives for it (the entity, the bound key, the property); null when one gives none, and the
    /// caller then reads no row. Call after <see cref="BindParams"/>, so the key is the request's value.
    /// </summary>
    public static async Task<JsonObject?> ResolveLookupsAsync(JsonObject where, Func<string, string, string, Task<string?>> read)
    {
        var missing = false;
        async Task<JsonNode?> Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject o when IsLookup(o):
                    var value = await read(Text(o["entity"]), Text(o["key"]), Text(o["property"]));
                    if (value is null) missing = true;
                    return value is null ? null : JsonValue.Create(value);
                case JsonObject o:
                    var copy = new JsonObject();
                    foreach (var (k, v) in o) copy[k] = await Walk(v);
                    return copy;
                case JsonArray a:
                    var items = new List<JsonNode?>();
                    foreach (var item in a) items.Add(await Walk(item));
                    return new JsonArray(items.ToArray());
                default:
                    return node?.DeepClone();
            }
        }
        var resolved = (JsonObject)(await Walk(where))!;
        return missing ? null : resolved;
    }

    /// <summary>SCRUM-1051: the "has no related rows" test on a list navigation; it stands alone in its object.</summary>
    public const string None = "none";

    /// <summary>SCRUM-1177: the signed-in user's employee id and user name as a value of a fixed <c>where</c>, resolved on the server by <see cref="SignedInUser"/>.</summary>
    public const string UserEmployeeId = "$user.employeeId", UserName = "$user.name";

    /// <summary>
    /// SCRUM-1191 (E1): the prefix of a page or form parameter as a value of a fixed <c>where</c> (<c>"DocumentId": "param:documentId"</c>), bound on the server by <see cref="BindParams"/>
    /// from what the request names (the url filter of a grid, the query of an options list); a parameter the request does not give reads no row.
    /// SCRUM-1105 (B5): <c>"param:&lt;name&gt;?"</c> is an optional parameter: bound the same way when the request gives it, and when it is missing or blank only the condition that holds it is
    /// dropped (a project filter that applies when a project is chosen); a required parameter next to it still reads no row when missing.
    /// </summary>
    public const string ParamPrefix = "param:";

    /// <summary>SCRUM-1105 (B5): the suffix of an optional parameter (<c>"param:projectId?"</c>).</summary>
    public const string OptionalParamSuffix = "?";

    /// <summary>SCRUM-1054 (B10): the signed-in user's application user id (<c>AssignedByApplicationUserId = "$user.id"</c>), resolved on the server like the others.</summary>
    public const string UserId = "$user.id";

    // SCRUM-1177: the filter a fixed where gives for a signed-in user value the user does not have; it keeps no row. FromWhere makes it; it is not an operator a definition can name
    internal const string Nothing = "nothing";

    /// <summary>SCRUM-1177: the entry of a fixed <c>where</c> that holds a computed comparison (an expression over the readable properties that gives true or false).</summary>
    public const string ComputedKey = "$expr";

    // SCRUM-1177: the filter FromWhere makes of a computed comparison; its value is the expression. It is not an operator a definition or the address can name
    internal const string Computed = "computed";

    // the catalog the related entity of a "none" test is looked up in when the caller passes none: the product's (the one the providers are built with)
    private static readonly Lazy<EntityCatalog> ProductCatalog = new(EntityCatalog.Default);

    /// <summary>The fields a filter may name: every readable property of the entity (the key included) under its camel-cased name; names are matched without regard to case, so a definition's PascalCase name works too.</summary>
    /// <remarks>SCRUM-1171: <paramref name="readable"/> is the user's readable set (<see cref="EntityAccess.ReadableAsync"/>): under a read grant only the granted fields may be filtered.</remarks>
    public static GridFields<T> Fields<T>(EntityRegistration entity, IReadOnlySet<string>? readable = null) where T : class
    {
        var fields = new GridFields<T>();
        var add = typeof(GridFields<T>).GetMethod(nameof(GridFields<T>.Add))!;
        foreach (var pi in ReadableProperties(typeof(T), entity, readable))
        {
            var p = Expression.Parameter(typeof(T), "x");
            add.MakeGenericMethod(pi.PropertyType).Invoke(fields, [EntityCatalog.Camel(pi.Name), Expression.Lambda(Expression.Property(p, pi), p), false]);
        }
        fields.TieBreak(EntityCatalog.Camel(entity.KeyProperty));
        return fields;
    }

    // the readable properties of the row type (the user's readable set under a read grant): the fields a filter may name, and the names a computed comparison may read
    private static IEnumerable<PropertyInfo> ReadableProperties(Type type, EntityRegistration entity, IReadOnlySet<string>? readable)
        => (readable ?? entity.Readable).OrderBy(n => n, StringComparer.Ordinal).Select(n => type.GetProperty(n)).OfType<PropertyInfo>();

    /// <summary>
    /// The rows that pass every filter. A filter on a property that is not readable, an unknown operator or a value that does not fit the property's type throws <see cref="GridQueryException"/>;
    /// so does a <c>"none"</c> test on anything but a list navigation to an entity of <paramref name="catalog"/> (the product's when omitted).
    /// SCRUM-1171: <paramref name="readable"/> is the user's readable set; under a read grant only the granted fields filter, and a <c>"none"</c> test (a navigation, never granted) is refused.
    /// </summary>
    public static IQueryable<T> Apply<T>(IQueryable<T> query, EntityRegistration entity, IReadOnlyList<GridFilter> filters, EntityCatalog? catalog = null, IReadOnlySet<string>? readable = null) where T : class
    {
        if (filters.Count == 0) return query;
        if (filters.Any(f => f.Op == Nothing)) return query.Where(Expression.Lambda<Func<T, bool>>(Expression.Constant(false), Expression.Parameter(typeof(T), "x")));
        // SCRUM-1171: under a read grant a path and a "none" test (both go through a navigation, never granted) are refused
        if (readable is not null && !ReferenceEquals(readable, entity.Readable) && filters.FirstOrDefault(f => f.Op == None || IsPath(f.Field)) is { } navigation)
            throw new GridQueryException($"'{navigation.Field}' is not readable under this permission.");
        var grid = filters.Where(f => f.Op is not (None or Computed or IsNull or Or) && !IsPath(f.Field)).ToList();
        if (grid.Count > 0) query = query.ApplyGridFilters(new GridRequest(1, 1, [], grid, null), Fields<T>(entity, readable));
        foreach (var f in filters.Where(f => IsPath(f.Field))) query = query.Where(Through<T>(entity, f, catalog));
        foreach (var f in filters.Where(f => f.Op == None && !IsPath(f.Field))) query = query.Where(NoRelated<T>(entity, f, catalog));
        foreach (var f in filters.Where(f => f.Op == Computed && !IsPath(f.Field))) query = query.Where(Comparison<T>(entity, f.Value, readable));
        foreach (var f in filters.Where(f => f.Op == IsNull && !IsPath(f.Field))) query = query.Where(NullTest<T>(entity, f, readable));   // SCRUM-1194
        foreach (var f in filters.Where(f => f.Op == Or)) query = query.Where(AnyOf<T>(entity, f, catalog, readable));                       // SCRUM-1194
        return query;
    }

    /// <summary>
    /// The same filters as one predicate (for a filtered measure, a count over a subset of the rows): <c>x =&gt; f1 &amp;&amp; f2 ...</c>; <c>null</c> when there is no filter. Refuses what
    /// <see cref="Apply{T}"/> refuses.
    /// </summary>
    public static Expression<Func<T, bool>>? Predicate<T>(EntityRegistration entity, IReadOnlyList<GridFilter> filters, EntityCatalog? catalog = null, IReadOnlySet<string>? readable = null) where T : class
    {
        if (filters.Count == 0) return null;
        // the grid code builds one Where per filter; read them back from the query it builds over an empty source and join them under one parameter
        var expression = Apply(Enumerable.Empty<T>().AsQueryable(), entity, filters, catalog, readable).Expression;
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
    /// The conditions of a fixed <c>where</c> that this grammar applies, as filters: the object form (<c>{ "Status": { "notIn": ["Closed", "Completed"] } }</c> becomes two <c>ne</c> filters),
    /// and (SCRUM-1177) a plain value on a path (<c>"Crew.IsActive": true</c>) or a signed-in user value (<c>"EmployeeId": "$user.employeeId"</c>) as <c>eq</c>. The other plain values are left
    /// to the caller's equality, exactly as before (<see cref="IsFilterForm"/> tells them apart). The user values come from <paramref name="user"/>; without it they match nothing.
    /// Call <see cref="Validate"/> first: this assumes a valid object.
    /// </summary>
    public static IReadOnlyList<GridFilter> FromWhere(JsonObject? where, SignedInUser? user = null)
    {
        var filters = new List<GridFilter>();
        if (where is null) return filters;
        foreach (var (name, node) in where)
        {
            if (IsComputed(name)) { filters.Add(new GridFilter(name, Computed, Text(node))); continue; }
            // SCRUM-1194: the branches of an OR group, with the user values written in (AnyOf has no user)
            if (name == OrKey) { filters.Add(new GridFilter(name, Or, new JsonArray((node as JsonArray ?? []).Select(b => (JsonNode?)(b is JsonObject branch ? WithUser(branch, user) : b?.DeepClone())).ToArray()).ToJsonString())); continue; }
            if (node is not JsonObject ops)
            {
                if (IsUserValue(node) || IsPath(name)) Add(filters, name, "eq", Text(node), user);
                continue;
            }
            foreach (var (op, value) in ops)
                switch (op)
                {
                    case "in": filters.Add(new GridFilter(name, "in", string.Join(',', Values(value)))); break;
                    case "notIn": filters.AddRange(Values(value).Select(v => new GridFilter(name, "ne", v))); break;
                    // the conditions on the related rows, read by NoRelated; the user values in them are resolved here (NoRelated has no user)
                    case None: filters.Add(new GridFilter(name, None, value is JsonObject conditions ? WithUser(conditions, user).ToJsonString() : "")); break;
                    case IsNull: filters.Add(new GridFilter(name, IsNull, value is JsonValue nv && nv.GetValueKind() == JsonValueKind.False ? "false" : "true")); break;   // SCRUM-1194
                    // SCRUM-1250 (ERP round 1): a day operator is a comparison with the start of that day or of the next; a value that is not a day keeps no row
                    case EntityFilterDays.BeforeDayEnd or EntityFilterDays.AfterDayStart: filters.Add(EntityFilterDays.Filter(name, op, Text(value), DateTime.Today) ?? new GridFilter(name, Nothing, "")); break;
                    default: Add(filters, name, op, Text(value), user); break;
                }
        }
        return filters;
    }

    /// <summary>True when the value of a fixed <c>where</c> entry is the object form (operators) rather than a plain value.</summary>
    public static bool IsOperatorForm(JsonNode? node) => node is JsonObject;

    /// <summary>
    /// SCRUM-1177: true when <see cref="FromWhere"/> turns the entry into filters: the object form, a path (<c>Crew.IsActive</c>) or a signed-in user value. A caller that applies the other
    /// plain values as equality itself skips these.
    /// </summary>
    public static bool IsFilterForm(string name, JsonNode? node) => node is JsonObject || IsPath(name) || IsUserValue(node) || IsComputed(name) || name == OrKey;

    /// <summary>SCRUM-1177: true for the value <c>"$user.employeeId"</c> or <c>"$user.name"</c>.</summary>
    public static bool IsUserValue(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String && (string)v! is UserEmployeeId or UserName or UserId;

    /// <summary>SCRUM-1191: true for a parameter value <c>"param:&lt;name&gt;"</c>; SCRUM-1105: or an optional one, <c>"param:&lt;name&gt;?"</c>.</summary>
    public static bool IsParamValue(JsonNode? node) => ParamOf(node) is not null;

    /// <summary>SCRUM-1105 (B5): the name of a parameter value and whether it is optional (<c>"param:projectId?"</c>); null for any other value or a parameter without a name.</summary>
    public static (string Name, bool Optional)? ParamOf(JsonNode? node)
    {
        if (node is not JsonValue v || v.GetValueKind() != JsonValueKind.String || (string)v! is not { } s || !s.StartsWith(ParamPrefix, StringComparison.Ordinal)) return null;
        var name = s[ParamPrefix.Length..];
        var optional = name.EndsWith(OptionalParamSuffix, StringComparison.Ordinal);
        if (optional) name = name[..^OptionalParamSuffix.Length];
        return name.Length > 0 ? (name, optional) : null;
    }

    /// <summary>SCRUM-1191: true when a parameter value appears anywhere in <paramref name="node"/> (a where, an operator object, a list, the conditions of a "none" test).</summary>
    public static bool HasParam(JsonNode? node) => node switch
    {
        JsonObject o => o.Any(e => HasParam(e.Value)),
        JsonArray a => a.Any(HasParam),
        _ => IsParamValue(node),
    };

    /// <summary>
    /// SCRUM-1191 (E1): <paramref name="where"/> with every parameter value replaced by the request's value (<paramref name="value"/> gives it by name). A plain value of an entry becomes
    /// <c>{ "eq": value }</c>, so it goes through this grammar and the text conversion of the grid filters; a value inside an operator, a list or a "none" test is replaced where it stands.
    /// The same object when it names no parameter; null when a parameter it names is missing or blank, and the caller then reads no row (fail closed).
    /// SCRUM-1105 (B5): a missing or blank OPTIONAL parameter (<c>"param:projectId?"</c>) drops only the smallest condition that holds it: the entry of a plain value, the operator it is the
    /// value of, or the whole list of an <c>in</c> / <c>notIn</c>; an operator object (or the conditions of a "none" test) left empty drops in turn. The rest of the where stays.
    /// Inside a "none" test a dropped condition narrows the result: fewer conditions on the related rows match more of them, so fewer rows pass. That is intended (the same as the
    /// definition without that condition). SCRUM-1194: an OR branch takes required parameters only (<see cref="Validate"/>), since a dropped branch would drop the whole group and widen it.
    /// </summary>
    public static JsonObject? BindParams(JsonObject? where, Func<string, string?> value)
    {
        if (where is null || !HasParam(where)) return where;
        var missing = false;
        // Drop: the node held a missing optional parameter, so the condition it belongs to is left out
        (JsonNode? Node, bool Drop) Bind(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject o:
                    var copy = new JsonObject();
                    foreach (var (k, v) in o)
                    {
                        // SCRUM-1250 (ERP round 1): a missing optional parameter of a day operator is today, not a dropped condition (EntityFilterDays)
                        if (EntityFilterDays.Is(k) && ParamOf(v) is { } dayParam && dayParam.Optional && string.IsNullOrWhiteSpace(value(dayParam.Name))) { copy[k] = EntityFilterDays.Today; continue; }
                        var b = Bind(v);
                        if (!b.Drop) copy[k] = b.Node;
                    }
                    return o.Count > 0 && copy.Count == 0 ? (null, true) : (copy, false);
                case JsonArray a:
                    var items = a.Select(Bind).ToList();
                    return items.Any(i => i.Drop) ? (null, true) : (new JsonArray(items.Select(i => i.Node).ToArray()), false);
                default:
                    if (ParamOf(node) is not { } param) return (node?.DeepClone(), false);
                    var text = value(param.Name);
                    if (!string.IsNullOrWhiteSpace(text)) return (JsonValue.Create(text.Trim()), false);
                    if (param.Optional) return (null, true);
                    missing = true;
                    return (null, false);
            }
        }
        var bound = new JsonObject();
        foreach (var (name, node) in where)
        {
            var b = Bind(node);
            if (b.Drop) continue;
            bound[name] = IsParamValue(node) ? new JsonObject { ["eq"] = b.Node } : b.Node;
        }
        return missing ? null : bound;
    }

    /// <summary>
    /// SCRUM-1301: <paramref name="where"/> as the run reads it once the request gives every required parameter, for a rights check that has no request yet: a missing required parameter keeps its
    /// condition (with its own name as the value, which no check of rights reads), a missing optional one drops it as <see cref="BindParams"/> does. With every required parameter given it is
    /// what <see cref="BindParams"/> gives. Never read rows with it.
    /// </summary>
    public static JsonObject? BindForRights(JsonObject? where, Func<string, string?> value)
    {
        var required = RequiredParams(where).ToHashSet(StringComparer.Ordinal);
        return BindParams(where, name => value(name) is { } given && !string.IsNullOrWhiteSpace(given) ? given : required.Contains(name) ? name : null);
    }

    private static IEnumerable<string> RequiredParams(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(e => RequiredParams(e.Value)),
        JsonArray a => a.SelectMany(n => RequiredParams(n)),
        _ => ParamOf(node) is { } param && !param.Optional ? new[] { param.Name } : Array.Empty<string>(),
    };

    private static bool IsPath(string name) => name.Contains('.');

    // "$expr", or a path to it ("Crew.$expr": a computed comparison of the related row)
    private static bool IsComputed(string name) => name == ComputedKey || name.EndsWith("." + ComputedKey, StringComparison.Ordinal);

    // one value of a fixed where: "$now" is the time of the read; a user value is the signed-in user's, and a user without it gets the filter that keeps nothing (eq) or no filter (ne)
    private static void Add(List<GridFilter> filters, string name, string op, string text, SignedInUser? user)
    {
        if (text is "$now") { filters.Add(new GridFilter(name, op, DateTime.Now.ToString("o", CultureInfo.InvariantCulture))); return; }
        if (text is not (UserEmployeeId or UserName or UserId)) { filters.Add(new GridFilter(name, op, text)); return; }
        var value = user?.Value(text);
        if (value is not null) filters.Add(new GridFilter(name, op, value));
        else if (op != "ne") filters.Add(new GridFilter(name, Nothing, ""));
    }

    // the conditions of a "none" test with the user values the user has written in (the ones the user does not have stay, and match nothing there)
    private static JsonObject WithUser(JsonObject conditions, SignedInUser? user)
    {
        var copy = (JsonObject)conditions.DeepClone();
        foreach (var (name, node) in conditions)
        {
            if (name == OrKey && node is JsonArray branches) { copy[name] = new JsonArray(branches.Select(b => (JsonNode?)(b is JsonObject branch ? WithUser(branch, user) : b?.DeepClone())).ToArray()); continue; }   // SCRUM-1194
            if (IsUserValue(node) && user?.Value((string)node!) is { } plain) copy[name] = plain;
            else if (node is JsonObject ops)
                foreach (var (op, value) in ops)
                    if (IsUserValue(value) && user?.Value((string)value!) is { } v) ((JsonObject)copy[name]!)[op] = v;
        }
        return copy;
    }

    /// <summary>
    /// Checks a fixed <c>where</c>: every name a readable property, a plain value that fits its type, an object form with known operators, a list for <c>in</c>/<c>notIn</c> (1 to 100 values without a comma),
    /// and no ordering operator on a text or yes/no property. SCRUM-1191: with <paramref name="allowParams"/> (the where of an entity grid or an options list) a value may be a parameter
    /// <c>"param:&lt;name&gt;"</c>, checked against the type when the request gives it; elsewhere such a text is an ordinary value, as before.
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> Validate(EntityRegistration entity, JsonObject? where, string pointer, EntityCatalog? catalog = null, bool allowParams = false)
    {
        var errors = new List<DefinitionFieldError>();
        if (where is null) return errors;
        foreach (var (name, node) in where)
        {
            var at = $"{pointer}/{name}";
            if (name == OrKey) { errors.AddRange(ValidateOr(entity, node, at, catalog, allowParams)); continue; }   // SCRUM-1194
            if (IsPath(name)) { errors.AddRange(ValidatePath(entity, name, node, at, catalog, allowParams)); continue; }
            if (name == ComputedKey) { errors.AddRange(ValidateComputed(entity, node, at)); continue; }
            if (node is JsonObject test && test.ContainsKey(None)) { errors.AddRange(ValidateNone(entity, name, test, at, catalog, allowParams)); continue; }
            var pi = entity.Readable.Contains(name) ? entity.ClrType.GetProperty(name) : null;
            if (pi is null) { errors.Add(new(at, "not-readable", "Def_Err_NotReadable", $"'{name}' is not a readable property of {entity.Name}.")); continue; }
            var under = Nullable.GetUnderlyingType(pi.PropertyType) ?? pi.PropertyType;
            if (node is not JsonObject ops)
            {
                if (allowParams && IsParamValue(node)) { }   // SCRUM-1191: a parameter, converted to the property's type when the request gives it
                else if (IsUserValue(node)) { if (!FitsUserValue(under, (string)node!)) errors.Add(UserValueError(at, name, (string)node!)); }
                else if (EntityJson.Convert(pi.PropertyType, node) is EntityJson.NotConvertible) errors.Add(new(at, "not-readable", "Def_Err_NotReadable", $"The value of '{name}' does not fit its type."));
                continue;
            }
            if (ops.Count == 0) errors.Add(new(at, "required", "Def_Err_Required", "An operator object needs at least one operator."));
            foreach (var (op, value) in ops)
            {
                var opAt = $"{at}/{op}";
                if (!Operators.Contains(op)) { errors.Add(new(opAt, "unknown-operator", "Def_Err_Type", $"The operator is one of: {string.Join(", ", Operators)}.")); continue; }
                if (op == IsNull)   // SCRUM-1194
                {
                    if (value is not JsonValue nv || nv.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) errors.Add(new(opAt, "wrong-type", "Def_Err_Type", "'null' is true (no value) or false (a value)."));
                    else if (pi.PropertyType.IsValueType && Nullable.GetUnderlyingType(pi.PropertyType) is null) errors.Add(new(opAt, "wrong-type", "Def_Err_Type", $"'{name}' always has a value, so 'null' cannot test it."));
                    continue;
                }
                if (EntityFilterDays.Is(op))   // SCRUM-1250 (ERP round 1)
                {
                    if (EntityFilterDays.Check(under, value, allowParams) is { } wrongDay) errors.Add(new(opAt, "wrong-type", "Def_Err_Type", wrongDay));
                    continue;
                }
                if (IsLookup(value))   // SCRUM-1194: a value read through another entity
                {
                    if (op is not ("eq" or "ne")) errors.Add(new(opAt, "wrong-type", "Def_Err_Type", $"A value read through another entity goes with 'eq' or 'ne', not '{op}'."));
                    else errors.AddRange(ValidateLookup((JsonObject)value!, under, name, opAt, catalog, allowParams));
                    continue;
                }
                if (op is "gt" or "gte" or "lt" or "lte" && (under == typeof(string) || under == typeof(bool)))
                    errors.Add(new(opAt, "wrong-type", "Def_Err_Type", $"'{op}' compares numbers and dates, not '{name}'."));
                if (op is "in" or "notIn")
                {
                    var list = value as JsonArray;
                    if (list is null || list.Count is 0 or > 100 || Values(list).Any(v => v.Contains(',')))
                        errors.Add(new(opAt, "wrong-type", "Def_Err_Type", $"'{op}' takes a list of 1 to 100 values without a comma."));
                    else if (Values(list).Any(v => !(allowParams && v.StartsWith(ParamPrefix, StringComparison.Ordinal)) && EntityJson.Convert(pi.PropertyType, v) is EntityJson.NotConvertible or null))
                        errors.Add(new(opAt, "not-readable", "Def_Err_NotReadable", $"A value of '{op}' does not fit the type of '{name}'."));
                }
                else if (allowParams && IsParamValue(value)) { }   // SCRUM-1191: a parameter, converted when the request gives it
                else if (IsUserValue(value))
                {
                    if (op is not ("eq" or "ne")) errors.Add(new(opAt, "wrong-type", "Def_Err_Type", $"A signed-in user value goes with 'eq' or 'ne', not '{op}'."));
                    else if (!FitsUserValue(under, (string)value!)) errors.Add(UserValueError(opAt, name, (string)value!));
                }
                else if (value is not JsonValue || EntityJson.Convert(pi.PropertyType, value) is EntityJson.NotConvertible or null)
                    errors.Add(new(opAt, "not-readable", "Def_Err_NotReadable", $"The value of '{op}' does not fit the type of '{name}'."));
            }
        }
        return errors;
    }

    // the employee id and the user id go into a whole-number property, the user name into a text property
    /// <summary>Whether a signed-in user value fits a property of the type <paramref name="under"/> (the type under Nullable); SCRUM-1064: the write values of <c>defaults</c> and <c>transform</c> use it too.</summary>
    internal static bool FitsUserValue(Type under, string value) => value is UserEmployeeId or UserId ? under == typeof(int) || under == typeof(long) : under == typeof(string);

    /// <summary>
    /// SCRUM-1177: checks a computed comparison: a text of the expression language over the readable properties, that the database can run (<see cref="CompiledExpression.ToLinq"/>)
    /// and that gives true or false. The expression's own error code is reported (<c>syntax</c>, <c>unknown-variable</c>, <c>not-translatable</c>, <c>type</c>).
    /// </summary>
    private static IEnumerable<DefinitionFieldError> ValidateComputed(EntityRegistration entity, JsonNode? node, string at)
    {
        if (node is not JsonValue v || v.GetValueKind() != JsonValueKind.String || string.IsNullOrWhiteSpace((string)v!))
            return [new(at, "wrong-type", "Def_Err_Type", $"'{ComputedKey}' is an expression (text) that gives true or false.")];
        try { Condition(entity, (string)v!, null, Expression.Parameter(entity.ClrType, "x")); return []; }
        catch (ExpressionException e) { return [new(at, e.Code, "Def_Err_Expression", e.Message)]; }
    }

    /// <summary>SCRUM-1177: <c>x =&gt; (the computed comparison over x) == true</c>; an expression the database cannot run, or one that does not give true or false, is refused.</summary>
    private static Expression<Func<T, bool>> Comparison<T>(EntityRegistration entity, string source, IReadOnlySet<string>? readable) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        try { return Expression.Lambda<Func<T, bool>>(Condition(entity, source, readable, x), x); }
        catch (ExpressionException e) { throw new GridQueryException($"The computed comparison \"{source}\" is refused ({e.Code}): {e.Message}"); }
    }

    // the expression's names are the readable properties, read the way Fields<T> reads them (any case); its answer as a test: true keeps the row, false and null do not
    private static Expression Condition(EntityRegistration entity, string source, IReadOnlySet<string>? readable, ParameterExpression x)
    {
        var fields = new Dictionary<string, PropertyInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var pi in ReadableProperties(x.Type, entity, readable)) fields.TryAdd(pi.Name, pi);
        var value = ExpressionCompiler.Compile(source, new HashSet<string>(fields.Keys, StringComparer.OrdinalIgnoreCase))
            .ToLinq(name => fields.TryGetValue(name, out var pi) ? Expression.Property(x, pi) : null);
        if (value.Type == typeof(bool?)) return Expression.Equal(value, Expression.Constant(true, typeof(bool?)));
        if (value is ConstantExpression { Value: null }) return Expression.Constant(false);
        throw new ExpressionException("type", "A computed comparison gives true or false, not a number or a text.");
    }

    private static DefinitionFieldError UserValueError(string at, string name, string value)
        => new(at, "wrong-type", "Def_Err_Type", $"'{value}' does not fit the type of '{name}' ({(value is UserEmployeeId or UserId ? "a whole number" : "a text")} is needed).");

    /// <summary>
    /// SCRUM-1177: checks a path entry (<c>"Crew.IsActive": true</c>): the first part a reference navigation to an entity of the catalog whose key is readable here, and the rest a valid
    /// entry of the related entity's fixed <c>where</c> (its readable properties only; a longer path goes on the same way).
    /// </summary>
    private static IEnumerable<DefinitionFieldError> ValidatePath(EntityRegistration entity, string name, JsonNode? node, string at, EntityCatalog? catalog, bool allowParams)
    {
        var dot = name.IndexOf('.');
        var (head, rest) = (name[..dot], name[(dot + 1)..]);
        var related = Parent(entity, head, catalog, out _);
        if (related is null || rest.Length == 0)
            return [new(at, "not-readable", "Def_Err_NotReadable", $"'{head}' is not a reference of {entity.Name} to a registered entity whose key is readable here.")];
        // the related entry is checked under its own name ({at}/{rest}); its errors are reported under this one ({at})
        return Validate(related, new JsonObject { [rest] = node?.DeepClone() }, at, catalog, allowParams)
            .Select(e => e with { Pointer = at + e.Pointer[(at.Length + 1 + rest.Length)..] }).ToList();
    }

    /// <summary>
    /// SCRUM-1177: the registration of the row a reference navigation of <paramref name="entity"/> points to (<c>CrewMember.Crew</c>), or null when it is not one, the related entity is not
    /// registered, or the navigation's key (<c>CrewId</c>, or the name its <c>[ForeignKey]</c> gives) is not readable on <paramref name="entity"/>.
    /// </summary>
    private static EntityRegistration? Parent(EntityRegistration entity, string name, EntityCatalog? catalog, out PropertyInfo? navigation) => Reference(entity, name, catalog, out navigation, out _);

    /// <summary>
    /// SCRUM-1177 (B9): <see cref="Parent"/> with the readable key the navigation goes through (<paramref name="key"/>), for a label placeholder of a related row (<c>{Discipline.Name}</c>): a
    /// reader under a read grant needs that key in the grant.
    /// </summary>
    internal static EntityRegistration? Reference(EntityRegistration entity, string name, EntityCatalog? catalog, out PropertyInfo? navigation, out string? key)
    {
        key = null;
        navigation = entity.ClrType.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        var type = navigation?.PropertyType;
        if (type is null || !type.IsClass || type == typeof(string) || typeof(System.Collections.IEnumerable).IsAssignableFrom(type)) return null;
        var entities = catalog ?? ProductCatalog.Value;
        var related = entities.Names.Select(entities.Get).FirstOrDefault(e => e!.ClrType == type);
        if (related is null) return null;
        var nav = navigation!;
        var keys = new List<string> { nav.Name + "Id" };
        if (nav.GetCustomAttribute<System.ComponentModel.DataAnnotations.Schema.ForeignKeyAttribute>() is { } fk) keys.Add(fk.Name);
        keys.AddRange(entity.ClrType.GetProperties().Where(p => p.GetCustomAttribute<System.ComponentModel.DataAnnotations.Schema.ForeignKeyAttribute>()?.Name == nav.Name).Select(p => p.Name));
        key = keys.FirstOrDefault(entity.Readable.Contains);
        return key is null ? null : related;
    }

    /// <summary>SCRUM-1177: <c>x =&gt; x.Crew != null &amp;&amp; (the rest of the filter over the related entity)</c>.</summary>
    private static Expression<Func<T, bool>> Through<T>(EntityRegistration entity, GridFilter filter, EntityCatalog? catalog) where T : class
    {
        var dot = filter.Field.IndexOf('.');
        var related = Parent(entity, filter.Field[..dot], catalog, out var navigation);
        if (related is null || dot == filter.Field.Length - 1)
            throw new GridQueryException($"\"{filter.Field}\" does not go through a reference of {entity.Name} to a registered entity whose key is readable.");
        LambdaExpression condition;
        try
        {
            condition = (LambdaExpression?)typeof(EntityFilters).GetMethod(nameof(Predicate))!.MakeGenericMethod(related.ClrType)
                .Invoke(null, [related, new List<GridFilter> { filter with { Field = filter.Field[(dot + 1)..] } }, catalog, null])
                ?? throw new GridQueryException($"\"{filter.Field}\" has no condition.");
        }
        catch (TargetInvocationException e) when (e.InnerException is not null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }   // a refused condition stays a GridQueryException
        var x = Expression.Parameter(typeof(T), "x");
        var parent = Expression.Property(x, navigation!);
        return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(Expression.NotEqual(parent, Expression.Constant(null, parent.Type)), new Rebind(condition.Parameters[0], parent).Visit(condition.Body)), x);
    }

    /// <summary>
    /// Checks a <c>"none"</c> test: alone in its object, on a list navigation of the entity to a registered entity, with <c>true</c> or conditions that are a valid fixed <c>where</c> of the
    /// related entity (its readable properties only).
    /// </summary>
    private static IEnumerable<DefinitionFieldError> ValidateNone(EntityRegistration entity, string name, JsonObject test, string at, EntityCatalog? catalog, bool allowParams)
    {
        if (test.Count != 1) return [new(at, "wrong-type", "Def_Err_Type", "'none' stands alone in its object.")];
        var related = Related(entity.ClrType, name, catalog, out _);
        if (related is null) return [new(at, "not-readable", "Def_Err_NotReadable", $"'{name}' is not a list of related rows of {entity.Name} whose entity is registered.")];
        return test[None] switch
        {
            JsonValue v when v.GetValueKind() == JsonValueKind.True => [],
            JsonObject conditions when conditions.Count > 0 => Validate(related, conditions, $"{at}/{None}", catalog, allowParams),
            _ => [new($"{at}/{None}", "wrong-type", "Def_Err_Type", "'none' is true or the conditions on the related rows.")],
        };
    }

    /// <summary>SCRUM-1051 (B10): the registration of the rows a list navigation holds (<see cref="Related"/>), for a caller that checks a "none" test against the reader's rights.</summary>
    internal static EntityRegistration? ListOf(Type type, string name, EntityCatalog? catalog) => Related(type, name, catalog, out _);

    /// <summary>The registration of the rows a list navigation of <paramref name="type"/> holds (<c>ICollection&lt;Line&gt; Lines</c>), or null when it is not one or not registered.</summary>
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
            var filters = FromWhere(conditions).Concat(conditions.Where(c => !IsFilterForm(c.Key, c.Value)).Select(c => new GridFilter(c.Key, "eq", Text(c.Value)))).ToList();
            try { condition = (LambdaExpression?)typeof(EntityFilters).GetMethod(nameof(Predicate))!.MakeGenericMethod(related.ClrType).Invoke(null, [related, filters, catalog, null]); }
            catch (TargetInvocationException e) when (e.InnerException is not null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }   // a refused condition stays a GridQueryException
        }
        var any = condition is null
            ? Expression.Call(typeof(Enumerable), nameof(Enumerable.Any), [related.ClrType], rows)
            : Expression.Call(typeof(Enumerable), nameof(Enumerable.Any), [related.ClrType], rows, condition);
        return Expression.Lambda<Func<T, bool>>(Expression.Not(any), x);
    }

    /// <summary>SCRUM-1194: checks an OR group: a list of 2 to 10 branches, each a valid fixed where of this entity with no OR group of its own.</summary>
    private static IEnumerable<DefinitionFieldError> ValidateOr(EntityRegistration entity, JsonNode? node, string at, EntityCatalog? catalog, bool allowParams)
    {
        if (node is not JsonArray branches || branches.Count is < 2 or > 10 || branches.Any(b => b is not JsonObject { Count: > 0 }))
            return [new(at, "wrong-type", "Def_Err_Type", $"'{OrKey}' is a list of 2 to 10 conditions (objects in the where grammar).")];
        var errors = new List<DefinitionFieldError>();
        for (var i = 0; i < branches.Count; i++)
        {
            var branch = (JsonObject)branches[i]!;
            if (branch.ContainsKey(OrKey)) { errors.Add(new($"{at}/{i}/{OrKey}", "wrong-type", "Def_Err_Type", $"An '{OrKey}' branch has no '{OrKey}' of its own.")); continue; }
            // a missing optional parameter drops the condition that holds it; inside a branch that would drop the whole group and widen the where, so a branch takes required parameters only
            if (HasOptionalParam(branch)) { errors.Add(new($"{at}/{i}", "wrong-type", "Def_Err_Type", $"An '{OrKey}' branch takes required parameters only (no '?').")); continue; }
            errors.AddRange(Validate(entity, branch, $"{at}/{i}", catalog, allowParams));
        }
        return errors;
    }

    private static bool HasOptionalParam(JsonNode? node) => node switch
    {
        JsonObject o => o.Any(e => HasOptionalParam(e.Value)),
        JsonArray a => a.Any(HasOptionalParam),
        _ => ParamOf(node)?.Optional == true,
    };

    /// <summary>
    /// SCRUM-1194: checks a lookup: only in the where of an entity grid or options list (<paramref name="allowParams"/>, where it is resolved); a registered entity, a property readable there of
    /// the filtered property's type, and a key that is a (required) parameter or a value of the entity's key type.
    /// </summary>
    private static IEnumerable<DefinitionFieldError> ValidateLookup(JsonObject lookup, Type under, string name, string at, EntityCatalog? catalog, bool allowParams)
    {
        if (!allowParams) return [new(at, "wrong-type", "Def_Err_Type", "A value read through another entity is allowed only in the where of an entity grid or options list.")];
        var entities = catalog ?? ProductCatalog.Value;
        var source = entities.Get(EntityJson.Str(lookup["entity"]));
        if (source is null) return [new($"{at}/entity", "unknown-entity", "Def_Err_UnknownEntity", "The entity of a lookup is not registered.")];
        var property = EntityJson.Str(lookup["property"]) ?? "";
        var pi = source.Readable.Contains(property) ? source.ClrType.GetProperty(property) : null;
        if (pi is null) return [new($"{at}/property", "not-readable", "Def_Err_NotReadable", $"'{property}' is not a readable property of {source.Name}.")];
        if ((Nullable.GetUnderlyingType(pi.PropertyType) ?? pi.PropertyType) != under) return [new($"{at}/property", "wrong-type", "Def_Err_Type", $"'{source.Name}.{property}' is not of the type of '{name}'.")];
        var key = lookup["key"];
        if (ParamOf(key) is { } param)
        {
            if (param.Optional) return [new($"{at}/key", "wrong-type", "Def_Err_Type", "The key of a lookup is a required parameter (no '?').")];
            return [];
        }
        if (EntityJson.Convert(source.ClrType.GetProperty(source.KeyProperty)!.PropertyType, key) is EntityJson.NotConvertible or null)
            return [new($"{at}/key", "wrong-type", "Def_Err_Type", $"The key of a lookup is a parameter or a value of the key of {source.Name}.")];
        return [];
    }

    /// <summary>SCRUM-1194: <c>x =&gt; x.Property == null</c> (or <c>!= null</c> for <c>false</c>) over a readable property that can be empty.</summary>
    private static Expression<Func<T, bool>> NullTest<T>(EntityRegistration entity, GridFilter test, IReadOnlySet<string>? readable) where T : class
    {
        var pi = ReadableProperties(typeof(T), entity, readable).FirstOrDefault(p => string.Equals(p.Name, test.Field, StringComparison.OrdinalIgnoreCase))
            ?? throw new GridQueryException($"'{test.Field}' is not readable.");
        if (pi.PropertyType.IsValueType && Nullable.GetUnderlyingType(pi.PropertyType) is null) throw new GridQueryException($"'{test.Field}' always has a value.");
        var x = Expression.Parameter(typeof(T), "x");
        Expression empty = Expression.Equal(Expression.Property(x, pi), Expression.Constant(null, pi.PropertyType));
        return Expression.Lambda<Func<T, bool>>(test.Value == "false" ? Expression.Not(empty) : empty, x);
    }

    /// <summary>SCRUM-1194: <c>x =&gt; branch1 || branch2 ...</c>, each branch the filters of its fixed where (a plain value is equality) under the same rights.</summary>
    private static Expression<Func<T, bool>> AnyOf<T>(EntityRegistration entity, GridFilter group, EntityCatalog? catalog, IReadOnlySet<string>? readable) where T : class
    {
        var branches = JsonNode.Parse(group.Value) as JsonArray ?? throw new GridQueryException($"'{OrKey}' is a list of conditions.");
        var x = Expression.Parameter(typeof(T), "x");
        Expression? any = null;
        foreach (var branch in branches.OfType<JsonObject>())
        {
            var filters = FromWhere(branch).Concat(branch.Where(c => !IsFilterForm(c.Key, c.Value)).Select(c => new GridFilter(c.Key, "eq", Text(c.Value)))).ToList();
            var predicate = Predicate<T>(entity, filters, catalog, readable);
            var part = predicate is null ? Expression.Constant(true) : Inline(predicate, x);
            any = any is null ? part : Expression.OrElse(any, part);
        }
        return Expression.Lambda<Func<T, bool>>(any ?? Expression.Constant(false), x);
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

/// <summary>
/// SCRUM-1177: the signed-in user's values a definition may name, resolved on the server only: <c>"$user.employeeId"</c> (the employee linked to the user account), <c>"$user.name"</c>
/// (the user name) and (SCRUM-1054) <c>"$user.id"</c> (the application user id). One resolver for every place that needs them (the fixed <c>where</c> of the entity providers; B2's <c>currentEmployee</c> write source): a value never comes from the address.
/// </summary>
public sealed record SignedInUser(int? EmployeeId, string? Name, int? Id = null)
{
    /// <summary>The signed-in user of the request the <paramref name="services"/> belong to; <paramref name="userName"/> is the request's user name. SCRUM-1054: <see cref="Id"/> is the application user id.</summary>
    public static SignedInUser From(IServiceProvider services, string? userName)
    {
        var current = services.GetService(typeof(ICurrentUserContext)) as ICurrentUserContext;
        return new(current?.EmployeeId, string.IsNullOrEmpty(userName) ? null : userName, current?.UserId);
    }

    /// <summary>The value of <c>"$user.employeeId"</c>, <c>"$user.name"</c> or <c>"$user.id"</c> as filter text, or null when the user has none.</summary>
    public string? Value(string token) => token switch
    {
        EntityFilters.UserEmployeeId => EmployeeId?.ToString(CultureInfo.InvariantCulture),
        EntityFilters.UserName => Name,
        EntityFilters.UserId => Id?.ToString(CultureInfo.InvariantCulture),
        _ => null,
    };
}
