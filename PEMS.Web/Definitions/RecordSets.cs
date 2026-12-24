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
public sealed class RecordSets(IServiceProvider services, PEMSDbContext db, IReadOnlyDictionary<string, object?> posted, IReadOnlyDictionary<string, object?> user, DateTime now,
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

    // ---- the check of the definition

    public static bool IsColumn(string? name) => name is { Length: > 0 and <= 64 } && char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    /// <summary>Checks a <c>sets</c> object; the names of the sets it declares.</summary>
    public static IReadOnlyList<string> Check(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject { Count: > 0 and <= MaxSets } sets) { errors.Add(new(at, "required", "Def_Err_Required", $"sets is an object of 1 to {MaxSets} named row sets.")); return []; }
        var names = sets.Select(s => s.Key).ToList();
        foreach (var (name, value) in sets)
        {
            var s = $"{at}/{name}";
            if (!IsColumn(name)) errors.Add(new(s, "invalid-name", "Def_Err_Key", "A row set is named by letters, digits and dashes."));
            if (value is not JsonObject set) { errors.Add(new(s, "wrong-type", "Def_Err_Type", "A row set is an object.")); continue; }
            foreach (var key in CatalogInputs.Of("sets.set").Unknown(set)) errors.Add(new($"{s}/{key}", "unknown-property", "Def_Err_UnknownProperty", $"'{key}' is not a property of a row set."));
            var others = names.Where(n => n != name).ToList();
            CheckSource(set, s, others, errors);
            CheckSteps(set, s, others, errors);
            var asked = Named(Expressions(set), "sets", out var whole);
            if (whole || asked.Any(n => !others.Contains(n))) errors.Add(new(s, "unknown-name", "Def_Err_Unknown", "An expression reads the other row sets by name: sets.<name>.size or sets.<name>.first."));
        }
        InOrder(names, n => SetsOf(sets[n]), out var circle);
        if (circle.Count > 0) errors.Add(new(at, "wrong-type", "Def_Err_Type", $"These row sets read each other in a circle: {string.Join(", ", circle)}."));
        return names;
    }

    // ---- the order: what reads what (the store sorts the keys of an object, so their order says nothing)

    /// <summary>The names, each after the ones it reads (then by name, so the order in the JSON never counts). <paramref name="circle"/>: the names left over because they wait for each other.</summary>
    internal static List<string> InOrder(IEnumerable<string> names, Func<string, IEnumerable<string>> reads, out IReadOnlyList<string> circle)
    {
        var left = names.Order(StringComparer.Ordinal).ToList();
        var all = left.ToHashSet(StringComparer.Ordinal);
        var waits = left.ToDictionary(n => n, n => reads(n).Where(r => r != n && all.Contains(r)).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        var ordered = new List<string>();
        while (left.FirstOrDefault(n => waits[n].Count == 0) is { } next)
        {
            ordered.Add(next);
            left.Remove(next);
            foreach (var n in left) waits[n].Remove(next);
        }
        circle = left;
        return ordered;
    }

    private static List<string> InOrder(IEnumerable<string> names, Func<string, IEnumerable<string>> reads)
    {
        var ordered = InOrder(names, reads, out var circle);
        return circle.Count == 0 ? ordered : throw new InvalidOperationException($"These names of a row set read each other in a circle: {string.Join(", ", circle)}.");
    }

    /// <summary>The names the expressions read directly under a root; a text that is no expression reads nothing (the check of the expression says so).</summary>
    private static HashSet<string> Named(IEnumerable<string> expressions, string root, out bool whole)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        whole = false;
        foreach (var expression in expressions)
        {
            if (!ExpressionCompiler.TryCompile(expression, out var compiled, out _)) continue;
            names.UnionWith(compiled!.Reads(root, out var all));
            whole |= all;
        }
        return names;
    }

    /// <summary>The sets a set reads: from, by, join, and sets.name in its expressions.</summary>
    private static IEnumerable<string> SetsOf(JsonNode? node)
    {
        if (node is not JsonObject set) return [];
        var read = Named(Expressions(set), "sets", out _);
        read.UnionWith(From(set));
        if (EntityJson.Str((set["by"] as JsonObject)?["set"]) is { } by) read.Add(by);
        foreach (var (_, join) in set["join"] as JsonObject ?? []) if (EntityJson.Str((join as JsonObject)?["set"]) is { } joined) read.Add(joined);
        return read;
    }

    /// <summary>Every expression of a set.</summary>
    private static IEnumerable<string> Expressions(JsonObject set)
    {
        var nodes = (set["join"] as JsonObject ?? []).SelectMany(j => OnTexts(j.Value))
            .Concat((set["add"] as JsonObject ?? []).SelectMany(a => TextsOf(a.Value)))
            .Concat((set["codes"] as JsonObject ?? []).SelectMany(c => CodeTexts(c.Value)))
            .Concat(TextsOf(set["when"])).Concat(WorkedTexts(set["where"]));
        var measures = (set["group"] as JsonObject)?["measures"] as JsonObject ?? [];
        return nodes.Concat(measures.SelectMany(m => m.Value is JsonObject measure ? TextsOf(measure["expr"]).Concat(TextsOf(measure["when"])) : []));
    }

    /// <summary>The expressions of a where: its values <c>expr:...</c>.</summary>
    private static IEnumerable<string> WorkedTexts(JsonNode? where) => Texts(where).Where(t => t.StartsWith(Worked, StringComparison.Ordinal)).Select(t => t[Worked.Length..]);

    private static IEnumerable<string> TextsOf(JsonNode? node) => EntityJson.Str(node) is { } text ? [text] : [];

    private static IEnumerable<string> OnTexts(JsonNode? join) => (OnOf((join as JsonObject)?["on"]) ?? []).SelectMany(o => TextsOf(o.Value));

    private static IEnumerable<string> CodeTexts(JsonNode? list) => (list as JsonArray ?? []).OfType<JsonObject>().SelectMany(e => TextsOf(e["list"]).Concat(TextsOf(e["when"])));

    /// <summary>The joins of a set, each after the aliases its <c>on</c> reads.</summary>
    private static List<string> JoinOrder(JsonObject joins, out IReadOnlyList<string> circle)
        => InOrder(joins.Select(j => j.Key), alias => OnTexts(joins[alias]).SelectMany(e => ExpressionCompiler.TryCompile(e, out var compiled, out _) ? compiled!.Roots : []), out circle);

    /// <summary>What the columns of a step read of the row: the texts of their expressions, or the column names themselves (digest).</summary>
    private static IEnumerable<string> ColumnsOf(string step, JsonNode? value)
        => step == "digest" ? EntityJson.Names(value) : Named(step == "codes" ? CodeTexts(value) : TextsOf(value), "row", out _);

    /// <summary>The columns of a step (add, codes, digest), each after the columns of the same step it reads.</summary>
    private static List<string> ColumnOrder(JsonObject set, string step) => set[step] is JsonObject columns ? InOrder(columns.Select(c => c.Key), c => ColumnsOf(step, columns[c])) : [];

    private static void CheckColumnOrder(JsonObject set, string s, List<DefinitionFieldError> errors)
    {
        foreach (var step in new[] { "add", "codes", "digest" })
        {
            if (set[step] is not JsonObject columns) continue;
            InOrder(columns.Select(c => c.Key), c => ColumnsOf(step, columns[c]), out var circle);
            if (circle.Count > 0) errors.Add(new($"{s}/{step}", "wrong-type", "Def_Err_Type", $"These columns read each other in a circle: {string.Join(", ", circle)}."));
            if (step == "digest") continue;
            Named(columns.SelectMany(c => step == "codes" ? CodeTexts(c.Value) : TextsOf(c.Value)), "row", out var whole);
            if (whole) errors.Add(new($"{s}/{step}", "wrong-type", "Def_Err_Type", "An expression names the column it reads: row.<name> or row['<name>']."));
        }
    }

    private static void CheckSource(JsonObject set, string s, IReadOnlyList<string> known, List<DefinitionFieldError> errors)
    {
        var sources = new[] { "model", "entity", "from", "rows" }.Count(set.ContainsKey);
        if (sources != 1) { errors.Add(new(s + "/model", "required", "Def_Err_Required", "A row set reads one source: model, entity, from or rows.")); return; }
        if (set["from"] is not null || set["rows"] is not null)
        {
            var from = From(set);
            if (set["rows"] is { } rows) { if (!IsRows(rows)) errors.Add(new(s + "/rows", "wrong-type", "Def_Err_Type", $"rows is a list of 1 to {MaxRows} fixed rows: a column to a value.")); }
            else if (from.Count == 0 || from.Any(f => !known.Contains(f))) errors.Add(new(s + "/from", "unknown-name", "Def_Err_Unknown", "from names one or more other row sets."));
            foreach (var key in new[] { "fields", "where", "by" }) if (set.ContainsKey(key)) errors.Add(new($"{s}/{key}", "unknown-property", "Def_Err_UnknownProperty", $"{key} belongs to a set that reads a model or an entity."));
            return;
        }
        var model = set["model"] is not null;
        if (model && !RecordSql.IsTypeKey(EntityJson.Str(set["model"]))) errors.Add(new(s + "/model", "invalid-name", "Def_Err_Key", "model is a model (module.slug)."));
        if (!model && !IsProperty(EntityJson.Str(set["entity"]))) errors.Add(new(s + "/entity", "invalid-name", "Def_Err_Key", "entity is the name of an entity that has no model."));
        if (set["fields"] is not JsonObject { Count: > 0 } fields || fields.Any(f => !IsColumn(f.Key) || !(model ? RecordSql.IsName(EntityJson.Str(f.Value)) : IsProperty(EntityJson.Str(f.Value)))))
            errors.Add(new(s + "/fields", "required", "Def_Err_Required", "fields is an object: a column of the set to a field of the model (or a property of the entity)."));
        if (set["where"] is { } where && !(model ? RecordFilter.IsWhere(where) : IsEntityWhere(where)))
            errors.Add(new(s + "/where", "wrong-type", "Def_Err_Type", model ? RecordFilter.WhereShape : "The where of an entity set is an object: a property to a value, null or { in | notIn | ne }."));
        foreach (var expression in WorkedTexts(set["where"])) CheckExpression(expression, s + "/where", WhereRoots, errors);
        if (set["by"] is { } by && (by is not JsonObject b || b["text"] is { } text && (text is not JsonValue tv || !tv.TryGetValue<bool>(out _) || (set["where"] as JsonObject)?.ContainsKey(EntityJson.Str(b["field"]) ?? "") == true) || CatalogInputs.Of("sets.by").Unknown(b).Any() || !(model ? RecordSql.IsName(EntityJson.Str(b["field"])) : IsProperty(EntityJson.Str(b["field"])))
                                    || !known.Contains(EntityJson.Str(b["set"]) ?? "") || !IsColumn(EntityJson.Str(b["column"]))))
            errors.Add(new(s + "/by", "wrong-type", "Def_Err_Type", "by is { field, set, column, text }: only the rows whose field holds a value of that column of another set; with text: true the values are texts, and the where has no entry of that field."));
    }

    private static void CheckSteps(JsonObject set, string s, IReadOnlyList<string> known, List<DefinitionFieldError> errors)
    {
        if (set["split"] is { } split && (split is not JsonObject sp || CatalogInputs.Of("sets.split").Unknown(sp).Any() || !IsColumn(EntityJson.Str(sp["field"])) || !IsColumn(EntityJson.Str(sp["as"]))))
            errors.Add(new(s + "/split", "wrong-type", "Def_Err_Type", "split is { field, by, as }: one row per part of the text (by) or of the list."));
        var roots = BaseRoots.ToList();
        if (set["join"] is { } joinNode)
        {
            if (joinNode is not JsonObject joins) errors.Add(new(s + "/join", "wrong-type", "Def_Err_Type", "join is an object: a name to { set, on }."));
            else
            {
                var ordered = JoinOrder(joins, out var circle);
                if (circle.Count > 0) errors.Add(new(s + "/join", "wrong-type", "Def_Err_Type", $"These joins read each other in a circle: {string.Join(", ", circle)}."));
                foreach (var alias in ordered.Concat(circle))
                {
                    var node = joins[alias];
                    var j = $"{s}/join/{alias}";
                    if (!IsProperty(alias) || roots.Contains(alias)) errors.Add(new(j, "invalid-name", "Def_Err_Key", "A join is named by letters and digits, not as another root."));
                    if (node is not JsonObject join || CatalogInputs.Of("sets.join").Unknown(join).Any() || !known.Contains(EntityJson.Str(join["set"]) ?? "") || OnOf(join["on"]) is not { } on)
                        errors.Add(new(j, "wrong-type", "Def_Err_Type", "A join is { set, on }: another row set, and its columns to expressions over this row."));
                    else foreach (var (column, expression) in on)
                        {
                            if (!IsColumn(column)) errors.Add(new($"{j}/on/{column}", "invalid-name", "Def_Err_Key", "A column of the joined set."));
                            CheckExpression(expression, $"{j}/on/{column}", roots, errors);
                        }
                    roots.Add(alias);
                }
            }
        }
        CheckColumnOrder(set, s, errors);
        CheckColumns(set["add"], s + "/add", roots, errors);
        if (set["codes"] is { } codesNode)
        {
            if (codesNode is not JsonObject codes) errors.Add(new(s + "/codes", "wrong-type", "Def_Err_Type", "codes is an object: a column to a list of { code, when }."));
            else
                foreach (var (column, list) in codes)
                {
                    if (!IsColumn(column) || list is not JsonArray { Count: > 0 } entries) { errors.Add(new($"{s}/codes/{column}", "wrong-type", "Def_Err_Type", "A codes column is a list of { code, when }.")); continue; }
                    for (var i = 0; i < entries.Count; i++)
                    {
                        if (entries[i] is not JsonObject entry || CatalogInputs.Of("sets.code").Unknown(entry).Any() || EntityJson.Str(entry["code"]) is not { Length: > 0 } == (entry["list"] is null))
                        { errors.Add(new($"{s}/codes/{column}/{i}", "wrong-type", "Def_Err_Type", "A code is { code, when } or { list, when }: one code, or the codes of a list.")); continue; }
                        if (entry["list"] is { } listed) CheckExpression(listed, $"{s}/codes/{column}/{i}/list", roots, errors);
                        if (entry["when"] is not null || entry["list"] is null) CheckExpression(entry["when"], $"{s}/codes/{column}/{i}/when", roots, errors);
                    }
                }
        }
        if (set["digest"] is { } digest && (digest is not JsonObject d || d.Any(p => !IsColumn(p.Key) || EntityJson.Names(p.Value) is not { Count: > 0 } n || !n.All(IsColumn))))
            errors.Add(new(s + "/digest", "wrong-type", "Def_Err_Type", "digest is an object: a column to the list of the columns it is made of."));
        if (set["when"] is { } when) CheckExpression(when, s + "/when", roots, errors);
        if (set["group"] is { } groupNode)
        {
            if (groupNode is not JsonObject group || CatalogInputs.Of("sets.group").Unknown(group).Any() || group["by"] is not JsonArray by || !EntityJson.Names(by).All(IsColumn) || group["measures"] is not JsonObject measures)
                errors.Add(new(s + "/group", "wrong-type", "Def_Err_Type", "group is { by, measures }: a list of columns, and the measures of each group."));
            else
                foreach (var (column, node) in measures)
                {
                    var m = $"{s}/group/measures/{column}";
                    if (!IsColumn(column) || node is not JsonObject measure || CatalogInputs.Of("sets.measure").Unknown(measure).Any() || !Functions.Contains(EntityJson.Str(measure["fn"])))
                    { errors.Add(new(m, "wrong-type", "Def_Err_Type", "A measure is { fn, expr, when, separator }; fn is one of " + string.Join(", ", Functions) + ".")); continue; }
                    if (EntityJson.Str(measure["fn"]) != "count") CheckExpression(measure["expr"], m + "/expr", roots, errors);
                    if (measure["when"] is { } only) CheckExpression(only, m + "/when", roots, errors);
                }
        }
        if (set["sort"] is { } sort && (sort is not JsonArray || !EntityJson.Names(sort).All(n => IsColumn(n.TrimStart('-'))))) errors.Add(new(s + "/sort", "wrong-type", "Def_Err_Type", "sort is a list of columns (-column for the largest first)."));
        if (set["limit"] is { } limit && !(limit is JsonValue lv && lv.TryGetValue<int>(out var most) && most > 0)) errors.Add(new(s + "/limit", "wrong-type", "Def_Err_Type", "limit is a whole number above 0."));
        if (set["number"] is { } number && !IsColumn(EntityJson.Str(number))) errors.Add(new(s + "/number", "invalid-name", "Def_Err_Key", "number is the column that takes the running number of the row."));
    }

    /// <summary>Checks an object of columns, each to an expression over <paramref name="roots"/>.</summary>
    public static void CheckColumns(JsonNode? node, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject columns) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "An object: a column to an expression.")); return; }
        foreach (var (column, expression) in columns)
        {
            if (!IsColumn(column)) errors.Add(new($"{at}/{column}", "invalid-name", "Def_Err_Key", "A column is named by letters, digits and dashes."));
            CheckExpression(expression, $"{at}/{column}", roots, errors);
        }
    }

    public static void CheckExpression(JsonNode? node, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        if (EntityJson.Str(node) is not { Length: > 0 and <= MaxExpression } expression)
            errors.Add(new(at, "wrong-type", "Def_Err_Type", $"An expression is a text of at most {MaxExpression} characters over {string.Join(", ", roots)}."));
        else if (!ExpressionCompiler.TryCompile(expression, out _, out var error, roots)) errors.Add(new(at, error!.Code, "Def_Err_Expression", error.Message));
    }

    private static bool IsProperty(string? name) => name is { Length: > 0 and <= 64 } && char.IsAsciiLetter(name[0]) && name.All(char.IsAsciiLetterOrDigit);

    private static bool IsEntityWhere(JsonNode node) => node is JsonObject where && where.All(w => IsProperty(w.Key) && (w.Value is null or JsonValue
        || w.Value is JsonObject { Count: 1 } o && EntityOperators.Contains(o.First().Key) && (o.First().Key == "ne" ? o.First().Value is null or JsonValue : o.First().Value is JsonArray { Count: > 0 } a && a.All(v => v is JsonValue))));

    /// <summary>The columns a join matches on; an expression alone is the column <c>id</c>.</summary>
    private static JsonObject? OnOf(JsonNode? on) => on is JsonObject columns ? columns : EntityJson.Str(on) is { } id ? new JsonObject { ["id"] = id } : null;

    private static bool IsRows(JsonNode node) => node is JsonArray { Count: > 0 and <= MaxRows } rows && rows.All(r => r is JsonObject row && row.All(c => IsColumn(c.Key) && c.Value is null or JsonValue));

    private static IReadOnlyList<string> From(JsonObject set) => EntityJson.Str(set["from"]) is { } one ? [one] : EntityJson.Names(set["from"]);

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
        if (set["rows"] is JsonArray given) return given.Select(r => ((JsonObject)r!).ToDictionary(c => c.Key, c => Value(ExpressionValues.FromJson(c.Value)), StringComparer.Ordinal)).ToList();
        var fields = ((JsonObject)set["fields"]!).ToDictionary(f => f.Key, f => EntityJson.Str(f.Value)!, StringComparer.Ordinal);
        if (!Bind(set["where"] as JsonObject, posted, out var where, Work)) return [];
        IReadOnlyList<int>? ids = null;
        if (set["by"] is JsonObject by)
        {
            var column = EntityJson.Str(by["column"])!;
            if (by["text"] is JsonValue asText && asText.TryGetValue<bool>(out var texts) && texts) return Named(fields, await TextRowsAsync(set, by, fields, where, column, ct));
            ids = this[EntityJson.Str(by["set"])!].Select(r => RecordLookups.Id(r.GetValueOrDefault(column))).OfType<int>().Distinct().Order().ToList();
            if (ids.Count == 0) return [];
        }
        var field = EntityJson.Str((set["by"] as JsonObject)?["field"]);
        var raw = EntityJson.Str(set["model"]) is { } model
            ? await ModelRowsAsync(model, fields.Values.Distinct(StringComparer.Ordinal).ToList(), where, field, ids, ct)
            : await EntityRowsAsync(EntityJson.Str(set["entity"])!, fields.Values.Distinct(StringComparer.Ordinal).ToList(), where, field, ids, ct);
        return Named(fields, raw);
    }

    /// <summary>The rows under the column names of the set.</summary>
    private static List<Dictionary<string, object?>> Named(Dictionary<string, string> fields, IEnumerable<Dictionary<string, object?>> raw)
        => raw.Select(r => fields.ToDictionary(f => f.Key, f => RecordValues.Shown(r.GetValueOrDefault(f.Value)), StringComparer.Ordinal)).ToList();

    /// <summary>The value of a where entry <c>expr:...</c>, over the sets worked out so far.</summary>
    private object? Work(string expression)
        => Value(ExpressionCompiler.Compile(expression, WhereRoots).Evaluate(Context(new Dictionary<string, object?>(StringComparer.Ordinal) { ["posted"] = posted, ["user"] = user, ["sets"] = Root() })));

    /// <summary>The rows whose field holds one of the texts of a column of another set, read in parts.</summary>
    private async Task<List<Dictionary<string, object?>>> TextRowsAsync(JsonObject set, JsonObject by, Dictionary<string, string> fields, JsonObject where, string column, CancellationToken ct)
    {
        var names = fields.Values.Distinct(StringComparer.Ordinal).ToList();
        var rows = new List<Dictionary<string, object?>>();
        foreach (var part in this[EntityJson.Str(by["set"])!].Select(r => TextOf(r.GetValueOrDefault(column))).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Chunk(TextPart))
        {
            var asked = (JsonObject)where.DeepClone();
            asked[EntityJson.Str(by["field"])!] = new JsonObject { ["in"] = new JsonArray(part.Select(t => (JsonNode?)JsonValue.Create(t)).ToArray()) };
            rows.AddRange(EntityJson.Str(set["model"]) is { } model ? await ModelRowsAsync(model, names, asked, null, null, ct) : await EntityRowsAsync(EntityJson.Str(set["entity"])!, names, asked, null, null, ct));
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
        string Mark(object? value) { parameters.Add(value); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); }
        static object? Scalar(JsonNode? n) => (object?)EntityJson.Str(n) ?? n switch { JsonValue v when v.TryGetValue<bool>(out var b) => (object)b, JsonValue v when v.TryGetValue<decimal>(out var d) => d, _ => null };
        string Many(JsonArray list) => string.Join(", ", list.Select(v => Mark(Scalar(v))));
        var conditions = new List<string>();
        foreach (var (property, node) in where)
        {
            var column = Column(property);
            conditions.Add(node switch
            {
                null => $"{column} IS NULL",
                JsonObject o when o["in"] is JsonArray some => $"{column} IN ({Many(some)})",
                JsonObject o when o["notIn"] is JsonArray none => $"({column} IS NULL OR {column} NOT IN ({Many(none)}))",
                JsonObject o when o.ContainsKey("ne") => o["ne"] is null ? $"{column} IS NOT NULL" : $"({column} IS NULL OR {column} <> {Mark(Scalar(o["ne"]))})",
                _ => $"{column} = {Mark(Scalar(node))}",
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
        var codes = ColumnOrder(set, "codes").Select(c => (Key: c, Entries: ((JsonArray)set["codes"]![c]!).Select(e => (Code: EntityJson.Str(e!["code"]), Of: e["list"] is { } list ? Compile(list, roots) : null, When: e["when"] is { } holds ? Compile(holds, roots) : null)).ToList())).ToList();
        var digest = ColumnOrder(set, "digest").Select(d => (Key: d, Columns: EntityJson.Names(set["digest"]![d]))).ToList();
        var when = set["when"] is { } w ? Compile(w, roots) : null;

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
            if (codes.Count > 0)
            {
                foreach (var (column, entries) in codes)
                {
                    var context = Context(at);   // of its own: a column of codes may read the codes written before it
                    row[column] = Listed(row.GetValueOrDefault(column)).Concat(entries.Where(e => e.When?.EvaluateCondition(context) != false).SelectMany(e => e.Of is { } of ? Listed(Value(of.Evaluate(context))) : [e.Code!])).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
                }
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
        => rows.SelectMany(r => (r.GetValueOrDefault(field) is System.Collections.IEnumerable list and not string ? list.Cast<object?>() : (r.GetValueOrDefault(field) as string ?? "").Split(by, StringSplitOptions.RemoveEmptyEntries).Select(p => (object?)p.Trim()))
            .Where(p => p is not (null or "")).Select(p => new Dictionary<string, object?>(r, StringComparer.Ordinal) { [into] = p })).ToList();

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

    public static string Digest(IEnumerable<object?> values) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', values.Select(TextOf))))).ToLowerInvariant();

    private static IEnumerable<string> Listed(object? value) => value switch { null => [], string s => s.Length == 0 ? [] : [s], System.Collections.IEnumerable list => list.Cast<object?>().Select(TextOf).Where(t => t.Length > 0), _ => [TextOf(value)] };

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
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"hasPermission\('([^']+)'\)")) asked.Add(m.Groups[1].Value);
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
