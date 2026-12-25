using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1111 (ERP finish B3): the "sourceCounts" of a record grid: how many rows of another grid data source name the row (the open findings of a record, when the findings are a source of
// their own, for example a rows-union of several checks):
//   "sourceCounts": [ { "name": "openChecks", "source": "shop-checks", "column": "orderId", "where": "row.severity != 'info'" } ]
// column: the column of the counted rows that holds the id of the row ("on": a field of the row instead of its id, SCRUM-1398: a number or a text). where: an expression over row, a counted row. The source is read once
// for the page, as the signed-in user, with its own permission, roles and row access; a source the reader may not read counts 0. A source read for a count gives no source counts of its
// own, so two sources that count each other do not call each other for ever.
// SCRUM-1086: "match" instead of column, for a page of one record whose lists each take its id: the source is read for each row with these request parameters (parameter: field of the row)
// and all its rows are counted, so the number is the length of the list the page shows:
//   "sourceCounts": [ { "name": "ordersCount", "source": "customer-orders", "match": { "id": "id" } } ]        at most MaxAsked rows
public static class RecordSourceCounts
{
    public const string Property = "sourceCounts";
    public const int MaxAsked = 10;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("sourceCount");
    private static readonly AsyncLocal<bool> Reading = new();

    /// <summary>The definition check of one entry; <paramref name="fields"/> are the columns the rows have (its name is checked with the other added columns).</summary>
    public static void Check(JsonObject count, string at, IReadOnlySet<string> fields, List<DefinitionFieldError> errors)
    {
        foreach (var name in Properties.Unknown(count)) errors.Add(new($"{at}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a property of a source count."));
        if (!Slug.IsValid(EntityJson.Str(count["source"]))) errors.Add(new(at + "/source", "required", "Def_Err_Required", "A source count names the grid data source whose rows it counts (source)."));
        if (count["match"] is { } asked)
        {
            if (asked is not JsonObject { Count: > 0 } map || count["column"] is not null || count["on"] is not null || map.Any(m => !RecordLookups.ColumnName.IsMatch(m.Key) || !fields.Contains(EntityJson.Str(m.Value) ?? "")))
                errors.Add(new(at + "/match", "wrong-type", "Def_Err_Type", "match maps a request parameter of the source to one of the fields of the rows; it stands instead of column and on."));
        }
        else if (!RecordLookups.ColumnName.IsMatch(EntityJson.Str(count["column"]) ?? "")) errors.Add(new(at + "/column", "required", "Def_Err_Required", "A source count names the column of the counted rows that holds the id of the row (column)."));
        if (count["on"] is { } on && !fields.Contains(EntityJson.Str(on) ?? "")) errors.Add(new(at + "/on", "not-exposed", "Def_Err_NotReadable", "on is one of the fields of the rows."));
        if (count["where"] is { } where && !RowsUnionList.IsWhere(where))
            errors.Add(new(at + "/where", "expression", "Def_Err_Type", "where is an expression over row, a row of the counted source."));
    }

    /// <summary>The number of counted rows by the value of <paramref name="column"/>; a row the where does not hold for (or that it cannot be worked out for) is not counted. Pure.</summary>
    public static Dictionary<string, long> Tally(IEnumerable<object> rows, string column, string? where, DateTime now)
    {
        var tally = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var row in RowsUnionList.Where(rows, where, now))
        {
            if (Key(row.GetValueOrDefault(column)) is { Length: > 0 } key) tally[key] = tally.GetValueOrDefault(key) + 1;
        }
        return tally;
    }

    /// <summary>A value as it is matched: an id the same whatever its number type, any other as its text.</summary>
    private static string Key(object? value) => EntityJson.Show(RecordLookups.Id(value) ?? value);

    /// <summary>Writes the counts into the rows of the page.</summary>
    internal static async Task FillAsync(IServiceProvider services, IReadOnlyList<Dictionary<string, object?>> rows, JsonArray? counts, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        foreach (var c in (counts ?? []).OfType<JsonObject>())
        {
            var name = EntityJson.Str(c["name"])!;
            Dictionary<string, long> tally = [];
            if (c["match"] is JsonObject asked)   // the length of the list each row's page shows
            {
                if (rows.Count > MaxAsked) throw new PEMS.Application.Grids.GridQueryException($"The source count '{name}' is for a page of one record.");
                foreach (var row in rows)
                {
                    row[name] = 0L;
                    if (Reading.Value) continue;
                    Reading.Value = true;
                    try
                    {
                        var passed = asked.Select(a => new KeyValuePair<string, string?>(a.Key, EntityJson.Show(row.GetValueOrDefault(EntityJson.Str(a.Value)!)))).ToList();
                        var list = await RowsUnionList.AllAsync(services.GetRequiredService<DataSourceExecutor>(), EntityJson.Str(c["source"])!, passed, CultureInfo.CurrentUICulture.Name, roles, userName, ct);
                        row[name] = RowsUnionList.Where(list, EntityJson.Str(c["where"]), DateTime.Now).LongCount();
                    }
                    finally { Reading.Value = false; }
                }
                continue;
            }
            if (!Reading.Value)
            {
                Reading.Value = true;
                try
                {
                    var read = await RowsUnionList.AllAsync(services.GetRequiredService<DataSourceExecutor>(), EntityJson.Str(c["source"])!, [], CultureInfo.CurrentUICulture.Name, roles, userName, ct);
                    tally = Tally(read, EntityJson.Str(c["column"])!, EntityJson.Str(c["where"]), DateTime.Now);
                }
                finally { Reading.Value = false; }
            }
            var on = EntityJson.Str(c["on"]) ?? "id";
            foreach (var row in rows) row[name] = tally.GetValueOrDefault(Key(row.GetValueOrDefault(on)));
        }
    }
}
