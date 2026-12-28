using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>The steps of one set over its rows: computed columns, groups, measures, order.</summary>
public sealed partial class RecordSets
{
    // ---- the steps of one set

    private List<Dictionary<string, object?>> Steps(JsonObject set, List<Dictionary<string, object?>> rows)
    {
        if (set["split"] is JsonObject split) rows = Split(rows, Str(split["field"])!, Str(split["by"]) ?? ";", Str(split["as"])!);

        var earlier = Root();
        var roots = BaseRoots.ToList();
        CompiledExpression? Given(JsonNode? expression) => expression is null ? null : Compile(expression, roots);
        var joins = Joins(set["join"] as JsonObject ?? [], roots);
        var add = ColumnOrder(set, "add").Select(a => (Key: a, Expression: Compile(set["add"]![a], roots))).ToList();
        var codes = ColumnOrder(set, "codes").Select(c => (Key: c, Entries: ((JsonArray)set["codes"]![c]!)
            .Select(e => (Code: Str(e!["code"]), Of: Given(e["list"]), When: Given(e["when"]))).ToList())).ToList();
        var digest = ColumnOrder(set, "digest").Select(d => (Key: d, Columns: EntityJson.Names(set["digest"]![d]))).ToList();
        var when = Given(set["when"]);

        var kept = new List<(Dictionary<string, object?> Row, Dictionary<string, object?> Roots)>();
        foreach (var row in rows)
        {
            var at = new Dictionary<string, object?>(StringComparer.Ordinal) { ["row"] = row, ["posted"] = posted, ["user"] = user, ["sets"] = earlier };
            foreach (var (alias, index, on) in joins)
            {
                var context = Context(at);
                at[alias] = Key(on.Select(o => Value(o.Evaluate(context)))) is { } key ? index.GetValueOrDefault(key) : null;
            }
            foreach (var (column, expression) in add) row[column] = Value(expression.Evaluate(Context(at)));
            foreach (var (column, entries) in codes)
            {
                var context = Context(at);   // of its own: a column of codes may read the codes written before it
                var given = entries.Where(e => e.When?.EvaluateCondition(context) != false)
                    .SelectMany(e => e.Of is { } of ? Listed(Value(of.Evaluate(context))) : [e.Code!]);
                row[column] = Listed(row.GetValueOrDefault(column)).Concat(given).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            }
            foreach (var (column, columns) in digest) row[column] = Digest(columns.Select(c => row.GetValueOrDefault(c)));
            if (when is null || when.EvaluateCondition(Context(at))) kept.Add((row, at));
        }

        var result = set["group"] is JsonObject group ? Grouped(group, kept, roots) : kept.Select(k => k.Row).ToList();
        if (EntityJson.Names(set["sort"]) is { Count: > 0 } sort) result = Sorted(result, sort);
        if (WholeNumber(set["limit"]) is { } most) result = result.Take(most).ToList();
        if (Str(set["number"]) is { } number) for (var i = 0; i < result.Count; i++) result[i][number] = i + 1;
        return result;
    }

    // the sets a set is joined to, each by the key of its rows; its alias is a root of what comes after it
    private List<(string Alias, Dictionary<string, Dictionary<string, object?>> Rows, List<CompiledExpression> On)> Joins(JsonObject joined, List<string> roots)
    {
        var joins = new List<(string Alias, Dictionary<string, Dictionary<string, object?>> Rows, List<CompiledExpression> On)>();
        foreach (var alias in JoinOrder(joined, out _))
        {
            var node = joined[alias]!;
            var on = OnOf(node["on"])!;
            var columns = on.Select(o => o.Key).ToList();
            var index = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
            foreach (var other in this[Str(node["set"])!])
                if (Key(columns.Select(c => other.GetValueOrDefault(c))) is { } key) index.TryAdd(key, other);
            joins.Add((alias, index, on.Select(o => Compile(o.Value, roots)).ToList()));
            roots.Add(alias);
        }
        return joins;
    }

    private static CompiledExpression Compile(JsonNode? expression, IReadOnlyCollection<string> roots)
        => ExpressionCompiler.Compile(Str(expression)!, roots.ToList());

    public static List<Dictionary<string, object?>> Split(IEnumerable<Dictionary<string, object?>> rows, string field, string by, string into)
    {
        IEnumerable<object?> Parts(object? value) => value is System.Collections.IEnumerable list and not string
            ? list.Cast<object?>()
            : (value as string ?? "").Split(by, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim());
        return rows.SelectMany(r => Parts(r.GetValueOrDefault(field)).Where(p => p is not (null or ""))
            .Select(p => new Dictionary<string, object?>(r, StringComparer.Ordinal) { [into] = p })).ToList();
    }

    /// <summary>The key of a join or a group; null when a part is empty (an empty value joins nothing).</summary>
    internal static string? Key(IEnumerable<object?> values, bool empty = false)
    {
        var parts = new List<string>();
        foreach (var value in values)
        {
            var text = TextOf(value);
            if (text.Length == 0 && !empty) return null;
            parts.Add(text);
        }
        return string.Join('\u001f', parts);
    }

    /// <summary>A value as one text: a number without trailing zeros, a list joined with commas.</summary>
    public static string TextOf(object? value) => value switch
    {
        null or DBNull => "",
        string s => s,
        bool b => b ? "true" : "false",
        System.Collections.IEnumerable list => string.Join(",", list.Cast<object?>().Select(TextOf)),
        _ when RecordPosting.Number(value) is { } n => n.ToString("0.############", CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    public static string Digest(IEnumerable<object?> values)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', values.Select(TextOf))))).ToLowerInvariant();

    private static IEnumerable<string> Listed(object? value) => value switch
    {
        null or "" => [],
        string s => [s],
        System.Collections.IEnumerable list => list.Cast<object?>().Select(TextOf).Where(t => t.Length > 0),
        _ => [TextOf(value)],
    };

    private List<Dictionary<string, object?>> Grouped(JsonObject group, List<(Dictionary<string, object?> Row, Dictionary<string, object?> Roots)> rows,
        IReadOnlyCollection<string> roots)
    {
        var by = EntityJson.Names(group["by"]);
        var measures = ((JsonObject)group["measures"]!)
            .Select(m => (m.Key, Fn: Str(m.Value!["fn"])!, Expression: m.Value["expr"] is { } e ? Compile(e, roots) : null,
            When: m.Value["when"] is { } only ? Compile(only, roots) : null, Separator: Str(m.Value["separator"]) ?? ",")).ToList();
        var groups = new Dictionary<string, (Dictionary<string, object?> Row, List<object?>[] Values)>(StringComparer.Ordinal);
        foreach (var (row, at) in rows)
        {
            var key = Key(by.Select(b => row.GetValueOrDefault(b)), empty: true)!;
            if (!groups.TryGetValue(key, out var found))
                groups[key] = found = (by.ToDictionary(b => b, b => row.GetValueOrDefault(b), StringComparer.Ordinal),
                    measures.Select(_ => new List<object?>()).ToArray());
            var context = Context(at);
            for (var i = 0; i < measures.Count; i++)
            {
                if (measures[i].When is { } only && !only.EvaluateCondition(context)) continue;
                found.Values[i].Add(measures[i].Expression is { } expression ? Value(expression.Evaluate(context)) : 1m);
            }
        }
        foreach (var (_, (row, values)) in groups)
            for (var i = 0; i < measures.Count; i++) row[measures[i].Key] = Measure(measures[i].Fn, values[i], measures[i].Separator);
        return groups.Values.Select(g => g.Row).ToList();
    }

    /// <summary>One measure over the values of a group, in the order of its rows (empty values are left out, except by count).</summary>
    public static object? Measure(string fn, IReadOnlyList<object?> values, string separator = ",")
    {
        if (fn == "count") return (decimal)values.Count;
        var given = values.Where(v => v is not (null or DBNull)).ToList();
        return fn switch
        {
            "sum" => given.Sum(v => RecordPosting.Number(v) ?? 0m),
            "min" => given.Count == 0 ? null : given.Min(Order),
            "max" => given.Count == 0 ? null : given.Max(Order),
            "first" => given.FirstOrDefault(),
            "list" => given.SelectMany(Listed).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList(),
            "join" => string.Join(separator, given.Select(TextOf).Where(t => t.Length > 0)),
            _ => throw new InvalidOperationException($"'{fn}' is not a measure."),
        };
    }

    private static readonly IComparer<object?> Order = Comparer<object?>.Create((x, y) => (x, y) switch
    {
        (null, null) => 0,
        (null, _) => 1,   // an empty value comes last
        (_, null) => -1,
        _ when x is not string && y is not string && RecordPosting.Number(x) is { } a && RecordPosting.Number(y) is { } b => a.CompareTo(b),
        _ => string.CompareOrdinal(TextOf(x), TextOf(y)),
    });

    public static List<Dictionary<string, object?>> Sorted(IEnumerable<Dictionary<string, object?>> rows, IReadOnlyList<string> sort)
    {
        IOrderedEnumerable<Dictionary<string, object?>>? ordered = null;
        foreach (var name in sort)
        {
            var column = name.TrimStart('-');
            Func<Dictionary<string, object?>, object?> value = r => r.GetValueOrDefault(column);
            ordered = (ordered, name.StartsWith('-')) switch
            {
                (null, true) => rows.OrderByDescending(value, Order), (null, false) => rows.OrderBy(value, Order),
                (_, true) => ordered.ThenByDescending(value, Order), (_, false) => ordered.ThenBy(value, Order),
            };
        }
        return ordered?.ToList() ?? rows.ToList();
    }
}
