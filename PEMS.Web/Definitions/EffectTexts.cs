using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1426: the <c>texts</c> of a create-record or update-records effect: names to a text in fa and en. The expressions of the effect read each as <c>step.texts.name</c>, in the language of
/// the user who takes the step, so a stored subject or note stands in the definition in both languages; <c>fillTokens(step.texts.name, 'number', record['number'])</c> puts values into it.
/// A name may stand for the choices of a field, <c>"result": { "texts": "shop.order.result" }</c>: <c>step.texts.result[record.result]</c> is the title of the value the record holds.
/// </summary>
public static class EffectTexts
{
    /// <summary>What <c>step.texts</c> reads for <paramref name="texts"/> in <paramref name="culture"/>.</summary>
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
        if (node is not JsonObject { Count: > 0 and <= 20 } texts || texts.Any(p => !RecordLookups.IsName(p.Key) || !(KindChecks.IsText(p.Value) || ParameterSettings.IsNamed(KindChecks.Str(ListOf(p.Value))))))
            errors.Add(new(at + "/texts", "wrong-type", "Def_Err_Type", "texts is 1 to 20 names, each a text in fa and en or { \"texts\": \"module.model.field\" }, read as step.texts.name."));
    }
}
