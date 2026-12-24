using System.Text.Json.Nodes;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// SCRUM-1349 (batch B5): arguments of a join or union stage of rows-pipeline taken from the rows themselves:
//   { "join":  { "source": "order-rows", "args": { "id": "row:orderId" }, "columns": { "orderNumber": "number", "contractId": "contract" } } }
//   { "union": { "source": "contract-orders", "args": { "contract": "row:contractId", "state": "param:state?" }, "columns": { "nodeId": "id", "label": "number" } } }
// The source is read once for each different value (or combination of values) the rows hold at that stage, with the filter the value gives, so a source with millions of rows is read by its own keys and
// not as a whole. A row whose value is empty asks nothing. join: a row takes the columns of the answer to its own values (match may narrow it further; many: one row per answer row). union: the answers
// are added below, in the order of the rows that asked. At most MaxAsked different values are asked in one stage; more is refused, never cut: a list that long is read by a source with its own condition.
public static class RowsPipelineEach
{
    public const string Prefix = "row:";
    public const int MaxAsked = 500;

    /// <summary>Whether a stage's arguments take a value of the rows.</summary>
    public static bool Asks(JsonObject? args) => args?.Any(a => IsRow(EntityJson.Str(a.Value))) == true;

    public static bool IsRow(string? text) => text is not null && text.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>
    /// The rows after the stages, run in order. <paramref name="read"/> gives the rows of a source under the filters handed to it; it is asked for a stage without row values once, and for a stage with
    /// them once for each different combination.
    /// </summary>
    public static async Task<List<Dictionary<string, object?>>> RunAsync(JsonArray stages, List<Dictionary<string, object?>> rows, IReadOnlyDictionary<string, string?> given, DateTime now, int maxRows,
        Func<string, List<KeyValuePair<string, string?>>, Task<List<Dictionary<string, object?>>>> read, string? culture = null)
    {
        var param = given.ToDictionary(g => g.Key, g => (object?)g.Value, StringComparer.Ordinal);
        List<Dictionary<string, object?>> One(JsonNode stage, List<Dictionary<string, object?>> over, List<Dictionary<string, object?>>? joined)
            => RowsPipelineStages.Run(new JsonArray(stage.DeepClone()), over, joined is null ? new Dictionary<int, List<Dictionary<string, object?>>>() : new() { [0] = joined }, param, now, culture);

        foreach (var stage in stages.OfType<JsonObject>())
        {
            var join = stage["join"] as JsonObject;
            if ((join ?? stage["union"] as JsonObject) is not { } other) { rows = One(stage, rows, null); continue; }
            var source = EntityJson.Str(other["source"])!;
            var args = other["args"] as JsonObject;
            if (!Asks(args)) { rows = One(stage, rows, RowsPipelineProvider.Filters(args, given) is { } filters ? await read(source, filters) : []); continue; }

            var answers = new Dictionary<string, List<Dictionary<string, object?>>>(StringComparer.OrdinalIgnoreCase);
            var asked = new List<string?>();
            var total = 0;
            foreach (var row in rows)
            {
                var own = Filters(args!, given, row);
                var key = own is null ? null : string.Join('\u001f', own.Select(f => f.Key + "=" + f.Value));
                asked.Add(key);
                if (key is null || answers.ContainsKey(key)) continue;
                if (answers.Count >= MaxAsked) throw new GridQueryException($"The data source '{source}' would be asked for more than {MaxAsked} different values; narrow the request.");
                answers[key] = await read(source, own!);
                if ((total += answers[key].Count) > maxRows) throw new GridQueryException($"The data source '{source}' gives more than {maxRows} rows; narrow the request.");
            }
            if (join is null) { rows = One(stage, rows, answers.Values.SelectMany(a => a).ToList()); continue; }
            var result = new List<Dictionary<string, object?>>();
            for (var i = 0; i < rows.Count; i++) result.AddRange(One(stage, [rows[i]], asked[i] is { } key ? answers[key] : []));
            rows = result;
        }
        return rows;
    }

    /// <summary>The filters one row hands to the source; null when a value of the row, or a required parameter of the request, is empty.</summary>
    private static List<KeyValuePair<string, string?>>? Filters(JsonObject args, IReadOnlyDictionary<string, string?> given, Dictionary<string, object?> row)
    {
        var filters = new List<KeyValuePair<string, string?>>();
        foreach (var (name, node) in args)
        {
            var text = EntityJson.Str(node)!;
            if (!IsRow(text))
            {
                if (RowsPipelineProvider.Filters(new JsonObject { [name] = text }, given) is not { } plain) return null;
                filters.AddRange(plain);
                continue;
            }
            var value = RowsPipelineStages.Text(row.GetValueOrDefault(text[Prefix.Length..]));
            if (string.IsNullOrWhiteSpace(value)) return null;
            filters.Add(new("f." + name, value));
        }
        return filters;
    }
}
