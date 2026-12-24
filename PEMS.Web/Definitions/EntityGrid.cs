using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using static PEMS.Web.Definitions.EntityExpressions;

namespace PEMS.Web.Definitions;

/// <summary>
/// Grid rows of a registered entity: <c>{ "kind": "grid", "provider": "entity", "parameters": { "entity": "Department", "fields": ["Code", "Name"], "search": ["Code", "Name"], "sort": ["-Name"],
/// "counts": [{ "name": "employees", "entity": "Employee", "foreignKey": "DepartmentId", "where": { "IsActive": true } }] } }</c>. <c>counts</c> adds a column with the number of related rows
/// (the related entity is registered too and read with its own rules). The foreign key matches the key of the row; SCRUM-932: <c>"parentKey": "Name"</c> matches another field of the row
/// instead (one of the data source's <c>fields</c>), for a relation kept by name (the module rows of a role by role name).
/// SCRUM-1054 (E2): a lookup's <c>label</c> may be an <see cref="EntityLabel"/> template (<c>"{Code} - {Name}"</c>) with an optional <c>labelFallback</c> property, and
/// <c>"labels": [{ "name": "fullName", "template": "{FirstName} {LastName}" }]</c> adds a text column composed from the row's own <c>fields</c>.
/// SCRUM-1177 (B9): <c>"computed": [{ "name": "available", "expression": "OnHandQuantity - ReservedQuantity", "sortable": true }]</c> adds a column worked out per row by the expression engine
/// over the data source's <c>fields</c> (any case; any function of the language). A <c>sortable</c> one must be one the database can run (<see cref="CompiledExpression.ToLinq"/>): it is then a
/// column of the grid like a field, so the grid sorts and filters it, and the default <c>sort</c> may name it.
/// SCRUM-1076 (B2): <c>"limit": 20</c> caps the rows the grid can reach (1 to 5000, as the <c>entity-options</c> limit): the first rows under the fixed <c>where</c> and the default <c>sort</c>;
/// the user's filters, sort and paging then work within them, so the total and the page count never pass the cap (a "newest 20" list).
/// SCRUM-1250 (ERP round 1): <c>phase</c>: the phase access of the record a row belongs to, as columns (<see cref="PhaseColumns"/>).
/// </summary>
public sealed partial class EntityGridProvider(IServiceScopeFactory scopes, EntityCatalog catalog) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    public string Key => "entity";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>A computed column (<c>computed</c>): a <c>Sortable</c> one is a column of the database, like a field.</summary>
    private sealed record ComputedColumn(string Name, string Source, bool Sortable);

    /// <summary>What a list reads: its fields, the rows its definition and the reader's rights leave, the default order and the cap (SCRUM-1076) taken in it.</summary>
    private sealed record GridSource(EntityRegistration Entity, EntityCatalog Catalog, IReadOnlySet<string> Readable, LambdaExpression? Visible, SignedInUser User, IReadOnlyList<string> Fields,
        IReadOnlyCollection<string> Search, JsonObject? Where, IReadOnlyList<JsonObject> Presets, IReadOnlyList<ComputedColumn> Sortable, IReadOnlyList<GridSort> Sort, int? Limit);

    // ------------------------------------------------------------------ the parameters of a request

    private static JsonArray ListOf(IReadOnlyDictionary<string, string?> parameters, string key) => JsonNode.Parse(parameters.GetValueOrDefault(key) ?? "[]") as JsonArray ?? [];

    private static IEnumerable<JsonObject> Entries(IReadOnlyDictionary<string, string?> parameters, string key) => ListOf(parameters, key).OfType<JsonObject>();

    private static List<string> Names(IReadOnlyDictionary<string, string?> parameters, string key) => ListOf(parameters, key).Select(x => EntityJson.Str(x) ?? "").ToList();

    /// <summary>The presets the list always applies (<c>apply</c>).</summary>
    private static List<JsonObject> Applied(IReadOnlyDictionary<string, string?> parameters)
    {
        var apply = Names(parameters, "apply");
        if (apply.Count == 0 || JsonNode.Parse(parameters.GetValueOrDefault("presets") ?? "{}") is not JsonObject presets) return [];
        return apply.Select(name => presets[name]).OfType<JsonObject>().ToList();
    }

    private static List<ComputedColumn> Computed(IReadOnlyDictionary<string, string?> parameters)
        => Entries(parameters, "computed").Select(c => new ComputedColumn(EntityJson.Str(c["name"]) ?? "", EntityJson.Str(c["expression"]) ?? "", KindChecks.IsTrue(c["sortable"])))
            .Where(c => c.Name.Length > 0 && c.Source.Length > 0).ToList();

    // ------------------------------------------------------------------ the rights

    /// <summary>
    /// SCRUM-1283: the rights checks of the query before a row is read: the properties the user may read (SCRUM-1171: the full read or a read grant), which must cover what the definition reads,
    /// and the related entity of a default sort through a reference (SCRUM-1190). Null when the user may not read; a sort through a reference under a read grant throws
    /// <see cref="GridQueryException"/>, the answer the query gives for it.
    /// </summary>
    private async Task<IReadOnlySet<string>?> GateAsync(IServiceProvider services, EntityRegistration entity, GridDataRequest request, CancellationToken ct)
    {
        var readable = await EntityAccess.ReadableAsync(services, entity, request.Parameters, request.Roles, ct);
        if (readable is null || !EntityAccess.Covers(readable, entity, Used(request.Parameters))) return null;
        // SCRUM-1190: a default sort through a reference (Crew.Name), under the same rules as a where path: never under a read grant, and the related entity must be readable
        foreach (var s in Names(request.Parameters, "sort").Where(s => s.Contains('.')))
        {
            if (!ReferenceEquals(readable, entity.Readable)) throw new GridQueryException($"The sort '{s}' is not readable under this permission.");
            if (SortTarget(entity, s) is not { } related || !await EntityAccess.CanReadAsync(services, related, request.Roles, ct)) return null;
        }
        return readable;
    }

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        if (catalog.Get(request.Parameters.GetValueOrDefault("entity")) is not { } entity) return true;
        using var scope = scopes.CreateScope();
        try { return await GateAsync(scope.ServiceProvider, entity, request, ct) is not null; }
        catch (GridQueryException) { return false; }   // SCRUM-1301: the gate throws it only for a sort the reader's rights refuse (the full read would serve it), and the query then refuses
    }

    /// <summary>
    /// SCRUM-1171: the properties a grid request reads: its fields, search, fixed where and both sides of the presets it applies (a read grant must cover them all). SCRUM-1177: a path
    /// (<c>Crew.IsActive</c>) and a computed comparison (<c>$expr</c>) are not names of this entity; <see cref="EntityFilters.Apply{T}"/> holds them to the same readable set (a path is refused
    /// under a read grant, and the comparison reads only the granted fields).
    /// </summary>
    private static List<string> Used(IReadOnlyDictionary<string, string?> parameters)
    {
        // SCRUM-1194: an OR group's entries; SCRUM-1250 (ERP round 1): and those of whereUnless
        var conditions = EntityFilters.EntryNames(JsonNode.Parse(parameters.GetValueOrDefault("where") ?? "{}") as JsonObject)
            .Concat(EntityWhereUnless.Names(parameters.GetValueOrDefault(EntityWhereUnless.Key))).Where(k => k != EntityFilters.ComputedKey && !k.Contains('.'));
        var sides = Applied(parameters).SelectMany(p => new[] { EntityJson.Str(p["left"]) ?? "", EntityJson.Str(p["right"]) ?? "" });
        return [.. Names(parameters, "fields"), .. Names(parameters, "search"), .. conditions, .. sides];
    }

    /// <summary>SCRUM-1190: the related entity of a sort path <c>Reference.Field</c> (one hop, its key readable here, the field readable there); null when it is not one.</summary>
    private EntityRegistration? SortTarget(EntityRegistration entity, string sort)
    {
        var path = sort.TrimStart('-').Split('.');
        if (path.Length != 2 || path[0].Length == 0 || path[1].Length == 0) return null;
        return EntityFilters.Reference(entity, path[0], catalog, out _, out _) is { } related && related.Readable.Contains(path[1]) ? related : null;
    }

    // ------------------------------------------------------------------ the rows

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var p = request.Parameters;
        var entity = catalog.Get(p.GetValueOrDefault("entity")) ?? throw new GridQueryException("unknown entity");
        using var scope = scopes.CreateScope();
        var services = scope.ServiceProvider;
        var readable = await GateAsync(services, entity, request, ct) ?? throw new UnauthorizedAccessException();   // SCRUM-1283: the gate MayAsync asks
        var db = services.GetRequiredService<PEMSDbContext>();
        var visible = await EntityRows.VisibleAsync(services, db, entity, request.Roles, request.UserName, ct, catalog: catalog, purpose: p.GetValueOrDefault("rows"));   // SCRUM-1154, SCRUM-1184
        if (await BoundAsync(services, request, ct) is not { } bound) return (Array.Empty<object>(), 0);
        var (where, filters) = bound;

        var user = SignedInUser.From(services, request.UserName);
        var fields = Names(p, "fields");
        var sort = Names(p, "sort").Select(s => new GridSort(EntityCatalog.Camel(s.TrimStart('-')), s.StartsWith('-'))).ToList();
        var computed = Computed(p);
        var limit = int.TryParse(p.GetValueOrDefault("limit"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cap) && cap is >= 1 and <= EntityOptionsProvider.MaxRows ? cap : (int?)null;
        var source = new GridSource(entity, catalog, readable, visible, user, fields, Names(p, "search"), where, Applied(p), computed.Where(c => c.Sortable).ToList(), sort, limit);
        Task<(List<Dictionary<string, object?>> Rows, int Total)> ReadAsync(GridRequest asked)
            => Call<Task<(List<Dictionary<string, object?>>, int)>>(typeof(EntityGridProvider), nameof(RowsAsync), [entity.ClrType], db, source, asked, ct);
        var grid = request.Grid with { Filters = filters, Sort = request.Grid.Sort.Count == 0 ? sort : request.Grid.Sort };
        var (rows, total) = await ReadAsync(grid);

        await FillAsync(new GridPage(services, db, entity, request, user, rows, ct));
        // SCRUM-1250 (ERP round 1); SCRUM-1350: a rule that says "over": "all" also compares the rows of the list that are not on this page
        var overlaps = p.GetValueOrDefault("overlaps");
        var others = await EntityGridOverlaps.OthersAsync(overlaps, rows, total, grid, EntityCatalog.Camel(entity.KeyProperty), async asked => (await ReadAsync(asked)).Rows);
        EntityGridColumns.Overlaps(overlaps, rows, others);
        // SCRUM-1250 (ERP round 1): the phase columns of the record each row belongs to; a computed column may read them
        var phase = JsonNode.Parse(p.GetValueOrDefault(PhaseColumns.Property) ?? "null");
        await PhaseColumns.FillAsync(services, phase, entity, rows, request.Roles, request.Culture);
        var columns = EntityGridColumns.Names(p).Concat(PhaseColumns.Names(phase)).ToList();
        foreach (var column in computed) Compute(column, entity.ClrType, fields, column.Sortable ? [] : columns, rows);
        return (rows.Cast<object>().ToList(), total);
    }

    /// <summary>
    /// The fixed where with the values of the request in it, and the filters of the user that are left. SCRUM-1191 (E1): a parameter of the where comes from the url equality filter of the same name
    /// ("f.documentId=eq:7" or "f.documentId=7"), which it consumes. SCRUM-1250 (ERP round 1): then <c>whereUnless</c> (an optional parameter the request did not give has left its entry).
    /// SCRUM-1194: then the values read through another entity. A missing parameter or value reads no row (null).
    /// </summary>
    private async Task<(JsonObject? Where, IReadOnlyList<GridFilter> Filters)?> BoundAsync(IServiceProvider services, GridDataRequest request, CancellationToken ct)
    {
        var filters = request.Grid.Filters;
        var json = request.Parameters.GetValueOrDefault("where");
        string? Given(string name) => request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value;
        if (JsonNode.Parse(json ?? "{}") is JsonObject asked && EntityFilters.HasParam(asked))
        {
            var consumed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var bound = EntityFilters.BindParams(asked, name => { consumed.Add(name); return Given(name); });
            if (bound is null) return null;
            json = bound.ToJsonString();
            filters = filters.Where(f => !(f.Op is "eq" or "" && consumed.Contains(f.Field))).ToList();
        }
        json = EntityWhereUnless.Apply(json, request.Parameters.GetValueOrDefault(EntityWhereUnless.Key), Given);
        var where = JsonNode.Parse(json ?? "{}") as JsonObject;
        if (EntityFilters.HasLookup(where) && (where = await EntityLookups.ResolveAsync(where!, services, request.Roles, request.UserName, catalog, ct)) is null) return null;
        return (where, filters);
    }

    private static async Task<(List<Dictionary<string, object?>> Rows, int Total)> RowsAsync<T>(PEMSDbContext db, GridSource source, GridRequest request, CancellationToken ct) where T : class
    {
        var columns = Columns<T>(source);
        var query = EntityRows.Of<T>(db, source.Visible);
        // the fixed where (a plain value is equality) and the presets the list always applies: both are definition data
        var x = Expression.Parameter(typeof(T), "x");
        var conditions = AllSame(x, EntityFilters.PlainEntries(source.Where));
        foreach (var preset in source.Presets) conditions = And(conditions, Compared(x, preset));
        if (conditions is not null) query = query.Where(Where<T>(conditions, x));
        // SCRUM-1177 (3c): operators, a path, the signed-in user's values and a computed comparison, over the user's readable set
        query = EntityFilters.Apply(query, source.Entity, EntityFilters.FromWhere(source.Where, source.User), source.Catalog, source.Readable);
        // SCRUM-1076 (B2): limit keeps the first rows under the fixed where and the default sort; the user's filters, sort and paging work within them
        if (source.Limit is int cap) query = query.ApplyGridSort(request with { Sort = source.Sort, Filters = [], Search = null }, columns).Take(cap);
        query = query.ApplyGridFilters(request, columns);
        var total = await query.CountAsync(ct);
        var found = await query.ApplyGridSort(request, columns).Paged(request).ToListAsync(ct);
        var shown = Shown(source).Select(f => (Name: EntityCatalog.Camel(f), Property: typeof(T).GetProperty(f)!)).ToList();
        var rows = new List<Dictionary<string, object?>>(found.Count);
        foreach (var row in found)
        {
            var cells = shown.ToDictionary(s => s.Name, s => Cell(s.Property.GetValue(row)));
            cells.TryAdd("id", cells[EntityCatalog.Camel(source.Entity.KeyProperty)]);   // SCRUM-1350: the key under the name a record source gives it, so a pipeline joins both alike
            rows.Add(cells);
        }
        return (rows, total);
    }

    private static IEnumerable<string> Shown(GridSource source) => source.Fields.Append(source.Entity.KeyProperty).Distinct();

    private static object? Cell(object? value) => value switch
    {
        DateTime date => date.ToString("s", CultureInfo.InvariantCulture),
        TimeSpan time => time.ToString("hh\\:mm", CultureInfo.InvariantCulture),
        Enum choice => choice.ToString(),
        _ => value,
    };

    /// <summary>The columns of the grid: the fields, the sortable computed ones (SCRUM-1177, B9: sort and filter run in the database) and the references the default sort goes through (SCRUM-1190).</summary>
    private static GridFields<T> Columns<T>(GridSource source)
    {
        var columns = new GridFields<T>();
        foreach (var name in Shown(source)) Add(columns, typeof(T).GetProperty(name)!, source.Search.Contains(name));
        foreach (var column in source.Sortable)
        {
            try { Add(columns, column.Name, InDatabase(typeof(T), column.Source, source.Fields)); }
            catch (ExpressionException e) { throw new GridQueryException($"The computed column \"{column.Name}\" is refused ({e.Code}): {e.Message}"); }
        }
        foreach (var path in source.Sort.Select(s => s.Field).Where(f => f.Contains('.')).Distinct()) Add(columns, path, ThroughReference(typeof(T), path));
        columns.TieBreak(EntityCatalog.Camel(source.Entity.KeyProperty));
        return columns;
    }

    /// <summary>SCRUM-1190: a default sort through a reference (checked by the gate), a column to sort by only: <c>x =&gt; x.Crew == null ? null : x.Crew.Name</c>.</summary>
    private static LambdaExpression ThroughReference(Type type, string path)
    {
        const BindingFlags AnyCase = BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase;
        var parts = path.Split('.');
        var x = Expression.Parameter(type, "x");
        var parent = Expression.Property(x, type.GetProperty(parts[0], AnyCase)!);
        var field = parent.Type.GetProperty(parts[1], AnyCase)!;
        var result = CanBeEmpty(field.PropertyType) ? field.PropertyType : typeof(Nullable<>).MakeGenericType(field.PropertyType);
        var isEmpty = Expression.Equal(parent, Expression.Constant(null, parent.Type));
        return Expression.Lambda(Expression.Condition(isEmpty, Expression.Constant(null, result), Expression.Convert(Expression.Property(parent, field), result)), x);
    }

    /// <summary>The condition of a preset (<c>{ left, op, right }</c>); a missing value on either side never matches (the meaning of SQL, said here).</summary>
    private static Expression Compared(Expression x, JsonObject preset)
    {
        var left = x.Type.GetProperty(EntityJson.Str(preset["left"])!)!;
        var right = x.Type.GetProperty(EntityJson.Str(preset["right"])!)!;
        var common = typeof(Nullable<>).MakeGenericType(Plain(left.PropertyType));
        var (l, r) = (Expression.Convert(Expression.Property(x, left), common), Expression.Convert(Expression.Property(x, right), common));
        var compared = EntityJson.Str(preset["op"]) switch
        {
            "lt" => Expression.LessThan(l, r),
            "lte" => Expression.LessThanOrEqual(l, r),
            "gt" => Expression.GreaterThan(l, r),
            "gte" => Expression.GreaterThanOrEqual(l, r),
            "eq" => Expression.Equal(l, r),
            _ => Expression.NotEqual(l, r),
        };
        return Expression.AndAlso(Expression.AndAlso(Expression.Property(l, "HasValue"), Expression.Property(r, "HasValue")), compared);
    }

    // ------------------------------------------------------------------ the computed columns

    /// <summary>
    /// The names a computed column may read, in any case: the fields of the data source (SCRUM-1177, B9) and, when it is not sortable, the columns added to a page
    /// (<see cref="EntityGridColumns"/>, SCRUM-1250, ERP round 1).
    /// </summary>
    private static HashSet<string> Roots(Type type, IEnumerable<string> fields, IEnumerable<string> columns)
        => new(fields.Where(f => type.GetProperty(f) is not null).Concat(columns), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// SCRUM-1177 (B9): a sortable computed column as a selector the database runs (<c>x =&gt; x.OnHandQuantity - x.ReservedQuantity</c>, see <see cref="CompiledExpression.ToLinq"/>); it gives what
    /// the expression engine gives over the same row. A part the database cannot run throws <see cref="ExpressionException"/> (<c>not-translatable</c>), as does an expression that gives nothing.
    /// </summary>
    private static LambdaExpression InDatabase(Type type, string source, IEnumerable<string> fields)
    {
        var x = Expression.Parameter(type, "x");
        var map = new Dictionary<string, PropertyInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in fields) if (type.GetProperty(f) is { } property) map.TryAdd(f, property);
        var body = ExpressionCompiler.Compile(source, Roots(type, fields, [])).ToLinq(n => map.TryGetValue(n, out var property) ? Expression.Property(x, property) : null);
        if (body is ConstantExpression { Value: null }) throw new ExpressionException("type", "A sortable computed column gives a number, a text, true/false or a date.");
        return Expression.Lambda(body, x);
    }

    /// <summary>
    /// SCRUM-1177 (B9): one computed column of this page, worked out per row by the expression engine over the row's fields (already read and covered above), the values the rule expressions see
    /// (numbers as numbers, dates as text). SCRUM-1250 (ERP round 1): one that is not sortable reads the <paramref name="columns"/> of the page too (a lookup text, a count, an overlap), by the
    /// name the definition gave them.
    /// </summary>
    private static void Compute(ComputedColumn column, Type type, List<string> fields, List<string> columns, List<Dictionary<string, object?>> rows)
    {
        CompiledExpression? compiled = null;
        try { compiled = ExpressionCompiler.Compile(column.Source, Roots(type, fields, columns)); }
        catch (ExpressionException) { }   // the catalog no longer has a field the definition was checked with: every cell is empty
        string KeyOf(string root)
            => fields.Find(f => string.Equals(f, root, StringComparison.OrdinalIgnoreCase)) is { } field ? EntityCatalog.Camel(field)
                : columns.First(c => string.Equals(c, root, StringComparison.OrdinalIgnoreCase));
        var keys = compiled?.Roots.ToDictionary(root => root, KeyOf, StringComparer.Ordinal);
        foreach (var row in rows) row[column.Name] = compiled is null ? null : Evaluated(compiled, keys!, row);
    }

    /// <summary>The value of a computed column for one row; an expression that fails on the row, or gives a list, leaves the cell empty.</summary>
    private static object? Evaluated(CompiledExpression expression, Dictionary<string, string> keys, Dictionary<string, object?> row)
    {
        try
        {
            var value = expression.Evaluate(new ExpressionContext(keys.ToDictionary(k => k.Key, k => row.GetValueOrDefault(k.Value), StringComparer.Ordinal), DateTime.Today));
            return value is System.Collections.IEnumerable and not string ? null : value;
        }
        catch (ExpressionException) { return null; }
    }
}
