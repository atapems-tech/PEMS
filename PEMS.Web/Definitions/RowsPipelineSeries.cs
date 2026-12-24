using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// SCRUM-1090 (batch B5): two stages of the data source rows-pipeline (RowsPipelineStages.cs) that make a series of values from a row, as pure functions:
//   ancestors { id, parent, as, level? }    one row per row and each row above it in its tree, itself first: as is the id of that row, level how far above it is (0 is the row itself). A row whose
//                                           parent is not among the rows, or that comes back to itself, ends there; at most ten levels
//   simulate  { shape, scale, repairMean, horizon, runs, seed?, columns }   per row, runs of a unit that works for a Weibull time (columns shape and scale) and is then repaired for an exponential time
//                                           (column repairMean) until the time horizon; columns names what is added: mean, p10 or p90 of availability (percent), or mean of downtime or stops. The same seed gives
//                                           the same numbers; a row without a positive shape, scale, repairMean, horizon or runs gets empty columns
public static class RowsPipelineSeries
{
    public const int MaxLevels = 10, MaxRuns = 100000, MaxSteps = 5_000_000;
    public static readonly IReadOnlySet<string> Measures = new HashSet<string>(StringComparer.Ordinal) { "availability", "availabilityP10", "availabilityP90", "downtime", "stops" };
    public static readonly IReadOnlyList<string> SimulateColumns = ["shape", "scale", "repairMean", "horizon", "runs"];

    public static List<Dictionary<string, object?>> Ancestors(List<Dictionary<string, object?>> rows, JsonObject stage)
    {
        string id = EntityJson.Str(stage["id"])!, parent = EntityJson.Str(stage["parent"])!, into = EntityJson.Str(stage["as"])!; var level = EntityJson.Str(stage["level"]);
        var parents = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase); var ids = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
            if (RowsPipelineStages.Text(row.GetValueOrDefault(id)) is { Length: > 0 } key && ids.TryAdd(key, row[id])) parents[key] = row.GetValueOrDefault(parent);
        var result = new List<Dictionary<string, object?>>();
        foreach (var row in rows)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var at = RowsPipelineStages.Text(row.GetValueOrDefault(id)); at is { Length: > 0 } && ids.TryGetValue(at, out var own) && seen.Count < MaxLevels && seen.Add(at); at = RowsPipelineStages.Text(parents[at]))
            {
                var copy = new Dictionary<string, object?>(row, StringComparer.Ordinal) { [into] = own };
                if (level is not null) copy[level] = seen.Count - 1;
                result.Add(copy);
            }
        }
        return result;
    }

    public static List<Dictionary<string, object?>> Simulate(List<Dictionary<string, object?>> rows, JsonObject stage)
    {
        var columns = ((JsonObject)stage["columns"]!).Select(c => (Name: c.Key, Measure: EntityJson.Str(c.Value)!)).ToList();
        foreach (var row in rows)
        {
            double Value(string name) => RowsPipelineStages.Number(row.GetValueOrDefault(EntityJson.Str(stage[name]) ?? "")) ?? 0;
            var seed = EntityJson.Str(stage["seed"]) is null ? 0 : (int)Math.Clamp(Value("seed"), int.MinValue, int.MaxValue);
            var found = Runs(Value("shape"), Value("scale"), Value("repairMean"), Value("horizon"), Value("runs") <= MaxRuns ? (int)Math.Max(Value("runs"), 0) : throw TooLong(), seed);
            foreach (var (name, measure) in columns) row[name] = found?.GetValueOrDefault(measure);
        }
        return rows;
    }

    private static GridQueryException TooLong() => new($"The simulation takes at most {MaxRuns} runs and {MaxSteps} stops in all; use fewer runs or a shorter time.");

    /// <summary>The means over the runs, and the tenth and ninetieth percentile of the availability; null when an input is not positive. More work than one request may take is refused, never cut (SCRUM-1384).</summary>
    public static IReadOnlyDictionary<string, double>? Runs(double shape, double scale, double repairMean, double horizon, int runs, int seed)
    {
        if (!(shape > 0 && scale > 0 && repairMean > 0 && horizon > 0 && runs > 0)) return null;
        var random = new Random(seed);
        double Draw() => random.NextDouble() is > 0 and var u ? u : 1e-9;
        var availability = new double[runs]; double downtime = 0, stops = 0; var steps = 0;
        for (var run = 0; run < runs; run++)
        {
            double clock = 0, down = 0;
            while (true)
            {
                if (++steps > MaxSteps) throw TooLong();
                clock += scale * Math.Pow(-Math.Log(1 - Draw()), 1 / shape);
                if (clock >= horizon) break;
                stops++;
                var repair = -repairMean * Math.Log(1 - Draw());
                down += repair; clock += repair;
                if (clock >= horizon) break;
            }
            down = Math.Min(down, horizon);
            availability[run] = 100 * (1 - down / horizon); downtime += down;
        }
        Array.Sort(availability);
        double Percentile(double part) => availability[(int)Math.Clamp(Math.Round(part * (runs - 1)), 0, runs - 1)];
        return new Dictionary<string, double>(StringComparer.Ordinal) { ["availability"] = availability.Average(), ["availabilityP10"] = Percentile(0.1), ["availabilityP90"] = Percentile(0.9), ["downtime"] = downtime / runs, ["stops"] = stops / runs };
    }

    /// <summary>The check of one of the two stages; <paramref name="column"/> reports a value that is not a column name.</summary>
    public static void Validate(string kind, JsonObject body, string at, Action<JsonNode?, string> column, List<DefinitionFieldError> errors)
    {
        foreach (var name in kind == "ancestors" ? ["id", "parent", "as"] : SimulateColumns) column(body[name], $"{at}/{name}");
        foreach (var name in new[] { "level", "seed" }) if (body[name] is { } given) column(given, $"{at}/{name}");
        if (kind == "ancestors") return;
        if (body["columns"] is not JsonObject { Count: > 0 } columns) { errors.Add(new(at + "/columns", "required", "Def_Err_Required", "columns maps a new column to a measure.")); return; }
        foreach (var (name, measure) in columns)
        {
            column(JsonValue.Create(name), $"{at}/columns/{name}");
            if (EntityJson.Str(measure) is not { } of || !Measures.Contains(of)) errors.Add(new($"{at}/columns/{name}", "wrong-type", "Def_Err_Type", "A measure of simulate is one of: " + string.Join(", ", Measures) + "."));
        }
    }
}
