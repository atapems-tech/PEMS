using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>The definition check of the counts and the computed columns of a source.</summary>
public static partial class RecordReadColumns
{
    /// <summary>The definition check of <c>counts</c>, <c>labels</c>, <c>computed</c> and <c>limit</c>; <paramref name="taken"/> are the column names the rows have already (fields, lookups, second names).</summary>
    public static void Check(JsonObject? parameters, IEnumerable<string> taken, List<DefinitionFieldError> errors)
    {
        if (parameters is null) return;
        var names = new HashSet<string>(taken, StringComparer.Ordinal) { "id" };
        bool New(JsonObject o, string at)
        {
            var name = Str(o["name"]);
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
            var template = Str(l["template"]);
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
        if (c["on"] is { } on && !(Str(on) is { } onName && own.Contains(onName)))   // SCRUM-1250 (wave 2c)
            errors.NotExposed(at + "/on", "on is one of the fields of the rows: the count totals the child rows whose parent lookup holds that field's value (not the row's id).");
        errors.ExpectOnly(c, CountProperties, at, "a property of a count");
        RecordAccess.CheckPermission(c[RecordAccess.Permission], at + "/permission", errors);   // SCRUM-1364
        if (!RecordSql.IsTypeKey(Str(c["recordType"]))) errors.Required(at + "/recordType", "A count names the child record type or model it totals (recordType).");
        var measure = c["measure"] is null ? "count" : Str(c["measure"]);
        var field = Str(c["field"]);
        var parent = Str(c["parent"]);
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
            if (c["field"] is not null || RecordMeasureAction.SumNames(Str(c["expr"])) is null)
                errors.WrongType(at + "/expr", "expr is a number expression over row that the database can work out, on a sum without field.");
        }
        else if (c["expr"] is not null) errors.WrongType(at + "/expr", "Only a sum has expr.");
        else if (measure != "count" && !RecordSql.IsName(field)) errors.Required(at + "/field", $"A {measure} names the child's field (field).");
        if (measure == Running && Str(c["on"]) != parent)
            errors.Required(at + "/on", "A running total is over the rows of the source itself: on and parent name the same field, whose value groups the rows.");
        if (parent == Itself && c["on"] is null) errors.Required(at + "/on", "parent id is the row a field points to: on names that field.");
        if (c["distinct"] is { } distinct && (!IsYesNo(distinct) || measure != "count" || !RecordSql.IsName(field)))   // SCRUM-1080
            errors.WrongType(at + "/distinct", "distinct is true or false, on a count that names the child's field: the number of its different values.");
        if (c["tree"] is { } tree && (measure != "count" || c["on"] is not null || !RecordSql.IsName(Str(tree))))   // SCRUM-1080
            errors.WrongType(at + "/tree", "tree is the lookup of the rows to their own type, on a count without on: the child rows of the row and of every row below it.");
        if (c[RecordThreads.Key] is { } thread && (!IsYesNo(thread) || measure != "count" || CatalogInputs.Of("count.thread").Unknown(c).Any()))   // SCRUM-1082
            errors.WrongType(at + "/thread", "thread is true or false, on a count with only name, recordType (the type of the rows) and parent: the rows of the thread of the row the reader may see.");
        if (c["order"] is { } order && (measure is not ("latest" or "list") || !RecordSql.IsName(Str(order))))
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
            if (Str(gate) is not { Length: > 0 } || expressed)
                errors.WrongType(at + "/gate", "gate is the name of a row gate of the model; a gate column has no expression.");
        }
        else if (c["param"] is { } param)   // SCRUM-1082: { name, param }: the value the request gives for the parameter, for the columns after it
        {
            if (Str(param) is not { } paramName || !RecordLookups.Label.IsMatch(paramName) || expressed)
                errors.WrongType(at + "/param", "param is the name of a request parameter; a parameter column has no expression.");
        }
        else if (c["relation"] is { } relation)   // SCRUM-1082: { name, relation }: who the employee of a column is to the reader, on the organization chart
        {
            if (Str(relation) is not { Length: > 0 } employeeColumn || expressed || !names.Contains(employeeColumn))
                errors.WrongType(at + "/relation", "relation is a column of the rows that holds an employee; a relation column has no expression.");
        }
        else if (Str(c["expression"]) is not { Length: > 0 } expression)
            errors.Required(at + "/expression", "A computed column has an expression over row and user.");
        else if (!ExpressionCompiler.TryCompile(expression, out _, out var error, Roots))
            errors.Add(new(at + "/expression", "expression", "Def_Err_Type", error!.Message));
        static bool HasText(JsonNode? text) => text is JsonObject o && (Str(o["fa"]) ?? Str(o["en"])) is not null;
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

    /// <summary>The names of the columns the three lists add, in order.</summary>
    public static IReadOnlyList<string> Added(JsonObject? parameters)
        => new[] { "counts", RecordSourceCounts.Property, RecordNearest.Property, "labels", "computed" }
            .SelectMany(k => (parameters?[k] as JsonArray ?? []).OfType<JsonObject>())
            .Select(o => Str(o["name"])).OfType<string>().ToList();

    /// <summary>The start check of the counts of a source over <paramref name="parent"/>: the child exists, its parent field points to this record type, and the named fields are its fields.</summary>
    public static IEnumerable<string> Problems(string what, JsonObject parameters, RecordType parent, IReadOnlyDictionary<string, RecordType> types)
    {
        foreach (var n in (parameters[RecordNearest.Property] as JsonArray ?? []).OfType<JsonObject>())
            foreach (var problem in RecordNearest.Problems($"{what}: the nearest column '{Str(n["name"])}'", n, types)) yield return problem;
        foreach (var c in (parameters["counts"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var at = $"{what}: the count '{Str(c["name"])}'";
            if (!types.TryGetValue(Str(c["recordType"]) ?? "", out var child))
            {
                yield return $"{at}: the record type '{Str(c["recordType"])}' does not exist.";
                continue;
            }
            // SCRUM-1250 (wave 2g): with "on" the child's parent field may also be a plain number field (a record of any kind named by number, with the kind in "where"); without it, a lookup to this type
            var named = Str(c["parent"]);
            var parentField = ParentField(child, named, types);
            var fits = c["on"] is null ? parentField is { Type: "lookup" } lookup && lookup.Target == parent.Key : parentField is { Type: "lookup" or "number" };
            if (named != Itself && !fits) yield return $"{at}: '{named}' is not a lookup of {child.Key} to {parent.Key}.";
            var measure = Str(c["measure"]) ?? "count";
            var summed = measure is "sum" or Running;
            if (Str(c["field"]) is { } field && (RecordFields.Of(child, field) is not { } totalled || summed && totalled.Type is not ("number" or "decimal")))
                yield return $"{at}: '{field}' is not a {(summed ? "number or decimal " : "")}field of {child.Key}.";
            if (measure == Running && child.Key != parent.Key)
                yield return $"{at}: a running total is over the rows of the source itself ({parent.Key}), not of {child.Key}.";
            if (c["expr"] is { } expr && RecordMeasureAction.SumSql(child, Str(expr)) is null)
                yield return $"{at}: the expression of expr names a field {child.Key} does not have.";
            if (RecordThreads.On(c) && child.Key != parent.Key)   // SCRUM-1082
                yield return $"{at}: a thread is counted over the type of the rows ({parent.Key}).";
            if (Str(c["tree"]) is { } tree && !(parent.Field(tree) is { Type: "lookup" } up && up.Target == parent.Key))   // SCRUM-1080
                yield return $"{at}: '{tree}' of tree is not a lookup of {parent.Key} to itself.";
            if (Str(c["order"]) is { } order && RecordFields.Of(child, order) is null)
                yield return $"{at}: '{order}' of order is not a field of {child.Key}.";
            foreach (var n in RecordWhere.FieldNames(c["where"] as JsonObject).Where(n => RecordFields.Of(child, n) is null))
                yield return $"{at}: '{n}' of where is not a field of {child.Key}.";
            if (Str(c["text"]) is { } text && RecordListTexts.Unknown(child, text, types) is { } part)
                yield return $"{at}: '{part}' of text is not a field of {child.Key}, nor of the row one of its lookups points to.";
        }
    }
}
