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
/// index of the yes/no column that says whether a row counts for it (null = every row of the group). SCRUM-1161: with <paramref name="FromIndex"/> the value is the days from the date in that
/// column to the date in <paramref name="ValueIndex"/> (a row without either date is skipped).</summary>
public sealed record AggregateMeasure(string Name, string Function, int? ValueIndex, int? FilterIndex = null, int? FromIndex = null);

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
/// <item>a measure <c>where</c> (same grammar) counts or sums only the rows of the group that pass it: <c>{ "name": "open", "fn": "count", "where": { "Status": "Open" } }</c>;</item>
/// <item><c>lookups</c> label the group key with a property of another registered entity, in the grid's lookup shape: <c>[ { "name": "disciplineName", "entity": "Discipline",
/// "foreignKey": "DisciplineId", "label": "Name" } ]</c>. The foreign key is the <c>groupBy</c> property (not with a month bucket); the labels are read for the groups of the page, and a user who may
/// not read the looked-up entity gets null in that column, as in the grid.</item>
/// <item>SCRUM-1158: <c>"through": "WorkOrder"</c>, a reference of the entity to a registered parent (its key readable here), aggregates the rows of the parents the page's filters keep:
/// the request's grid filters apply to the parent (<c>f.status=eq:Open</c> is <c>WorkOrder.Status</c>), the reader needs the parent's full read, and only rows whose parent the reader may
/// see under the parent's row scope count. The fixed where can name the parent too, as a path (<c>"WorkOrder.Priority": "Critical"</c>). The CMMS spare cost of the filtered work orders:
/// <c>{ "entity": "MaintenanceSpareUsage", "through": "WorkOrder", "where": { "IsActive": true }, "measures": [ { "name": "spareCost", "fn": "sum", "property": "TotalCost" } ] }</c>.</item>
/// <item>SCRUM-1161: a measure reads the days between two readable date properties in place of <c>property</c>: <c>{ "name": "avgCompletionDays", "fn": "avg", "days": { "from": "CreatedDate",
/// "to": "CompletionDate" } }</c> (to minus from, in days with the fraction; a row without either date is skipped; sum, avg, min and max).</item>
/// <item>SCRUM-1250 (ERP round 1): a measure <c>{ "fn": "expr", "expr": "..." }</c> is worked out from the measures before it (<see cref="AggregateExpressions"/>), and <c>measureRows</c> gives
/// the one row of totals as a row per measure, each with the <c>label</c> of its measure (<see cref="AggregateMeasureRows"/>).</item>
/// </list>
/// </summary>
public sealed class EntityAggregateProvider(IServiceScopeFactory scopes, EntityCatalog catalog) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    /// <summary>
    /// SCRUM-1283: the rights checks of the query that need no row: the properties the user may read (the full read or a read grant; null: nothing), and with <c>through</c> the full read of the
    /// parent (the query checks that again where it uses it). Null when the user may not read. What the definition reads is held to that set by <see cref="Covered"/>.
    /// </summary>
    private async Task<IReadOnlySet<string>?> GateAsync(IServiceProvider services, EntityRegistration entity, GridDataRequest request, CancellationToken ct)
    {
        if (OpenCounts.On(request.Parameters)) return entity.Readable;   // SCRUM-1087
        var readable = await EntityAccess.ReadableAsync(services, entity, request.Parameters, request.Roles, ct);
        if (readable is null) return null;
        if (request.Parameters.GetValueOrDefault("through") is { Length: > 0 } throughName && EntityFilters.Reference(entity, throughName, catalog, out _, out _) is { } parent
            && !await EntityAccess.CanReadAsync(services, parent, request.Roles, ct)) return null;
        return readable;
    }

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        if (catalog.Get(request.Parameters.GetValueOrDefault("entity")) is not { } entity) return true;
        using var scope = ActionScope.Open(scopes);
        if (await GateAsync(scope.ServiceProvider, entity, request, ct) is not { } readable) return false;
        try { return Covered(readable, entity, Read(request.Parameters)); }   // SCRUM-1301: the query's own check
        catch (System.Text.Json.JsonException) { return true; }   // a malformed definition: refused for that, not for the user
    }

    /// <summary>What the query reads, from its parameters: the group, the measures and the properties they read, the fixed where, and its plain entries (the filter forms left out).</summary>
    private sealed record Reads(string? GroupBy, IReadOnlyList<JsonObject> Measures, List<string> ValueProperties, JsonObject? WhereObject, Dictionary<string, string?> Where);

    private static Reads Read(IReadOnlyDictionary<string, string?> parameters)
    {
        var groupBy = parameters.GetValueOrDefault("groupBy");
        if (string.IsNullOrEmpty(groupBy)) groupBy = null;
        var measureNodes = (JsonNode.Parse(parameters.GetValueOrDefault("measures") ?? "[]") as JsonArray ?? []).OfType<JsonObject>().ToList();
        var valueProperties = measureNodes.SelectMany(m => ValueNames(m)).Distinct(StringComparer.Ordinal).ToList();
        var whereObject = JsonNode.Parse(parameters.GetValueOrDefault("where") ?? "{}") as JsonObject;
        var where = whereObject?.Where(w => !EntityFilters.IsFilterForm(w.Key, w.Value))
            .ToDictionary(w => w.Key, w => w.Value is JsonValue jv && jv.TryGetValue<string>(out var text) ? text : w.Value?.ToJsonString(), StringComparer.Ordinal) ?? new Dictionary<string, string?>(StringComparer.Ordinal);
        return new Reads(groupBy, measureNodes, valueProperties, whereObject, where);
    }

    /// <summary>
    /// SCRUM-1171: under a read grant the group, the measured values and the plain where are granted fields; the filters are checked against the same set (EntityFilters.Fields).
    /// SCRUM-1301: one check, asked by the query and by <see cref="MayAsync"/>.
    /// </summary>
    private static bool Covered(IReadOnlySet<string> readable, EntityRegistration entity, Reads reads)
        => EntityAccess.Covers(readable, entity, reads.ValueProperties.Concat(reads.Where.Keys).Concat(reads.GroupBy is null ? Array.Empty<string>() : [reads.GroupBy]));

    public const int DefaultMaxRows = 50000;
    public const int AbsoluteMaxRows = 200000;
    public const int MostMonths = 480;   // of a bucket without gaps
    public const int MaxMonths = 120;
    public const int MaxLookups = 10;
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
        if (EntityRows.CheckPurpose(entity, parameters!["rows"]) is { } wrongRows) errors.Add(wrongRows);   // SCRUM-1184
        OpenCounts.Check(parameters, errors);   // SCRUM-1087
        RecordAccess.CheckPermission(parameters!["permission"], "/permission", errors);   // SCRUM-1350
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
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (parameters["measures"] is not JsonArray measures || measures.Count is 0 or > 10) errors.Add(new("/measures", "required", "Def_Err_Required", "measures is a list of 1 to 10 aggregates."));
        else
        {
            for (var i = 0; i < measures.Count; i++)
            {
                if (measures[i] is not JsonObject m) { errors.Add(new($"/measures/{i}", "wrong-type", "Def_Err_Type", "A measure is an object.")); continue; }
                var name = EntityJson.Str(m["name"]);
                var fn = EntityJson.Str(m["fn"]);
                if (string.IsNullOrWhiteSpace(name)) errors.Add(new($"/measures/{i}/name", "required", "Def_Err_Required", "A measure needs a name (the column key)."));
                else if (!names.Add(name) || (groupBy is not null && name == EntityCatalog.Camel(groupBy))) errors.Add(new($"/measures/{i}/name", "duplicate", "Def_Err_Duplicate", $"The column name '{name}' is used twice."));
                if (AggregateExpressions.Is(m)) { if (AggregateExpressions.Check(m, i) is { } wrongExpression) errors.Add(wrongExpression); continue; }   // SCRUM-1250 (ERP round 1): a measure worked out from the measures before it
                if (m["where"] is { } mw)
                {
                    if (mw is JsonObject { Count: > 0 } measureWhere) errors.AddRange(EntityFilters.Validate(entity, measureWhere, $"/measures/{i}/where"));
                    else errors.Add(new($"/measures/{i}/where", "wrong-type", "Def_Err_Type", "A measure where is an object with at least one condition."));
                }
                if (fn is null || !Functions.Contains(fn)) { errors.Add(new($"/measures/{i}/fn", "unknown-function", "Def_Err_Type", "fn is count, sum, avg, min, max or expr.")); continue; }
                if (fn == "count") continue;
                if (m["days"] is { } days)   // SCRUM-1161: the days between two dates
                {
                    if (m["property"] is not null) errors.Add(new($"/measures/{i}/days", "wrong-type", "Def_Err_Type", "A measure reads either property or days, not both."));
                    else if (days is not JsonObject { Count: 2 } between || !IsDate(entity, EntityJson.Str(between["from"])) || !IsDate(entity, EntityJson.Str(between["to"])))
                        errors.Add(new($"/measures/{i}/days", "not-date", "Def_Err_NotReadable", $"days is {{ \"from\": ..., \"to\": ... }}, two readable date properties of {entity.Name}."));
                    continue;
                }
                var prop = entity.ClrType.GetProperty(EntityJson.Str(m["property"]) ?? "");
                var type = prop is null ? null : Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
                if (prop is null || !entity.Readable.Contains(prop.Name) || type is null || !Numbers.Contains(type))
                    errors.Add(new($"/measures/{i}/property", "not-numeric", "Def_Err_NotReadable", $"{fn} reads a readable number property of {entity.Name}."));
            }
        }
        if (parameters["where"] is JsonObject where) errors.AddRange(EntityFilters.Validate(entity, where, "/where"));
        errors.AddRange(AggregateMeasureRows.Validate(parameters));   // SCRUM-1250 (ERP round 1): the row of totals as a row per measure, and the labels of the measures
        // SCRUM-1158: the parent the page's filters apply to
        if (parameters["through"] is { } through && (EntityJson.Str(through) is not { Length: > 0 } navigation || EntityFilters.Reference(entity, navigation, catalog, out _, out _) is null))
            errors.Add(new("/through", "not-readable", "Def_Err_NotReadable", $"through is a reference of {entity.Name} to a registered entity whose key is readable here."));
        if (parameters["lookups"] is { } lookupsNode)
        {
            if (lookupsNode is not JsonArray lookups || lookups.Count > MaxLookups) errors.Add(new("/lookups", "wrong-type", "Def_Err_Type", $"lookups is a list of at most {MaxLookups} lookups."));
            else
                for (var i = 0; i < lookups.Count; i++)
                {
                    if (lookups[i] is not JsonObject l) { errors.Add(new($"/lookups/{i}", "wrong-type", "Def_Err_Type", "A lookup is an object.")); continue; }
                    var name = EntityJson.Str(l["name"]);
                    if (string.IsNullOrWhiteSpace(name)) errors.Add(new($"/lookups/{i}/name", "required", "Def_Err_Required", "A lookup needs a name (the column key)."));
                    else if (!names.Add(name) || (groupBy is not null && name == EntityCatalog.Camel(groupBy))) errors.Add(new($"/lookups/{i}/name", "duplicate", "Def_Err_Duplicate", $"The column name '{name}' is used twice."));
                    var target = catalog.Get(EntityJson.Str(l["entity"]));
                    if (target is null) { errors.Add(new($"/lookups/{i}/entity", "unknown-entity", "Def_Err_UnknownEntity", "The looked-up entity is not registered.")); continue; }
                    if (groupBy is null || EntityJson.Str(l["foreignKey"]) != groupBy || parameters["bucket"] is not null)
                        errors.Add(new($"/lookups/{i}/foreignKey", "not-group", "Def_Err_Type", "A lookup labels the group: foreignKey is the groupBy property, without a month bucket."));
                    else if (Underlying(entity.ClrType.GetProperty(groupBy)?.PropertyType) != Underlying(target.ClrType.GetProperty(target.KeyProperty)?.PropertyType))
                        errors.Add(new($"/lookups/{i}/foreignKey", "wrong-type", "Def_Err_Type", $"{groupBy} and the key of {target.Name} are not the same type."));
                    if (!target.Readable.Contains(EntityJson.Str(l["label"]) ?? "")) errors.Add(new($"/lookups/{i}/label", "not-readable", "Def_Err_NotReadable", $"'{EntityJson.Str(l["label"])}' is not a readable property of {target.Name}."));
                }
        }
        return errors;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var entity = catalog.Get(request.Parameters.GetValueOrDefault("entity")) ?? throw new GridQueryException("unknown entity");
        using var scope = ActionScope.Open(scopes);
        var readable = await GateAsync(scope.ServiceProvider, entity, request, ct) ?? throw new UnauthorizedAccessException();   // SCRUM-1171: the full read or a read grant; SCRUM-1283: the gate MayAsync asks
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var open = OpenCounts.On(request.Parameters);   // SCRUM-1087
        var visible = open ? null : await EntityRows.VisibleAsync(scope.ServiceProvider, db, entity, request.Roles, request.UserName, ct, purpose: request.Parameters.GetValueOrDefault("rows"));   // SCRUM-1154: the rows the user may see, as in the grid; SCRUM-1184: a named scope

        var reads = Read(request.Parameters);
        var (groupBy, measureNodes, valueProperties, whereObject, where) = reads;
        // a filtered measure reads one yes/no column after the value columns: the rows of the group it counts
        var measureFilters = measureNodes.Select(m => m["where"] as JsonObject).Where(w => w is not null).Select(w => w!.ToJsonString()).Distinct(StringComparer.Ordinal).ToList();
        var measures = measureNodes.Where(m => !AggregateExpressions.Is(m)).Select(m => new AggregateMeasure(EntityJson.Str(m["name"])!, EntityJson.Str(m["fn"])!,
            EntityJson.Str(m["fn"]) == "count" ? null : valueProperties.IndexOf(DaysEnd(m, "to") ?? EntityJson.Str(m["property"])!) + 1,
            m["where"] is JsonObject w ? 1 + valueProperties.Count + measureFilters.IndexOf(w.ToJsonString()) : null,
            EntityJson.Str(m["fn"]) != "count" && DaysEnd(m, "from") is { } start ? valueProperties.IndexOf(start) + 1 : null)).ToList();
        var user = SignedInUser.From(scope.ServiceProvider, request.UserName);   // SCRUM-1177: "$user.employeeId" and "$user.name" of the fixed where and the measure where, never from the address
        // SCRUM-1158: with "through" the page's filters are on the parent: the reader needs its full read, and its row scope keeps only the rows of parents the reader may see
        // SCRUM-1250 (ERP round 1): with measureRows the grid's filters on the two columns of the rows are filters of those rows, not of the entity
        var measureRows = groupBy is null ? AggregateMeasureRows.Of(request.Parameters) : null;
        IReadOnlyList<GridFilter> pageFilters = measureRows is null ? OpenCounts.Filters(request) : OpenCounts.Filters(request).Where(f => !AggregateMeasureRows.IsColumn(measureRows, f.Field)).ToList();
        PropertyInfo? throughNavigation = null;
        LambdaExpression? parentVisible = null;
        if (request.Parameters.GetValueOrDefault("through") is { Length: > 0 } throughName)
        {
            var parent = EntityFilters.Reference(entity, throughName, catalog, out throughNavigation, out _) ?? throw new GridQueryException($"\"{throughName}\" is not a reference of {entity.Name} to a registered entity.");
            if (!await EntityAccess.CanReadAsync(scope.ServiceProvider, parent, request.Roles, ct)) throw new UnauthorizedAccessException();
            parentVisible = await EntityRows.VisibleAsync(scope.ServiceProvider, db, parent, request.Roles, request.UserName, ct, catalog: catalog);
            pageFilters = pageFilters.Select(f => f with { Field = throughNavigation!.Name + "." + f.Field }).ToList();
        }
        var filters = EntityFilters.FromWhere(whereObject, user).Concat(pageFilters).ToList();
        if (!Covered(readable, entity, reads)) throw new UnauthorizedAccessException();   // SCRUM-1171, SCRUM-1301: the check MayAsync asks
        var maxRows = int.TryParse(request.Parameters.GetValueOrDefault("maxRows"), CultureInfo.InvariantCulture, out var configured) ? Math.Clamp(configured, 1, AbsoluteMaxRows) : DefaultMaxRows;

        var load = typeof(EntityAggregateProvider).GetMethod(nameof(Load), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity.ClrType);
        var rows = await (Task<List<object?[]>>)load.Invoke(null, [db, entity, readable, visible, groupBy, valueProperties, where, filters,
            measureFilters.Select(f => (IReadOnlyList<GridFilter>)EntityFilters.FromWhere(JsonNode.Parse(f) as JsonObject, user).Concat(Plain(JsonNode.Parse(f) as JsonObject)).ToList()).ToList(), maxRows,
            throughNavigation, parentVisible, catalog, ct])!;
        List<Dictionary<string, object?>> grouped;
        if (groupBy is null) grouped = [Totals(rows, measures)];
        else if (request.Parameters.GetValueOrDefault("bucket") == "month")
            grouped = Months(rows, EntityCatalog.Camel(groupBy), measures, int.TryParse(request.Parameters.GetValueOrDefault("months"), CultureInfo.InvariantCulture, out var window) ? Math.Clamp(window, 1, MaxMonths) : null, DateTime.Now);
        else grouped = Aggregate(rows, EntityCatalog.Camel(groupBy), measures);
        AggregateExpressions.Apply(grouped, measureNodes, DateTime.Today);   // SCRUM-1250 (ERP round 1): the expr measures, over the values of each row
        if (measureRows is not null) return AggregateMeasureRows.Page(AggregateMeasureRows.Rows(grouped[0], measureNodes, measureRows, request.Culture), measureRows, request.Grid);
        var (items, total) = Shape(grouped, request.Grid);

        // lookups: the label of the group key (a discipline name for a discipline id), one query per lookup for the groups of this page, as the entity grid does
        if (groupBy is not null && items.Count > 0 && JsonNode.Parse(request.Parameters.GetValueOrDefault("lookups") ?? "[]") is JsonArray lookups && lookups.Count > 0)
        {
            var page = items.Cast<Dictionary<string, object?>>().ToList();
            var groupName = EntityCatalog.Camel(groupBy);
            var ids = GroupIds(page, groupName);
            foreach (var l in lookups.OfType<JsonObject>())
            {
                var target = catalog.Get(EntityJson.Str(l["entity"]))!;
                var column = EntityJson.Str(l["name"])!;
                var labels = new Dictionary<string, string>(StringComparer.Ordinal);
                if (ids.Count > 0 && (open ? target.Readable : await EntityAccess.ReadableAsync(scope.ServiceProvider, target, request.Roles, ct)) is { } targetReadable && EntityAccess.Covers(targetReadable, target, [EntityJson.Str(l["label"]) ?? ""]))
                {
                    var lm = typeof(EntityGridProvider).GetMethod(nameof(EntityGridProvider.Labels), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(target.ClrType);
                    var targetVisible = open ? null : await EntityRows.VisibleAsync(scope.ServiceProvider, db, target, request.Roles, request.UserName, ct);
                    labels = await (Task<Dictionary<string, string>>)lm.Invoke(null, [db, ids, target.KeyProperty, EntityJson.Str(l["label"])!, targetVisible, ct])!;
                }
                Label(page, groupName, column, labels);
            }
        }
        return (items, total);
    }

    /// <summary>SCRUM-1104: the distinct group keys of the rows, without the empty key of the rows that have none.</summary>
    public static List<object> GroupIds(IEnumerable<Dictionary<string, object?>> rows, string groupName)
        => rows.Select(r => r.GetValueOrDefault(groupName)).OfType<object>().Where(v => EntityJson.Show(v).Length > 0).Distinct().ToList();

    /// <summary>SCRUM-1104: puts the label of each row's group key in <paramref name="column"/>; a key without a label (no such row, no read right, the empty group) gets null.</summary>
    public static void Label(IEnumerable<Dictionary<string, object?>> rows, string groupName, string column, IReadOnlyDictionary<string, string> labels)
    {
        foreach (var row in rows)
            row[column] = row.GetValueOrDefault(groupName) is { } key && EntityJson.Show(key) is { Length: > 0 } shown ? labels.GetValueOrDefault(shown) : null;
    }

    private static Type? Underlying(Type? type) => type is null ? null : Nullable.GetUnderlyingType(type) ?? type;

    // SCRUM-1161: a readable date property of the entity (an end of a days measure)
    private static bool IsDate(EntityRegistration entity, string? name)
        => name is not null && entity.Readable.Contains(name) && Underlying(entity.ClrType.GetProperty(name)?.PropertyType) is { } type && Dates.Contains(type);

    // SCRUM-1161: the end of a days measure ("from" or "to"), null for any other measure
    private static string? DaysEnd(JsonObject measure, string end) => measure["days"] is JsonObject days ? EntityJson.Str(days[end]) : null;

    // the properties a measure reads: none for count, the two dates of a days measure, else its property
    private static IEnumerable<string> ValueNames(JsonObject measure)
    {
        if (EntityJson.Str(measure["fn"]) == "count" || AggregateExpressions.Is(measure)) return [];
        if (measure["days"] is JsonObject) return [DaysEnd(measure, "from")!, DaysEnd(measure, "to")!];
        return [EntityJson.Str(measure["property"])!];
    }

    /// <summary>The plain (equality) entries of a measure where as eq filters, so a measure where speaks one grammar.</summary>
    private static IEnumerable<GridFilter> Plain(JsonObject? where)
        => where is null ? [] : where.Where(w => !EntityFilters.IsFilterForm(w.Key, w.Value)).Select(w => new GridFilter(w.Key, "eq", w.Value is JsonValue jv && jv.TryGetValue<string>(out var t) ? t : w.Value?.ToJsonString() ?? ""));

    /// <summary>
    /// Reads the group column (or nothing, as null, for totals), the value columns and one yes/no column per filtered measure, of the rows that pass the fixed filters and the grid filters,
    /// at most <paramref name="maxRows"/> of them.
    /// </summary>
    private static async Task<List<object?[]>> Load<T>(PEMSDbContext db, EntityRegistration entity, IReadOnlySet<string> readable, LambdaExpression? visible, string? groupBy, IReadOnlyList<string> valueProperties, IReadOnlyDictionary<string, string?> where,
        IReadOnlyList<GridFilter> filters, IReadOnlyList<IReadOnlyList<GridFilter>> measureFilters, int maxRows, PropertyInfo? throughNavigation, LambdaExpression? parentVisible, EntityCatalog catalog,
        CancellationToken ct) where T : class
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
            columns.Add(Expression.Convert(EntityFilters.Inline(EntityFilters.Predicate<T>(entity, measureFilter, readable: readable)!, x), typeof(object)));
        var selector = Expression.Lambda<Func<T, object?[]>>(Expression.NewArrayInit(typeof(object), columns), x);
        IQueryable<T> query = EntityRows.Of<T>(db, visible);
        if (predicate is not null) query = query.Where(Expression.Lambda<Func<T, bool>>(predicate, x));
        if (throughNavigation is not null && parentVisible is not null) query = query.Where(ParentVisible<T>(throughNavigation, parentVisible));   // SCRUM-1158
        query = EntityFilters.Apply(query, entity, filters, catalog, readable);
        return await query.Take(maxRows).Select(selector).ToListAsync(ct);
    }

    /// <summary>SCRUM-1158: <c>x =&gt; x.Parent != null &amp;&amp; (the parent's row scope over x.Parent)</c>.</summary>
    internal static Expression<Func<T, bool>> ParentVisible<T>(PropertyInfo navigation, LambdaExpression parentVisible) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        var parent = Expression.Property(x, navigation);
        var body = new ParameterSwap(parentVisible.Parameters[0], parent).Visit(parentVisible.Body);
        return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(Expression.NotEqual(parent, Expression.Constant(null, parent.Type)), body), x);
    }

    private sealed class ParameterSwap(ParameterExpression from, Expression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }

    private static decimal? Number(object? value) => value is null ? null : Convert.ToDecimal(value, CultureInfo.InvariantCulture);

    // SCRUM-1161: the days from one date to another, with the fraction (as TimeSpan.TotalDays); null when either is missing
    private static decimal? Days(object? start, object? end) => AsDate(start) is { } f && AsDate(end) is { } t ? (decimal)(t - f).TotalDays : null;

    private static DateTime? AsDate(object? value) => value switch
    {
        DateTime d => d,
        DateOnly d => d.ToDateTime(TimeOnly.MinValue),
        DateTimeOffset d => d.UtcDateTime,
        _ => null,
    };

    /// <summary>The measures of one group of rows; a filtered measure only sees the rows whose filter column is true.</summary>
    private static void Measure(Dictionary<string, object?> row, IReadOnlyCollection<object?[]> group, IReadOnlyList<AggregateMeasure> measures)
    {
        foreach (var m in measures)
        {
            IReadOnlyCollection<object?[]> rows = m.FilterIndex is int f ? group.Where(r => r[f] is true).ToList() : group;
            if (m.Function == "count") { row[m.Name] = rows.Count; continue; }
            if (m.Function == "countDistinct") { row[m.Name] = rows.Select(r => r[m.ValueIndex!.Value]).Where(v => v is not null && v is not DBNull).Select(v => v!.ToString()).Distinct(StringComparer.Ordinal).Count(); continue; }   // SCRUM-1250 (wave 2c)
            var values = rows.Select(r => m.FromIndex is int fi ? Days(r[fi], r[m.ValueIndex!.Value]) : Number(r[m.ValueIndex!.Value])).Where(v => v.HasValue).Select(v => v!.Value).ToList();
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
    /// <paramref name="now"/> are kept, each one present (a month without rows counts 0), oldest first. SCRUM-1087: with <paramref name="empty"/> every month between the first and the last one with
    /// rows is present too, so a chart over time and a running total have no gap.
    /// </summary>
    public static List<Dictionary<string, object?>> Months(IEnumerable<object?[]> rows, string groupName, IReadOnlyList<AggregateMeasure> measures, int? months, DateTime now, bool empty = false)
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
            : empty && byMonth.Count > 0 ? Between(byMonth.Keys.Min(StringComparer.Ordinal)!, byMonth.Keys.Max(StringComparer.Ordinal)!) : byMonth.Keys.Order(StringComparer.Ordinal).ToList();
        return keys.Select(k =>
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal) { [groupName] = k };
            Measure(row, byMonth.GetValueOrDefault(k) ?? [], measures);
            return row;
        }).ToList();
    }

    // the months from the first to the last; dates further apart than a chart can show (a mistyped year) keep only the last ones
    private static List<string> Between(string first, string last)
    {
        static DateTime Day(string month) => DateTime.ParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var (from, to) = (Day(first), Day(last));
        var count = Math.Min((to.Year - from.Year) * 12 + to.Month - from.Month + 1, MostMonths);
        return Enumerable.Range(0, count).Select(i => to.AddMonths(i - count + 1).ToString("yyyy-MM", CultureInfo.InvariantCulture)).ToList();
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
