using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// The "sourceCounts" of a record grid: how many rows of another grid data source name the row (the open findings of a record, when the findings are a source of
// their own, for example a rows-union of several checks): "sourceCounts". A source read for a count gives no source counts of its own, so two sources that
// count each other do not call each other for ever.
public static class RecordSourceCounts
{
    public const string Property = "sourceCounts";
    public const int MaxAsked = 10;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("sourceCount");
    private static readonly AsyncLocal<bool> Reading = new();

    /// <summary>The definition check of one entry; <paramref name="fields"/> are the columns the rows have (its name is checked with the other added
    /// columns).</summary>
    public static void Check(JsonObject count, string at, IReadOnlySet<string> fields, List<DefinitionFieldError> errors)
    {
        errors.ExpectOnly(count, Properties, at, "a property of a source count");
        if (!Slug.IsValid(Str(count["source"]))) errors.Required(at + "/source", "A source count names the grid data source whose rows it counts (source).");
        if (count["match"] is { } asked)
        {
            if (asked is not JsonObject { Count: > 0 } map || count["column"] is not null || count["on"] is not null
                || map.Any(m => !RecordLookups.ColumnName.IsMatch(m.Key) || !fields.Contains(Str(m.Value) ?? "")))
                errors.WrongType(at + "/match",
                    "match maps a request parameter of the source to one of the fields of the rows; it stands instead of column and on.");
        }
        else if (!RecordLookups.ColumnName.IsMatch(Str(count["column"]) ?? ""))
            errors.Required(at + "/column", "A source count names the column of the counted rows that holds the id of the row (column).");
        if (count["on"] is { } on && !fields.Contains(Str(on) ?? "")) errors.NotExposed(at + "/on", "on is one of the fields of the rows.");
        if (count["where"] is { } where && !RowsUnionList.IsWhere(where))
            errors.Add(new(at + "/where", "expression", "Def_Err_Type", "where is an expression over row, a row of the counted source."));
    }

    /// <summary>The number of counted rows by the value of <paramref name="column"/>; a row the where does not hold for (or that it cannot be worked out for)
    /// is not counted. Pure.</summary>
    public static Dictionary<string, long> Tally(IEnumerable<object> rows, string column, string? where, DateTime now)
    {
        var tally = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var row in RowsUnionList.Where(rows, where, now))
        {
            if (Key(row.GetValueOrDefault(column)) is { Length: > 0 } key) tally[key] = tally.GetValueOrDefault(key) + 1;
        }
        return tally;
    }

    private static string Key(object? value) => EntityJson.Show(RecordLookups.Id(value) ?? value);

    internal static async Task FillAsync(IServiceProvider services, IReadOnlyList<Dictionary<string, object?>> rows, JsonArray? counts,
        IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        foreach (var c in (counts ?? []).OfType<JsonObject>())
        {
            var name = Str(c["name"])!;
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
                        var passed = asked.Select(a => new KeyValuePair<string, string?>(a.Key, EntityJson.Show(row.GetValueOrDefault(Str(a.Value)!))))
                            .ToList();
                        var list = await RowsUnionList.AllAsync(services.GetRequiredService<DataSourceExecutor>(), Str(c["source"])!, passed,
                            CultureInfo.CurrentUICulture.Name, roles, userName, ct);
                        row[name] = RowsUnionList.Where(list, Str(c["where"]), Clock.Now).LongCount();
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
                    var read = await RowsUnionList.AllAsync(services.GetRequiredService<DataSourceExecutor>(), Str(c["source"])!, [],
                        CultureInfo.CurrentUICulture.Name, roles, userName, ct);
                    tally = Tally(read, Str(c["column"])!, Str(c["where"]), Clock.Now);
                }
                finally { Reading.Value = false; }
            }
            var on = Str(c["on"]) ?? "id";
            foreach (var row in rows) row[name] = tally.GetValueOrDefault(Key(row.GetValueOrDefault(on)));
        }
    }
}
