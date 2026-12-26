using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

// SCRUM-1089 (batch B5): the stages of the data source rows-pipeline (RowsPipeline.cs) as pure functions over rows in memory; nothing here reads a source. One stage is an object with one key:
//   split    { column, as, separator? }              one row per part of a list text (",", trimmed); a row whose text is empty is left out
//   where    "expression over row and param"         keeps the rows for which it holds (one that cannot be worked out does not hold)
//   compute  { name: "expression" | { calc, ... } }    adds columns in order (a later one may read an earlier one); calc: days or hours { from, to } with the time of day, ln, exp { of }, pow { of, by }
//   join     { source, args?, match?, columns, default?, many? }  columns of the first row of another source whose keys are equal (match: own column to its column); without match the first row, for every row; many: true gives one row per matching row
//   union    { source, args?, columns? }             the rows of another source after the rows so far; columns: new name to its column (every column under its own name when left out)
//   group    { by, measures: { name: { calc, of?, when? } } }   one row per value of by; by [] is one row of totals, also of no rows
//   window   { by?, order, columns: { name: { calc, of? } } }   a value read over the neighbours of the row in its group: rank, previous, next, runningSum, sum, count
//   ancestors, simulate                               a series of values made from a row (RowsPipelineSeries.cs)
//   unpivot  { columns, name?, value?, skipEmpty? }  one row per named column of a row: its name (in "key") and its value (in "value"), beside the other columns (a row of totals as a list)
//   texts    { name: { of, texts: { "Open": { fa, en } } } }  the text of a code in the reader's language ({column} in it is that column of the row, SCRUM-1385); a value without an entry stays as it is
//   ancestors, simulate                               a series of values made from a row (RowsPipelineSeries.cs)
//   stages   "order-lines-shown"                     the stages of that source in this place, put in before the run (ParameterStages.cs, SCRUM-1427)
//   sort     [ "-count", "name" ]    limit  10    select  { "new": "old" }
public static class RowsPipelineStages
{
    public static readonly IReadOnlySet<string> Names = new HashSet<string>(StringComparer.Ordinal) { "split", "where", "compute", "join", "union", "group", "window", "ancestors", "simulate", "unpivot", "texts", "sort", "limit", "select", "stages" };
    public static readonly IReadOnlySet<string> ComputeFunctions = new HashSet<string>(StringComparer.Ordinal) { "days", "hours", "ln", "exp", "pow" };
    public static readonly IReadOnlySet<string> MeasureFunctions = new HashSet<string>(StringComparer.Ordinal) { "count", "countDistinct", "sum", "avg", "min", "max", "median", "first", "last", "slope", "intercept", "join" };
    public static readonly IReadOnlySet<string> WindowFunctions = new HashSet<string>(StringComparer.Ordinal) { "rank", "previous", "next", "runningSum", "sum", "min", "max", "count" };
    public static readonly string[] Roots = ["row", "param"];

    /// <summary>Runs the stages in order. <paramref name="joined"/> gives the rows of the source a join or union stage names, read before (by the place of the stage).</summary>
    public static List<Dictionary<string, object?>> Run(JsonArray stages, List<Dictionary<string, object?>> rows, IReadOnlyDictionary<int, List<Dictionary<string, object?>>> joined,
        IReadOnlyDictionary<string, object?> param, DateTime now, string? culture = null)
    {
        for (var i = 0; i < stages.Count; i++)
        {
            if (stages[i] is not JsonObject { Count: 1 } stage) continue;
            var (name, node) = stage.First();
            rows = name switch
            {
                "split" => Split(rows, (JsonObject)node!),
                "where" => Where(rows, EntityJson.Str(node)!, param, now),
                "compute" => Compute(rows, (JsonObject)node!, param, now),
                "join" => Join(rows, joined.GetValueOrDefault(i) ?? [], (JsonObject)node!),
                "union" => Union(rows, joined.GetValueOrDefault(i) ?? [], (JsonObject)node!),
                "group" => Group(rows, (JsonObject)node!, param, now),
                "window" => Window(rows, (JsonObject)node!),
                "ancestors" => RowsPipelineSeries.Ancestors(rows, (JsonObject)node!),
                "simulate" => RowsPipelineSeries.Simulate(rows, (JsonObject)node!),
                "unpivot" => Unpivot(rows, (JsonObject)node!),
                "texts" => Texts(rows, (JsonObject)node!, culture),
                "sort" => Sorted(rows, (JsonArray)node!),
                "limit" => rows.Take(node!.GetValue<int>()).ToList(),
                "select" => rows.Select(r => ((JsonObject)node!).ToDictionary(c => c.Key, c => r.GetValueOrDefault(EntityJson.Str(c.Value)!), StringComparer.Ordinal)).ToList(),
                "stages" => throw new PEMS.Application.Grids.GridQueryException($"The stages of the data source '{EntityJson.Str(node)}' could not be read."),   // SCRUM-1427: they are put in before the run
                _ => rows,
            };
        }
        return rows;
    }

    private static List<Dictionary<string, object?>> Split(List<Dictionary<string, object?>> rows, JsonObject stage)
    {
        var column = EntityJson.Str(stage["column"])!; var into = EntityJson.Str(stage["as"])!; var separator = EntityJson.Str(stage["separator"]) ?? ",";
        return rows.SelectMany(r => (Text(r.GetValueOrDefault(column)) ?? "").Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => new Dictionary<string, object?>(r, StringComparer.Ordinal) { [into] = part })).ToList();
    }

    private static List<Dictionary<string, object?>> Where(List<Dictionary<string, object?>> rows, string expression, IReadOnlyDictionary<string, object?> param, DateTime now)
    {
        var compiled = ExpressionCompiler.Compile(expression, Roots);
        return rows.Where(r => Holds(compiled, r, param, now)).ToList();
    }

    private static List<Dictionary<string, object?>> Compute(List<Dictionary<string, object?>> rows, JsonObject columns, IReadOnlyDictionary<string, object?> param, DateTime now)
    {
        foreach (var (name, node) in columns)
        {
            if (node is JsonObject call) { foreach (var row in rows) row[name] = Call(call, row); continue; }
            var compiled = ExpressionCompiler.Compile(EntityJson.Str(node)!, Roots);
            foreach (var row in rows)
                try { row[name] = compiled.Evaluate(Context(row, param, now)) switch { double n => double.IsFinite(n) ? n : null, bool b => b, string s => s, _ => null }; }
                catch (ExpressionException) { row[name] = null; }
        }
        return rows;
    }

    private static object? Call(JsonObject call, Dictionary<string, object?> row)
    {
        double? Read(string key) => Number(row.GetValueOrDefault(EntityJson.Str(call[key]) ?? ""));
        double? Span(Func<TimeSpan, double> unit) => Date(row.GetValueOrDefault(EntityJson.Str(call["from"]) ?? "")) is { } from && Date(row.GetValueOrDefault(EntityJson.Str(call["to"]) ?? "")) is { } to ? unit(to - from) : null;
        var value = EntityJson.Str(call["calc"]) switch
        {
            "days" => Span(t => t.TotalDays),
            "hours" => Span(t => t.TotalHours),
            "ln" => Read("of") is { } x and > 0 ? Math.Log(x) : null,
            "exp" => Read("of") is { } x ? Math.Exp(x) : null,
            "pow" => Read("of") is { } x && Read("by") is { } y ? Math.Pow(x, y) : null,
            _ => (double?)null,
        };
        return value is { } v && double.IsFinite(v) ? v : null;
    }

    private static List<Dictionary<string, object?>> Join(List<Dictionary<string, object?>> rows, List<Dictionary<string, object?>> others, JsonObject stage)
    {
        var on = (stage["match"] as JsonObject ?? []).Select(p => (Own: p.Key, Other: EntityJson.Str(p.Value)!)).ToList();
        var columns = ((JsonObject)stage["columns"]!).Select(p => (Name: p.Key, Other: EntityJson.Str(p.Value)!)).ToList();
        var missing = Plain(stage["default"]);
        if (stage["many"]?.GetValue<bool>() == true)   // one row per matching row; a row without a match is left out
        {
            var matches = others.Select(o => (Key: Key(o, on.Select(p => p.Other)), Row: o)).Where(o => o.Key is not null).ToLookup(o => o.Key!, o => o.Row, StringComparer.OrdinalIgnoreCase);
            return rows.SelectMany(row => (Key(row, on.Select(o => o.Own)) is { } key ? matches[key] : []).Select(match =>
            {
                var joined = new Dictionary<string, object?>(row, StringComparer.Ordinal);
                foreach (var (name, other) in columns) joined[name] = match.GetValueOrDefault(other);
                return joined;
            })).ToList();
        }
        var byKey = new Dictionary<string, Dictionary<string, object?>>(StringComparer.OrdinalIgnoreCase);
        foreach (var other in others) if (Key(other, on.Select(o => o.Other)) is { } key) byKey.TryAdd(key, other);
        foreach (var row in rows)
        {
            var match = Key(row, on.Select(o => o.Own)) is { } key ? byKey.GetValueOrDefault(key) : null;
            foreach (var (name, other) in columns) row[name] = match is null ? missing : match.GetValueOrDefault(other) ?? missing;
        }
        return rows;
    }

    // SCRUM-1067: the rows of a second source below the first ones
    private static List<Dictionary<string, object?>> Union(List<Dictionary<string, object?>> rows, List<Dictionary<string, object?>> others, JsonObject stage)
        => rows.Concat(others.Select(o => stage["columns"] is JsonObject columns ? columns.ToDictionary(c => c.Key, c => o.GetValueOrDefault(EntityJson.Str(c.Value)!), StringComparer.Ordinal) : new(o, StringComparer.Ordinal))).ToList();

    // SCRUM-1067: a row of totals as the rows of a list
    private static List<Dictionary<string, object?>> Unpivot(List<Dictionary<string, object?>> rows, JsonObject stage)
    {
        var columns = EntityJson.Names(stage["columns"]);
        string name = EntityJson.Str(stage["name"]) ?? "key", value = EntityJson.Str(stage["value"]) ?? "value";
        var skip = stage["skipEmpty"] is JsonValue v && v.TryGetValue<bool>(out var on) && on;
        return rows.SelectMany(row => columns.Where(c => !skip || !string.IsNullOrEmpty(Text(row.GetValueOrDefault(c)))).Select(c =>
        {
            var one = row.Where(r => !columns.Contains(r.Key)).ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal);
            one[name] = c; one[value] = row.GetValueOrDefault(c);
            return one;
        })).ToList();
    }

    private static readonly Regex Slot = new(@"\{([A-Za-z_][A-Za-z0-9_-]*)\}", RegexOptions.Compiled);

    private static List<Dictionary<string, object?>> Texts(List<Dictionary<string, object?>> rows, JsonObject stage, string? culture)
    {
        foreach (var (name, node) in stage)
            foreach (var row in rows)
            {
                var given = row.GetValueOrDefault(EntityJson.Str(node!["of"])!);
                var shown = RecordReadColumns.Text((JsonObject)node, given, culture);
                row[name] = shown is string text && !ReferenceEquals(shown, given) ? Slot.Replace(text, m => row.TryGetValue(m.Groups[1].Value, out var value) ? Text(value) ?? "" : m.Value) : shown;
            }
        return rows;
    }

    private static object? Median(List<double> numbers)
    {
        if (numbers.Count == 0) return null;
        numbers.Sort();
        var middle = numbers.Count / 2;
        return numbers.Count % 2 == 1 ? numbers[middle] : (numbers[middle - 1] + numbers[middle]) / 2;
    }

    private static List<Dictionary<string, object?>> Group(List<Dictionary<string, object?>> rows, JsonObject stage, IReadOnlyDictionary<string, object?> param, DateTime now)
    {
        var by = EntityJson.Names(stage["by"]);
        var groups = by.Count == 0 ? [rows] : rows.GroupBy(r => GroupKey(r, by), StringComparer.OrdinalIgnoreCase).Select(g => g.ToList()).ToList();
        var measures = ((JsonObject)stage["measures"]!).Select(p => (Name: p.Key, Measure: (JsonObject)p.Value!)).Select(m => (m.Name, m.Measure,
            When: EntityJson.Str(m.Measure["when"]) is { } when ? ExpressionCompiler.Compile(when, Roots) : null)).ToList();
        return groups.Select(group =>
        {
            var row = by.ToDictionary(b => b, b => group[0].GetValueOrDefault(b), StringComparer.Ordinal);
            foreach (var (name, measure, when) in measures)
                row[name] = Measure(measure, when is null ? group : group.Where(r => Holds(when, r, param, now)).ToList());
            return row;
        }).ToList();
    }

    private static object? Measure(JsonObject measure, List<Dictionary<string, object?>> rows)
    {
        var fn = EntityJson.Str(measure["calc"]);
        if (fn == "count") return rows.Count;
        var of = EntityJson.Str(measure["of"])!;
        if (fn is "slope" or "intercept")   // least squares of the column "of" over the column "over"
        {
            var over = EntityJson.Str(measure["over"])!;
            var points = rows.Select(r => (X: Number(r.GetValueOrDefault(over)), Y: Number(r.GetValueOrDefault(of)))).Where(p => p.X is not null && p.Y is not null).Select(p => (X: p.X!.Value, Y: p.Y!.Value)).ToList();
            if (points.Count < 2) return null;
            double mx = points.Average(p => p.X), my = points.Average(p => p.Y), spread = points.Sum(p => (p.X - mx) * (p.X - mx));
            if (spread == 0) return null;
            var slope = points.Sum(p => (p.X - mx) * (p.Y - my)) / spread;
            return fn == "slope" ? slope : my - slope * mx;
        }
        var values = rows.Select(r => r.GetValueOrDefault(of)).Where(v => v is not null && !(v is string { Length: 0 })).ToList();
        if (fn == "countDistinct") return values.Select(Text).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if (fn == "sum") return values.Sum(v => Number(v) ?? 0);
        if (values.Count == 0) return null;
        return fn switch
        {
            "avg" => values.Select(Number).OfType<double>().ToList() is { Count: > 0 } numbers ? numbers.Average() : null,
            "median" => Median(values.Select(Number).OfType<double>().ToList()),
            "min" => values.Order(ByValue).First(),
            "max" => values.Order(ByValue).Last(),
            "first" => values[0],
            "last" => values[^1],
            "join" => string.Join(EntityJson.Str(measure["separator"]) ?? ", ", values.Select(Text)),   // SCRUM-1080: the texts of the rows as one text, in their order
            _ => null,
        };
    }

    private static List<Dictionary<string, object?>> Window(List<Dictionary<string, object?>> rows, JsonObject stage)
    {
        var by = EntityJson.Names(stage["by"]);
        var columns = ((JsonObject)stage["columns"]!).Select(p => (Name: p.Key, Fn: EntityJson.Str(p.Value!["calc"]), Of: EntityJson.Str(p.Value!["of"]) ?? "")).ToList();
        foreach (var group in rows.GroupBy(r => GroupKey(r, by), StringComparer.OrdinalIgnoreCase).ToList())
        {
            var ordered = stage["order"] is JsonArray order ? Sorted(group.ToList(), order) : group.ToList();
            foreach (var (name, fn, of) in columns)
            {
                var values = ordered.Select(r => r.GetValueOrDefault(of)).ToList();   // read before the column is written, so a column may take the name of the one it reads
                var total = fn == "sum" ? values.Sum(v => Number(v) ?? 0) : 0;
                var ends = fn is "min" or "max" ? values.Where(v => v is not null && !(v is string { Length: 0 })).Order(ByValue).ToList() : [];
                var running = 0d;
                for (var i = 0; i < ordered.Count; i++)
                    ordered[i][name] = fn switch
                    {
                        "rank" => i + 1,
                        "count" => ordered.Count,
                        "previous" => i > 0 ? values[i - 1] : null,
                        "next" => i < values.Count - 1 ? values[i + 1] : null,
                        "runningSum" => running += Number(values[i]) ?? 0,
                        "sum" => total,
                        "min" => ends.FirstOrDefault(),
                        "max" => ends.LastOrDefault(),
                        _ => null,
                    };
            }
        }
        return rows;
    }

    /// <summary>The rows in the order of the names (a leading "-" is descending); an empty value comes first, equal rows keep their order.</summary>
    public static List<Dictionary<string, object?>> Sorted(List<Dictionary<string, object?>> rows, JsonArray order)
    {
        IOrderedEnumerable<Dictionary<string, object?>>? sorted = null;
        foreach (var entry in order.Select(EntityJson.Str).OfType<string>())
        {
            var descending = entry.StartsWith('-'); var name = descending ? entry[1..] : entry;
            object? Value(Dictionary<string, object?> r) => r.GetValueOrDefault(name);
            sorted = (sorted, descending) switch
            {
                (null, false) => rows.OrderBy(Value, ByValue),
                (null, true) => rows.OrderByDescending(Value, ByValue),
                (_, false) => sorted!.ThenBy(Value, ByValue),
                _ => sorted!.ThenByDescending(Value, ByValue),
            };
        }
        return sorted?.ToList() ?? rows;
    }

    /// <summary>The rows as they are answered: a whole number without a fraction, another one with at most six decimals.</summary>
    public static List<Dictionary<string, object?>> Shown(IEnumerable<Dictionary<string, object?>> rows)
        => rows.Select(r => r.ToDictionary(c => c.Key, c => c.Value is double n ? n == Math.Floor(n) && Math.Abs(n) < 1e15 ? (long)n : Math.Abs(n) < 1e20 ? Math.Round((decimal)n, 6) : n : c.Value, StringComparer.Ordinal)).ToList();

    private static readonly Comparer<object?> ByValue = Comparer<object?>.Create((a, b) =>
        a is null || b is null ? (a is null ? 0 : 1) - (b is null ? 0 : 1)
        : a is DateTime da && b is DateTime db ? da.CompareTo(db)
        : a is not string && b is not string && Number(a) is { } na && Number(b) is { } nb ? na.CompareTo(nb)
        : string.Compare(Text(a), Text(b), StringComparison.OrdinalIgnoreCase));

    private static bool Holds(CompiledExpression compiled, Dictionary<string, object?> row, IReadOnlyDictionary<string, object?> param, DateTime now)
    {
        try { return compiled.EvaluateCondition(Context(row, param, now)); }
        catch (ExpressionException) { return false; }
    }

    // a date keeps its time of day as text (the expression language reads a DateTime as its day)
    private static ExpressionContext Context(Dictionary<string, object?> row, IReadOnlyDictionary<string, object?> param, DateTime now)
        => new(new Dictionary<string, object?> { ["row"] = row.ToDictionary(c => c.Key, c => c.Value is DateTime d ? d.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) : c.Value, StringComparer.Ordinal), ["param"] = param }, now);

    private static string GroupKey(Dictionary<string, object?> row, IReadOnlyList<string> by) => string.Join('\u001f', by.Select(b => Text(row.GetValueOrDefault(b))));

    // a key with an empty part matches nothing; a join without keys has one key for all
    private static string? Key(Dictionary<string, object?> row, IEnumerable<string> names)
    {
        var parts = names.Select(n => Text(row.GetValueOrDefault(n))).ToList();
        return parts.Any(string.IsNullOrEmpty) ? null : string.Join('\u001f', parts);
    }

    internal static string? Text(object? value) => value switch { null => null, DateTime d => d.ToString("O", CultureInfo.InvariantCulture), _ => Convert.ToString(value, CultureInfo.InvariantCulture) };

    internal static double? Number(object? value) => value switch
    {
        null or bool or DateTime => null,
        string s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null,
        IConvertible c => c.ToDouble(CultureInfo.InvariantCulture),
        _ => null,
    };

    private static DateTime? Date(object? value) => value switch
    {
        DateTime d => d,
        string s when DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d,
        _ => null,
    };

    private static object? Plain(JsonNode? node) => ExpressionValues.FromJson(node);
}
