using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, P5): the read-time columns of a record grid (data source <c>provider: record</c>), worked out for the rows of the page after they are read, in this order:
/// <c>"counts": [ { "name": "childCount", "recordType": "example.item", "parent": "parent", "where": { "is-active": true } },
/// { "name": "latestCategory", "recordType": "shop.review", "parent": "order", "measure": "latest", "field": "review-category", "order": "revision-no" } ]</c>: a total of the child rows of each
/// row (the words of a stored rollup, <see cref="RecordRollups"/>: measure count (default), sum, min, max or latest), one grouped read for the ids of the page, under the child's read right and row access
/// (a child the reader may not read gives 0 for a count and nothing for the others); a model on an adopted table has no column to keep a stored rollup in.
/// <c>"labels": [ { "name": "assigneeName", "template": "{assigneeFirst} {assigneeLast}" } ]</c>: a text composed from the row's own columns (fields, lookup columns, counts).
/// <c>"computed": [ { "name": "isOverdue", "expression": "row['due-date'] != null &amp;&amp; row['due-date'] &lt; today() &amp;&amp; row['is-active']" } ]</c>: an expression over <c>row</c> (every column so far)
/// , <c>user</c> (name, roles, employee, department, discipline, id) and <c>site</c> (name, mail); an expression that fails on a row leaves that cell empty. A column made here is not sorted or filtered by
/// (<c>sortable</c> is refused: a record read has no database form of an expression).
/// SCRUM-1250 (wave 2g): <c>"on"</c> totals the child rows whose <c>parent</c> field (a lookup, or a number field) holds the value of the row's field <c>on</c> (the id when it is "id"), so a count may follow a number
/// that names a record by its id with the kind of record in <c>where</c>.
/// SCRUM-1080: <c>"tree": "parent"</c> (the lookup of the rows' own type to itself) totals the child rows of the row and of every row below it that the reader may see (active ones), and <c>"distinct": true</c>
/// counts the different values of <c>field</c>: how many letters carry a tag or one of its sub-tags.
/// <c>"limit": 20</c> caps the rows the grid can reach (1 to 5000): the first rows under the fixed where and the default sort; the user's filters, sort and paging work within them.
/// A field the reader may not read is read empty before any of this, so a template or an expression sees nothing of it.
/// </summary>
public static class RecordReadColumns
{
    public const int MaxColumns = 30, MaxLimit = 5000;
    public static readonly IReadOnlySet<string> Measures = new HashSet<string>(StringComparer.Ordinal) { "count", "sum", "min", "max", "latest", "list", Running };
    /// <summary>SCRUM-1364: <c>site</c> is the installation, as in <c>values.compute</c> (<see cref="ValuesComputeStep.Site"/>): its name, and <c>site.mail</c>, whether e-mail is switched on.</summary>
    public static readonly string[] Roots = ["row", "user", "site"];
    /// <summary>SCRUM-1350 (ERP round 1): <c>"measure": "running"</c>, on a source of the same record type and with <c>on</c> = the field of <c>parent</c>: for each row, the sum of <c>field</c> over
    /// the rows before it (by id) that hold the same value there, under the where (what the earlier lines of a delivery already used of an ordered line).</summary>
    public const string Running = "running";
    /// <summary>SCRUM-1350 (ERP round 1): <c>"parent": "id"</c> with <c>on</c>: the row the field <c>on</c> points to itself, counted under the where (1 when it holds, else 0).</summary>
    private const string Itself = "id";
    private static string ParentColumn(RecordType child, string parent) => parent == Itself ? RecordSql.Sys(child, "id") : RecordSql.Column(child, parent);
    private static readonly CatalogInputs CountProperties = CatalogInputs.Of("count");

    /// <summary>The definition check of <c>counts</c>, <c>labels</c>, <c>computed</c> and <c>limit</c>; <paramref name="taken"/> are the column names the rows have already (fields, lookups, second names).</summary>
    public static void Check(JsonObject? parameters, IEnumerable<string> taken, List<DefinitionFieldError> errors)
    {
        if (parameters is null) return;
        var names = new HashSet<string>(taken, StringComparer.Ordinal) { "id" };
        bool New(JsonObject o, string at)
        {
            var name = EntityJson.Str(o["name"]);
            if (name is not null && RecordLookups.ColumnName.IsMatch(name) && names.Add(name)) return true;
            errors.WrongType(at + "/name", "name is a new column of the rows (letters and digits, a letter first), not a field, a lookup column or another added column.");
            return false;
        }
        IEnumerable<(JsonObject Item, string At)> List(string key)
        {
            if (parameters[key] is not { } node) yield break;
            if (node is not JsonArray list || list.Count is 0 or > MaxColumns || list.Any(x => x is not JsonObject))
            {
                errors.WrongType("/" + key, $"{key} is a list of 1 to {MaxColumns} objects.");
                yield break;
            }
            for (var i = 0; i < list.Count; i++) yield return ((JsonObject)list[i]!, $"/{key}/{i}");
        }

        var own = new HashSet<string>(names, StringComparer.Ordinal);
        foreach (var (c, at) in List("counts"))
        {
            New(c, at);
            CheckCount(c, at, own, errors);
        }
        foreach (var (c, at) in List(RecordSourceCounts.Property))   // SCRUM-1111 (ERP finish B3): how many rows of another source name the row
        {
            New(c, at);
            RecordSourceCounts.Check(c, at, own, errors);
        }
        foreach (var (n, at) in List(RecordNearest.Property))   // SCRUM-1086 (ERP finish B3): the record whose number is nearest to a text of the row
        {
            New(n, at);
            RecordNearest.Check(n, at, own, errors);
        }
        foreach (var (l, at) in List("labels"))
        {
            // the names before this one are what a template may read
            var readable = names.ToHashSet(StringComparer.Ordinal);
            New(l, at);
            var template = EntityJson.Str(l["template"]);
            if (!EntityLabel.IsTemplate(template) || !RecordLookups.IsLabel(template))
                errors.WrongType(at + "/template", "template is a text with {column} placeholders, such as \"{firstName} {lastName}\".");
            else if (RecordLookups.Names(template!).FirstOrDefault(n => !readable.Contains(n)) is { } unknown)
                errors.NotExposed(at + "/template", $"'{unknown}' of the template is not a column of the rows (a field, a lookup column or a count).");
        }
        foreach (var (c, at) in List("computed"))
        {
            New(c, at);
            CheckComputed(c, at, names, errors);
        }
        if (parameters["limit"] is { } limit && WholeNumber(limit) is not (>= 1 and <= MaxLimit))
            errors.WrongType("/limit", $"limit is a whole number from 1 to {MaxLimit}: the most rows the grid can reach.");
    }

    private static void CheckCount(JsonObject c, string at, HashSet<string> own, List<DefinitionFieldError> errors)
    {
        if (c["on"] is { } on && !(EntityJson.Str(on) is { } onName && own.Contains(onName)))   // SCRUM-1250 (wave 2c)
            errors.NotExposed(at + "/on", "on is one of the fields of the rows: the count totals the child rows whose parent lookup holds that field's value (not the row's id).");
        errors.ExpectKnown(c, CountProperties, at, "a property of a count");
        RecordAccess.CheckPermission(c[RecordAccess.Permission], at + "/permission", errors);   // SCRUM-1364
        if (!RecordSql.IsTypeKey(EntityJson.Str(c["recordType"]))) errors.Required(at + "/recordType", "A count names the child record type or model it totals (recordType).");
        var measure = c["measure"] is null ? "count" : EntityJson.Str(c["measure"]);
        var field = EntityJson.Str(c["field"]);
        var parent = EntityJson.Str(c["parent"]);
        var through = c["distinct"] is null && c["tree"] is null && RecordCountThrough.Fits(parent, measure);
        if (!RecordSql.IsName(parent) && !through)
            errors.Required(at + "/parent", "A count names the child's lookup field to this record (parent), or for count, sum, min and max without distinct and tree a lookup and the lookup of its record (order.customer).");
        if (measure is null || !Measures.Contains(measure))
            errors.WrongType(at + "/measure", $"measure is one of: {string.Join(", ", Measures)} (count when left out).");
        else if (measure == "count" && c["field"] is not null && !Distinct(c)) errors.WrongType(at + "/field", "A count has no field.");
        // SCRUM-1250 (ERP round 1): a list of composed texts names no field
        else if (measure == "list" && c["text"] is not null) RecordListTexts.Check(c, at, errors);
        // SCRUM-1350 (ERP round 1): a sum may total an expression over the child row instead of one field ("expr": "row.quantity * row['unit-price']", the words of record.measure)
        else if (measure == "sum" && c["expr"] is not null)
        {
            if (c["field"] is not null || RecordMeasureAction.SumNames(EntityJson.Str(c["expr"])) is null)
                errors.WrongType(at + "/expr", "expr is a number expression over row that the database can work out, on a sum without field.");
        }
        else if (c["expr"] is not null) errors.WrongType(at + "/expr", "Only a sum has expr.");
        else if (measure != "count" && !RecordSql.IsName(field)) errors.Required(at + "/field", $"A {measure} names the child's field (field).");
        if (measure == Running && EntityJson.Str(c["on"]) != parent)
            errors.Required(at + "/on", "A running total is over the rows of the source itself: on and parent name the same field, whose value groups the rows.");
        if (parent == Itself && c["on"] is null) errors.Required(at + "/on", "parent id is the row a field points to: on names that field.");
        if (c["distinct"] is { } distinct && (!IsYesNo(distinct) || measure != "count" || !RecordSql.IsName(field)))   // SCRUM-1080
            errors.WrongType(at + "/distinct", "distinct is true or false, on a count that names the child's field: the number of its different values.");
        if (c["tree"] is { } tree && (measure != "count" || c["on"] is not null || !RecordSql.IsName(EntityJson.Str(tree))))   // SCRUM-1080
            errors.WrongType(at + "/tree", "tree is the lookup of the rows to their own type, on a count without on: the child rows of the row and of every row below it.");
        if (c[RecordThreads.Key] is { } thread && (!IsYesNo(thread) || measure != "count" || CatalogInputs.Of("count.thread").Unknown(c).Any()))   // SCRUM-1082
            errors.WrongType(at + "/thread", "thread is true or false, on a count with only name, recordType (the type of the rows) and parent: the rows of the thread of the row the reader may see.");
        if (c["order"] is { } order && (measure is not ("latest" or "list") || !RecordSql.IsName(EntityJson.Str(order))))
            errors.WrongType(at + "/order", "order names the child field that picks the newest row of a latest, or sorts a list.");
        if (c["text"] is null ? c["separator"] is not null : measure != "list") errors.WrongType(at + "/text", "text and separator belong to a list.");
        errors.ExpectWhere(c["where"], at + "/where");
        errors.Expect(c["everyRow"], IsYesNo, at + "/everyRow", "everyRow is true or false: the total is of every child row, also of the rows the reader may not see (the reader still needs the child's read right).");
    }

    // a computed column: the answer of a row gate, a request parameter, a relation to the reader or an expression
    private static void CheckComputed(JsonObject c, string at, HashSet<string> names, List<DefinitionFieldError> errors)
    {
        var expressed = c["expression"] is not null;
        // SCRUM-1250 (wave 2, P19): { name, gate }: the answer of the model's named row gate for the row (one query for the page)
        if (c["gate"] is { } gate)
        {
            if (EntityJson.Str(gate) is not { Length: > 0 } || expressed)
                errors.WrongType(at + "/gate", "gate is the name of a row gate of the model; a gate column has no expression.");
        }
        else if (c["param"] is { } param)   // SCRUM-1082: { name, param }: the value the request gives for the parameter, for the columns after it
        {
            if (EntityJson.Str(param) is not { } paramName || !RecordLookups.Label.IsMatch(paramName) || expressed)
                errors.WrongType(at + "/param", "param is the name of a request parameter; a parameter column has no expression.");
        }
        else if (c["relation"] is { } relation)   // SCRUM-1082: { name, relation }: who the employee of a column is to the reader, on the organization chart
        {
            if (EntityJson.Str(relation) is not { Length: > 0 } employeeColumn || expressed || !names.Contains(employeeColumn))
                errors.WrongType(at + "/relation", "relation is a column of the rows that holds an employee; a relation column has no expression.");
        }
        else if (EntityJson.Str(c["expression"]) is not { Length: > 0 } expression)
            errors.Required(at + "/expression", "A computed column has an expression over row and user.");
        else if (!ExpressionCompiler.TryCompile(expression, out _, out var error, Roots))
            errors.Add(new(at + "/expression", "expression", "Def_Err_Type", error!.Message));
        static bool HasText(JsonNode? text) => text is JsonObject o && (EntityJson.Str(o["fa"]) ?? EntityJson.Str(o["en"])) is not null;
        if (c["texts"] is { } texts && (texts is not JsonObject map || map.Count is 0 or > 40 || map.Any(t => !HasText(t.Value))))
            errors.WrongType(at + "/texts", "texts maps a value of the column to its text: { \"value\": { \"fa\": \"...\", \"en\": \"...\" } } (1 to 40 values).");
        if (c["sortable"] is { } sortable && (!IsYesNo(sortable) || On(sortable)))
            errors.NotExposed(at + "/sortable", "A computed column of a record source is worked out after the read, so it is not sortable (sortable is false or left out).");
    }

    /// <summary>SCRUM-1250 (wave 2): <c>"everyRow": true</c> on a count: the total is of every child row under its where, not only of the rows the reader may see (how many open tasks a space
    /// has, for who administers the spaces and sees none of the tasks). The child's read right is still asked; the number is all that is shown.</summary>
    public static bool EveryRow(JsonObject count) => On(count["everyRow"]);

    /// <summary>SCRUM-1080: <c>"distinct": true</c> on a count: the different values of its field, not the rows.</summary>
    public static bool Distinct(JsonObject count) => On(count["distinct"]);

    /// <summary>
    /// SCRUM-1250 (wave 2): <c>"texts": { "Lead": { "fa": "...", "en": "..." } }</c> on a computed column: the text shown for a value of the expression, in the reader's language
    /// (a code as its name, a flag as a word). A value without an entry is shown as it is; a flag that is off and has no entry shows nothing.
    /// </summary>
    public static object? Text(JsonObject column, object? value, string? culture)
    {
        if (value is null || column["texts"] is not JsonObject texts) return value;
        var key = value switch { bool b => b ? "true" : "false", IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => value.ToString() ?? "" };
        if (texts[key] is not JsonObject text) return value is false ? null : value;   // a flag that is off and has no text shows nothing
        var fa = culture is not null && culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase);
        return EntityJson.Str(text[fa ? "fa" : "en"]) ?? EntityJson.Str(text[fa ? "en" : "fa"]) ?? value;
    }

    /// <summary>The names of the columns the three lists add, in order.</summary>
    public static IReadOnlyList<string> Added(JsonObject? parameters)
        => new[] { "counts", RecordSourceCounts.Property, RecordNearest.Property, "labels", "computed" }
            .SelectMany(k => (parameters?[k] as JsonArray ?? []).OfType<JsonObject>())
            .Select(o => EntityJson.Str(o["name"])).OfType<string>().ToList();

    /// <summary>The start check of the counts of a source over <paramref name="parent"/>: the child exists, its parent field points to this record type, and the named fields are its fields.</summary>
    public static IEnumerable<string> Problems(string what, JsonObject parameters, RecordType parent, IReadOnlyDictionary<string, RecordType> types)
    {
        foreach (var n in (parameters[RecordNearest.Property] as JsonArray ?? []).OfType<JsonObject>())
            foreach (var problem in RecordNearest.Problems($"{what}: the nearest column '{EntityJson.Str(n["name"])}'", n, types)) yield return problem;
        foreach (var c in (parameters["counts"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var at = $"{what}: the count '{EntityJson.Str(c["name"])}'";
            if (!types.TryGetValue(EntityJson.Str(c["recordType"]) ?? "", out var child))
            {
                yield return $"{at}: the record type '{EntityJson.Str(c["recordType"])}' does not exist.";
                continue;
            }
            // SCRUM-1250 (wave 2g): with "on" the child's parent field may also be a plain number field (a record of any kind named by number, with the kind in "where"); without it, a lookup to this type
            var named = EntityJson.Str(c["parent"]);
            var parentField = ParentField(child, named, types);
            var fits = c["on"] is null ? parentField is { Type: "lookup" } lookup && lookup.Target == parent.Key : parentField is { Type: "lookup" or "number" };
            if (named != Itself && !fits) yield return $"{at}: '{named}' is not a lookup of {child.Key} to {parent.Key}.";
            var measure = EntityJson.Str(c["measure"]) ?? "count";
            var summed = measure is "sum" or Running;
            if (EntityJson.Str(c["field"]) is { } field && (RecordFields.Of(child, field) is not { } totalled || summed && totalled.Type is not ("number" or "decimal")))
                yield return $"{at}: '{field}' is not a {(summed ? "number or decimal " : "")}field of {child.Key}.";
            if (measure == Running && child.Key != parent.Key)
                yield return $"{at}: a running total is over the rows of the source itself ({parent.Key}), not of {child.Key}.";
            if (c["expr"] is { } expr && RecordMeasureAction.SumSql(child, EntityJson.Str(expr)) is null)
                yield return $"{at}: the expression of expr names a field {child.Key} does not have.";
            if (RecordThreads.On(c) && child.Key != parent.Key)   // SCRUM-1082
                yield return $"{at}: a thread is counted over the type of the rows ({parent.Key}).";
            if (EntityJson.Str(c["tree"]) is { } tree && !(parent.Field(tree) is { Type: "lookup" } up && up.Target == parent.Key))   // SCRUM-1080
                yield return $"{at}: '{tree}' of tree is not a lookup of {parent.Key} to itself.";
            if (EntityJson.Str(c["order"]) is { } order && RecordFields.Of(child, order) is null)
                yield return $"{at}: '{order}' of order is not a field of {child.Key}.";
            foreach (var n in RecordWhere.FieldNames(c["where"] as JsonObject).Where(n => RecordFields.Of(child, n) is null))
                yield return $"{at}: '{n}' of where is not a field of {child.Key}.";
            if (EntityJson.Str(c["text"]) is { } text && RecordListTexts.Unknown(child, text, types) is { } part)
                yield return $"{at}: '{part}' of text is not a field of {child.Key}, nor a property of the row one of its lookups points to.";
        }
    }

    /// <summary>The field of the child that names the record of a count; SCRUM-1086 (ERP finish B3): or, for "order.customer", that field of the record its lookup points to.</summary>
    private static RecordField? ParentField(RecordType child, string? named, IReadOnlyDictionary<string, RecordType> types)
    {
        if (RecordCountThrough.Of(named) is not { } path) return child.Field(named);
        return child.Field(path.Lookup) is { Type: "lookup", Target: { } middle } && types.TryGetValue(middle, out var between) ? between.Field(path.Field) : null;
    }

    /// <summary>
    /// The one read of a count for the parents <paramref name="ids"/>: a row per parent that has child rows (<c>k</c> the parent id, <c>v</c> the value), under the fixed where and the row access of the
    /// child. The values go into <paramref name="parameters"/>. SCRUM-1086: without <paramref name="ids"/> it reads every parent, for a filter or a sort by the count (<see cref="RecordShownColumns"/>);
    /// a count over a tree always names them.
    /// </summary>
    public static string CountSql(RecordType child, JsonObject count, IReadOnlyCollection<int>? ids, IReadOnlyCollection<string> roles, string? userName, List<object?> parameters,
        IReadOnlyDictionary<string, RecordType>? targets = null, RecordType? between = null, RecordType? own = null, IReadOnlyDictionary<string, RecordType>? models = null)
    {
        var tree = own is null ? null : EntityJson.Str(count["tree"]);
        // SCRUM-1080: the rows below each row, first so its parameters come first
        var nodes = tree is null ? null : TreeSql(own!, tree, ids ?? [], roles, userName, parameters);
        var filter = new RecordFilter(child, parameters) { Targets = targets };
        // SCRUM-1250 (wave 2): a total of every child row shows a number, never a row
        if (!EveryRow(count)) RecordRowAccess.Apply(filter, child, roles, userName);
        filter.Fixed(count["where"] as JsonObject, userName);
        var measure = EntityJson.Str(count["measure"]) ?? "count";
        if (between is not null)   // SCRUM-1086 (ERP finish B3): the child rows name the record through another one
            return RecordCountThrough.Sql(child, between, EntityJson.Str(count["parent"])!, measure, EntityJson.Str(count["field"]), filter.Sql, ids, filter.Param);
        var parent = ParentColumn(child, EntityJson.Str(count["parent"])!);
        if (nodes is null) filter.Add(ids is null ? $"{parent} IS NOT NULL" : $"{parent} IN ({string.Join(", ", ids.Select(id => filter.Param(id)))})");
        // SCRUM-1350: or the sum's expression
        var column = EntityJson.Str(count["field"]) is { } field ? RecordSql.Column(child, field) : RecordMeasureAction.SumSql(child, EntityJson.Str(count["expr"]));
        var id = RecordSql.Sys(child, "id");
        var from = RecordSql.Quoted(child.Key) + filter.Sql;
        if (measure == Running)   // a row per row of the source: k is its own id
            return $"SELECT {id} AS [k], COALESCE(SUM({column}) OVER (PARTITION BY {parent} ORDER BY {id} ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS [v] FROM {from};";
        if (nodes is not null)   // SCRUM-1080
        {
            var counted = (Distinct(count) ? "DISTINCT " : "") + "x.[v]";
            return $"{nodes} SELECT t.[root] AS [k], COUNT({counted}) AS [v] FROM [t] t "
                + $"INNER JOIN (SELECT {parent} AS [k], {column ?? id} AS [v] FROM {from}) x ON x.[k] = t.[node] GROUP BY t.[root];";
        }
        if (measure == "latest")   // the field of the newest child row by order, then by id (as the stored rollup)
        {
            var order = EntityJson.Str(count["order"]) is { } by ? RecordSql.Column(child, by) + " DESC, " : "";
            var newest = $"ROW_NUMBER() OVER (PARTITION BY {parent} ORDER BY {order}{id} DESC)";
            return $"SELECT x.[k], x.[v] FROM (SELECT {parent} AS [k], {column} AS [v], {newest} AS [n] FROM {from}) x WHERE x.[n] = 1;";
        }
        // SCRUM-1250 (ERP round 1): one composed text per child row, in the order of the child rows
        if (measure == "list" && EntityJson.Str(count["text"]) is { } text)
        {
            // the texts are worked out in an inner select: an aggregate cannot be over an expression that holds a sub-select (a property of a looked-up row)
            var by = EntityJson.Str(count["order"]) is { } listOrder ? RecordSql.Column(child, listOrder) : "NULL";
            var separator = filter.Param(EntityJson.Str(count["separator"]) ?? ", ");
            var composed = RecordListTexts.Sql(child, text, filter.Param, models);
            return $"SELECT x.[k], STRING_AGG(CONVERT(nvarchar(max), x.[v]), {separator}) WITHIN GROUP (ORDER BY x.[o], x.[i]) AS [v] "
                + $"FROM (SELECT {parent} AS [k], {composed} AS [v], {by} AS [o], {id} AS [i] FROM {from}) x GROUP BY x.[k];";
        }
        // SCRUM-1250 (wave 2c): the values of the field of the child rows of each parent as one comma list (the ids a card may be dropped on)
        if (measure == "list")
            return $"SELECT {parent} AS [k], STRING_AGG(CONVERT(nvarchar(60), {column}), ',') WITHIN GROUP (ORDER BY {column}) AS [v] FROM {from} GROUP BY {parent};";
        var aggregate = measure switch
        {
            "count" => Distinct(count) ? $"COUNT(DISTINCT {column})" : "COUNT(*)",
            "sum" => $"COALESCE(SUM({column}), 0)",
            "min" => $"MIN({column})",
            _ => $"MAX({column})",
        };
        return $"SELECT {parent} AS [k], {aggregate} AS [v] FROM {from} GROUP BY {parent};";
    }

    /// <summary>
    /// SCRUM-1080: the two named queries of a tree count: <c>n</c>, the active rows of <paramref name="own"/> the reader may see with their parent, and <c>t</c>, each of <paramref name="ids"/>
    /// (<c>root</c>) with itself and every row below it (<c>node</c>), at most <see cref="RecordTrees.MaxDepth"/> levels down.
    /// </summary>
    private static string TreeSql(RecordType own, string tree, IReadOnlyCollection<int> ids, IReadOnlyCollection<string> roles, string? userName, List<object?> parameters)
    {
        var filter = new RecordFilter(own, parameters);
        RecordRowAccess.Apply(filter, own, roles, userName);
        filter.Add(RecordSql.Sys(own, "isActive") + " = 1");
        return $"WITH [n] AS (SELECT {RecordSql.Sys(own, "id")} AS [id], {RecordSql.Column(own, tree)} AS [parent] FROM {RecordSql.Quoted(own.Key)}{filter.Sql}), "
            + $"[t] AS (SELECT [id] AS [root], [id] AS [node], 0 AS [level] FROM [n] WHERE [id] IN ({string.Join(", ", ids.Select(id => filter.Param(id)))}) "
            + $"UNION ALL SELECT t.[root], n.[id], t.[level] + 1 FROM [t] t INNER JOIN [n] n ON n.[parent] = t.[node] WHERE t.[level] < {RecordTrees.MaxDepth.ToString(CultureInfo.InvariantCulture)})";
    }

    /// <summary>Writes a count into the rows: the value read for the row's id, else 0 for a count or a sum and nothing for the others; <paramref name="values"/> null (the reader may not read the child) gives 0 for a count and nothing else.</summary>
    public static void FillCount(IReadOnlyList<Dictionary<string, object?>> rows, string name, string measure, IReadOnlyDictionary<int, object?>? values, string? on = null)
    {
        var zero = measure == "count" || measure is "sum" or Running && values is not null;
        foreach (var row in rows)
        {
            row[name] = zero ? 0 : null;
            if (values is not null && RecordLookups.Id(row.GetValueOrDefault(on ?? "id")) is { } id && values.TryGetValue(id, out var value)) row[name] = value;
        }
    }

    /// <summary>Writes the composed text columns into the rows (an empty text reads as nothing).</summary>
    public static void FillLabels(IReadOnlyList<Dictionary<string, object?>> rows, JsonArray? labels)
    {
        foreach (var l in (labels ?? []).OfType<JsonObject>())
            if (EntityJson.Str(l["name"]) is { } name && EntityJson.Str(l["template"]) is { } template)
                foreach (var row in rows) row[name] = RecordLookups.Compose(template, n => row.GetValueOrDefault(n));
    }

    /// <summary>
    /// Writes the computed columns into the rows, in order (a later one may read an earlier one). <paramref name="user"/> is the <c>user</c> root, <paramref name="permissions"/> the permissions
    /// the caller resolved for the names the expressions ask. An expression that does not compile or fails on a row leaves the cell empty.
    /// </summary>
    public static void FillComputed(IReadOnlyList<Dictionary<string, object?>> rows, JsonArray? computed, IReadOnlyDictionary<string, object?> user, IReadOnlyCollection<string> permissions, DateTime now, string? culture = null,
        IReadOnlyDictionary<string, object?>? site = null)
    {
        site ??= ValuesComputeStep.Site(null);   // SCRUM-1364
        foreach (var c in (computed ?? []).OfType<JsonObject>())
        {
            if (EntityJson.Str(c["name"]) is not { } name) continue;
            var compiled = ExpressionCompiler.TryCompile(EntityJson.Str(c["expression"]) ?? "", out var e, out _, Roots) ? e : null;
            foreach (var row in rows)
            {
                var roots = new Dictionary<string, object?> { ["row"] = new Dictionary<string, object?>(row, StringComparer.Ordinal), ["user"] = user, ["site"] = site };
                row[name] = Text(c, Cell(compiled, new ExpressionContext(roots, now) { Permissions = permissions }), culture);
            }
        }
    }

    /// <summary>What an expression gives for a cell: a flag, a text or a number (whole when it is one); nothing without an expression, for any other value and for one that fails.</summary>
    private static object? Cell(CompiledExpression? expression, ExpressionContext context)
    {
        try
        {
            return expression?.Evaluate(context) switch
            {
                double n when double.IsFinite(n) => n == Math.Floor(n) && Math.Abs(n) < 1e15 ? (object)(long)n : Math.Round((decimal)n, 6),
                bool b => b,
                string t => t,
                _ => null,
            };
        }
        catch (Exception e) when (e is ExpressionException or OverflowException) { return null; }
    }

    /// <summary>The cap of a source (<c>limit</c>), or null.</summary>
    public static int? Limit(string? limit) => RecordLookups.Id(limit) is { } cap && cap is >= 1 and <= MaxLimit ? cap : null;

    /// <summary>
    /// The FROM of a capped read: the first <paramref name="cap"/> rows under the fixed conditions (<paramref name="fixedSql"/>: row access and the fixed where) in the default order, as a
    /// table of the same name parts, so the user's filters, search, sort and paging (<paramref name="userSql"/>) work within them.
    /// </summary>
    public static string CappedFrom(RecordType type, int cap, string fixedSql, string defaultOrder, string userSql)
        => $" FROM (SELECT TOP ({cap.ToString(CultureInfo.InvariantCulture)}) * FROM {RecordSql.Quoted(type.Key)}{fixedSql} ORDER BY {defaultOrder}) AS [capped]{userSql}";

    /// <summary>Adds the counts, labels and computed columns of the request to the rows of the page.</summary>
    internal static async Task ApplyAsync(IServiceProvider services, PEMSDbContext db, IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyDictionary<string, string?> parameters,
        IReadOnlyCollection<string> roles, string? userName, Func<string, string?> parameter, CancellationToken ct)
    {
        JsonArray? List(string key) => parameters.Json(key) as JsonArray;
        var counts = List("counts");
        var labels = List("labels");
        var computed = List("computed");
        var sourced = List(RecordSourceCounts.Property);
        var nearest = List(RecordNearest.Property);
        if (rows.Count == 0 || counts is null && sourced is null && nearest is null && labels is null && computed is null) return;

        List<int> Ids(string column) => rows.Select(r => RecordLookups.Id(r.GetValueOrDefault(column))).OfType<int>().Distinct().ToList();
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        var ids = Ids("id");
        foreach (var c in (counts ?? []).OfType<JsonObject>())
        {
            var name = EntityJson.Str(c["name"])!;
            var measure = EntityJson.Str(c["measure"]) ?? "count";
            var on = EntityJson.Str(c["on"]);   // SCRUM-1250 (wave 2c): the parent lookup is matched to this field of the row instead of its id
            var keys = on is null ? ids : Ids(on);
            var child = await registry.GetAsync(EntityJson.Str(c["recordType"]), ct) ?? throw new GridQueryException($"The count '{name}' is not set up.");
            // SCRUM-1080: a tree count reads the rows' own type too, under the reader's access to it
            var own = c["tree"] is not null && await registry.GetAsync(parameters.GetValueOrDefault("recordType"), ct) is { } rowType
                ? await RecordRowAccess.BindAsync(services, rowType, roles, ct) : null;
            Dictionary<int, object?>? values = null;
            // the child's own read right, row grant and field rights: a reader without them sees no total of it
            // SCRUM-1364: or the permission the count names
            var shown = RecordListTexts.Fields(EntityJson.Str(c["text"])).Append(EntityJson.Str(c["field"])).OfType<string>();
            if (await RecordFieldGrants.ReaderAsync(services, child, c, RecordFieldGrants.CountNames(c), roles, ct) is { } seen && shown.All(n => child.Field(n)?.CanRead(roles) != false))
                values = await TotalsAsync(services, db, seen, c, keys, own, roles, userName, parameter, ct);
            FillCount(rows, name, measure, values, measure == Running ? null : on);
        }
        await RecordSourceCounts.FillAsync(services, rows, sourced, roles, userName, ct);   // SCRUM-1111 (ERP finish B3)
        await RecordNearest.FillAsync(services, db, rows, nearest, roles, userName, ct);   // SCRUM-1086 (ERP finish B3)
        FillLabels(rows, labels);
        if (computed is null) return;
        computed = await FillGatesAsync(services, db, rows, computed, parameters.GetValueOrDefault("recordType"), ids, roles, userName, ct);
        // SCRUM-1082: a parameter column holds what the request gives, so an expression after it can compare a row with it (the row that is open in a thread)
        foreach (var c in Naming(computed, "param")) Fill(rows, c, _ => parameter(EntityJson.Str(c["param"])!));
        await FillRelationsAsync(services, db, rows, Naming(computed, "relation"), roles, userName, ct);
        computed = Without(computed, "param", "relation");
        var context = await RecordComputedSql.ContextAsync(services, db, computed.OfType<JsonObject>(), roles, userName, ct);
        FillComputed(rows, computed, (IReadOnlyDictionary<string, object?>)context.Roots["user"]!, context.Permissions!, context.Now, CultureInfo.CurrentUICulture.Name, (IReadOnlyDictionary<string, object?>)context.Roots["site"]!);
    }

    /// <summary>The columns that name a gate, a parameter or a relation.</summary>
    private static List<JsonObject> Naming(JsonArray columns, string key) => columns.OfType<JsonObject>().Where(c => EntityJson.Str(c[key]) is not null).ToList();

    private static JsonArray Without(JsonArray columns, params string[] keys)
        => new(columns.OfType<JsonObject>().Where(c => keys.All(k => c[k] is null)).Select(c => c.DeepClone()).ToArray());

    private static void Fill(IReadOnlyList<Dictionary<string, object?>> rows, JsonObject column, Func<Dictionary<string, object?>, object?> value)
    {
        var name = EntityJson.Str(column["name"])!;
        foreach (var row in rows) row[name] = value(row);
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, P19): a gate column asks the model's named gate for the page's rows in one query, the same question an action with that gate asks. The other columns are returned.
    /// </summary>
    private static async Task<JsonArray> FillGatesAsync(IServiceProvider services, PEMSDbContext db, IReadOnlyList<Dictionary<string, object?>> rows, JsonArray computed, string? recordType, List<int> ids,
        IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        var gates = Naming(computed, "gate");
        if (gates.Count == 0) return computed;
        var own = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(recordType, ct);
        foreach (var c in gates)
        {
            var allowed = own is null ? new HashSet<int>() : await RecordGates.AllowedAsync(services, db, own, EntityJson.Str(c["gate"])!, ids, roles, userName, ct);
            Fill(rows, c, row => Text(c, RecordLookups.Id(row.GetValueOrDefault("id")) is { } id && allowed.Contains(id), CultureInfo.CurrentUICulture.Name));
        }
        return Without(computed, "gate");
    }

    /// <summary>SCRUM-1082: a relation column says who the employee of another column is to the reader: "me", "manager" or "subordinate" (empty for anybody else).</summary>
    private static async Task FillRelationsAsync(IServiceProvider services, PEMSDbContext db, IReadOnlyList<Dictionary<string, object?>> rows, List<JsonObject> columns, IReadOnlyCollection<string> roles,
        string? userName, CancellationToken ct)
    {
        if (columns.Count == 0) return;
        var me = RecordLookups.Id((await UserAsync(db, userName, roles, ["user.employee"], ct))["employee"]);
        var resolver = services.GetService<PEMS.Application.Organization.IOrganizationSubordinateResolver>();
        var chart = me is { } own && resolver is not null ? await resolver.GetRelationsAsync(own, ct: ct) : null;
        foreach (var c in columns)
            Fill(rows, c, row => Relation(RecordLookups.Id(row.GetValueOrDefault(EntityJson.Str(c["relation"])!)), me, chart?.ManagerEmployeeIds, chart?.SubordinateIds));
    }

    /// <summary>The value of a count for every key: what the rows of <paramref name="child"/> total under its where; no value for a key without rows.</summary>
    private static async Task<Dictionary<int, object?>> TotalsAsync(IServiceProvider services, PEMSDbContext db, RecordType child, JsonObject c, List<int> keys, RecordType? own, IReadOnlyCollection<string> roles, string? userName,
        Func<string, string?> parameter, CancellationToken ct)
    {
        var between = await RecordCountThrough.BetweenAsync(child, EntityJson.Str(c["parent"]), async key => await services.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct));
        if (RecordThreads.On(c)) return new(await RecordThreads.CountAsync(db, child, EntityJson.Str(c["parent"])!, keys, roles, userName, ct));   // SCRUM-1082
        var values = new Dictionary<int, object?>();
        if (keys.Count == 0 || !EveryRow(c) && !RecordRowAccess.Reaches(child, roles)) return values;
        // the where of a count is bound as the where of the source (param:name from the request; a missing required one reads no row)
        var probe = new RecordFilter(child, []);
        var where = await RecordWhere.PrepareAsync(services, probe, child, c["where"] as JsonObject, parameter, ct);
        if (probe.Sql.Length > 0) return values;
        var bound = new JsonObject(c.Where(p => p.Key != "where").Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))) { ["where"] = where?.DeepClone() };
        var p = new List<object?>();
        var models = EntityJson.Str(c["text"]) is { } text ? await RecordListTexts.ReadableAsync(services, child, text, roles, ct) : null;   // SCRUM-1082
        foreach (var found in await RecordDb.RowsAsync(db, CountSql(child, bound, keys, roles, userName, p, probe.Targets, between, own, models), p, ["k", "v"], ct))
            if (RecordLookups.Id(found["k"]) is { } parent) values[parent] = RecordValues.Shown(found["v"]);
        return values;
    }

    /// <summary>SCRUM-1364: the <c>site</c> root of a computed column, from the settings and the mail sender of the server.</summary>
    internal static Dictionary<string, object?> SiteOf(IServiceProvider services) => ValuesComputeStep.Site(services.GetService<IConfiguration>(), services.GetService<IEmailSender>());

    /// <summary>SCRUM-1082: who <paramref name="employee"/> is to the reader <paramref name="me"/>. Pure.</summary>
    public static string? Relation(int? employee, int? me, IEnumerable<int>? managers, IReadOnlySet<int>? subordinates)
    {
        if (employee is not { } id || me is null) return null;
        if (id == me) return "me";
        if (managers?.Contains(id) == true) return "manager";
        return subordinates?.Contains(id) == true ? "subordinate" : null;
    }

    /// <summary>SCRUM-1080: the facts of the user's person: the account's full name, the employee's name (empty without an employee), position, department name, e-mail and phone.</summary>
    public static readonly string[] PersonFacts = ["fullName", "employeeName", "position", "departmentName", "email", "phone"];

    /// <summary>The <c>user</c> root of a computed column: name and roles, and the user's id, employee, department and discipline when an expression names one of them (one read).</summary>
    internal static async Task<Dictionary<string, object?>> UserAsync(PEMSDbContext db, string? userName, IReadOnlyCollection<string> roles, IReadOnlyList<string> expressions, CancellationToken ct)
    {
        string[] ids = ["id", "employee", "department", "discipline"];
        var user = new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = userName, ["roles"] = roles.ToList() };
        foreach (var name in ids) user[name] = null;
        // SCRUM-1080: who the user is, for a letter head or a form's sender
        if (userName is not null && expressions.Any(x => PersonFacts.Any(f => x.Contains("user." + f, StringComparison.Ordinal))))
        {
            var person = await RecordDb.RowsAsync(db, """
                SELECT TOP (1) COALESCE(NULLIF(u.[FullName], N''), u.[UserName]), NULLIF(LTRIM(RTRIM(CONCAT(e.[FirstName], N' ', e.[LastName]))), N''),
                    COALESCE(p.[Title], e.[Position]), d.[Name], COALESCE(e.[Email], u.[Email]), COALESCE(e.[Phone], u.[PhoneNumber])
                FROM [AspNetUsers] u LEFT JOIN [Employees] e ON e.[EmployeeId] = u.[EmployeeId]
                    LEFT JOIN [Positions] p ON p.[PositionId] = e.[PositionId] LEFT JOIN [Departments] d ON d.[DepartmentId] = e.[DepartmentId]
                WHERE u.[UserName] = @p0;
                """, [userName], PersonFacts, ct);
            if (person.Count == 1) foreach (var (k, v) in person[0]) user[k] = RecordValues.Shown(v);
        }
        string[] asking = ["user.id", "employee", "department", "discipline"];
        if (userName is null || !expressions.Any(x => asking.Any(a => x.Contains(a, StringComparison.Ordinal)))) return user;
        var found = await RecordDb.RowsAsync(db, """
            SELECT TOP (1) u.[Id], u.[EmployeeId], e.[DepartmentId], e.[DisciplineId]
            FROM [AspNetUsers] u LEFT JOIN [Employees] e ON e.[EmployeeId] = u.[EmployeeId] WHERE u.[UserName] = @p0;
            """, [userName], ids, ct);
        if (found.Count == 1) foreach (var (k, v) in found[0]) user[k] = RecordValues.Shown(v);
        return user;
    }
}
