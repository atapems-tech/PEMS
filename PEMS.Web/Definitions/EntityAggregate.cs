using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>One aggregate column: its name in the row, the function (count, sum, avg, min, max), the index of the value it reads (null for count) and, for a filtered measure (SCRUM-1104), the
/// index of the yes/no column that says whether a row counts for it (null = every row of the group).</summary>
public sealed record AggregateMeasure(string Name, string Function, int? ValueIndex, int? FilterIndex = null);

/// <summary>
/// SCRUM-592: aggregates of a registered entity as a data source definition: <c>{ "kind": "grid", "provider": "entity-aggregate", "parameters": { "entity": "WorkOrder", "groupBy": "Status",
/// "measures": [ { "name": "orders", "fn": "count" }, { "name": "hours", "fn": "sum", "property": "EstimatedHours" } ], "where": { "IsActive": true }, "maxRows": 50000 } }</c>. Same rights as the entity grid
/// (the entity's read permission and roles), same paging and sorting contract; the rows are read as the group column and the value columns only, at most <c>maxRows</c> of them, and grouped here.
/// <para>SCRUM-1104 (all optional, a definition without them gets what it got before):</para>
/// <list type="bullet">
/// <item>the request's grid filters (<c>/d/key?f.status=in:Open,Closed&amp;f.createdDate=gte:2026-01-01</c>) are applied through <see cref="EntityFilters"/>, on readable properties only;</item>
/// <item><c>where</c> takes the operator form too: <c>"Status": { "notIn": ["Closed", "Completed"] }</c>;</item>
/// <item>without <c>groupBy</c> the answer is one row of totals (also when no row matches: counts 0, the other functions null);</item>
/// <item><c>"bucket": "month"</c> groups a date <c>groupBy</c> by month (<c>yyyy-MM</c>); <c>"months": 12</c> keeps the 12 months that end with the current one, a month without rows included;</item>
/// <item>a measure <c>where</c> (same grammar) counts or sums only the rows of the group that pass it: <c>{ "name": "open", "fn": "count", "where": { "Status": "Open" } }</c>.</item>
/// </list>
/// </summary>
public sealed class EntityAggregateProvider(IServiceScopeFactory scopes, EntityCatalog catalog) : IGridDataProvider
{
    public const int DefaultMaxRows = 50000;
    public const int AbsoluteMaxRows = 200000;
    public const int MaxMonths = 120;
    private static readonly HashSet<string> Functions = new(StringComparer.Ordinal) { "count", "sum", "avg", "min", "max" };
    private static readonly HashSet<Type> Numbers = [typeof(int), typeof(long), typeof(short), typeof(byte), typeof(decimal), typeof(double), typeof(float)];
    private static readonly HashSet<Type> Dates = [typeof(DateTime), typeof(DateOnly), typeof(DateTimeOffset)];

    public string Key => "entity-aggregate";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var entity = catalog.Get(EntityJson.Str(parameters?["entity"]));
        if (entity is null) return [new("/entity", "unknown-entity", "Def_Err_UnknownEntity", $"parameters.entity must be one of: {string.Join(", ", catalog.Names)}.")];
        var errors = new List<DefinitionFieldError>();
        var groupBy = EntityJson.Str(parameters!["groupBy"]);
        if (parameters["groupBy"] is not null && (groupBy is null || !entity.Readable.Contains(groupBy))) errors.Add(new("/groupBy", "not-readable", "Def_Err_NotReadable", $"groupBy must be a readable property of {entity.Name}."));
        if (parameters["bucket"] is { } bucket)
        {
            var groupType = groupBy is null ? null : entity.ClrType.GetProperty(groupBy)?.PropertyType;
            if (EntityJson.Str(bucket) != "month") errors.Add(new("/bucket", "wrong-type", "Def_Err_Type", "bucket is \"month\"."));
            else if (groupType is null || !Dates.Contains(Nullable.GetUnderlyingType(groupType) ?? groupType)) errors.Add(new("/bucket", "wrong-type", "Def_Err_Type", "A month bucket groups a readable date property (groupBy)."));
        }
        if (parameters["months"] is { } months && (parameters["bucket"] is null || !(months is JsonValue mo && mo.TryGetValue<int>(out var n) && n is >= 1 and <= MaxMonths)))
            errors.Add(new("/months", "range", "Def_Err_Range", $"months is a whole number from 1 to {MaxMonths}, with bucket \"month\"."));
        if (parameters["maxRows"] is { } mr && !(mr is JsonValue mv && mv.TryGetValue<int>(out var rows) && rows is >= 1 and <= AbsoluteMaxRows)) errors.Add(new("/maxRows", "range", "Def_Err_Range", $"maxRows is a whole number from 1 to {AbsoluteMaxRows}."));
        if (parameters["measures"] is not JsonArray measures || measures.Count is 0 or > 10) errors.Add(new("/measures", "required", "Def_Err_Required", "measures is a list of 1 to 10 aggregates."));
        else
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < measures.Count; i++)
            {
                if (measures[i] is not JsonObject m) { errors.Add(new($"/measures/{i}", "wrong-type", "Def_Err_Type", "A measure is an object.")); continue; }
                var name = EntityJson.Str(m["name"]);
                var fn = EntityJson.Str(m["fn"]);
                if (string.IsNullOrWhiteSpace(name)) errors.Add(new($"/measures/{i}/name", "required", "Def_Err_Required", "A measure needs a name (the column key)."));
                else if (!names.Add(name) || (groupBy is not null && name == EntityCatalog.Camel(groupBy))) errors.Add(new($"/measures/{i}/name", "duplicate", "Def_Err_Duplicate", $"The column name '{name}' is used twice."));
                if (m["where"] is { } mw)
                {
                    if (mw is JsonObject { Count: > 0 } measureWhere) errors.AddRange(EntityFilters.Validate(entity, measureWhere, $"/measures/{i}/where"));
                    else errors.Add(new($"/measures/{i}/where", "wrong-type", "Def_Err_Type", "A measure where is an object with at least one condition."));
                }
                if (fn is null || !Functions.Contains(fn)) { errors.Add(new($"/measures/{i}/fn", "unknown-function", "Def_Err_Type", "fn is count, sum, avg, min or max.")); continue; }
                if (fn == "count") continue;
                var prop = entity.ClrType.GetProperty(EntityJson.Str(m["property"]) ?? "");
                var type = prop is null ? null : Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
                if (prop is null || !entity.Readable.Contains(prop.Name) || type is null || !Numbers.Contains(type))
                    errors.Add(new($"/measures/{i}/property", "not-numeric", "Def_Err_NotReadable", $"{fn} reads a readable number property of {entity.Name}."));
            }
        }
        if (parameters["where"] is JsonObject where) errors.AddRange(EntityFilters.Validate(entity, where, "/where"));
        return errors;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var entity = catalog.Get(request.Parameters.GetValueOrDefault("entity")) ?? throw new GridQueryException("unknown entity");
        using var scope = ActionScope.Open(scopes);
        if (!await EntityAccess.CanReadAsync(scope.ServiceProvider, entity, request.Roles, ct)) throw new UnauthorizedAccessException();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();

        var groupBy = request.Parameters.GetValueOrDefault("groupBy");
        if (string.IsNullOrEmpty(groupBy)) groupBy = null;
        var measureNodes = (JsonNode.Parse(request.Parameters.GetValueOrDefault("measures") ?? "[]") as JsonArray ?? []).OfType<JsonObject>().ToList();
        var valueProperties = measureNodes.Where(m => EntityJson.Str(m["fn"]) != "count").Select(m => EntityJson.Str(m["property"])!).Distinct(StringComparer.Ordinal).ToList();
        // a filtered measure reads one yes/no column after the value columns: the rows of the group it counts
        var measureFilters = measureNodes.Select(m => m["where"] as JsonObject).Where(w => w is not null).Select(w => w!.ToJsonString()).Distinct(StringComparer.Ordinal).ToList();
        var measures = measureNodes.Select(m => new AggregateMeasure(EntityJson.Str(m["name"])!, EntityJson.Str(m["fn"])!,
            EntityJson.Str(m["fn"]) == "count" ? null : valueProperties.IndexOf(EntityJson.Str(m["property"])!) + 1,
            m["where"] is JsonObject w ? 1 + valueProperties.Count + measureFilters.IndexOf(w.ToJsonString()) : null)).ToList();
        var whereObject = JsonNode.Parse(request.Parameters.GetValueOrDefault("where") ?? "{}") as JsonObject;
        var where = whereObject?.Where(w => !EntityFilters.IsOperatorForm(w.Value))
            .ToDictionary(w => w.Key, w => w.Value is JsonValue jv && jv.TryGetValue<string>(out var text) ? text : w.Value?.ToJsonString(), StringComparer.Ordinal) ?? new Dictionary<string, string?>(StringComparer.Ordinal);
        var filters = EntityFilters.FromWhere(whereObject).Concat(request.Grid.Filters).ToList();
        var maxRows = int.TryParse(request.Parameters.GetValueOrDefault("maxRows"), CultureInfo.InvariantCulture, out var configured) ? Math.Clamp(configured, 1, AbsoluteMaxRows) : DefaultMaxRows;

        var load = typeof(EntityAggregateProvider).GetMethod(nameof(Load), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity.ClrType);
        var rows = await (Task<List<object?[]>>)load.Invoke(null, [db, entity, groupBy, valueProperties, where, filters,
            measureFilters.Select(f => (IReadOnlyList<GridFilter>)EntityFilters.FromWhere(JsonNode.Parse(f) as JsonObject).Concat(Plain(JsonNode.Parse(f) as JsonObject)).ToList()).ToList(), maxRows, ct])!;
        List<Dictionary<string, object?>> grouped;
        if (groupBy is null) grouped = [Totals(rows, measures)];
        else if (request.Parameters.GetValueOrDefault("bucket") == "month")
            grouped = Months(rows, EntityCatalog.Camel(groupBy), measures, int.TryParse(request.Parameters.GetValueOrDefault("months"), CultureInfo.InvariantCulture, out var window) ? Math.Clamp(window, 1, MaxMonths) : null, DateTime.Now);
        else grouped = Aggregate(rows, EntityCatalog.Camel(groupBy), measures);
        return Shape(grouped, request.Grid);
    }

    /// <summary>The plain (equality) entries of a measure where as eq filters, so a measure where speaks one grammar.</summary>
    private static IEnumerable<GridFilter> Plain(JsonObject? where)
        => where is null ? [] : where.Where(w => !EntityFilters.IsOperatorForm(w.Value)).Select(w => new GridFilter(w.Key, "eq", w.Value is JsonValue jv && jv.TryGetValue<string>(out var t) ? t : w.Value?.ToJsonString() ?? ""));

    /// <summary>
    /// Reads the group column (or nothing, as null, for totals), the value columns and one yes/no column per filtered measure, of the rows that pass the fixed filters and the grid filters,
    /// at most <paramref name="maxRows"/> of them.
    /// </summary>
    private static async Task<List<object?[]>> Load<T>(PEMSDbContext db, EntityRegistration entity, string? groupBy, IReadOnlyList<string> valueProperties, IReadOnlyDictionary<string, string?> where,
        IReadOnlyList<GridFilter> filters, IReadOnlyList<IReadOnlyList<GridFilter>> measureFilters, int maxRows, CancellationToken ct) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        Expression? predicate = null;
        foreach (var (name, raw) in where)
        {
            var property = typeof(T).GetProperty(name)!;
            var value = EntityJson.Convert(property.PropertyType, raw);
            var equal = Expression.Equal(Expression.Property(x, property), Expression.Constant(value, property.PropertyType));
            predicate = predicate is null ? equal : Expression.AndAlso(predicate, equal);
        }
        var columns = new List<Expression> { groupBy is null ? (Expression)Expression.Constant(null, typeof(object)) : Expression.Convert(Expression.Property(x, groupBy), typeof(object)) };
        columns.AddRange(valueProperties.Select(v => (Expression)Expression.Convert(Expression.Property(x, v), typeof(object))));
        foreach (var measureFilter in measureFilters)
            columns.Add(Expression.Convert(EntityFilters.Inline(EntityFilters.Predicate<T>(entity, measureFilter)!, x), typeof(object)));
        var selector = Expression.Lambda<Func<T, object?[]>>(Expression.NewArrayInit(typeof(object), columns), x);
        IQueryable<T> query = db.Set<T>().AsNoTracking();
        if (predicate is not null) query = query.Where(Expression.Lambda<Func<T, bool>>(predicate, x));
        query = EntityFilters.Apply(query, entity, filters);
        return await query.Take(maxRows).Select(selector).ToListAsync(ct);
    }

    private static decimal? Number(object? value) => value is null ? null : Convert.ToDecimal(value, CultureInfo.InvariantCulture);

    /// <summary>The measures of one group of rows; a filtered measure only sees the rows whose filter column is true.</summary>
    private static void Measure(Dictionary<string, object?> row, IReadOnlyCollection<object?[]> group, IReadOnlyList<AggregateMeasure> measures)
    {
        foreach (var m in measures)
        {
            IReadOnlyCollection<object?[]> rows = m.FilterIndex is int f ? group.Where(r => r[f] is true).ToList() : group;
            if (m.Function == "count") { row[m.Name] = rows.Count; continue; }
            var values = rows.Select(r => Number(r[m.ValueIndex!.Value])).Where(v => v.HasValue).Select(v => v!.Value).ToList();
            decimal? value = null;
            if (values.Count > 0)
                value = m.Function switch { "sum" => values.Sum(), "avg" => Math.Round(values.Average(), 6), "min" => values.Min(), "max" => values.Max(), _ => (decimal?)null };
            row[m.Name] = value;
        }
    }

    /// <summary>Groups the rows by their first column and computes the measures; the group column keeps the key under <paramref name="groupName"/>. A group without a key (null) is one group with an empty key.</summary>
    public static List<Dictionary<string, object?>> Aggregate(IEnumerable<object?[]> rows, string groupName, IReadOnlyList<AggregateMeasure> measures)
    {
        var result = new List<Dictionary<string, object?>>();
        foreach (var group in rows.GroupBy(r => r[0]?.ToString() ?? "", StringComparer.Ordinal))
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal) { [groupName] = group.First()[0] is { } key ? key : "" };
            Measure(row, group.ToList(), measures);
            result.Add(row);
        }
        return result;
    }

    /// <summary>SCRUM-1104: one row with the measures over all the rows (no group column); with no row, counts are 0 and the other functions null.</summary>
    public static Dictionary<string, object?> Totals(IEnumerable<object?[]> rows, IReadOnlyList<AggregateMeasure> measures)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        Measure(row, rows.ToList(), measures);
        return row;
    }

    /// <summary>
    /// SCRUM-1104: groups by the month (<c>yyyy-MM</c>) of the date in the first column; rows without a date are left out. With <paramref name="months"/>, only the months that end with the month of
    /// <paramref name="now"/> are kept, each one present (a month without rows counts 0), oldest first.
    /// </summary>
    public static List<Dictionary<string, object?>> Months(IEnumerable<object?[]> rows, string groupName, IReadOnlyList<AggregateMeasure> measures, int? months, DateTime now)
    {
        static string? Month(object? value) => value switch
        {
            DateTime d => d.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            DateOnly d => d.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            DateTimeOffset d => d.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            _ => null,
        };
        var byMonth = rows.Select(r => (Key: Month(r[0]), Row: r)).Where(p => p.Key is not null).GroupBy(p => p.Key!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Select(p => p.Row).ToList(), StringComparer.Ordinal);
        var keys = months is int n
            ? Enumerable.Range(0, n).Select(i => new DateTime(now.Year, now.Month, 1).AddMonths(i - n + 1).ToString("yyyy-MM", CultureInfo.InvariantCulture)).ToList()
            : byMonth.Keys.Order(StringComparer.Ordinal).ToList();
        return keys.Select(k =>
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal) { [groupName] = k };
            Measure(row, byMonth.GetValueOrDefault(k) ?? [], measures);
            return row;
        }).ToList();
    }

    /// <summary>Sorting (by the group or a measure column; the group ascending when nothing is asked) and the page of the standard grid request; the total is the number of groups.</summary>
    public static (IReadOnlyList<object> Items, int Total) Shape(List<Dictionary<string, object?>> rows, GridRequest grid)
    {
        IEnumerable<Dictionary<string, object?>> ordered = rows;
        IOrderedEnumerable<Dictionary<string, object?>>? sorted = null;
        foreach (var sort in grid.Sort)
        {
            object? Key(Dictionary<string, object?> r) => r.TryGetValue(sort.Field, out var v) ? v : null;
            sorted = sorted is null
                ? (sort.Descending ? rows.OrderByDescending(Key, ValueComparer.Instance) : rows.OrderBy(Key, ValueComparer.Instance))
                : (sort.Descending ? sorted.ThenByDescending(Key, ValueComparer.Instance) : sorted.ThenBy(Key, ValueComparer.Instance));
        }
        if (sorted is not null) ordered = sorted;
        else if (rows.Count > 0) { var first = rows[0].Keys.First(); ordered = rows.OrderBy(r => r[first], ValueComparer.Instance); }
        var page = ordered.Skip((grid.Page - 1) * grid.PageSize).Take(grid.PageSize).Cast<object>().ToList();
        return (page, rows.Count);
    }

    /// <summary>Numbers compare as numbers, everything else as text; null sorts first.</summary>
    private sealed class ValueComparer : IComparer<object?>
    {
        public static readonly ValueComparer Instance = new();
        public int Compare(object? a, object? b)
        {
            if (a is null || b is null) return a is null ? (b is null ? 0 : -1) : 1;
            if (a is IConvertible && b is IConvertible && decimal.TryParse(Convert.ToString(a, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var x)
                && decimal.TryParse(Convert.ToString(b, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var y)) return x.CompareTo(y);
            return string.Compare(a.ToString(), b.ToString(), StringComparison.OrdinalIgnoreCase);
        }
    }
}
