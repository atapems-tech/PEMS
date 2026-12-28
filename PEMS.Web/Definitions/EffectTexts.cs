using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The <c>texts</c> of an effect: names to a text in fa and en. The expressions of the effect that write rows (also a ledger row) read each as
/// <c>step.texts.name</c>, in the language of the user who takes the step, so a stored subject or note stands in the definition in both languages.</summary>
public static class EffectTexts
{
    public static Dictionary<string, object?> Of(JsonObject? texts, string culture)
        => (texts ?? []).ToDictionary(p => p.Key, p => ListOf(p.Value) switch
        {
            null => (object?)ValuesComputeStep.TextIn(p.Value, culture),
            JsonObject list => Of(list, culture),
            _ => null,   // the name of a field without choices
        }, StringComparer.Ordinal);

    private static JsonNode? ListOf(JsonNode? text) => (text as JsonObject)?["texts"];

    /// <summary><paramref name="texts"/> with the choices of every named field filled in (<see cref="ParameterSettings"/>).</summary>
    public static async Task<JsonObject?> FilledAsync(IServiceProvider services, JsonObject? texts, CancellationToken ct)
        => texts?.Any(p => ListOf(p.Value) is not null) == true ? await new ParameterSettings(services).FilledAsync(texts, ct) as JsonObject : texts;

    /// <summary>The shape: 1 to 20 names (letters and digits), each a text in fa and en or the choices of a field.</summary>
    public static void Check(JsonObject effect, string at, List<DefinitionFieldError> errors)
    {
        if (effect["texts"] is not { } node) return;
        if (node is not JsonObject { Count: > 0 and <= 20 } texts
            || texts.Any(p => !RecordLookups.IsName(p.Key) || !(IsInBoth(p.Value) || ParameterSettings.IsNamed(Str(ListOf(p.Value))))))
            errors.WrongType(at + "/texts",
                "texts is 1 to 20 names, each a text in fa and en or { \"texts\": \"module.model.field\" }, read as step.texts.name.");
    }
}
