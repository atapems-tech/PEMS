using System.Text.Json.Nodes;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// a rows-pipeline reads its base source page by page, so it works over a source of any size. The first stages that take each row by itself run on every page;
// what stays in memory is what they leave: a row a where drops is never held, a group after them is folded page by page, a limit after them ends the read.
// maxRows is the most rows held, and more is refused, never cut.
public static class RowsPipelineBatches
{
    private static readonly HashSet<string> Each = new(StringComparer.Ordinal) { "where", "compute", "select", "texts", "split", "unpivot", "join" };
    private static readonly HashSet<string> Kept = new(StringComparer.Ordinal) { "compute", "select", "texts" };

    // how the measures of two pages are put together; the others (avg, median, a distinct count, a slope) need every row
    private static readonly Dictionary<string, string> Merges = new(StringComparer.Ordinal) { ["count"] = "sum", ["sum"] = "sum", ["min"] = "min",
        ["max"] = "max", ["first"] = "first", ["last"] = "last" };

    private static (string Name, JsonNode? Value) Of(JsonNode? stage) => stage is JsonObject { Count: 1 } one ? (one.First().Key, one.First().Value)
        : ("", null);

    /// <summary>Whether the stages give one row for each row of the source, in its order, so a page of the pipeline is the same page of its source.</summary>
    public static bool RowForRow(JsonArray stages)
        => stages.All(s => Of(s) is var (name, value) && (Kept.Contains(name) || name == "join" && value?["many"]?.GetValue<bool>() != true));

    /// <summary>The group stage that puts the groups of two pages together; null when a measure needs every row of its group.</summary>
    public static JsonObject? Merge(JsonObject group)
    {
        var measures = new JsonObject();
        foreach (var (name, measure) in (JsonObject)group["measures"]!)
        {
            if (!Merges.TryGetValue(Str(measure!["calc"]) ?? "", out var calc)) return null;
            measures[name] = new JsonObject { ["calc"] = calc, ["of"] = name };
        }
        return new JsonObject { ["by"] = group["by"]?.DeepClone(), ["measures"] = measures };
    }

    /// <summary>
    /// The rows after <paramref name="stages"/>. <paramref name="page"/> gives the rows of page 1, 2, ... of the source and whether more follow;
    /// <paramref name="run"/> runs stages over rows (<see cref="RowsPipelineEach.RunAsync"/>).
    /// </summary>
    public static async Task<List<Dictionary<string, object?>>> RunAsync(JsonArray stages, int maxRows,
        Func<int, Task<(List<Dictionary<string, object?>> Rows, bool More)>> page,
        Func<JsonArray, List<Dictionary<string, object?>>, Task<List<Dictionary<string, object?>>>> run)
    {
        static JsonArray Part(IEnumerable<JsonNode?> part) => new(part.Select(s => s?.DeepClone()).ToArray());
        var first = stages.TakeWhile(s => Each.Contains(Of(s).Name)).Count();
        var (next, value) = Of(stages.ElementAtOrDefault(first));
        var merge = next == "group" ? Merge((JsonObject)value!) : null;
        var most = next == "limit" ? value!.GetValue<int>() : int.MaxValue;
        if (merge is not null) first++;   // the group runs on every page too
        var each = Part(stages.Take(first));
        var held = new List<Dictionary<string, object?>>();
        for (var number = 1; ; number++)
        {
            var (rows, more) = await page(number);
            rows = await run(each, rows);
            if (merge is null || number == 1) held.AddRange(rows);
            else held = await run(new JsonArray(new JsonObject { ["group"] = merge.DeepClone() }), [.. held, .. rows]);
            if (held.Count > maxRows) throw new GridQueryException($"The list needs more than {maxRows} rows at once; narrow the request.");
            if (!more || held.Count >= most) return await run(Part(stages.Skip(first)), held);
        }
    }
}
