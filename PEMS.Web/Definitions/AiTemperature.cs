using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The input <c>temperature</c> of the actions that ask the AI engine: how freely it words its answer, 0 to 1.</summary>
internal static class AiTemperature
{
    private const string Input = "temperature";
    private const double Usual = 0.2;

    public static void Check(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        if (parameters[Input] is { } given && Number(given) is not (>= 0 and <= 1))
            errors.Add(new("/" + Input, "out-of-range", "Def_Err_Range", "temperature is a number from 0 to 1."));
    }

    public static double Of(JsonObject parameters) => Number(parameters[Input]) ?? Usual;

    private static double? Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<double>(out var number) ? number : null;
}
