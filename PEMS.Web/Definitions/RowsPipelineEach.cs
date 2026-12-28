using System.Text.Json.Nodes;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// Arguments of a join or union stage of rows-pipeline taken from the rows themselves. At most MaxAsked different values are asked in one stage; more is
// refused, never cut: a list that long is read by a source with its own condition.
public static class RowsPipelineEach
{
    public const string Prefix = "row:";
    public const int MaxAsked = 500;
    private const string All = "rows:";

    /// <summary>The condition over <c>param</c> of a join or union: when it does not hold the source is not asked, as if it had no row.</summary>
    public const string When = "when";

    internal static Dictionary<string, object?> Param(IReadOnlyDictionary<string, string?> given)
        => given.ToDictionary(g => g.Key, g => (object?)g.Value, StringComparer.Ordinal);

    /// <summary>Whether the source of a join or union is asked at all (<see cref="When"/>).</summary>
    internal static bool Asked(JsonObject other, Dictionary<string, object?> param, DateTime now)
        => Str(other[When]) is not { } when || RowsPipelineStages.Needed(when, param, now);

    /// <summary>Whether a stage's arguments take a value of the rows.</summary>
    public static bool Asks(JsonObject? args) => args?.Any(a => IsRow(Str(a.Value))) == true;

    public static bool IsRow(string? text) => text is not null && text.StartsWith(Prefix, StringComparison.Ordinal);

    public static string? AllOf(string? text) => text is not null && text.StartsWith(All, StringComparison.Ordinal) ? text[All.Length..] : null;

    /// <summary>Whether the filters ask for the values of many rows at once: such an answer belongs to one page of rows, so only the latest is kept.</summary>
    public static bool AsksMany(IEnumerable<KeyValuePair<string, string?>> filters)
        => filters.Any(f => f.Value?.StartsWith("in:", StringComparison.Ordinal) == true);

    public static async Task<List<Dictionary<string, object?>>> RunAsync(JsonArray stages, List<Dictionary<string, object?>> rows,
        IReadOnlyDictionary<string, string?> given, DateTime now, int maxRows,
        Func<GridSource, List<KeyValuePair<string, string?>>, Task<List<Dictionary<string, object?>>>> read, string? culture = null)
    {
        var param = Param(given);
        List<Dictionary<string, object?>> One(JsonNode stage, List<Dictionary<string, object?>> over, List<Dictionary<string, object?>>? joined)
            => RowsPipelineStages.Run(new JsonArray(stage.DeepClone()), over, joined is null ? new Dictionary<int, List<Dictionary<string, object?>>>()
                : new() { [0] = joined }, param, now, culture);

        foreach (var stage in stages.OfType<JsonObject>())
        {
            var join = stage["join"] as JsonObject;
            if ((join ?? stage["union"] as JsonObject) is not { } other) { rows = One(stage, rows, null); continue; }
            var (source, args) = GridSource.Of(other);
            if (!Asked(other, param, now)) { rows = One(stage, rows, []); continue; }
            if (args?.FirstOrDefault(a => AllOf(Str(a.Value)) is not null) is { Key: { } many })
                { rows = One(stage, rows, await ManyAsync(source, args!, many, rows, given, maxRows, read)); continue; }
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
                if (answers.Count >= MaxAsked)
                    throw new GridQueryException(
                        $"The data source '{source.Name}' would be asked for more than {MaxAsked} different values; narrow the request.");
                answers[key] = await read(source, own!);
                if ((total += answers[key].Count) > maxRows)
                    throw new GridQueryException($"The data source '{source.Name}' gives more than {maxRows} rows; narrow the request.");
            }
            if (join is null) { rows = One(stage, rows, answers.Values.SelectMany(a => a).ToList()); continue; }
            var result = new List<Dictionary<string, object?>>();
            for (var i = 0; i < rows.Count; i++) result.AddRange(One(stage, [rows[i]], asked[i] is { } key ? answers[key] : []));
            rows = result;
        }
        return rows;
    }

    // the rows of the source for the values the column holds, a page of values at a time; a value with a comma is asked alone
    private static async Task<List<Dictionary<string, object?>>> ManyAsync(GridSource source, JsonObject args, string name,
        List<Dictionary<string, object?>> rows, IReadOnlyDictionary<string, string?> given, int maxRows,
        Func<GridSource, List<KeyValuePair<string, string?>>, Task<List<Dictionary<string, object?>>>> read)
    {
        var column = AllOf(Str(args[name]))!;
        if (RowsPipelineProvider.Filters(new JsonObject(args.Where(a => a.Key != name).Select(a => KeyValuePair.Create(a.Key, a.Value?.DeepClone()))),
            given) is not { } others) return [];
        var values = rows.Select(r => RowsPipelineStages.Text(r.GetValueOrDefault(column))).OfType<string>().Where(v => v.Trim().Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToLookup(v => v.Contains(','));
        var found = new List<Dictionary<string, object?>>();
        foreach (var asked in values[false].Chunk(GridRequest.MaxPageSize).Select(some => "in:" + string.Join(',', some))
            .Concat(values[true].Select(one => "eq:" + one)))
        {
            found.AddRange(await read(source, [.. others, new("f." + name, asked)]));
            if (found.Count > maxRows) throw new GridQueryException($"The data source '{source.Name}' gives more than {maxRows} rows; narrow the request.");
        }
        return found;
    }

    private static List<KeyValuePair<string, string?>>? Filters(JsonObject args, IReadOnlyDictionary<string, string?> given, Dictionary<string, object?> row)
    {
        var filters = new List<KeyValuePair<string, string?>>();
        foreach (var (name, node) in args)
        {
            var text = Str(node)!;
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
