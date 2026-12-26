using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1066: row sets, a calculation over several models as data. "sets" is an object; each entry is a named list of rows that another one may read:
//   "sets": {
//     "stock":  { "model": "shop.stock", "fields": { "item": "material", "qty": "on-hand" }, "where": { "is-active": true }, "by": { "field": "material", "set": "lines", "column": "item" } },
//     "orders": { "entity": "Order", "fields": { "id": "OrderId", "state": "Status" }, "where": { "Status": { "in": ["Open"] } } },     a table that has no model yet (column to property)
//     "codes":  { "model": "shop.item", ..., "by": { "field": "code", "set": "lines", "column": "code", "text": true } },     by a text instead of an id
//     "period": { "rows": [ { "days": 30 } ], "add": { "start": "coalesce(posted.start, addDays(today(), 1 - row.days))" } },     fixed rows (SCRUM-1373); [ {} ] is one row for values worked out once
//     "recent": { "model": "shop.order", ..., "where": { "ordered": { "gte": "expr:sets.period.first.start" } } },     a where value worked out over posted, user and sets (SCRUM-1373)
//     "lines":  { "from": "orders",                       the rows of another set, or of several ([ "a", "b" ])
//                 "split": { "field": "notes", "by": ";", "as": "note" },                      one row per part of a text or a list
//                 "join":  { "item": { "set": "stock", "on": { "item": "row.itemId" } } },     the first row of that set whose columns hold these values; its alias is a root (null: no row); "on": "row.itemId" matches the column id
//                 "add":   { "total": "row.qty * 2" },      columns, each may read the others (row.total)
//                 "codes": { "issues": [ { "code": "NoStock", "when": "isEmpty(item)" } ] },   the codes whose condition holds, a list in alphabetical order ({ "list": "stock.issues" }: the codes of another list)
//                 "digest": { "print": [ "id", "total" ] }, a SHA-256 text of these columns
//                 "when":  "row.total > 0",                 only the rows that keep it
//                 "group": { "by": [ "itemId" ], "measures": { "total": { "fn": "sum", "expr": "row.total", "when": "..." } } },
//                 "sort":  [ "-total", "id" ], "limit": 100, "number": "index" } }
// The steps run in this order. The order of the KEYS never counts, because the store sorts the keys of an object: the sets, the joins and the columns of a step are worked out in the order in which they
// read each other, and a circle is refused. A column that reads its own name reads the value the row came with. Expressions read row, the join aliases, posted, user and sets (sets.<name>.size and sets.<name>.first of the other ones). A value
// "param:<name>" in a where is the posted value ("param:<name>?" leaves the entry out when there is none; a required one without a value gives an empty set). The reads are the engine's own
// (no user access): whoever offers the rows (record-sets, record.merge) checks the right. Every number is a decimal, a date is its ISO text.
public sealed partial class RecordSets(IServiceProvider services, PEMSDbContext db, IReadOnlyDictionary<string, object?> posted, IReadOnlyDictionary<string, object?> user, DateTime now,
    IReadOnlyCollection<string>? permissions = null)
{
    public const int MaxSets = 60;
    private const int MaxExpression = 2000;
    private const int PageRows = 5000;
    private const int MaxLoaded = 200_000;
    private const string Param = "param:", Worked = "expr:";
    private const int MaxRows = 200, TextPart = 50;   // the fixed rows of a set; the texts one read asks for
    private static readonly string[] WhereRoots = ["posted", "user", "sets"];
    public static readonly IReadOnlyList<string> BaseRoots = ["row", "posted", "user", "sets"];
    private static readonly string[] Functions = ["sum", "count", "min", "max", "first", "list", "join"];
    private static readonly string[] EntityOperators = ["in", "ne", "notIn"];

    private readonly Dictionary<string, List<Dictionary<string, object?>>> _sets = new(StringComparer.Ordinal);

    public IReadOnlyList<Dictionary<string, object?>> this[string name] => _sets.TryGetValue(name, out var rows) ? rows : [];

    // ---- the run

    /// <summary>The rows of a set that reads a table, given by the caller instead of the database (a test of a shipped calculation).</summary>
    public Func<string, List<Dictionary<string, object?>>>? Given { get; init; }

    /// <summary>Works out every set, each after the sets it reads.</summary>
    public async Task RunAsync(JsonObject sets, CancellationToken ct)
    {
        foreach (var name in InOrder(sets.Select(s => s.Key), n => SetsOf(sets[n])))
        {
            var set = (JsonObject)sets[name]!;
            _sets[name] = Steps(set, set["from"] is null && set["rows"] is null && Given is not null ? Given(name) : await LoadAsync(set, ct));
        }
    }

    /// <summary>The root <c>sets</c>: the size and the first row of every set worked out so far.</summary>
    public Dictionary<string, object?> Root() => _sets.ToDictionary(s => s.Key, s => (object?)new Dictionary<string, object?>(StringComparer.Ordinal)
    {
        ["size"] = s.Value.Count, ["first"] = s.Value.Count > 0 ? s.Value[0] : null,
    }, StringComparer.Ordinal);

    public ExpressionContext Context(IReadOnlyDictionary<string, object?> roots) => new(roots, now) { Permissions = permissions };

    /// <summary>The value of a column as an expression answered it: a number as a decimal (without the noise of a double), else as it is.</summary>
    public static object? Value(object? result) => result switch
    {
        double d when double.IsFinite(d) && Math.Abs(d) < 1e15 => Convert.ToDecimal(d),
        double => null,
        _ => result,
    };

    private async Task<List<Dictionary<string, object?>>> LoadAsync(JsonObject set, CancellationToken ct)
    {
        if (set["from"] is not null) return From(set).SelectMany(f => this[f]).Select(r => new Dictionary<string, object?>(r, StringComparer.Ordinal)).ToList();
        if (set["rows"] is JsonArray given)
            return given.Select(r => ((JsonObject)r!).ToDictionary(c => c.Key, c => Value(ExpressionValues.FromJson(c.Value)), StringComparer.Ordinal)).ToList();
        var fields = ((JsonObject)set["fields"]!).ToDictionary(f => f.Key, f => EntityJson.Str(f.Value)!, StringComparer.Ordinal);
        if (!Bind(set["where"] as JsonObject, posted, out var where, Work)) return [];
        IReadOnlyList<int>? ids = null;
        if (set["by"] is JsonObject by)
        {
            var column = EntityJson.Str(by["column"])!;
            if (On(by["text"])) return Named(fields, await TextRowsAsync(set, by, fields, where, column, ct));
            ids = this[EntityJson.Str(by["set"])!].Select(r => RecordLookups.Id(r.GetValueOrDefault(column))).OfType<int>().Distinct().Order().ToList();
            if (ids.Count == 0) return [];
        }
        var field = EntityJson.Str((set["by"] as JsonObject)?["field"]);
        return Named(fields, await ReadAsync(set, fields, where, field, ids, ct));
    }

    /// <summary>The rows of the model or the entity of a set.</summary>
    private Task<List<Dictionary<string, object?>>> ReadAsync(JsonObject set, Dictionary<string, string> fields, JsonObject where, string? by, IReadOnlyList<int>? ids, CancellationToken ct)
    {
        var names = fields.Values.Distinct(StringComparer.Ordinal).ToList();
        return EntityJson.Str(set["model"]) is { } model
            ? ModelRowsAsync(model, names, where, by, ids, ct)
            : EntityRowsAsync(EntityJson.Str(set["entity"])!, names, where, by, ids, ct);
    }

    /// <summary>The rows under the column names of the set.</summary>
    private static List<Dictionary<string, object?>> Named(Dictionary<string, string> fields, IEnumerable<Dictionary<string, object?>> raw)
        => raw.Select(r => fields.ToDictionary(f => f.Key, f => RecordValues.Shown(r.GetValueOrDefault(f.Value)), StringComparer.Ordinal)).ToList();

    /// <summary>The value of a where entry <c>expr:...</c>, over the sets worked out so far.</summary>
    private object? Work(string expression)
    {
        var roots = new Dictionary<string, object?>(StringComparer.Ordinal) { ["posted"] = posted, ["user"] = user, ["sets"] = Root() };
        return Value(ExpressionCompiler.Compile(expression, WhereRoots).Evaluate(Context(roots)));
    }

    /// <summary>The rows whose field holds one of the texts of a column of another set, read in parts.</summary>
    private async Task<List<Dictionary<string, object?>>> TextRowsAsync(JsonObject set, JsonObject by, Dictionary<string, string> fields, JsonObject where, string column, CancellationToken ct)
    {
        var texts = this[EntityJson.Str(by["set"])!].Select(r => TextOf(r.GetValueOrDefault(column))).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
        var rows = new List<Dictionary<string, object?>>();
        foreach (var part in texts.Chunk(TextPart))
        {
            var asked = (JsonObject)where.DeepClone();
            asked[EntityJson.Str(by["field"])!] = new JsonObject { ["in"] = new JsonArray(part.Select(t => (JsonNode?)JsonValue.Create(t)).ToArray()) };
            rows.AddRange(await ReadAsync(set, fields, asked, null, null, ct));
        }
        return rows;
    }

    /// <summary>The where with its <c>param:</c> values and, worked out by <paramref name="work"/>, its <c>expr:</c> values; false when a required one has none (the set is empty).</summary>
    public static bool Bind(JsonObject? where, IReadOnlyDictionary<string, object?> posted, out JsonObject bound, Func<string, object?>? work = null)
    {
        var complete = true;
        JsonNode? Walk(JsonNode? node, out bool drop)
        {
            drop = false;
            switch (node)
            {
                case JsonObject o:
                    var copy = new JsonObject();
                    foreach (var (key, value) in o) { var walked = Walk(value, out var dropped); if (!dropped) copy[key] = walked; }
                    drop = o.Count > 0 && copy.Count == 0;
                    return copy;
                case JsonArray a:
                    var list = new JsonArray();
                    foreach (var value in a) { var walked = Walk(value, out var dropped); if (!dropped) list.Add(walked); }
                    return list;
                case not null when EntityJson.Str(node) is { } text && text.StartsWith(Param, StringComparison.Ordinal):
                    var name = text[Param.Length..].TrimEnd('?');
                    var given = RecordPosting.Text(posted.GetValueOrDefault(name));
                    if (!string.IsNullOrWhiteSpace(given)) return JsonValue.Create(given);
                    if (text.EndsWith('?')) drop = true; else complete = false;
                    return null;
                case not null when work is not null && EntityJson.Str(node) is { } source && source.StartsWith(Worked, StringComparison.Ordinal):
                    var worked = work(source[Worked.Length..]);
                    if (worked is bool yes) return JsonValue.Create(yes);
                    if (worked is decimal amount) return JsonValue.Create(amount);
                    if (TextOf(worked) is { Length: > 0 } shown) return JsonValue.Create(shown);
                    complete = false;
                    return null;
                default: return node?.DeepClone();
            }
        }
        bound = where is null ? [] : (JsonObject)Walk(where, out _)!;
        return complete;
    }

    private async Task<List<Dictionary<string, object?>>> ModelRowsAsync(string model, List<string> fields, JsonObject where, string? by, IReadOnlyList<int>? ids, CancellationToken ct)
    {
        var reader = new RecordRows(services);
        if (by is not null) return (await reader.RowsByAsync(model, fields, by, ids!, where, ct)).OrderBy(r => RecordLookups.Id(r["id"])).ToList();
        var rows = new List<Dictionary<string, object?>>();
        for (var last = 0; ;)   // pages by id: a read answers at most PageRows rows
        {
            var asked = (JsonObject)where.DeepClone();
            if (last > 0)
            {
                if (asked.ContainsKey("id")) break;
                asked["id"] = new JsonObject { ["gt"] = last };
            }
            var page = await reader.RowsAsync(model, fields, asked, null, PageRows, null, ct);
            rows.AddRange(page);
            if (page.Count < PageRows) break;
            if (rows.Count >= MaxLoaded) throw new InvalidOperationException($"A row set of {model} reads more than {MaxLoaded} rows.");
            last = RecordLookups.Id(page[^1]["id"]) ?? throw new InvalidOperationException($"A row of {model} has no id.");
        }
        return rows;
    }

    private async Task<List<Dictionary<string, object?>>> EntityRowsAsync(string entity, List<string> properties, JsonObject where, string? by, IReadOnlyList<int>? ids, CancellationToken ct)
    {
        if (RecordWhere.EntityKeyTable(entity) is not { } table) throw new InvalidOperationException($"'{entity}' is not an entity a row set can read.");
        var rows = new List<Dictionary<string, object?>>();
        foreach (var chunk in ids is null ? [Array.Empty<int>()] : ids.Chunk(500))
        {
            var (sql, parameters) = EntitySql(table, entity, properties, where, by, chunk);
            rows.AddRange((await RecordDb.RowsAsync(db, sql, parameters, properties, ct)).Select(r => new Dictionary<string, object?>(r, StringComparer.Ordinal)));
        }
        return rows;
    }

    /// <summary>The SELECT of an entity set (pure; a name the entity does not have throws).</summary>
    internal static (string Sql, List<object?> Parameters) EntitySql((string Table, string Key, IReadOnlyDictionary<string, string> Columns) table, string entity, IReadOnlyList<string> properties, JsonObject where,
        string? by, IReadOnlyList<int> ids)
    {
        string Column(string property) => table.Columns.TryGetValue(property, out var c) ? c : throw new InvalidOperationException($"'{property}' is not a stored property of {entity}.");
        var parameters = new List<object?>();
        string Mark(object? value) => RecordDb.Param(parameters, value);
        string Many(JsonArray list) => string.Join(", ", list.Select(v => Mark(ModelFlowRouting.Plain(v))));
        var conditions = new List<string>();
        foreach (var (property, node) in where)
        {
            var column = Column(property);
            conditions.Add(node switch
            {
                null => $"{column} IS NULL",
                JsonObject o when o["in"] is JsonArray some => $"{column} IN ({Many(some)})",
                JsonObject o when o["notIn"] is JsonArray none => $"({column} IS NULL OR {column} NOT IN ({Many(none)}))",
                JsonObject o when o.ContainsKey("ne") => o["ne"] is null ? $"{column} IS NOT NULL" : $"({column} IS NULL OR {column} <> {Mark(ModelFlowRouting.Plain(o["ne"]))})",
                _ => $"{column} = {Mark(ModelFlowRouting.Plain(node))}",
            });
        }
        if (by is not null) conditions.Add($"{Column(by)} IN ({string.Join(", ", ids.Select(i => i.ToString(CultureInfo.InvariantCulture)))})");
        return ($"SELECT {string.Join(", ", properties.Select(Column))} FROM {table.Table}{(conditions.Count == 0 ? "" : " WHERE " + string.Join(" AND ", conditions))} ORDER BY {table.Key};", parameters);
    }

    // ---- the steps of one set

    private List<Dictionary<string, object?>> Steps(JsonObject set, List<Dictionary<string, object?>> rows)
    {
        if (set["split"] is JsonObject split) rows = Split(rows, EntityJson.Str(split["field"])!, EntityJson.Str(split["by"]) ?? ";", EntityJson.Str(split["as"])!);

        var earlier = Root();
        var roots = BaseRoots.ToList();
        CompiledExpression? Given(JsonNode? expression) => expression is null ? null : Compile(expression, roots);
        var joins = new List<(string Alias, Dictionary<string, Dictionary<string, object?>> Rows, List<CompiledExpression> On)>();
        var joined = set["join"] as JsonObject ?? [];
        foreach (var alias in JoinOrder(joined, out _))
        {
            var node = joined[alias]!;
            var on = OnOf(node["on"])!;
            var columns = on.Select(o => o.Key).ToList();
            var index = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
            foreach (var other in this[EntityJson.Str(node["set"])!])
                if (Key(columns.Select(c => other.GetValueOrDefault(c))) is { } key) index.TryAdd(key, other);
            joins.Add((alias, index, on.Select(o => Compile(o.Value, roots)).ToList()));
            roots.Add(alias);
        }
        var add = ColumnOrder(set, "add").Select(a => (Key: a, Expression: Compile(set["add"]![a], roots))).ToList();
        var codes = ColumnOrder(set, "codes").Select(c => (Key: c, Entries: ((JsonArray)set["codes"]![c]!)
            .Select(e => (Code: EntityJson.Str(e!["code"]), Of: Given(e["list"]), When: Given(e["when"]))).ToList())).ToList();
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
                var given = entries.Where(e => e.When?.EvaluateCondition(context) != false).SelectMany(e => e.Of is { } of ? Listed(Value(of.Evaluate(context))) : [e.Code!]);
                row[column] = Listed(row.GetValueOrDefault(column)).Concat(given).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            }
            foreach (var (column, columns) in digest) row[column] = Digest(columns.Select(c => row.GetValueOrDefault(c)));
            if (when is null || when.EvaluateCondition(Context(at))) kept.Add((row, at));
        }

        var result = set["group"] is JsonObject group ? Grouped(group, kept, roots) : kept.Select(k => k.Row).ToList();
        if (EntityJson.Names(set["sort"]) is { Count: > 0 } sort) result = Sorted(result, sort);
        if (set["limit"] is JsonValue limit && limit.TryGetValue<int>(out var most)) result = result.Take(most).ToList();
        if (EntityJson.Str(set["number"]) is { } number) for (var i = 0; i < result.Count; i++) result[i][number] = i + 1;
        return result;
    }

    private static CompiledExpression Compile(JsonNode? expression, IReadOnlyCollection<string> roots) => ExpressionCompiler.Compile(EntityJson.Str(expression)!, roots.ToList());

    public static List<Dictionary<string, object?>> Split(IEnumerable<Dictionary<string, object?>> rows, string field, string by, string into)
    {
        IEnumerable<object?> Parts(object? value) => value is System.Collections.IEnumerable list and not string
            ? list.Cast<object?>()
            : (value as string ?? "").Split(by, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim());
        return rows.SelectMany(r => Parts(r.GetValueOrDefault(field)).Where(p => p is not (null or "")).Select(p => new Dictionary<string, object?>(r, StringComparer.Ordinal) { [into] = p })).ToList();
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

    private List<Dictionary<string, object?>> Grouped(JsonObject group, List<(Dictionary<string, object?> Row, Dictionary<string, object?> Roots)> rows, IReadOnlyCollection<string> roots)
    {
        var by = EntityJson.Names(group["by"]);
        var measures = ((JsonObject)group["measures"]!).Select(m => (m.Key, Fn: EntityJson.Str(m.Value!["fn"])!, Expression: m.Value["expr"] is { } e ? Compile(e, roots) : null,
            When: m.Value["when"] is { } only ? Compile(only, roots) : null, Separator: EntityJson.Str(m.Value["separator"]) ?? ",")).ToList();
        var groups = new Dictionary<string, (Dictionary<string, object?> Row, List<object?>[] Values)>(StringComparer.Ordinal);
        foreach (var (row, at) in rows)
        {
            var key = Key(by.Select(b => row.GetValueOrDefault(b)), empty: true)!;
            if (!groups.TryGetValue(key, out var found))
                groups[key] = found = (by.ToDictionary(b => b, b => row.GetValueOrDefault(b), StringComparer.Ordinal), measures.Select(_ => new List<object?>()).ToArray());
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

    /// <summary>The permissions the expressions of <paramref name="node"/> ask with <c>hasPermission</c>, resolved once for <paramref name="roles"/>.</summary>
    public static async Task<IReadOnlyCollection<string>> PermissionsAsync(IServiceProvider services, JsonNode? node, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var asked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var text in Texts(node).Where(t => t.Contains("hasPermission", StringComparison.Ordinal)))
            asked.UnionWith(System.Text.RegularExpressions.Regex.Matches(text, @"hasPermission\('([^']+)'\)").Select(m => m.Groups[1].Value));
        var held = new List<string>();
        foreach (var permission in asked) if (await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, roles, ct)) held.Add(permission);
        return held;
    }

    /// <summary>Every text inside a JSON value.</summary>
    public static IEnumerable<string> Texts(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Texts(p.Value)),
        JsonArray a => a.SelectMany(Texts),
        _ => EntityJson.Str(node) is { } text ? [text] : [],
    };
}
