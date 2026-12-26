using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1269, SCRUM-88: the picture of a flow, from its own definition: one box per status, one arrow per step, a status as many rows below the first one as it is steps away from it. A step from
/// several statuses is an arrow from each; a step that stays where it is has none. Pure.
/// </summary>
public static class FlowPicture
{
    private static readonly TranslatableText Title = TranslatableText.Of(("en", "The statuses of the flow and the steps between them"), ("fa", "وضعیت‌های گردش‌کار و گام‌های میان آن‌ها"));
    private static readonly TranslatableText Apart = TranslatableText.Of(("en", "No step leads here"), ("fa", "هیچ گامی به اینجا نمی‌رسد"));

    public static LayeredDiagramOptions Of(JsonObject flow, CultureInfo culture)
    {
        var statuses = (flow["statuses"] as JsonArray ?? []).OfType<JsonObject>().Where(s => EntityJson.Str(s["slug"]) is not null).DistinctBy(s => EntityJson.Str(s["slug"])).ToDictionary(s => EntityJson.Str(s["slug"])!, StringComparer.Ordinal);
        var steps = (flow["transitions"] as JsonArray ?? []).OfType<JsonObject>().SelectMany(t => Arrows(t, culture)).Where(a => statuses.ContainsKey(a.From) && statuses.ContainsKey(a.To)).ToList();
        var first = statuses.FirstOrDefault(s => DefinitionChecks.On(s.Value["initial"])).Key ?? statuses.Keys.FirstOrDefault();
        var depth = Depths(first, steps);
        var last = depth.Count == 0 ? 0 : depth.Values.Max();
        var layers = Enumerable.Range(0, last + 1).Select(n => new DiagramLayer { Key = Layer(n), Title = Numbered(n + 1) }).ToList();
        if (statuses.Keys.Any(s => !depth.ContainsKey(s))) layers.Add(new DiagramLayer { Key = Layer(last + 1), Title = Apart });
        return new LayeredDiagramOptions
        {
            Id = "flow", Title = Title, Layers = layers, Links = steps,
            Nodes = statuses.Select(s => new DiagramNode
            {
                Id = s.Key, Layer = Layer(depth.GetValueOrDefault(s.Key, last + 1)), Label = PageRenderer.TextOf(s.Value["title"], culture) ?? s.Key,
                Tone = ToneOf(s.Value, s.Key == first),
            }).ToList(),
        };
    }

    /// <summary>SCRUM-1419: the colour a status names; without one the first is primary and an end is success.</summary>
    public static string? ToneOf(JsonObject status, bool first)
        => EntityJson.Str(status["tone"]) ?? (first ? "primary" : DefinitionChecks.On(status["final"]) ? "success" : null);

    private static string Layer(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static TranslatableText Numbered(int n) => TranslatableText.Of(("en", $"Step {n}"), ("fa", $"گام {n}"));

    private static IEnumerable<DiagramLink> Arrows(JsonObject step, CultureInfo culture)
    {
        if (EntityJson.Str(step["to"]) is not { } to) return [];
        var from = step["from"] is JsonArray many ? many.Select(EntityJson.Str) : [EntityJson.Str(step["from"])];
        var label = PageRenderer.TextOf(step["title"], culture) ?? EntityJson.Str(step["slug"]);
        return from.OfType<string>().Where(f => f != to).Select(f => new DiagramLink { From = f, To = to, Label = label });
    }

    /// <summary>How many steps every status is away from <paramref name="first"/>; a status no step reaches is not there.</summary>
    private static Dictionary<string, int> Depths(string? first, IReadOnlyList<DiagramLink> steps)
    {
        var depth = new Dictionary<string, int>(StringComparer.Ordinal);
        if (first is null) return depth;
        depth[first] = 0;
        var next = new Queue<string>([first]);
        while (next.TryDequeue(out var at))
            foreach (var step in steps.Where(s => s.From == at && depth.TryAdd(s.To, depth[at] + 1))) next.Enqueue(step.To);
        return depth;
    }
}
