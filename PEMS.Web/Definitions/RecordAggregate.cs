using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// Aggregates of a record type for dashboards and reports: <c>{ "kind": "grid", "provider": "record-aggregate", "parameters": { "recordType": "tool-loans-loan", "groupBy": "status",
/// "measures": [ { "name": "loans", "fn": "count" }, { "name": "items", "fn": "sum", "field": "quantity" } ], "where": { "isActive": true }, "maxRows": 50000 } }</c>. Same grouping (in the
/// database, <see cref="RecordAggregateSql"/>; <c>maxRows</c> is the most groups), sorting and paging as <see cref="AggregateGroups"/>. SCRUM-1009: <c>groupBy</c> may be a list of two fields (a likelihood by impact matrix in one read); a measure <c>{ "fn": "share", "of": "loans" }</c> is
/// a measure's part of its total over all groups (0 to 1) and <c>{ "fn": "ratio", "of": "weighted", "by": "weights" }</c> one measure divided by another (a weighted average); both name earlier
/// measures and give null when they would divide by zero. SCRUM-1209: <c>{ "name": "score", "fn": "expr", "expr": "measures.weight * measures.rating" }</c> works out an expression (ADR-0015) per group
/// over <c>measures</c> (the group's values and the measures before it) and, with <c>"settings": "x-settings"</c>, <c>settings</c> (the newest active row of that record type, as in a computed
/// field, SCRUM-1027); null when it does not work out or the settings row is missing. Without <c>groupBy</c> the result is one row of totals (a KPI strip over the whole record type). SCRUM-1204: <c>"filterable": ["parentId"]</c>
/// lets the page filter those fields (<c>/d/x?f.parentId=7</c>, the operators of the record grid); other request filters are refused, and without it none is applied.
/// </summary>
public sealed class RecordAggregateProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>, IReadsUnderPermission
{
    /// <summary>SCRUM-1082: one row may hold the count of every folder of a list page.</summary>
    public const int MaxMeasures = 20;

    /// <summary>SCRUM-1283: the read of the type, as the query asks it first; SCRUM-1301: and no field hidden from the reader in what the definition reads (<see cref="ReadsHidden"/>).</summary>
    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var (type, may) = await OpenCounts.GateAsync(scope.ServiceProvider, request.Parameters, request.Roles, ct);
        if (type is null || !may) return may;
        try { return !ReadsHidden(type, request.Roles, Read(request.Parameters)); }
        catch (System.Text.Json.JsonException) { return true; }   // a malformed definition: refused for that, not for the user
    }

    /// <summary>
    /// What the query reads, from its parameters: the group fields, the measures (the derived ones included), the fields the plain measures read and the fields a page may filter. SCRUM-1250 (E13):
    /// and the fields the measures' own <c>where</c> test.
    /// </summary>
    private sealed record Reads(IReadOnlyList<string> Groups, IReadOnlyList<JsonObject> Measures, List<string> ValueFields, List<string> Filterable)
    {
        public List<string> Conditioned { get; init; } = [];

        /// <summary>SCRUM-1250 (wave 2c): the own fields a distinct count and a days measure read (they need not be numbers, and a hidden one may not be read).</summary>
        public List<string> Other { get; init; } = [];
    }

    private static Reads Read(IReadOnlyDictionary<string, string?> parameters)
    {
        var allNodes = (JsonNode.Parse(parameters.GetValueOrDefault("measures") ?? "[]") as JsonArray ?? []).OfType<JsonObject>().ToList();
        return new Reads(GroupNames(parameters.GetValueOrDefault("groupBy")), allNodes,
            allNodes.Where(m => !Derived.Contains(EntityJson.Str(m["fn"]) ?? "") && EntityJson.Str(m["fn"]) is not ("count" or "countDistinct") && m["days"] is null).Select(m => EntityJson.Str(m["field"])!).Distinct(StringComparer.Ordinal).ToList(),
            EntityJson.Names(JsonNode.Parse(parameters.GetValueOrDefault("filterable") ?? "[]")).Where(n => n.Length > 0).ToList())
        {
            Other = allNodes.Where(m => EntityJson.Str(m["fn"]) == "countDistinct").Select(m => EntityJson.Str(m["field"]))
                .Concat(allNodes.Where(m => m["days"] is JsonObject).SelectMany(m => new[] { EntityJson.Str(m["days"]!["from"]), EntityJson.Str(m["days"]!["to"]) }))
                .OfType<string>().Where(n => !RecordChildPick.Read(parameters.GetValueOrDefault("with")).ContainsKey(n)).Distinct(StringComparer.Ordinal).ToList(),   // SCRUM-1250 (wave 2c)
            Conditioned = allNodes.Select(m => m["where"]).OfType<JsonObject>().SelectMany(w => RecordWhere.FieldNames(w)).Distinct(StringComparer.Ordinal).ToList(),   // SCRUM-1250 (E13; P8: the own fields of the new parts)
        };
    }

    /// <summary>SCRUM-1263: whether a total, group or filter is over a field the reader may not read, which would show its values. SCRUM-1301: one check, asked by the query and by <see cref="MayAsync"/>.</summary>
    private static bool ReadsHidden(RecordType type, IReadOnlyCollection<string> roles, Reads reads)
        => type.HiddenFrom(roles) is { Count: > 0 } hidden && reads.Groups.Concat(reads.ValueFields).Concat(reads.Filterable).Concat(reads.Conditioned).Concat(reads.Other).Any(hidden.Contains);

    private static readonly HashSet<string> Functions = new(StringComparer.Ordinal) { "count", "countDistinct", "sum", "avg", "min", "max" };
    private static readonly HashSet<string> Derived = new(StringComparer.Ordinal) { "share", "ratio", "expr" };
    private static readonly IReadOnlyCollection<string> ExprRoots = ["measures", "settings"];   // SCRUM-1209
    public string Key => "record-aggregate";

    /// <summary>The group fields: one name, or a list of one or two (JSON text in the request).</summary>
    public static IReadOnlyList<string> GroupNames(JsonNode? node)
    {
        if (node is JsonArray a) return a.Select(x => EntityJson.Str(x) ?? "").ToList();
        if (node is null || EntityJson.Str(node) is not { } s) return Array.Empty<string>();
        return s.TrimStart().StartsWith('[') ? GroupNames(JsonNode.Parse(s)) : new[] { s };
    }

    public static IReadOnlyList<string> GroupNames(string? text) => text is null ? Array.Empty<string>() : GroupNames(JsonValue.Create(text));

    /// <summary>SCRUM-1250 (E6): the group field is a date taken by month (<c>yyyy-MM</c>); with <see cref="Months"/> only the last months up to the one of <see cref="Now"/> are kept, a month without rows counting 0.</summary>
    public sealed record MonthBucket(int? Months, DateTime Now, bool Empty = false);   // SCRUM-1087: Empty, every month between the first and the last

    /// <summary>SCRUM-1250 (E6): <c>"bucket": "month"</c> (and <c>"months": n</c>) of the parameters; null when the source does not bucket.</summary>
    private static MonthBucket? BucketOf(IReadOnlyDictionary<string, string?> parameters)
        => parameters.GetValueOrDefault("bucket") == "month"
            ? new MonthBucket(int.TryParse(parameters.GetValueOrDefault("months"), CultureInfo.InvariantCulture, out var window) ? Math.Clamp(window, 1, AggregateGroups.MaxMonths) : null,
                DateTime.Now, parameters.GetValueOrDefault("emptyMonths") == "true") : null;

    /// <summary>A measure worked out from other measures after the grouping: share of the total of <c>Of</c>, or <c>Of</c> divided by <c>By</c>.</summary>
    public sealed record DerivedMeasure(string Name, string Function, string Of, string? By, string? Expr = null, string? Settings = null);

    /// <summary>Groups the rows (the group values first, then the measured values) by one or two fields and adds the derived measures. Pure, so it is tested without a database.</summary>
    public static List<Dictionary<string, object?>> Compute(IEnumerable<object?[]> rows, IReadOnlyList<string> groups, IReadOnlyList<AggregateMeasure> measures, IReadOnlyList<DerivedMeasure> derived,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>? settings = null, MonthBucket? bucket = null)
    {
        List<Dictionary<string, object?>> result;
        if (groups.Count == 0)
        {
            // no groupBy: one row of totals over all the rows read (a count of 0 when there are none)
            const string all = "\u001Fall";
            var shiftedUp = measures.Select(m => m with { ValueIndex = m.ValueIndex + 1, FilterIndex = m.FilterIndex + 1 }).ToList();   // SCRUM-1250 (E13): a measure's where column too
            result = AggregateGroups.Aggregate(rows.Select(r => new object?[] { "" }.Concat(r).ToArray()), all, shiftedUp)
                .Select(row => row.Where(kv => kv.Key != all).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal)).ToList();
            if (result.Count == 0) result.Add(measures.ToDictionary(m => m.Name, m => m.Function == "count" ? (object?)0 : null, StringComparer.Ordinal));
        }
        else if (groups.Count == 1)
            result = bucket is null ? AggregateGroups.Aggregate(rows, groups[0], measures) : AggregateGroups.Months(rows, groups[0], measures, bucket.Months, bucket.Now, bucket.Empty);   // SCRUM-1250 (E6)
        else
        {
            const string sep = "\u001F", key = "\u001Fgroup";
            var originals = new Dictionary<string, (object? A, object? B)>(StringComparer.Ordinal);
            var keyed = rows.Select(r =>
            {
                var k = (r[0]?.ToString() ?? "") + sep + (r[1]?.ToString() ?? "");
                originals.TryAdd(k, (r[0], r[1]));
                return new object?[] { k }.Concat(r.Skip(2)).ToArray();
            }).ToList();
            var shifted = measures.Select(m => m with { ValueIndex = m.ValueIndex - 1, FilterIndex = m.FilterIndex - 1 }).ToList();   // SCRUM-1250 (E13): a measure's where column too
            result = AggregateGroups.Aggregate(keyed, key, shifted).Select(row =>
            {
                var (a, b) = originals[(string)row[key]!];
                var shaped = new Dictionary<string, object?>(StringComparer.Ordinal) { [groups[0]] = a ?? "", [groups[1]] = b ?? "" };
                foreach (var (n, v) in row) if (n != key) shaped[n] = v;
                return shaped;
            }).ToList();
        }
        foreach (var d in derived)
        {
            if (d.Function == "expr")
                AddExpression(result, d, settings);
            else if (d.Function == "share")
            {
                var total = result.Sum(r => Num(r.GetValueOrDefault(d.Of)) ?? 0m);
                foreach (var r in result) r[d.Name] = total == 0m || Num(r.GetValueOrDefault(d.Of)) is not { } part ? null : (object?)Math.Round(part / total, 6);
            }
            else
                foreach (var r in result)
                    r[d.Name] = Num(r.GetValueOrDefault(d.Of)) is { } top && Num(r.GetValueOrDefault(d.By!)) is { } bottom && bottom != 0m ? (object?)Math.Round(top / bottom, 6) : null;
        }
        return result;
    }

    // SCRUM-1209: an expression over the group's values, the measures before it and a settings row; empty when it does not work out or the settings row is missing
    private static void AddExpression(List<Dictionary<string, object?>> rows, DerivedMeasure measure, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>? settings)
    {
        IReadOnlyDictionary<string, object?>? settingsRow = null;
        var missing = measure.Settings is { } key && (settings is null || !settings.TryGetValue(key, out settingsRow));
        var compiled = !missing && ExpressionCompiler.TryCompile(measure.Expr ?? "", out var c, out _, ExprRoots) ? c : null;
        var shown = settingsRow is null ? new Dictionary<string, object?>() : RecordRules.Shown(settingsRow);
        foreach (var row in rows) row[measure.Name] = compiled is null ? null : Worked(compiled, new(row, StringComparer.Ordinal), shown);
    }

    private static object? Worked(CompiledExpression expression, Dictionary<string, object?> measures, IReadOnlyDictionary<string, object?> settings)
    {
        try
        {
            var value = expression.Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["measures"] = measures, ["settings"] = settings }, DateTime.Today));
            return value is double n ? double.IsFinite(n) ? Math.Round((decimal)n, 6) : null : value is bool or string ? value : null;
        }
        catch (Exception ex) when (ex is ExpressionException or OverflowException) { return null; }
    }

    private static decimal? Num(object? v) => v switch
    {
        null => null,
        decimal m => m,
        int i => i,
        long l => l,
        double d => (decimal)d,
        _ => decimal.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Number, CultureInfo.InvariantCulture, out var x) ? x : null,
    };
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        RecordAccess.CheckAllRows(parameters, errors);   // SCRUM-1250 (wave 2d)
        OpenCounts.Check(parameters, errors);   // SCRUM-1087
        RecordAccess.CheckPermission(parameters?[RecordAccess.Permission], "/permission", errors);   // SCRUM-1364
        var groups = GroupNames(parameters?["groupBy"]);
        var groupNode = parameters?["groupBy"];
        if ((groupNode is not null && groups.Count == 0) || groups.Count > 2 || groups.Any(g => !RecordSql.IsName(g)) || groups.Distinct(StringComparer.Ordinal).Count() != groups.Count)
            errors.Add(new("/groupBy", "invalid-name", "Def_Err_Key", "groupBy is a field name or a list of two different field names; left out, the result is one row of totals."));
        if (parameters?["bucket"] is { } bucketNode && (EntityJson.Str(bucketNode) != "month" || groups.Count != 1))   // SCRUM-1250 (E6)
            errors.Add(new("/bucket", "wrong-type", "Def_Err_Type", "bucket is \"month\" and groups the one date field of groupBy by month (yyyy-MM)."));
        if (parameters?["emptyMonths"] is { } emptyNode && (parameters["bucket"] is null || parameters["months"] is not null || !(emptyNode is JsonValue ev && ev.TryGetValue<bool>(out _))))   // SCRUM-1087
            errors.Add(new("/emptyMonths", "wrong-type", "Def_Err_Type", "emptyMonths is true or false, with bucket \"month\" and without months: a month without rows between the first and the last one counts 0."));
        if (parameters?["months"] is { } monthsNode && (parameters["bucket"] is null || !(monthsNode is JsonValue mo && mo.TryGetValue<int>(out var months) && months is >= 1 and <= AggregateGroups.MaxMonths)))
            errors.Add(new("/months", "range", "Def_Err_Range", $"months is a whole number from 1 to {AggregateGroups.MaxMonths}, with bucket \"month\": the last months up to the current one, a month without rows counting 0."));
        if (parameters?["maxRows"] is { } mr && !(mr is JsonValue mv && mv.TryGetValue<int>(out var max) && max is >= 1 and <= AggregateGroups.AbsoluteMost))
            errors.Add(new("/maxRows", "range", "Def_Err_Range", $"maxRows is a whole number from 1 to {AggregateGroups.AbsoluteMost}."));
        if (parameters?["measures"] is not JsonArray measures || measures.Count is 0 or > MaxMeasures) { errors.Add(new("/measures", "required", "Def_Err_Required", $"measures is a list of 1 to {MaxMeasures} aggregates.")); return errors; }
        var names = new HashSet<string>(groups, StringComparer.Ordinal);
        var measured = new HashSet<string>(StringComparer.Ordinal);   // the plain measures a share or ratio may name
        for (var i = 0; i < measures.Count; i++)
        {
            if (measures[i] is not JsonObject m) { errors.Add(new($"/measures/{i}", "wrong-type", "Def_Err_Type", "A measure is an object.")); continue; }
            var name = EntityJson.Str(m["name"]);
            if (name is null || string.IsNullOrWhiteSpace(name) || !names.Add(name)) errors.Add(new($"/measures/{i}/name", "duplicate", "Def_Err_Duplicate", "A measure has a name of its own (the column key)."));
            var fn = EntityJson.Str(m["fn"]);
            if (fn is not null && Derived.Contains(fn)) { CheckDerived(m, fn, $"/measures/{i}", measured, errors); continue; }
            // SCRUM-1250 (E13): a plain measure may count or total only the rows that pass its own where (the record where grammar, with the operator form)
            if (m["where"] is { } measureWhere && !RecordFilter.IsWhere(measureWhere, requireEntry: true))
                errors.Add(new($"/measures/{i}/where", "wrong-type", "Def_Err_Type", "A measure where is an object of at least one field: a value, or operators (eq, ne, gt, gte, lt, lte, in, notIn, null)."));
            if (fn is null || !Functions.Contains(fn)) errors.Add(new($"/measures/{i}/fn", "unknown-function", "Def_Err_Type", "fn is count, sum, avg, min, max, share, ratio or expr."));
            else if (m["days"] is { } daysNode)   // SCRUM-1250 (wave 2c)
            {
                if (fn is "count" or "countDistinct" || daysNode is not JsonObject { Count: 2 } days || !RecordSql.IsName(EntityJson.Str(days["from"])) || !RecordSql.IsName(EntityJson.Str(days["to"])))
                    errors.Add(new($"/measures/{i}/days", "wrong-type", "Def_Err_Type", "days is { from, to }: two date fields (or aliases of with) of a sum, avg, min or max measure; its value is the days from the first to the second."));
                else if (name is not null) measured.Add(name);
            }
            else if (fn != "count" && !RecordSql.IsName(EntityJson.Str(m["field"]))) errors.Add(new($"/measures/{i}/field", "required", "Def_Err_Required", $"{fn} reads a number field (field)."));
            else if (name is not null) measured.Add(name);
        }
        if (parameters["where"] is { } w && w is not JsonObject) errors.Add(new("/where", "wrong-type", "Def_Err_Type", "where is an object: field to value."));
        foreach (var problem in RecordChildPick.Check(parameters["with"])) errors.Add(new("/with", "wrong-type", "Def_Err_Type", problem));   // SCRUM-1250 (wave 2c)
        if (parameters["limit"] is { } lim && !(lim is JsonValue lv && lv.TryGetValue<int>(out var limit) && limit is >= 1 and <= 1000))
            errors.Add(new("/limit", "range", "Def_Err_Range", "limit is a whole number from 1 to 1000: the groups kept after the sort."));
        if (parameters["sort"] is { } srt && (srt is not JsonArray sa || sa.Count is 0 or > 3 || EntityJson.Names(sa).Any(n => !RecordSql.IsName(n.TrimStart('-')))))
            errors.Add(new("/sort", "invalid-name", "Def_Err_Key", "sort is a list of up to 3 group or measure names, a leading - for descending: the order when the request asks for none."));
        if (parameters["filterable"] is { } fl && (fl is not JsonArray || EntityJson.Names(fl).Any(n => !RecordSql.IsName(n))))   // SCRUM-1204
            errors.Add(new("/filterable", "invalid-name", "Def_Err_Key", "filterable is a list of the field names a page may filter (f.{field})."));
        errors.AddRange(AggregateMeasureRows.Validate(parameters));   // SCRUM-1398: the row of totals as a row per measure
        errors.Expect(parameters["as"], n => n is JsonObject second && second.All(x => RecordLookups.Label.IsMatch(x.Key) && groups.Contains(EntityJson.Str(x.Value) ?? "")), "/as", "as maps a second column name (letters and digits) to a field of groupBy.");   // SCRUM-1398
        RecordLookups.Check(parameters, groups, "groupBy fields", errors);   // SCRUM-1028: the label of a lookup group
        return errors;
    }

    private static int MostGroups(IReadOnlyDictionary<string, string?> parameters)
        => int.TryParse(parameters.GetValueOrDefault("maxRows"), CultureInfo.InvariantCulture, out var configured) ? Math.Clamp(configured, 1, AggregateGroups.AbsoluteMost) : AggregateGroups.DefaultMost;

    // a measure worked out from the ones before it: an expression (SCRUM-1209), a share or a ratio
    private static void CheckDerived(JsonObject m, string fn, string at, HashSet<string> measured, List<DefinitionFieldError> errors)
    {
        const string Earlier = "an earlier count, sum, avg, min or max measure";
        if (fn != "expr")
        {
            if (EntityJson.Str(m["of"]) is not { } of || !measured.Contains(of)) errors.Add(new(at + "/of", "unknown-measure", "Def_Err_Type", $"{fn} names {Earlier} (of)."));
            if (fn == "ratio" && (EntityJson.Str(m["by"]) is not { } by || !measured.Contains(by))) errors.Add(new(at + "/by", "unknown-measure", "Def_Err_Type", $"ratio divides by {Earlier} (by)."));
            return;
        }
        if (EntityJson.Str(m["expr"]) is not { } source || !ExpressionCompiler.TryCompile(source, out _, out _, ExprRoots))
            errors.Add(new(at + "/expr", "invalid-expression", "Def_Err_Type", "expr is an expression over measures (the group values and the measures before it) and settings."));
        if (m["settings"] is { } st && (EntityJson.Str(st) is not { } sk || !RecordSql.IsTypeKey(sk)))
            errors.Add(new(at + "/settings", "invalid-name", "Def_Err_Key", "settings names the record type or model whose newest active row the expression reads."));
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var (gated, may) = await OpenCounts.GateAsync(scope.ServiceProvider, request.Parameters, request.Roles, ct);   // SCRUM-1283: the gate MayAsync asks
        var type = gated ?? throw new GridQueryException("unknown record type");
        if (!may) throw new UnauthorizedAccessException();
        var reads = Read(request.Parameters);
        var (groups, allNodes, valueFields, filterable) = reads;
        if (groups.Count > 2) throw new GridQueryException("groupBy names at most two fields");
        var measureNodes = allNodes.Where(m => !Derived.Contains(EntityJson.Str(m["fn"]) ?? "")).ToList();
        var derived = allNodes.Where(m => Derived.Contains(EntityJson.Str(m["fn"]) ?? ""))
            .Select(m => new DerivedMeasure(EntityJson.Str(m["name"])!, EntityJson.Str(m["fn"])!, EntityJson.Str(m["of"]) ?? "", EntityJson.Str(m["by"]), EntityJson.Str(m["expr"]), EntityJson.Str(m["settings"]))).ToList();
        if (RecordFields.Unknown(type, groups.Concat(valueFields)) is { } unknown) throw new GridQueryException($"'{unknown}' is not a field of {type.Key}.");
        var bucket = BucketOf(request.Parameters);   // SCRUM-1250 (E6)
        if (bucket is not null && groups.Count == 1 && RecordFields.Of(type, groups[0]) is not { Type: "date" or "datetime" }) throw new GridQueryException($"'{groups[0]}' is not a date field of {type.Key}: a month bucket groups a date.");
        if (valueFields.FirstOrDefault(v => RecordFields.Of(type, v)!.Type is not ("number" or "decimal")) is { } notNumber) throw new GridQueryException($"'{notNumber}' is not a number field.");
        // SCRUM-1250 (E13): each distinct measure where is one bit column after the values; its measure counts or totals the rows where it is 1
        var measureWheres = measureNodes.Select(m => m["where"]).OfType<JsonObject>().Select(w => w.ToJsonString()).Distinct(StringComparer.Ordinal).ToList();
        // SCRUM-1250 (wave 2c): after the measure wheres come one column for each days measure (the days from one date to another, worked out by the database) and each distinct count (the field)
        var extra = new List<(JsonObject Node, string Sql)>();
        var picks = RecordChildPick.Read(request.Parameters.GetValueOrDefault("with"));
        if (RecordFields.Unknown(type, RecordChildPick.OwnFields(picks)) is { } notTied) throw new GridQueryException($"'{notTied}' is not a field of {type.Key}.");
        if (RecordFields.Unknown(type, reads.Other) is { } notRead) throw new GridQueryException($"'{notRead}' is not a field of {type.Key}.");
        string DateColumn(string name)
            => picks.TryGetValue(name, out var pick) ? RecordChildPick.Sql(type, pick) ?? throw new GridQueryException($"The pick '{name}' of with is not set up.")
                : RecordFields.Of(type, name) is { Type: "date" or "datetime" } ? RecordSql.Column(type, name) : throw new GridQueryException($"'{name}' is not a date field of {type.Key} or an alias of with.");
        foreach (var m in measureNodes)
            if (m["days"] is JsonObject days) extra.Add((m, $"CAST(DATEDIFF_BIG(second, {DateColumn(EntityJson.Str(days["from"])!)}, {DateColumn(EntityJson.Str(days["to"])!)}) AS float) / 86400.0"));
            else if (EntityJson.Str(m["fn"]) == "countDistinct") extra.Add((m, RecordSql.Column(type, EntityJson.Str(m["field"])!)));
        var asked = measureNodes.Select(m => new RecordAggregateSql.Asked(EntityJson.Str(m["fn"])!,
            extra.FindIndex(e => e.Node == m) is var at and >= 0 ? groups.Count + valueFields.Count + measureWheres.Count + at
                : EntityJson.Str(m["fn"]) == "count" ? null : valueFields.IndexOf(EntityJson.Str(m["field"])!) + groups.Count,
            m["where"] is JsonObject mw ? groups.Count + valueFields.Count + measureWheres.IndexOf(mw.ToJsonString()) : null)).ToList();
        var measures = measureNodes.Select((m, i) => AggregateMeasure.Grouped(m, groups.Count + i)).ToList();
        var maxRows = MostGroups(request.Parameters);
        var parameters = new List<object?> { maxRows + 1 };
        var filter = new RecordFilter(type, parameters);
        // SCRUM-1005: a count never includes a row the user may not see; SCRUM-1250 (wave 2d): allRows counts the rows the where keeps
        if (!RecordAccess.AllRows(request.Parameters)) RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);
        string? Asked(string name) => request.Filtered(name) ?? request.Queried(name);
        filter.Fixed(await RecordWhere.PrepareAsync(scope.ServiceProvider, filter, type, JsonNode.Parse(request.Parameters.GetValueOrDefault("where") ?? "{}") as JsonObject, Asked, ct), request.UserName);   // SCRUM-1250 (P8)
        // SCRUM-1204: the page filters (f.{field}) on the fields named in filterable, so a detail page totals the children of its own record; without filterable they are not applied
        if (RecordFields.Unknown(type, filterable) is { } notField) throw new GridQueryException($"'{notField}' is not a field of {type.Key}.");
        if (filterable.Count > 0) foreach (var f in PageFilters(request)) filter.Column(f, filterable);
        if (ReadsHidden(type, request.Roles, reads)) throw new UnauthorizedAccessException();   // SCRUM-1263, SCRUM-1301: the check MayAsync asks
        if (RecordFields.Unknown(type, reads.Conditioned) is { } notTested) throw new GridQueryException($"'{notTested}' is not a field of {type.Key}.");   // SCRUM-1250 (E13)
        var columns = groups.Concat(valueFields).ToList();
        var selected = columns.Select(c => RecordSql.Column(type, c)).ToList();
        foreach (var measureWhere in measureWheres)   // SCRUM-1250 (E13): the measure's where as a bit, its values parameters of the same read
        {
            var tested = new RecordFilter(type, parameters);
            tested.Fixed(await RecordWhere.PrepareAsync(scope.ServiceProvider, tested, type, JsonNode.Parse(measureWhere) as JsonObject, Asked, ct), request.UserName);   // SCRUM-1087: a measure may test a path, and its parameters
            selected.Add($"CAST(CASE WHEN {tested.Condition} THEN 1 ELSE 0 END AS bit)");
        }
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        selected.AddRange(extra.Select(e => e.Sql));
        // SCRUM-1384: the database groups, over every row the filter keeps; a month bucket is read as a date (not its text), so the months are cut from the value
        var keys = groups.Select(g => bucket is not null ? RecordAggregateSql.GroupKey.Month : RecordFields.Of(type, g) is { Type: "date" or "datetime" } ? RecordAggregateSql.GroupKey.Second : RecordAggregateSql.GroupKey.Plain).ToList();
        var names = Enumerable.Range(0, groups.Count + measures.Count).Select(at => "v" + at.ToString(CultureInfo.InvariantCulture)).ToList();
        var rows = await RecordDb.RowsAsync(db, RecordAggregateSql.Of(selected, RecordSql.Quoted(type.Key) + filter.Sql, keys, asked), parameters, names, ct);
        AggregateGroups.Refuse(rows.Count, maxRows);
        var settingsKeys = derived.Select(d => d.Settings).OfType<string>().Distinct(StringComparer.Ordinal).ToList();   // SCRUM-1209
        var settings = settingsKeys.Count == 0 ? null : await RecordRules.SettingsAsync(scope.ServiceProvider, db, settingsKeys, ct);
        var grouped = Compute(rows.Select(r => names.Select((n, at) => bucket is not null && at == 0 ? r[n] : RecordValues.Shown(r[n])).ToArray()), groups, measures, derived, settings, bucket);
        // SCRUM-1028: a group by a lookup field gets the label of the row it points to (lookups name group fields)
        await RecordLookups.ApplyAsync(scope.ServiceProvider, db, type, grouped, request.Parameters.GetValueOrDefault("lookups"), request.Roles, request.UserName, request.Culture, ct);
        if (groups.Count == 0 && AggregateMeasureRows.Of(request.Parameters) is { } shape)   // SCRUM-1398
            return AggregateMeasureRows.Page(AggregateMeasureRows.Rows(grouped[0], allNodes, shape, request.Culture), shape, request.Grid);
        return Shaped(grouped, request);
    }

    // SCRUM-1398: with measureRows a filter on one of its two columns is a filter of those rows, not of the records
    private static IEnumerable<GridFilter> PageFilters(GridDataRequest request)
    {
        var (shape, second) = (AggregateMeasureRows.Of(request.Parameters), request.Parameters.Json(RecordGridProvider.AliasParameter) as JsonObject);
        return request.Grid.Filters.Where(f => shape is null || !AggregateMeasureRows.IsColumn(shape, f.Field)).Select(f => f with { Field = EntityJson.Str(second?[f.Field]) ?? f.Field });   // SCRUM-1425: a page filters by the name it shows (as)
    }

    // SCRUM-1250 (wave 2c): `sort` is the order when the request asks for none, `limit` keeps the first groups of the order
    private static (IReadOnlyList<object> Items, int Total) Shaped(List<Dictionary<string, object?>> grouped, GridDataRequest request)
    {
        foreach (var (second, group) in request.Parameters.Json(RecordGridProvider.AliasParameter) as JsonObject ?? [])   // SCRUM-1398: "as", a second name of a group field, as in a grid
            foreach (var row in grouped) row[second] = row.GetValueOrDefault(EntityJson.Str(group) ?? "");
        var sortRequest = request.Grid;
        if (sortRequest.Sort.Count == 0 && JsonNode.Parse(request.Parameters.GetValueOrDefault("sort") ?? "[]") is JsonArray defaultSort && defaultSort.Count > 0)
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
