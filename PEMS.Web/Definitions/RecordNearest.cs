using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.Shared.Search;

namespace PEMS.Web.Definitions;

// SCRUM-1086 (ERP finish B3, generic engine): the "nearest" columns of a record grid: the id of the record whose number is nearest to a number typed on the row, so a page can link to it although
// the two were never joined and the typed one may carry a revision or another ending:
//   "nearest": [ { "name": "drawingId", "field": "drawing-no", "recordType": "shop.drawing", "code": "number", "match": { "site": "site" }, "where": { "is-active": true }, "everyRow": true } ]
// field: the text of the row. code: the number of the looked-for record. match: its fields that must equal a field of the row. The nearest is the same number, else the same one without its
// revision ending, else the longest one that starts the other (DocumentNumberMatcher). everyRow: also a record the reader may not see (its id only; the read right of its model is asked anyway).
// SCRUM-1133: "list": "<field of the other record>" gives the texts of that field of every record whose number fits, joined with ", " (the equipment drawn on a P&ID), in place of the one id.
// For a page of one record or a short list: the candidates of each group of same values are read at once, for at most MaxGroups groups.
public static class RecordNearest
{
    public const string Property = "nearest";
    public const int MaxGroups = 20;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("nearestColumn");

    public sealed record Candidate(int Id, string? Code, string? Text = null);

    /// <summary>The definition check of one entry; <paramref name="fields"/> are the columns the rows have (its name is checked with the other added columns).</summary>
    public static void Check(JsonObject nearest, string at, IReadOnlySet<string> fields, List<DefinitionFieldError> errors)
    {
        foreach (var name in Properties.Unknown(nearest)) errors.Add(new($"{at}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a property of a nearest column."));
        if (!fields.Contains(EntityJson.Str(nearest["field"]) ?? "")) errors.Add(new(at + "/field", "not-exposed", "Def_Err_NotReadable", "field is one of the fields of the rows: the text that is compared."));
        if (!RecordSql.IsTypeKey(EntityJson.Str(nearest["recordType"]))) errors.Add(new(at + "/recordType", "required", "Def_Err_Required", "A nearest column names the record type or model it looks in (recordType)."));
        if (!RecordSql.IsName(EntityJson.Str(nearest["code"]))) errors.Add(new(at + "/code", "required", "Def_Err_Required", "A nearest column names the field of the other record that holds its number (code)."));
        if (nearest["list"] is { } list && !RecordSql.IsName(EntityJson.Str(list))) errors.Add(new(at + "/list", "wrong-type", "Def_Err_Type", "list is the field of the other record whose texts are shown."));
        if (nearest["list"] is not null && nearest["everyRow"] is not null) errors.Add(new(at + "/everyRow", "not-allowed", "Def_Err_Type", "everyRow gives an id only: a list shows only records the reader may see."));
        if (nearest["match"] is { } same && (same is not JsonObject { Count: > 0 } map || map.Any(m => !RecordSql.IsName(m.Key) || !fields.Contains(EntityJson.Str(m.Value) ?? ""))))
            errors.Add(new(at + "/match", "wrong-type", "Def_Err_Type", "match maps a field of the other record to one of the fields of the rows."));
        if (nearest["where"] is { } where && !RecordFilter.IsWhere(where)) errors.Add(new(at + "/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
        if (nearest["everyRow"] is { } every && !(every is JsonValue v && v.TryGetValue<bool>(out _))) errors.Add(new(at + "/everyRow", "wrong-type", "Def_Err_Type", "everyRow is true or false."));
    }

    /// <summary>What an entry names that the record types do not have.</summary>
    public static IEnumerable<string> Problems(string at, JsonObject nearest, IReadOnlyDictionary<string, RecordType> types)
    {
        if (!types.TryGetValue(EntityJson.Str(nearest["recordType"]) ?? "", out var other)) { yield return $"{at}: the record type '{EntityJson.Str(nearest["recordType"])}' does not exist."; yield break; }
        foreach (var name in (nearest["match"] as JsonObject ?? []).Select(m => m.Key).Append(EntityJson.Str(nearest["code"]) ?? "")
                     .Concat(nearest["list"] is { } list ? [EntityJson.Str(list) ?? ""] : Array.Empty<string>()).Concat(RecordWhere.FieldNames(nearest["where"] as JsonObject)))
            if (RecordFields.Of(other, name) is null) yield return $"{at}: '{name}' is not a field of {other.Key}.";
    }

    /// <summary>The id of the nearest candidate; null when the text is empty or none is near. Pure.</summary>
    public static int? Of(IReadOnlyList<Candidate> candidates, string? text) => DocumentNumberMatcher.FindBestMatch(candidates, text, c => c.Code)?.Id;

    /// <summary>The texts of every candidate whose number fits, joined with ", "; null when there is none. Pure.</summary>
    public static string? ListOf(IReadOnlyList<Candidate> candidates, string? text)
        => string.Join(", ", candidates.Where(c => !string.IsNullOrWhiteSpace(c.Text) && DocumentNumberMatcher.IsMatch(c.Code, text)).Select(c => c.Text)) is { Length: > 0 } texts ? texts : null;

    /// <summary>Writes the ids, or the texts of a list, into the rows of the page.</summary>
    internal static async Task FillAsync(IServiceProvider services, PEMSDbContext db, IReadOnlyList<Dictionary<string, object?>> rows, JsonArray? columns, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        foreach (var column in (columns ?? []).OfType<JsonObject>())
        {
            string name = EntityJson.Str(column["name"])!, field = EntityJson.Str(column["field"])!, code = EntityJson.Str(column["code"])!;
            var list = EntityJson.Str(column["list"]);
            foreach (var row in rows) row[name] = null;
            if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(column["recordType"]), ct) is not { } type || RecordFields.Of(type, code) is null || list is not null && RecordFields.Of(type, list) is null)
                throw new GridQueryException($"The nearest column '{name}' is not set up.");
            if (type.Field(code)?.CanRead(roles) == false || list is not null && type.Field(list)?.CanRead(roles) == false || await RecordAccess.ReaderAsync(services, type, null, roles, ct) is not { } seen) continue;
            var every = column["everyRow"] is JsonValue ev && ev.TryGetValue<bool>(out var on) && on;
            if (!every && !RecordRowAccess.Reaches(seen, roles)) continue;
            var same = (column["match"] as JsonObject ?? []).Select(m => (Other: m.Key, Own: EntityJson.Str(m.Value)!)).ToList();
            var groups = rows.Where(r => !string.IsNullOrWhiteSpace(r.GetValueOrDefault(field)?.ToString())).GroupBy(r => string.Join("\u001f", same.Select(s => EntityJson.Show(r.GetValueOrDefault(s.Own)))), StringComparer.Ordinal).ToList();
            if (groups.Count > MaxGroups) throw new GridQueryException($"The nearest column '{name}' is for a short list.");
            foreach (var group in groups)
            {
                if (same.Any(s => group.First().GetValueOrDefault(s.Own) is null)) continue;
                var p = new List<object?>();
                var filter = new RecordFilter(seen, p);
                if (!every) RecordRowAccess.Apply(filter, seen, roles, userName);
                filter.Fixed(column["where"] as JsonObject, userName);
                foreach (var (other, own) in same) filter.Add($"{RecordSql.Column(seen, other)} = {filter.Param(group.First().GetValueOrDefault(own))}");
                var found = await RecordDb.RowsAsync(db, $"SELECT {RecordSql.Sys(seen, "id")}, {RecordSql.Column(seen, code)}, {RecordSql.Column(seen, list ?? code)} FROM {RecordSql.Quoted(seen.Key)}{filter.Sql} "
                    + $"ORDER BY {RecordSql.Sys(seen, "id")};", p, ["id", "code", "text"], ct);
                var candidates = found.Select(f => new Candidate(Convert.ToInt32(f["id"], CultureInfo.InvariantCulture), f["code"] as string, f["text"] as string)).ToList();
                foreach (var row in group)
                {
                    var text = row.GetValueOrDefault(field)?.ToString();
                    row[name] = list is null ? Of(candidates, text) : ListOf(candidates, text);
                }
            }
        }
    }
}
