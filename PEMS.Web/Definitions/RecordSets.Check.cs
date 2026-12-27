using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

/// <summary>The check of the definition of row sets, and the order they are worked out in.</summary>
public sealed partial class RecordSets
{
    public static bool IsColumn(string? name) => name is { Length: > 0 and <= 64 } && char.IsAsciiLetter(name[0])
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    /// <summary>Checks a <c>sets</c> object; the names of the sets it declares.</summary>
    public static IReadOnlyList<string> Check(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject { Count: > 0 and <= MaxSets } sets)
            { errors.Required(at, $"sets is an object of 1 to {MaxSets} named row sets."); return []; }
        var names = sets.Select(s => s.Key).ToList();
        foreach (var (name, value) in sets)
        {
            var s = $"{at}/{name}";
            if (!IsColumn(name)) errors.InvalidName(s, "A row set is named by letters, digits and dashes.");
            if (value is not JsonObject set) { errors.WrongType(s, "A row set is an object."); continue; }
            errors.ExpectOnly(set, CatalogInputs.Of("sets.set"), s, "a property of a row set");
            var others = names.Where(n => n != name).ToList();
            CheckSource(set, s, others, errors);
            CheckSteps(set, s, others, errors);
            var asked = Named(Expressions(set), "sets", out var whole);
            if (whole || asked.Any(n => !others.Contains(n)))
                errors.Add(new(s, "unknown-name", "Def_Err_Unknown", "An expression reads the other row sets by name: sets.<name>.size or sets.<name>.first."));
        }
        InOrder(names, n => SetsOf(sets[n]), out var circle);
        if (circle.Count > 0) errors.WrongType(at, $"These row sets read each other in a circle: {string.Join(", ", circle)}.");
        return names;
    }

    // ---- the order: what reads what (the store sorts the keys of an object, so their order says nothing)

    /// <summary>The names, each after the ones it reads (then by name, so the order in the JSON never counts). <paramref name="circle"/>: the names left over
    /// because they wait for each other.</summary>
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
        return circle.Count == 0 ? ordered
            : throw new InvalidOperationException($"These names of a row set read each other in a circle: {string.Join(", ", circle)}.");
    }

    /// <summary>The names the expressions read directly under a root; a text that is no expression reads nothing (the check of the expression says
    /// so).</summary>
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
        if (Str((set["by"] as JsonObject)?["set"]) is { } by) read.Add(by);
        foreach (var (_, join) in set["join"] as JsonObject ?? []) if (Str((join as JsonObject)?["set"]) is { } joined) read.Add(joined);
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
    private static IEnumerable<string> WorkedTexts(JsonNode? where)
        => Texts(where).Where(t => t.StartsWith(Worked, StringComparison.Ordinal)).Select(t => t[Worked.Length..]);

    private static IEnumerable<string> TextsOf(JsonNode? node) => Str(node) is { } text ? [text] : [];

    private static IEnumerable<string> OnTexts(JsonNode? join) => (OnOf((join as JsonObject)?["on"]) ?? []).SelectMany(o => TextsOf(o.Value));

    private static IEnumerable<string> CodeTexts(JsonNode? list)
        => (list as JsonArray ?? []).OfType<JsonObject>().SelectMany(e => TextsOf(e["list"]).Concat(TextsOf(e["when"])));

    /// <summary>The joins of a set, each after the aliases its <c>on</c> reads.</summary>
    private static List<string> JoinOrder(JsonObject joins, out IReadOnlyList<string> circle)
        => InOrder(joins.Select(j => j.Key),
            alias => OnTexts(joins[alias]).SelectMany(e => ExpressionCompiler.TryCompile(e, out var compiled, out _) ? compiled!.Roots : []), out circle);

    /// <summary>What the columns of a step read of the row: the texts of their expressions, or the column names themselves (digest).</summary>
    private static IEnumerable<string> ColumnsOf(string step, JsonNode? value)
        => step == "digest" ? EntityJson.Names(value) : Named(step == "codes" ? CodeTexts(value) : TextsOf(value), "row", out _);

    /// <summary>The columns of a step (add, codes, digest), each after the columns of the same step it reads.</summary>
    private static List<string> ColumnOrder(JsonObject set, string step) => set[step] is JsonObject columns
        ? InOrder(columns.Select(c => c.Key), c => ColumnsOf(step, columns[c])) : [];

    private static void CheckColumnOrder(JsonObject set, string s, List<DefinitionFieldError> errors)
    {
        foreach (var step in new[] { "add", "codes", "digest" })
        {
            if (set[step] is not JsonObject columns) continue;
            InOrder(columns.Select(c => c.Key), c => ColumnsOf(step, columns[c]), out var circle);
            if (circle.Count > 0) errors.WrongType($"{s}/{step}", $"These columns read each other in a circle: {string.Join(", ", circle)}.");
            if (step == "digest") continue;
            Named(columns.SelectMany(c => step == "codes" ? CodeTexts(c.Value) : TextsOf(c.Value)), "row", out var whole);
            if (whole) errors.WrongType($"{s}/{step}", "An expression names the column it reads: row.<name> or row['<name>'].");
        }
    }

    private static void CheckSource(JsonObject set, string s, IReadOnlyList<string> known, List<DefinitionFieldError> errors)
    {
        var sources = new[] { "model", "entity", "from", "rows" }.Count(set.ContainsKey);
        if (sources != 1) { errors.Required(s + "/model", "A row set reads one source: model, entity, from or rows."); return; }
        if (set["from"] is not null || set["rows"] is not null)
        {
            var from = From(set);
            if (set["rows"] is { } rows)
            {
                if (!IsRows(rows)) errors.WrongType(s + "/rows", $"rows is a list of 1 to {MaxRows} fixed rows: a column to a value.");
            }
            else if (from.Count == 0 || from.Any(f => !known.Contains(f)))
                errors.Add(new(s + "/from", "unknown-name", "Def_Err_Unknown", "from names one or more other row sets."));
            foreach (var key in new[] { "fields", "where", "by" })
                if (set.ContainsKey(key)) errors.Unknown($"{s}/{key}", $"{key} belongs to a set that reads a model or an entity.");
            return;
        }
        var model = set["model"] is not null;
        bool IsField(JsonNode? name) => model ? RecordSql.IsName(Str(name)) : RecordSql.IsProperty(Str(name));
        bool IsBy(JsonNode? node)
        {
            if (CatalogInputs.Of("sets.by").Fit(node) is not { } by || !IsField(by["field"])) return false;
            var inWhere = (set["where"] as JsonObject)?.ContainsKey(Str(by["field"])!) == true;
            if (by["text"] is { } text && (!IsYesNo(text) || inWhere)) return false;
            return known.Contains(Str(by["set"]) ?? "") && IsColumn(Str(by["column"]));
        }
        if (model && !RecordSql.IsTypeKey(Str(set["model"]))) errors.InvalidName(s + "/model", "model is a model (module.slug).");
        if (!model && !RecordSql.IsProperty(Str(set["entity"])))
            errors.InvalidName(s + "/entity", "entity is the name of an entity that has no model.");
        if (set["fields"] is not JsonObject { Count: > 0 } fields || fields.Any(f => !IsColumn(f.Key) || !IsField(f.Value)))
            errors.Required(s + "/fields", "fields is an object: a column of the set to a field of the model (or a property of the entity).");
        if (set["where"] is { } where && !(model ? RecordFilter.IsWhere(where) : IsEntityWhere(where)))
            errors.WrongType(s + "/where", model ? RecordFilter.WhereShape
                : "The where of an entity set is an object: a property to a value, null or operators (eq, ne, gt, gte, lt, lte, in, notIn, null).");
        foreach (var expression in WorkedTexts(set["where"])) CheckExpression(expression, s + "/where", WhereRoots, errors);
        if (set["by"] is { } by && !IsBy(by))
            errors.WrongType(s + "/by", "by is { field, set, column, text }: only the rows whose field holds a value of that column of another set; with text: "
                + "true the values are texts, and the where has no entry of that field.");
    }

    private static void CheckSteps(JsonObject set, string s, IReadOnlyList<string> known, List<DefinitionFieldError> errors)
    {
        if (set["split"] is { } split && (CatalogInputs.Of("sets.split").Fit(split) is not { } sp || !IsColumn(Str(sp["field"])) || !IsColumn(Str(sp["as"]))))
            errors.WrongType(s + "/split", "split is { field, by, as }: one row per part of the text (by) or of the list.");
        var roots = CheckJoins(set["join"], s + "/join", known, errors);
        CheckColumnOrder(set, s, errors);
        CheckColumns(set["add"], s + "/add", roots, errors);
        if (set["codes"] is { } codes) CheckCodes(codes, s + "/codes", roots, errors);
        if (set["digest"] is { } digest
            && (digest is not JsonObject d || d.Any(p => !IsColumn(p.Key) || EntityJson.Names(p.Value) is not { Count: > 0 } n || !n.All(IsColumn))))
            errors.WrongType(s + "/digest", "digest is an object: a column to the list of the columns it is made of.");
        if (set["when"] is { } when) CheckExpression(when, s + "/when", roots, errors);
        if (set["group"] is { } group) CheckGroup(group, s + "/group", roots, errors);
        if (set["sort"] is { } sort && (sort is not JsonArray || !EntityJson.Names(sort).All(n => IsColumn(n.TrimStart('-')))))
            errors.WrongType(s + "/sort", "sort is a list of columns (-column for the largest first).");
        if (set["limit"] is { } limit && WholeNumber(limit) is not > 0)
            errors.WrongType(s + "/limit", "limit is a whole number above 0.");
        if (set["number"] is { } number && !IsColumn(Str(number)))
            errors.InvalidName(s + "/number", "number is the column that takes the running number of the row.");
    }

    /// <summary>
    /// Checks the joins of a set. The answer is the roots the expressions of its later steps may read: the base ones and the name of each join.
    /// </summary>
    private static List<string> CheckJoins(JsonNode? node, string at, IReadOnlyList<string> known, List<DefinitionFieldError> errors)
    {
        var roots = BaseRoots.ToList();
        if (node is null) return roots;
        if (node is not JsonObject joins) { errors.WrongType(at, "join is an object: a name to { set, on }."); return roots; }
        var ordered = JoinOrder(joins, out var circle);
        if (circle.Count > 0) errors.WrongType(at, $"These joins read each other in a circle: {string.Join(", ", circle)}.");
        foreach (var alias in ordered.Concat(circle))
        {
            var j = $"{at}/{alias}";
            if (!RecordSql.IsProperty(alias) || roots.Contains(alias))
                errors.InvalidName(j, "A join is named by letters and digits, not as another root.");
            CheckJoin(joins[alias], j, known, roots, errors);
            roots.Add(alias);
        }
        return roots;
    }

    private static void CheckJoin(JsonNode? node, string at, IReadOnlyList<string> known, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        if (CatalogInputs.Of("sets.join").Fit(node) is not { } join || !known.Contains(Str(join["set"]) ?? "") || OnOf(join["on"]) is not { } on)
        {
            errors.WrongType(at, "A join is { set, on }: another row set, and its columns to expressions over this row.");
            return;
        }
        foreach (var (column, expression) in on)
        {
            if (!IsColumn(column)) errors.InvalidName($"{at}/on/{column}", "A column of the joined set.");
            CheckExpression(expression, $"{at}/on/{column}", roots, errors);
        }
    }

    private static void CheckCodes(JsonNode node, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject codes) { errors.WrongType(at, "codes is an object: a column to a list of { code, when }."); return; }
        foreach (var (column, list) in codes)
        {
            if (!IsColumn(column) || list is not JsonArray { Count: > 0 } entries)
            {
                errors.WrongType($"{at}/{column}", "A codes column is a list of { code, when }.");
                continue;
            }
            for (var i = 0; i < entries.Count; i++) CheckCode(entries[i], $"{at}/{column}/{i}", roots, errors);
        }
    }

    private static void CheckCode(JsonNode? node, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        if (CatalogInputs.Of("sets.code").Fit(node) is not { } entry || Str(entry["code"]) is not { Length: > 0 } == (entry["list"] is null))
        {
            errors.WrongType(at, "A code is { code, when } or { list, when }: one code, or the codes of a list.");
            return;
        }
        if (entry["list"] is { } listed) CheckExpression(listed, at + "/list", roots, errors);
        if (entry["when"] is not null || entry["list"] is null) CheckExpression(entry["when"], at + "/when", roots, errors);
    }

    private static void CheckGroup(JsonNode node, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        var group = CatalogInputs.Of("sets.group").Fit(node);
        if (group?["by"] is not JsonArray by || !EntityJson.Names(by).All(IsColumn) || group["measures"] is not JsonObject measures)
        {
            errors.WrongType(at, "group is { by, measures }: a list of columns, and the measures of each group.");
            return;
        }
        foreach (var (column, definition) in measures)
        {
            var m = $"{at}/measures/{column}";
            if (!IsColumn(column) || CatalogInputs.Of("sets.measure").Fit(definition) is not { } measure || !Functions.Contains(Str(measure["fn"])))
            {
                errors.WrongType(m, "A measure is { fn, expr, when, separator }; fn is one of " + string.Join(", ", Functions) + ".");
                continue;
            }
            if (Str(measure["fn"]) != "count") CheckExpression(measure["expr"], m + "/expr", roots, errors);
            if (measure["when"] is { } only) CheckExpression(only, m + "/when", roots, errors);
        }
    }

    /// <summary>Checks an object of columns, each to an expression over <paramref name="roots"/>.</summary>
    public static void CheckColumns(JsonNode? node, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject columns) { errors.WrongType(at, "An object: a column to an expression."); return; }
        foreach (var (column, expression) in columns)
        {
            if (!IsColumn(column)) errors.InvalidName($"{at}/{column}", "A column is named by letters, digits and dashes.");
            CheckExpression(expression, $"{at}/{column}", roots, errors);
        }
    }

    public static void CheckExpression(JsonNode? node, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        errors.ExpectExpression(node, roots, at, $"An expression is a text of at most {MaxExpression} characters over {string.Join(", ", roots)}.",
            MaxExpression);
    }

    private static bool IsEntityWhere(JsonNode node)
        => node is JsonObject where && where.All(w => RecordSql.IsProperty(w.Key) && WhereSql.IsValue(w.Value));

    /// <summary>The columns a join matches on; an expression alone is the column <c>id</c>.</summary>
    private static JsonObject? OnOf(JsonNode? on) => on is JsonObject columns ? columns : Str(on) is { } id ? new JsonObject { ["id"] = id } : null;

    private static bool IsRows(JsonNode node)
        => node is JsonArray { Count: > 0 and <= MaxRows } rows
            && rows.All(r => r is JsonObject row && row.All(c => IsColumn(c.Key) && c.Value is null or JsonValue));

    private static IReadOnlyList<string> From(JsonObject set) => Str(set["from"]) is { } one ? [one] : EntityJson.Names(set["from"]);
}
