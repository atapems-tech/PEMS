using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// stages that several rows-pipelines run alike stand once, in one of them or in a source of their own: <c>"stages": [ { "union": { ... } }, { "stages":
/// "order-lines-shown" } ]</c> runs the stages of the source <c>order-lines-shown</c> in that place, never its rows. They are put in before the settings and
/// texts, so a shared stage may name those too. A shared list holds no shared list itself.
/// </summary>
public sealed partial class ParameterSettings
{
    /// <summary>The <paramref name="parameters"/> with their shared stages put in: what a run reads, and what the access check must see, as a shared stage may
    /// read a source of its own. A list that is not there stays named; the pipeline then refuses to run and its access check says no.</summary>
    public async Task<JsonNode?> WithStagesAsync(JsonNode? parameters, CancellationToken ct)
    {
        var shared = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
        foreach (var source in SharedStages(parameters))
            if (await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync("data-source", source, "core", ct) is { } found
                && StagesOf(JsonNode.Parse(found.PayloadJson)) is { } stages) shared[source] = stages;
        return shared.Count == 0 ? parameters : WithStages(parameters!, source => shared.GetValueOrDefault(source));
    }

    /// <summary>The sources whose stages the <paramref name="parameters"/> of a rows-pipeline take.</summary>
    public static IReadOnlyList<string> SharedStages(JsonNode? parameters)
        => ((parameters as JsonObject)?["stages"] as JsonArray ?? []).Select(Shared).OfType<string>().Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The stages of the payload of a rows-pipeline; null when it has none.</summary>
    public static JsonArray? StagesOf(JsonNode? payload) => (payload as JsonObject)?["parameters"]?["stages"] as JsonArray;

    /// <summary>A copy of <paramref name="parameters"/> with the stages <paramref name="stages"/> gives in the place of each shared list. Pure.</summary>
    public static JsonNode WithStages(JsonNode parameters, Func<string, JsonArray?> stages)
    {
        var filled = (JsonObject)parameters.DeepClone();
        filled["stages"] = new JsonArray(((JsonArray)parameters["stages"]!)
            .SelectMany(s => Shared(s) is { } source && stages(source) is { } shared ? shared.AsEnumerable() : [s]).Select(s => s?.DeepClone()).ToArray());
        return filled;
    }

    private static string? Shared(JsonNode? stage) => stage is JsonObject { Count: 1 } one ? Str(one["stages"]) : null;
}
