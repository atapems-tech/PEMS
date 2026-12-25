using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1399: the stages an installation changed in an old workflow, carried one by one by the rule of a customized container (<see cref="DefinitionMembers.Upgrade"/>): a stage with the steps that
/// leave it is one member. What nobody changed since it was shipped is the product's; a changed one is tried in the delivered flow, and one that does not fit is left out and told. Pure.
/// </summary>
public static class LegacyFlowStages
{
    /// <summary>
    /// The delivered flow with the stages that differ between <paramref name="was"/> (the version shipped before, laid over it) and <paramref name="mine"/> (the one in force); null when nothing
    /// is carried. <paramref name="problem"/> answers what is wrong with a flow, or null.
    /// </summary>
    public static (JsonObject? Flow, IReadOnlyList<string> Left) Carry(JsonObject delivered, JsonObject was, JsonObject mine, Func<JsonObject, string?> problem)
    {
        var flow = (JsonObject)delivered.DeepClone();
        var waiting = Items(mine, "statuses").Select(s => Slug(s)!).Where(s => !JsonNode.DeepEquals(Member(was, s), Member(mine, s))).ToList();
        for (var fitted = true; fitted;)   // a stage may lead to one that is added after it
        {
            fitted = false;
            foreach (var stage in waiting.ToList())
            {
                var trial = Put(flow, mine, stage);
                if (Refusal(trial, stage, problem) is not null) continue;
                (flow, fitted) = (trial, true);
                waiting.Remove(stage);
            }
        }
        // stages that need each other fit only together
        var together = waiting.Aggregate(flow, (f, stage) => Put(f, mine, stage));
        if (waiting.All(stage => Refusal(together, stage, problem) is null)) { flow = together; waiting.Clear(); }

        var order = Items(mine, "statuses").Select(Slug).ToList();
        if (!order.SequenceEqual(Items(was, "statuses").Select(Slug)))
            flow["statuses"] = new JsonArray(Items(flow, "statuses").OrderBy(s => order.IndexOf(Slug(s))).Select(s => s.DeepClone()).ToArray());
        return (JsonNode.DeepEquals(flow, delivered) ? null : flow,
            waiting.Select(s => $"the changes of the stage '{EntityJson.Str(Find(mine, "statuses", s)!["title"]?["en"]) ?? s}': {Refusal(Put(flow, mine, s), s, problem)}").ToList());
    }

    internal static IEnumerable<JsonObject> Items(JsonObject flow, string list) => (flow[list] as JsonArray ?? []).OfType<JsonObject>();
    internal static string? Slug(JsonObject item) => EntityJson.Str(item["slug"]);
    internal static bool Leaves(JsonObject step, string status) => (step["from"] as JsonArray ?? []).Any(f => EntityJson.Str(f) == status);

    /// <summary>False for a step a page takes on its own: it was none of the old workflow.</summary>
    internal static bool OfPeople(JsonObject step) => EntityJson.Str(step["by"]) != "step";

    private static JsonObject? Find(JsonObject flow, string list, string? slug) => Items(flow, list).FirstOrDefault(i => Slug(i) == slug);
    private static IEnumerable<JsonObject> Steps(JsonObject flow, string stage) => Items(flow, "transitions").Where(t => Leaves(t, stage));

    /// <summary>A stage as one member: the status and the steps that leave it.</summary>
    private static JsonArray Member(JsonObject flow, string stage) => new([Find(flow, "statuses", stage)?.DeepClone(), .. Steps(flow, stage).Select(t => t.DeepClone())]);

    private static string? Refusal(JsonObject flow, string stage, Func<JsonObject, string?> problem)
        => Steps(flow, stage).Any(OfPeople) ? problem(flow) : "nobody could leave it.";

    /// <summary><paramref name="flow"/> with the stage of <paramref name="mine"/>, the ends its steps reach, and where a running approval of an added stage goes on.</summary>
    private static JsonObject Put(JsonObject flow, JsonObject mine, string stage)
    {
        var result = (JsonObject)flow.DeepClone();
        var (statuses, steps) = ((JsonArray)result["statuses"]!, (JsonArray)result["transitions"]!);
        var own = Steps(mine, stage).ToList();
        foreach (var gone in Steps(result, stage).Where(t => own.All(o => Slug(o) != Slug(t))).ToList()) steps.Remove(gone);
        foreach (var step in own) Set(steps, step);
        Set(statuses, Find(mine, "statuses", stage)!);
        foreach (var end in own.Select(t => Find(mine, "statuses", EntityJson.Str(t["to"]))).OfType<JsonObject>().Where(s => s["final"] is not null && Find(result, "statuses", Slug(s)) is null).ToList())
            Set(statuses, end);
        TakePlaces(result["legacy"] as JsonObject, mine["legacy"] as JsonObject, result);
        TakePlaces(result["legacy"]?["stages"] as JsonObject, mine["legacy"]?["stages"] as JsonObject, result);
        return result;
    }

    /// <summary>The entries of <paramref name="theirs"/> that name a status the flow has now.</summary>
    private static void TakePlaces(JsonObject? places, JsonObject? theirs, JsonObject flow)
    {
        foreach (var (name, status) in theirs ?? [])
            if (places is not null && !places.ContainsKey(name) && EntityJson.Str(status) is { } slug && Find(flow, "statuses", slug) is not null) places[name] = slug;
    }

    /// <summary>Puts an item in place of the one with its slug, or behind the others.</summary>
    private static void Set(JsonArray list, JsonObject item)
    {
        var at = list.ToList().FindIndex(i => i is JsonObject o && Slug(o) == Slug(item));
        if (at < 0) list.Add(item.DeepClone());
        else list[at] = item.DeepClone();
    }
}
