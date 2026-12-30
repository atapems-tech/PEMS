using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>The steps the links of a part name (<c>step</c>) against the workflow the part reads (<c>openSteps</c>). A step the workflow does not have looks
/// like a closed one, so the link would be hidden from everybody without a word.</summary>
public static class StepNames
{
    private const string Binding = "openSteps", Address = "/d/", Workflow = ".workflow";

    /// <summary>The model whose workflow the part reads; null when it reads none, or another source.</summary>
    public static string? FlowOf(JsonObject? bindings)
        => Str((bindings?[Binding] as JsonObject)?["source"])?.Split('?')[0] is { } source && source.Length > Address.Length + Workflow.Length
            && source.StartsWith(Address, StringComparison.Ordinal) && source.EndsWith(Workflow, StringComparison.Ordinal)
            ? source[Address.Length..^Workflow.Length] : null;

    /// <summary>The steps of <paramref name="blocks"/> the workflow <paramref name="flowJson"/> does not have, each with the place of its block.</summary>
    public static IEnumerable<(int Block, string Step)> Unknown(JsonNode? blocks, string flowJson)
    {
        var steps = ((JsonNode.Parse(flowJson) as JsonObject)?["transitions"] as JsonArray ?? []).Select(t => Str((t as JsonObject)?["slug"])).ToHashSet();
        return (blocks as JsonArray ?? []).SelectMany((block, i) => (Str((block as JsonObject)?["step"]) ?? "")
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(s => !steps.Contains(s)).Select(s => (i, s)));
    }

    /// <summary>The unknown steps of the pages of a container whose workflow stands in it too.</summary>
    public static IReadOnlyList<DefinitionFieldError> Problems(IReadOnlyList<SectionedDefinition> held)
    {
        var flows = held.Where(d => d.Kind == DefinitionSections.Flow).GroupBy(d => d.Key).ToDictionary(g => g.Key, g => g.First().PayloadJson);
        var found = new List<DefinitionFieldError>();
        if (flows.Count == 0) return found;
        foreach (var page in held.Where(d => d.Kind == "page" && d.PayloadJson.Contains(Binding, StringComparison.Ordinal)))
            foreach (var (part, at) in Holders(JsonNode.Parse(page.PayloadJson), "", "bindings"))
                if (FlowOf(part["bindings"] as JsonObject) is { } key && flows.TryGetValue(key, out var flow))
                    found.AddRange(Unknown((part["inputs"] as JsonObject)?["blocks"], flow).Select(u => DefinitionFieldError.Told(
                        page.At($"{at}/inputs/blocks/{u.Block}/step"), "unknown-step", "Def_Err_UnknownField", InBoth("page.unknownStep", key, u.Step))));
        return found;
    }

    /// <summary>The objects of a page that hold <paramref name="property"/>, each with its place.</summary>
    internal static IEnumerable<(JsonObject Part, string At)> Holders(JsonNode? node, string at, string property) => node switch
    {
        JsonObject o => (o.ContainsKey(property) ? new[] { (o, at) } : [])
            .Concat(o.SelectMany(p => Holders(p.Value, at + "/" + DefinitionSections.Escape(p.Key), property))),
        JsonArray list => list.SelectMany((item, i) => Holders(item, $"{at}/{i}", property)),
        _ => [],
    };
}
