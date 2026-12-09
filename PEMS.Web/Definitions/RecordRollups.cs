using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-35 (field type catalog, ADR-0017): a rollup field keeps a total of the child records that point to the record through a lookup.
//   { "name": "itemCount", "type": "number",  "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "count", "where": { "isActive": true } }, "title": { ... } }
//   { "name": "total",     "type": "decimal", "rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "sum", "field": "amount" }, "title": { ... } }
//   { "name": "lastValue", "type": "decimal", "rollup": { "recordType": "kri-value", "parent": "kriId", "measure": "latest", "field": "value", "order": "period" }, "title": { ... } }
// measure is count, sum, min, max, avg or latest (field: a number or decimal field of the child; none for count). latest (SCRUM-1206) keeps the field of the newest child row: the
// highest "order" (any field of the child, e.g. a period or a date; ties and no order: the highest id), so a parent can compare its latest reading with its own limits. The value is a column of the parent like any field, so grids, filters, sorting,
// export, rules and computed fields read it as they read any number. The engine writes it, never a form: record.create, record.createFrom, record.update, record.delete and record.toggle of a
// child work out the totals of the parents the child pointed to before and after the write (the whole total again, so it heals itself); a new record starts at 0 for count and sum; a rollup
// field added to a record type that already has rows is worked out at start. The computed fields of a parent whose total changed are worked out again with it (SCRUM-1206). A total counts every child row the where admits, whatever the reader may see (row access applies to reading rows,
// not to a total). A rollup over a child's own rollup follows up to three levels.

/// <summary>The rollup of a field: <see cref="Measure"/> of <see cref="Field"/> over the rows of <see cref="RecordType"/> whose lookup <see cref="Parent"/> is this record.</summary>
public sealed record RecordRollup(string RecordType, string Parent, string Measure, string? Field, JsonObject? Where, string? Order = null);

public static class RecordRollups
{
    public static readonly IReadOnlySet<string> Measures = new HashSet<string>(StringComparer.Ordinal) { "count", "sum", "min", "max", "avg", "latest" };
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal) { "recordType", "parent", "measure", "field", "where", "order" };
    private const int MaxDepth = 3;

    public static RecordRollup? Parse(JsonNode? node)
        => node is JsonObject r && EntityJson.Str(r["recordType"]) is { } type && EntityJson.Str(r["parent"]) is { } parent && EntityJson.Str(r["measure"]) is { } measure
            ? new RecordRollup(type, parent, measure, EntityJson.Str(r["field"]), r["where"] is JsonObject w ? (JsonObject)w.DeepClone() : null, EntityJson.Str(r["order"]))
            : null;

    /// <summary>The definition check of a field's <c>rollup</c> (the child record type and its fields are checked at start, <see cref="Problems"/>).</summary>
    public static void Validate(JsonObject field, string type, string at, List<DefinitionFieldError> errors)
    {
        if (field["rollup"] is not { } node) return;
        at += "/rollup";
        if (node is not JsonObject r) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "rollup is { recordType, parent, measure, field, where, order }.")); return; }
        foreach (var p in r) if (!Properties.Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a rollup."));
        if (type is not ("number" or "decimal")) errors.Add(new(at, "wrong-type", "Def_Err_Type", "A rollup field is a number or decimal field."));
        if (EntityJson.Str(r["recordType"]) is not { } child || !RecordSql.TypeKey.IsMatch(child)) errors.Add(new($"{at}/recordType", "required", "Def_Err_Required", "A rollup names the child record type it totals (recordType)."));
        if (EntityJson.Str(r["parent"]) is not { } parent || !RecordSql.FieldName.IsMatch(parent)) errors.Add(new($"{at}/parent", "required", "Def_Err_Required", "A rollup names the child's lookup field to this record (parent)."));
        var measure = EntityJson.Str(r["measure"]);
        if (measure is null || !Measures.Contains(measure)) errors.Add(new($"{at}/measure", "required", "Def_Err_Required", $"measure is one of: {string.Join(", ", Measures)}."));
        if (measure == "count" && r["field"] is not null) errors.Add(new($"{at}/field", "wrong-type", "Def_Err_Type", "A count has no field."));
        if (measure is not null and not "count" && (EntityJson.Str(r["field"]) is not { } f || !RecordSql.FieldName.IsMatch(f))) errors.Add(new($"{at}/field", "required", "Def_Err_Required", $"A {measure} names the child's number or decimal field (field)."));
        if (r["order"] is { } order && (measure != "latest" || EntityJson.Str(order) is not { } o || !RecordSql.FieldName.IsMatch(o)))
            errors.Add(new($"{at}/order", "wrong-type", "Def_Err_Type", "order names the child field that picks the newest row, and only a latest has it."));
        if (r["where"] is { } w && w is not JsonObject) errors.Add(new($"{at}/where", "wrong-type", "Def_Err_Type", "where is an object: child field to value."));
        foreach (var other in new[] { "compute", "numbering", "default", "required", "unique" })
            if (field[other] is not null) errors.Add(new($"{at}", "overlap", "Def_Err_Overlap", $"A rollup field is worked out by the engine, so it has no {other}."));
    }

    /// <summary>The start check: the child record type exists, its parent field is a lookup to this record type, and the totalled field and the where names are its fields.</summary>
    public static IEnumerable<string> Problems(RecordType type, IReadOnlyDictionary<string, RecordType> types)
    {
        foreach (var f in type.Fields.Where(f => f.Rollup is not null))
        {
            var r = f.Rollup!;
            var at = $"record-type {type.Key}: the rollup field '{f.Name}'";
            if (!types.TryGetValue(r.RecordType, out var child)) { yield return $"{at}: the record type '{r.RecordType}' does not exist."; continue; }
            if (child.Field(r.Parent) is not { Type: "lookup" } lookup || lookup.Target != type.Key) yield return $"{at}: '{r.Parent}' is not a lookup of {child.Key} to {type.Key}.";
            if (r.Field is not null && child.Field(r.Field) is not { Type: "number" or "decimal" }) yield return $"{at}: '{r.Field}' is not a number or decimal field of {child.Key}.";
            if (r.Order is not null && RecordFields.Of(child, r.Order) is null) yield return $"{at}: '{r.Order}' of order is not a field of {child.Key}.";
            foreach (var n in (r.Where?.Select(w => w.Key) ?? []).Where(n => RecordFields.Of(child, n) is null))
                yield return $"{at}: '{n}' of where is not a field of {child.Key}.";
        }
    }

    /// <summary>The statement that works out <paramref name="field"/> of the parent rows <paramref name="ids"/> (all rows when null) from the child rows; the values go into <paramref name="parameters"/>.</summary>
    public static string RefreshSql(RecordType parent, RecordField field, RecordType child, List<object?> parameters, IReadOnlyCollection<int>? ids, string? userName)
    {
        var r = field.Rollup!;
        var filter = new RecordFilter(child, parameters);
        filter.Fixed(r.Where, userName);
        filter.Add($"c.{RecordSql.Column(child, r.Parent)} = p.[Id]");
        var column = r.Field is null ? null : "c." + RecordSql.Column(child, r.Field);
        var aggregate = r.Measure switch
        {
            "count" => "COUNT(*)",
            "sum" => $"COALESCE(SUM({column}), 0)",
            "avg" => $"AVG(CAST({column} AS decimal(38, 6)))",
            "min" => $"MIN({column})",
            _ => $"MAX({column})",
        };
        var where = ids is null ? "" : $" WHERE p.[Id] IN ({string.Join(", ", ids.Select(id => filter.Param(id)))})";
        if (r.Measure == "latest")   // SCRUM-1206: the field of the newest child row by order, then by id
        {
            var order = r.Order is null ? "" : $"c.{RecordSql.Column(child, r.Order)} DESC, ";
            return $"UPDATE p SET p.{RecordSql.Column(parent, field.Name)} = (SELECT TOP (1) {column} FROM {RecordSql.Quoted(child.Key)} c{filter.Sql} ORDER BY {order}c.[Id] DESC) FROM {RecordSql.Quoted(parent.Key)} p{where};";
        }
        return $"UPDATE p SET p.{RecordSql.Column(parent, field.Name)} = (SELECT {aggregate} FROM {RecordSql.Quoted(child.Key)} c{filter.Sql}) FROM {RecordSql.Quoted(parent.Key)} p{where};";
    }

    /// <summary>The ids a row's lookup <paramref name="name"/> points to, across the rows given (before and after a write).</summary>
    public static IReadOnlyCollection<int> Parents(IEnumerable<IReadOnlyDictionary<string, object?>> rows, string name)
        => rows.Select(r => r.GetValueOrDefault(name)).Where(v => v is not null and not DBNull)
            .Select(v => int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0)
            .Where(id => id > 0).Distinct().ToList();

    /// <summary>Works out again the rollup fields that total <paramref name="child"/>, for the parents the written <paramref name="rows"/> point to (pass the row before and after the write).</summary>
    internal static async Task RefreshAsync(IServiceProvider services, PEMSDbContext db, RecordType child, IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, string? userName, CancellationToken ct, int depth = 0)
    {
        if (depth >= MaxDepth || rows.Count == 0) return;
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        foreach (var parent in await registry.AllAsync(ct))
        {
            var fields = parent.Fields.Where(f => f.Rollup?.RecordType == child.Key).ToList();
            if (fields.Count == 0) continue;
            var touched = new HashSet<int>();
            foreach (var field in fields)
            {
                var ids = Parents(rows, field.Rollup!.Parent);
                if (ids.Count == 0) continue;
                var parameters = new List<object?>();
                await RecordDb.ExecuteAsync(db, RefreshSql(parent, field, child, parameters, ids, userName), parameters, ct);
                touched.UnionWith(ids);
            }
            // a total over the parent's own rollup (a grand total two levels up) follows
            if (touched.Count == 0) continue;
            var parentRows = new List<IReadOnlyDictionary<string, object?>>();
            foreach (var id in touched)
                if (await RecordFields.RowAsync(db, parent, id, ct) is { } row) { await ComputedAsync(services, db, parent, id, row, userName, ct); parentRows.Add(row); }
            await RefreshAsync(services, db, parent, parentRows, userName, ct, depth + 1);
        }
    }

    /// <summary>SCRUM-1206: the computed fields of a parent whose total changed follow the new total (a state from the latest reading, a flag from a count), as a save of the parent would
    /// work them out. A computed value that does not fit its field leaves the row as it was; the next save of the parent reports it.</summary>
    private static async Task ComputedAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, Dictionary<string, object?> row, string? userName, CancellationToken ct)
    {
        var computed = type.Fields.Where(f => f.Compute is not null).ToList();
        if (computed.Count == 0) return;
        var keys = computed.Select(f => f.ComputeSettings).OfType<string>().ToList();
        var settings = keys.Count == 0 ? null : await RecordRules.SettingsAsync(services, db, keys, ct);
        if (RecordComputed.Apply(type, row, userName, DateTime.Today, settings) is not null) return;
        var parameters = new List<object?> { id };
        var sets = new List<string>();
        foreach (var f in computed)
        {
            parameters.Add(row.GetValueOrDefault(f.Name));
            sets.Add($"{RecordSql.Column(type, f.Name)} = @p{(parameters.Count - 1).ToString(CultureInfo.InvariantCulture)}");
        }
        await RecordDb.ExecuteAsync(db, $"UPDATE {RecordSql.Quoted(type.Key)} SET {string.Join(", ", sets)} WHERE [Id] = @p0;", parameters, ct);
    }

    /// <summary>Works out every rollup field of <paramref name="type"/> named in <paramref name="names"/> for all its rows (a rollup field just added to a type that has rows).</summary>
    internal static async Task RecomputeAsync(PEMSDbContext db, RecordType type, IReadOnlyCollection<string> names, IReadOnlyDictionary<string, RecordType> types, CancellationToken ct)
    {
        foreach (var field in type.Fields.Where(f => f.Rollup is not null && names.Contains(f.Name)))
        {
            if (!types.TryGetValue(field.Rollup!.RecordType, out var child) || Problems(type, types).Any(p => p.Contains($"'{field.Name}'", StringComparison.Ordinal))) continue;
            var parameters = new List<object?>();
            await RecordDb.ExecuteAsync(db, RefreshSql(type, field, child, parameters, null, null), parameters, ct);
        }
    }
}
