using PEMS.Application.Definitions;
using System.Text.Json.Nodes;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (G7, wave 2): <c>"rowsFrom": { "columns": ["a", "b"], "name": "column", "value": "value", "skipEmpty": true }</c> on a record grid turns each record row into one row per named column
/// (an unpivot): the row keeps its other columns and gets <c>name</c> (the column's field name) and <c>value</c> (its value). The columns are fields of the source. The page and the total count
/// record rows; the page then holds up to as many rows as columns per record. <c>skipEmpty</c> leaves out the columns that are empty.
/// </summary>
public static class RecordRowsFrom
{
    public const string Parameter = "rowsFrom";

    public static void Check(JsonObject? parameters, IReadOnlyList<string> fields, List<DefinitionFieldError> errors)
    {
        if (parameters?[Parameter] is not { } node) return;
        if (node is not JsonObject o || EntityJson.Names(o["columns"]) is not { Count: > 0 and <= 30 } columns || columns.Any(c => !fields.Contains(c))
            || (o["name"] is { } n && !(EntityJson.Str(n) is { } nn && RecordLookups.Label.IsMatch(nn))) || (o["value"] is { } v && !(EntityJson.Str(v) is { } vn && RecordLookups.Label.IsMatch(vn)))
            || (o["skipEmpty"] is { } s && !(s is JsonValue sv && sv.TryGetValue<bool>(out _))))
            errors.Add(new("/" + Parameter, "wrong-type", "Def_Err_Type", "rowsFrom is { columns: [1 to 30 of the fields], name?, value?, skipEmpty?, with? }: one row per column of each record."));
        else if (node["with"] is { } with && !(with is JsonObject wo && wo.All(w => RecordLookups.Label.IsMatch(w.Key) && EntityJson.Names(w.Value) is { } list && list.Count == EntityJson.Names(node["columns"]).Count && list.All(RecordLookups.Label.IsMatch))))
            errors.Add(new("/" + Parameter + "/with", "wrong-type", "Def_Err_Type", "rowsFrom.with is { name: [one read column for each of the columns] }."));
    }

    public static List<Dictionary<string, object?>> Apply(List<Dictionary<string, object?>> rows, JsonObject? spec)
    {
        if (spec is null) return rows;
        var columns = EntityJson.Names(spec["columns"]);
        var nameKey = EntityJson.Str(spec["name"]) ?? "column";
        var valueKey = EntityJson.Str(spec["value"]) ?? "value";
        var skip = spec["skipEmpty"] is JsonValue sv && sv.TryGetValue<bool>(out var b) && b;
        var result = new List<Dictionary<string, object?>>();
        var with = (spec["with"] as JsonObject)?.Select(w => (Name: w.Key, Sources: EntityJson.Names(w.Value))).ToList() ?? [];
        foreach (var row in rows)
            for (var i = 0; i < columns.Count; i++)
            {
                var column = columns[i];
                var value = row.GetValueOrDefault(column);
                if (skip && (value is null || value is DBNull || (value is string text && text.Length == 0))) continue;
                var copy = new Dictionary<string, object?>(row) { [nameKey] = column, [valueKey] = value };
                foreach (var (withName, sources) in with) copy[withName] = i < sources.Count ? row.GetValueOrDefault(sources[i]) : null;
                result.Add(copy);
            }
        return result;
    }
}
