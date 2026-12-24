using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1111 (ERP finish B3): the "sourceCounts" of a record grid: how many rows of another grid data source name the row (the open findings of a record, when the findings are a source of
// their own, for example a rows-union of several checks):
//   "sourceCounts": [ { "name": "openChecks", "source": "shop-checks", "column": "orderId", "where": "row.severity != 'info'" } ]
// column: the column of the counted rows that holds the id of the row ("on": a field of the row instead of its id). where: an expression over row, a counted row. The source is read once
// for the page, as the signed-in user, with its own permission, roles and row access; a source the reader may not read counts 0. A source read for a count gives no source counts of its
// own, so two sources that count each other do not call each other for ever.
public static class RecordSourceCounts
{
    public const string Property = "sourceCounts";
    private static readonly CatalogInputs Properties = CatalogInputs.Of("sourceCount");
    private static readonly AsyncLocal<bool> Reading = new();

    /// <summary>The definition check of one entry; <paramref name="fields"/> are the columns the rows have (its name is checked with the other added columns).</summary>
    public static void Check(JsonObject count, string at, IReadOnlySet<string> fields, List<DefinitionFieldError> errors)
    {
        foreach (var name in Properties.Unknown(count)) errors.Add(new($"{at}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a property of a source count."));
        if (!Slug.IsValid(EntityJson.Str(count["source"]))) errors.Add(new(at + "/source", "required", "Def_Err_Required", "A source count names the grid data source whose rows it counts (source)."));
        if (!RecordLookups.ColumnName.IsMatch(EntityJson.Str(count["column"]) ?? "")) errors.Add(new(at + "/column", "required", "Def_Err_Required", "A source count names the column of the counted rows that holds the id of the row (column)."));
        if (count["on"] is { } on && !fields.Contains(EntityJson.Str(on) ?? "")) errors.Add(new(at + "/on", "not-exposed", "Def_Err_NotReadable", "on is one of the fields of the rows."));
        if (count["where"] is { } where && !RowsUnionList.IsWhere(where))
            errors.Add(new(at + "/where", "expression", "Def_Err_Type", "where is an expression over row, a row of the counted source."));
    }

    /// <summary>The number of counted rows by the id they name; a row the where does not hold for (or that it cannot be worked out for) is not counted. Pure.</summary>
    public static Dictionary<int, long> Tally(IEnumerable<object> rows, string column, string? where, DateTime now)
    {
        var tally = new Dictionary<int, long>();
        foreach (var row in RowsUnionList.Where(rows, where, now))
        {
            if (RecordLookups.Id(row.GetValueOrDefault(column)) is not { } id) continue;
            tally[id] = tally.GetValueOrDefault(id) + 1;
        }
        return tally;
    }

    /// <summary>Writes the counts into the rows of the page.</summary>
    internal static async Task FillAsync(IServiceProvider services, IReadOnlyList<Dictionary<string, object?>> rows, JsonArray? counts, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        foreach (var c in (counts ?? []).OfType<JsonObject>())
        {
            var name = EntityJson.Str(c["name"])!;
            Dictionary<int, long> tally = [];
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
            foreach (var row in rows) row[name] = RecordLookups.Id(row.GetValueOrDefault(on)) is { } id ? tally.GetValueOrDefault(id) : 0L;
        }
    }
}
