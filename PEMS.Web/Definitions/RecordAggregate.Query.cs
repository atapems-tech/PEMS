using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// the run of record-aggregate: the checks against the record type, the columns and the filter of the read, then the grouped rows as they are answered
public sealed partial class RecordAggregateProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var type = (await OpenCounts.GateAsync(services, request.Parameters, request.Roles, ct)).Readable();   // the gate MayAsync asks
        var reads = Read(request.Parameters);
        var groups = reads.Groups;
        var bucket = BucketOf(request.Parameters);
        CheckFields(type, reads, bucket);
        var measureNodes = reads.Measures.Where(m => !IsDerived(m)).ToList();
        var derived = reads.Measures.Where(IsDerived).Select(DerivedOf).ToList();
        // each distinct measure where is one bit column after the values; its measure counts or totals the rows where it is 1
        var measureWheres = measureNodes.Select(m => m["where"]).OfType<JsonObject>().Select(w => w.ToJsonString()).Distinct(StringComparer.Ordinal).ToList();
        var worked = WorkedColumns(type, reads, measureNodes, request);
        var asked = AskedOf(reads, measureNodes, measureWheres, worked);
        var measures = measureNodes.Select((m, i) => AggregateMeasure.Grouped(m, groups.Count + i)).ToList();

        var maxRows = MostGroups(request.Parameters);
        var parameters = new List<object?> { maxRows + 1 };
        var filter = await FilterAsync(services, type, reads, request, parameters, ct);
        var selected = groups.Concat(reads.ValueFields).Select(c => RecordSql.Column(type, c)).ToList();
        foreach (var measureWhere in measureWheres)   // its values are parameters of the same read; it may test a path
        {
            var tested = new RecordFilter(type, parameters);
            await tested.WhereAsync(services, JsonNode.Parse(measureWhere) as JsonObject, request.Asked, request.UserName, ct);
            selected.Add($"CAST(CASE WHEN {tested.Condition} THEN 1 ELSE 0 END AS bit)");
        }
        selected.AddRange(worked.Select(e => e.Sql));

        var db = services.GetRequiredService<PEMSDbContext>();
        var keys = groups.Select(g => KeyOf(type, g, bucket)).ToList();
        var names = Enumerable.Range(0, groups.Count + measures.Count).Select(at => "v" + at.ToString(CultureInfo.InvariantCulture)).ToList();
        var rows = await RecordDb.RowsAsync(db, RecordAggregateSql.Of(selected, RecordSql.Quoted(type.Key) + filter.Sql, keys, asked), parameters, names, ct);
        AggregateGroups.Refuse(rows.Count, maxRows);
        var settingsKeys = derived.Select(d => d.Settings).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var settings = settingsKeys.Count == 0 ? null : await RecordRules.SettingsAsync(services, db, settingsKeys, ct);
        var values = rows.Select(r => names.Select((n, at) => bucket is not null && at == 0 ? r[n] : RecordValues.Shown(r[n])).ToArray());
        var grouped = Compute(values, groups, measures, derived, settings, bucket);
        // a group by a lookup field gets the label of the row it points to (lookups name group fields)
        var lookups = request.Parameters.GetValueOrDefault("lookups");
        await RecordLookups.ApplyAsync(services, db, type, grouped, lookups, request.Roles, request.UserName, request.Culture, ct);
        if (groups.Count == 0 && AggregateMeasureRows.Of(request.Parameters) is { } shape)
            return AggregateMeasureRows.Page(AggregateMeasureRows.Rows(grouped[0], reads.Measures, shape, request.Culture), shape, request.Grid);
        return Shaped(grouped, request);
    }

    private static DerivedMeasure DerivedOf(JsonObject m)
        => new(Str(m["name"])!, Str(m["fn"])!, Str(m["of"]) ?? "", Str(m["by"]), Str(m["expr"]), Str(m["settings"]));

    /// <summary>Refuses a group or a value that is not a field of the type, or not of the type of field its use needs.</summary>
    private static void CheckFields(RecordType type, Reads reads, MonthBucket? bucket)
    {
        var groups = reads.Groups;
        if (groups.Count > 2) throw new GridQueryException("groupBy names at most two fields");
        if (RecordFields.Unknown(type, groups.Concat(reads.ValueFields)) is { } unknown)
            throw new GridQueryException($"'{unknown}' is not a field of {type.Key}.");
        if (bucket is not null && groups.Count == 1 && RecordFields.Of(type, groups[0]) is not { Type: "date" or "datetime" })
            throw new GridQueryException($"'{groups[0]}' is not a date field of {type.Key}: a month bucket groups a date.");
        if (reads.ValueFields.FirstOrDefault(v => RecordFields.Of(type, v)!.Type is not ("number" or "decimal")) is { } notNumber)
            throw new GridQueryException($"'{notNumber}' is not a number field.");
    }

    /// <summary>
    /// The columns after the measure wheres: one for each days measure (the days from one date to another, worked out by the database) and one for each
    /// distinct count (the field).
    /// </summary>
    private static List<(JsonObject Node, string Sql)> WorkedColumns(RecordType type, Reads reads, List<JsonObject> measureNodes, GridDataRequest request)
    {
        var picks = RecordChildPick.Read(request.Parameters.GetValueOrDefault("with"));
        if (RecordFields.Unknown(type, RecordChildPick.OwnFields(picks)) is { } notTied)
            throw new GridQueryException($"'{notTied}' is not a field of {type.Key}.");
        if (RecordFields.Unknown(type, reads.Other) is { } notRead) throw new GridQueryException($"'{notRead}' is not a field of {type.Key}.");
        string DateColumn(string name)
        {
            if (picks.TryGetValue(name, out var pick))
                return RecordChildPick.Sql(type, pick) ?? throw new GridQueryException($"The pick '{name}' of with is not set up.");
            return RecordFields.Of(type, name) is { Type: "date" or "datetime" } ? RecordSql.Column(type, name)
                : throw new GridQueryException($"'{name}' is not a date field of {type.Key} or an alias of with.");
        }
        var worked = new List<(JsonObject Node, string Sql)>();
        foreach (var m in measureNodes)
            if (m["days"] is JsonObject days)
                worked.Add((m, $"CAST(DATEDIFF_BIG(second, {DateColumn(Str(days["from"])!)}, {DateColumn(Str(days["to"])!)}) AS float) / 86400.0"));
            else if (Str(m["fn"]) == "countDistinct") worked.Add((m, RecordSql.Column(type, Str(m["field"])!)));
        return worked;
    }

    /// <summary>
    /// The measures as the read asks them: each with the place of its value and of its where among the columns (groups, values, wheres, worked out ones).
    /// </summary>
    private static List<RecordAggregateSql.Asked> AskedOf(Reads reads, List<JsonObject> measureNodes, List<string> measureWheres,
        List<(JsonObject Node, string Sql)> worked)
    {
        var firstWhere = reads.Groups.Count + reads.ValueFields.Count;
        int? ValueOf(JsonObject m)
        {
            if (worked.FindIndex(e => e.Node == m) is var at and >= 0) return firstWhere + measureWheres.Count + at;
            return Str(m["fn"]) == "count" ? null : reads.ValueFields.IndexOf(Str(m["field"])!) + reads.Groups.Count;
        }
        return measureNodes.Select(m => new RecordAggregateSql.Asked(Str(m["fn"])!, ValueOf(m),
            m["where"] is JsonObject where ? firstWhere + measureWheres.IndexOf(where.ToJsonString()) : null)).ToList();
    }

    /// <summary>
    /// The rows that are read: those the user may see (<c>allRows</c>: every row the where keeps), the where of the source and the filters of the page.
    /// </summary>
    private static async Task<RecordFilter> FilterAsync(IServiceProvider services, RecordType type, Reads reads, GridDataRequest request,
        List<object?> parameters, CancellationToken ct)
    {
        var filter = new RecordFilter(type, parameters);
        if (!RecordAccess.AllRows(request.Parameters)) RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);
        var where = JsonNode.Parse(request.Parameters.GetValueOrDefault("where") ?? "{}") as JsonObject;
        await filter.WhereAsync(services, where, request.Asked, request.UserName, ct);
        // the page filters (f.{field}) on the fields named in filterable, so a detail page totals the children of its own record; without filterable they
        // are not applied
        if (RecordFields.Unknown(type, reads.Filterable) is { } notField) throw new GridQueryException($"'{notField}' is not a field of {type.Key}.");
        if (reads.Filterable.Count > 0) foreach (var f in PageFilters(request)) filter.Column(f, reads.Filterable);
        if (ReadsHidden(type, request.Roles, reads)) throw new UnauthorizedAccessException();   // the check MayAsync asks
        if (RecordFields.Unknown(type, reads.Conditioned) is { } notTested) throw new GridQueryException($"'{notTested}' is not a field of {type.Key}.");
        return filter;
    }

    /// <summary>How the database groups by a field; a month bucket is read as a date (not its text), so the months are cut from the value.</summary>
    private static RecordAggregateSql.GroupKey KeyOf(RecordType type, string group, MonthBucket? bucket)
    {
        if (bucket is not null) return RecordAggregateSql.GroupKey.Month;
        return RecordFields.Of(type, group) is { Type: "date" or "datetime" } ? RecordAggregateSql.GroupKey.Second : RecordAggregateSql.GroupKey.Plain;
    }

    // with measureRows a filter on one of its two columns is a filter of those rows, not of the records
    private static IEnumerable<GridFilter> PageFilters(GridDataRequest request)
    {
        var (shape, second) = (AggregateMeasureRows.Of(request.Parameters), request.Parameters.Json(RecordGridProvider.AliasParameter) as JsonObject);
        // a page filters by the name it shows (as)
        return request.Grid.Filters.Where(f => shape is null || !AggregateMeasureRows.IsColumn(shape, f.Field))
            .Select(f => f with { Field = Str(second?[f.Field]) ?? f.Field });
    }

    // `sort` is the order when the request asks for none, `limit` keeps the first groups of the order
    private static (IReadOnlyList<object> Items, int Total) Shaped(List<Dictionary<string, object?>> grouped, GridDataRequest request)
    {
        // "as", a second name of a group field, as in a grid
        foreach (var (second, group) in request.Parameters.Json(RecordGridProvider.AliasParameter) as JsonObject ?? [])
            foreach (var row in grouped) row[second] = row.GetValueOrDefault(Str(group) ?? "");
        var sortRequest = request.Grid;
        if (sortRequest.Sort.Count == 0 && JsonNode.Parse(request.Parameters.GetValueOrDefault("sort") ?? "[]") is JsonArray defaultSort
            && defaultSort.Count > 0)
            sortRequest = sortRequest with { Sort = EntityJson.Names(defaultSort).Select(n => new GridSort(n.TrimStart('-'), n.StartsWith('-'))).ToList() };
        if (int.TryParse(request.Parameters.GetValueOrDefault("limit"), CultureInfo.InvariantCulture, out var keep) && keep > 0)
        {
            var all = AggregateGroups.Shape(grouped, sortRequest with { Page = 1, PageSize = Math.Max(1, keep) });
            grouped = all.Items.Cast<Dictionary<string, object?>>().ToList();
            sortRequest = sortRequest with { Page = request.Grid.Page, PageSize = request.Grid.PageSize };
        }
        return AggregateGroups.Shape(grouped, sortRequest);
    }
}
