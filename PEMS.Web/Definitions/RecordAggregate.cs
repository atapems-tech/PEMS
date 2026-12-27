using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>
/// Aggregates of a record type for dashboards and reports: <c>{ "kind": "grid", "provider": "record-aggregate", "parameters": { "recordType":
/// "tool-loans-loan", "groupBy": "status",
/// "measures": [ { "name": "loans", "fn": "count" }, { "name": "items", "fn": "sum", "field": "quantity" } ], "where": { "isActive": true }, "maxRows": 50000 }
/// }</c>. Same grouping (in the database, <see cref="RecordAggregateSql"/>; <c>maxRows</c> is the most groups), sorting and paging as
/// <see cref="AggregateGroups"/>. <c>groupBy</c> may be a list of two fields (a likelihood by impact matrix in one read); a measure <c>{ "fn": "share", "of":
/// "loans" }</c> is a measure's part of its total over all groups (0 to 1) and <c>{ "fn": "ratio", "of": "weighted", "by": "weights" }</c> one measure divided
/// by another (a weighted average); both name earlier measures and give null when they would divide by zero. <c>{ "name": "score", "fn": "expr", "expr":
/// "measures.weight * measures.rating" }</c> works out an expression (ADR-0015) per group over <c>measures</c> (the group's values and the measures before it)
/// and, with <c>"settings": "x-settings"</c>, <c>settings</c> (the newest active row of that record type, as in a computed field); null when it does not work
/// out or the settings row is missing. Without <c>groupBy</c> the result is one row of totals (a KPI strip over the whole record type). <c>"filterable":
/// ["parentId"]</c> lets the page filter those fields (<c>/d/x?f.parentId=7</c>, the operators of the record grid); other request filters are refused, and
/// without it none is applied.
/// </summary>
public sealed partial class RecordAggregateProvider(IServiceScopeFactory scopes) : DefinitionHandler("record-aggregate"),
    IGridDataProvider, IAccessGate<GridDataRequest>, IReadsUnderPermission
{
    /// <summary>One row may hold the count of every folder of a list page.</summary>
    public const int MaxMeasures = 20;

    /// <summary>The read of the type, as the query asks it first; And no field hidden from the reader in what the definition reads
    /// (<see cref="ReadsHidden"/>).</summary>
    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var (type, may) = await OpenCounts.GateAsync(scope.ServiceProvider, request.Parameters, request.Roles, ct);
        if (type is null || !may) return may;
        try { return !ReadsHidden(type, request.Roles, Read(request.Parameters)); }
        catch (System.Text.Json.JsonException) { return true; }   // a malformed definition: refused for that, not for the user
    }

    /// <summary>
    /// What the query reads, from its parameters: the group fields, the measures (the derived ones included), the fields the plain measures read and the fields
    /// a page may filter. and the fields the measures' own <c>where</c> test.
    /// </summary>
    private sealed record Reads(IReadOnlyList<string> Groups, IReadOnlyList<JsonObject> Measures, List<string> ValueFields, List<string> Filterable)
    {
        public List<string> Conditioned { get; init; } = [];

        /// <summary>The own fields a distinct count and a days measure read (they need not be numbers, and a hidden one may not be read).</summary>
        public List<string> Other { get; init; } = [];
    }

    private static Reads Read(IReadOnlyDictionary<string, string?> parameters)
    {
        var allNodes = (JsonNode.Parse(parameters.GetValueOrDefault("measures") ?? "[]") as JsonArray ?? []).OfType<JsonObject>().ToList();
        static bool ReadsField(JsonObject m) => !IsDerived(m) && Str(m["fn"]) is not ("count" or "countDistinct") && m["days"] is null;
        return new Reads(GroupNames(parameters.GetValueOrDefault("groupBy")), allNodes,
            allNodes.Where(ReadsField).Select(m => Str(m["field"])!).Distinct(StringComparer.Ordinal).ToList(),
            EntityJson.Names(JsonNode.Parse(parameters.GetValueOrDefault("filterable") ?? "[]")).Where(n => n.Length > 0).ToList())
        {
            Other = allNodes.Where(m => Str(m["fn"]) == "countDistinct").Select(m => Str(m["field"]))
                .Concat(allNodes.Where(m => m["days"] is JsonObject).SelectMany(m => new[] { Str(m["days"]!["from"]), Str(m["days"]!["to"]) }))
                .OfType<string>().Where(n => !RecordChildPick.Read(parameters.GetValueOrDefault("with")).ContainsKey(n)).Distinct(StringComparer.Ordinal)
                    .ToList(),
            Conditioned = allNodes.Select(m => m["where"]).OfType<JsonObject>().SelectMany(w => RecordWhere.FieldNames(w)).Distinct(StringComparer.Ordinal)
                .ToList(),
        };
    }

    /// <summary>Whether a total, group or filter is over a field the reader may not read, which would show its values. One check, asked by the query and by
    /// <see cref="MayAsync"/>.</summary>
    private static bool ReadsHidden(RecordType type, IReadOnlyCollection<string> roles, Reads reads)
        => type.HiddenFrom(roles) is { Count: > 0 } hidden
           && new[] { reads.Groups, reads.ValueFields, reads.Filterable, reads.Conditioned, reads.Other }.Any(names => names.Any(hidden.Contains));

    private static readonly HashSet<string> Functions = new(StringComparer.Ordinal) { "count", "countDistinct", "sum", "avg", "min", "max" };
    private static readonly HashSet<string> Derived = new(StringComparer.Ordinal) { "share", "ratio", "expr" };
    private static bool IsDerived(JsonObject measure) => Derived.Contains(Str(measure["fn"]) ?? "");
    private static readonly IReadOnlyCollection<string> ExprRoots = ["measures", "settings"];

    /// <summary>The group fields: one name, or a list of one or two (JSON text in the request).</summary>
    public static IReadOnlyList<string> GroupNames(JsonNode? node)
    {
        if (node is JsonArray a) return a.Select(x => Str(x) ?? "").ToList();
        if (node is null || Str(node) is not { } s) return Array.Empty<string>();
        return s.TrimStart().StartsWith('[') ? GroupNames(JsonNode.Parse(s)) : new[] { s };
    }

    public static IReadOnlyList<string> GroupNames(string? text) => text is null ? Array.Empty<string>() : GroupNames(JsonValue.Create(text));

    /// <summary>The group field is a date taken by month (<c>yyyy-MM</c>); with <see cref="Months"/> only the last months up to the one of <see cref="Now"/>
    /// are kept, a month without rows counting 0.</summary>
    public sealed record MonthBucket(int? Months, DateTime Now, bool Empty = false);   // Empty, every month between the first and the last

    /// <summary><c>"bucket": "month"</c> (and <c>"months": n</c>) of the parameters; null when the source does not bucket.</summary>
    private static MonthBucket? BucketOf(IReadOnlyDictionary<string, string?> parameters)
    {
        if (parameters.GetValueOrDefault("bucket") != "month") return null;
        int? months = int.TryParse(parameters.GetValueOrDefault("months"), CultureInfo.InvariantCulture, out var window)
            ? Math.Clamp(window, 1, AggregateGroups.MaxMonths) : null;
        return new MonthBucket(months, Clock.Now, parameters.GetValueOrDefault("emptyMonths") == "true");
    }

    /// <summary>A measure worked out from other measures after the grouping: share of the total of <c>Of</c>, or <c>Of</c> divided by <c>By</c>.</summary>
    public sealed record DerivedMeasure(string Name, string Function, string Of, string? By, string? Expr = null, string? Settings = null);

    /// <summary>Groups the rows (the group values first, then the measured values) by one or two fields and adds the derived measures. Pure, so it is tested
    /// without a database.</summary>
    public static List<Dictionary<string, object?>> Compute(IEnumerable<object?[]> rows, IReadOnlyList<string> groups, IReadOnlyList<AggregateMeasure> measures,
        IReadOnlyList<DerivedMeasure> derived,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>? settings = null, MonthBucket? bucket = null)
    {
        List<Dictionary<string, object?>> result;
        if (groups.Count == 0)
        {
            // no groupBy: one row of totals over all the rows read (a count of 0 when there are none)
            const string all = "\u001Fall";
            // a measure's where column too
            var shiftedUp = measures.Select(m => m with { ValueIndex = m.ValueIndex + 1, FilterIndex = m.FilterIndex + 1 }).ToList();
            result = AggregateGroups.Aggregate(rows.Select(r => new object?[] { "" }.Concat(r).ToArray()), all, shiftedUp)
                .Select(row => row.Where(kv => kv.Key != all).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal)).ToList();
            if (result.Count == 0) result.Add(measures.ToDictionary(m => m.Name, m => m.Function == "count" ? (object?)0 : null, StringComparer.Ordinal));
        }
        else if (groups.Count == 1)
            result = bucket is null ? AggregateGroups.Aggregate(rows, groups[0], measures)
                : AggregateGroups.Months(rows, groups[0], measures, bucket.Months, bucket.Now, bucket.Empty);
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
            // a measure's where column too
            var shifted = measures.Select(m => m with { ValueIndex = m.ValueIndex - 1, FilterIndex = m.FilterIndex - 1 }).ToList();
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
                foreach (var r in result)
                    r[d.Name] = total == 0m || Num(r.GetValueOrDefault(d.Of)) is not { } part ? null : (object?)Math.Round(part / total, 6);
            }
            else
                foreach (var r in result)
                {
                    var (top, bottom) = (Num(r.GetValueOrDefault(d.Of)), Num(r.GetValueOrDefault(d.By!)));
                    r[d.Name] = top is null || bottom is null or 0m ? null : Math.Round(top.Value / bottom.Value, 6);
                }
        }
        return result;
    }

    // an expression over the group's values, the measures before it and a settings row; empty when it does not work out or the settings row is missing
    private static void AddExpression(List<Dictionary<string, object?>> rows, DerivedMeasure measure,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>? settings)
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
            var value = expression.Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["measures"] = measures, ["settings"] = settings },
                Clock.Today));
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

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        RecordAccess.CheckAllRows(parameters, errors);
        OpenCounts.Check(parameters, errors);
        RecordAccess.CheckPermission(parameters?[RecordAccess.Permission], "/permission", errors);
        var groups = GroupNames(parameters?["groupBy"]);
        CheckGroups(parameters, groups, errors);
        errors.ExpectRange(parameters?["maxRows"], 1, AggregateGroups.AbsoluteMost, "/maxRows",
            $"maxRows is a whole number from 1 to {AggregateGroups.AbsoluteMost}.");
        if (parameters?["measures"] is not JsonArray measures || measures.Count is 0 or > MaxMeasures)
            { errors.Required("/measures", $"measures is a list of 1 to {MaxMeasures} aggregates."); return; }
        var names = new HashSet<string>(groups, StringComparer.Ordinal);
        var measured = new HashSet<string>(StringComparer.Ordinal);   // the plain measures a share or ratio may name
        for (var i = 0; i < measures.Count; i++)
        {
            if (measures[i] is not JsonObject m) { errors.WrongType($"/measures/{i}", "A measure is an object."); continue; }
            var name = Str(m["name"]);
            if (name is null || string.IsNullOrWhiteSpace(name) || !names.Add(name))
                errors.Duplicate($"/measures/{i}/name", "A measure has a name of its own (the column key).");
            var fn = Str(m["fn"]);
            if (fn is not null && Derived.Contains(fn)) { CheckDerived(m, fn, $"/measures/{i}", measured, errors); continue; }
            // a plain measure may count or total only the rows that pass its own where (the record where grammar, with the operator form)
            if (m["where"] is { } measureWhere && !RecordFilter.IsWhere(measureWhere, requireEntry: true))
                errors.WrongType($"/measures/{i}/where",
                    "A measure where is an object of at least one field: a value, or operators (eq, ne, gt, gte, lt, lte, in, notIn, null).");
            if (fn is null || !Functions.Contains(fn))
                errors.Add(new($"/measures/{i}/fn", "unknown-function", "Def_Err_Type", "fn is count, sum, avg, min, max, share, ratio or expr."));
            else if (m["days"] is { } daysNode)
            {
                if (fn is "count" or "countDistinct" || daysNode is not JsonObject { Count: 2 } days || !RecordSql.IsName(Str(days["from"]))
                    || !RecordSql.IsName(Str(days["to"])))
                    errors.WrongType($"/measures/{i}/days",
                        "days is { from, to }: two date fields (or aliases of with) of a sum, avg, min or max measure; its value is the days from the first to "
                        + "the second.");
                else if (name is not null) measured.Add(name);
            }
            else if (fn != "count" && !RecordSql.IsName(Str(m["field"])))
                errors.Required($"/measures/{i}/field", $"{fn} reads a number field (field).");
            else if (name is not null) measured.Add(name);
        }
        if (parameters["where"] is { } w && w is not JsonObject) errors.WrongType("/where", "where is an object: field to value.");
        foreach (var problem in RecordChildPick.Check(parameters["with"])) errors.WrongType("/with", problem);
        errors.ExpectRange(parameters["limit"], 1, 1000, "/limit", "limit is a whole number from 1 to 1000: the groups kept after the sort.");
        if (parameters["sort"] is { } srt
            && (srt is not JsonArray sa || sa.Count is 0 or > 3 || EntityJson.Names(sa).Any(n => !RecordSql.IsName(n.TrimStart('-')))))
            errors.InvalidName("/sort", "sort is a list of up to 3 group or measure names, a leading - for descending: the order when the request asks for "
                + "none.");
        if (parameters["filterable"] is { } fl && (fl is not JsonArray || EntityJson.Names(fl).Any(n => !RecordSql.IsName(n))))
            errors.InvalidName("/filterable", "filterable is a list of the field names a page may filter (f.{field}).");
        errors.AddRange(AggregateMeasureRows.Validate(parameters));   // the row of totals as a row per measure
        bool IsSecondName(KeyValuePair<string, JsonNode?> x) => RecordLookups.Label.IsMatch(x.Key) && groups.Contains(Str(x.Value) ?? "");
        errors.Expect(parameters["as"], n => n is JsonObject second
            && second.All(IsSecondName), "/as", "as maps a second column name (letters and digits) to a field of groupBy.");
        RecordLookups.Check(parameters, groups, "groupBy fields", errors);   // the label of a lookup group
    }

    /// <summary>What the rows are grouped by: one or two fields, or the months of a date field.</summary>
    private static void CheckGroups(JsonObject? parameters, IReadOnlyList<string> groups, List<DefinitionFieldError> errors)
    {
        var groupNode = parameters?["groupBy"];
        var namesGroups = groups.Count <= 2 && groups.All(g => RecordSql.IsName(g)) && groups.Distinct(StringComparer.Ordinal).Count() == groups.Count;
        if (groupNode is not null && groups.Count == 0 || !namesGroups)
            errors.InvalidName("/groupBy", "groupBy is a field name or a list of two different field names; left out, the result is one row of totals.");
        if (parameters?["bucket"] is { } bucketNode && (Str(bucketNode) != "month" || groups.Count != 1))
            errors.WrongType("/bucket", "bucket is \"month\" and groups the one date field of groupBy by month (yyyy-MM).");
        if (parameters?["emptyMonths"] is { } emptyNode && (parameters["bucket"] is null || parameters["months"] is not null || !IsYesNo(emptyNode)))
            errors.WrongType("/emptyMonths",
                "emptyMonths is true or false, with bucket \"month\" and without months: a month without rows between the first and the last one counts 0.");
        if (parameters?["months"] is { } monthsNode && (parameters["bucket"] is null || WholeNumber(monthsNode) is not (>= 1 and <= AggregateGroups.MaxMonths)))
            errors.OutOfRange("/months", $"months is a whole number from 1 to {AggregateGroups.MaxMonths}, with bucket \"month\": the last months up to the "
                + "current one, a month without rows counting 0.");
    }

    private static int MostGroups(IReadOnlyDictionary<string, string?> parameters)
        => int.TryParse(parameters.GetValueOrDefault("maxRows"), CultureInfo.InvariantCulture, out var configured)
            ? Math.Clamp(configured, 1, AggregateGroups.AbsoluteMost) : AggregateGroups.DefaultMost;

    // a measure worked out from the ones before it: an expression, a share or a ratio
    private static void CheckDerived(JsonObject m, string fn, string at, HashSet<string> measured, List<DefinitionFieldError> errors)
    {
        const string Earlier = "an earlier count, sum, avg, min or max measure";
        if (fn != "expr")
        {
            if (Str(m["of"]) is not { } of || !measured.Contains(of))
                errors.Add(new(at + "/of", "unknown-measure", "Def_Err_Type", $"{fn} names {Earlier} (of)."));
            if (fn == "ratio" && (Str(m["by"]) is not { } by || !measured.Contains(by)))
                errors.Add(new(at + "/by", "unknown-measure", "Def_Err_Type", $"ratio divides by {Earlier} (by)."));
            return;
        }
        if (Str(m["expr"]) is not { } source || !ExpressionCompiler.TryCompile(source, out _, out _, ExprRoots))
            errors.Add(new(at + "/expr", "invalid-expression", "Def_Err_Type",
                "expr is an expression over measures (the group values and the measures before it) and settings."));
        if (m["settings"] is { } st && (Str(st) is not { } sk || !RecordSql.IsTypeKey(sk)))
            errors.InvalidName(at + "/settings", "settings names the record type or model whose newest active row the expression reads.");
    }
}
