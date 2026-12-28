using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>What a field of a model says to the input a form gives it: a written line of a form (<see cref="ModelFieldLines.FormField"/>) and the derived
/// form of the model ask the same. tools/unify/section_sources.py (<c>form_field</c>) holds the same rules.</summary>
public sealed record FieldInput(string Name, string Type, JsonNode? Label)
{
    private static readonly Dictionary<string, string> Kinds = new(StringComparer.Ordinal)
    {
        ["number"] = "number", ["decimal"] = "number", ["date"] = "date", ["datetime"] = "dateTime", ["bool"] = "checkbox", ["lookup"] = "select",
        ["choice"] = "select", ["user"] = "select",
    };

    public const string Select = "select", Long = "textarea";

    public bool Multiline { get; init; }

    /// <summary>The field has choices of its own; <see cref="Open"/>: a new word may be typed beside them.</summary>
    public bool Listed { get; init; }
    public bool Open { get; init; }

    /// <summary>The model or the field whose choices are offered; null when the form lists them itself, or there are none.</summary>
    public string? Choices { get; init; }

    public bool Required { get; init; }
    public JsonNode? MaxLength { get; init; }
    public JsonNode? Min { get; init; }
    public JsonNode? Max { get; init; }

    /// <summary>The line of the form; what the field does not say is null. At the address of the model (<paramref name="ofModel"/>) a user is typed.</summary>
    public JsonObject Line(bool ofModel)
    {
        var (closed, typed) = (Listed && !Open, ofModel && Type == "user");
        return new()
        {
            ["name"] = Name, ["label"] = Label?.DeepClone(),
            ["kind"] = closed ? Select : Type == "text" && Multiline ? Long : typed ? "text" : Kinds.GetValueOrDefault(Type, "text"),
            ["optionsFrom"] = ModelTargets.IsPlatform(Choices) ? null : ModelFieldLines.OptionsOf(Choices), ["required"] = Required ? true : null,
            ["maxLength"] = typed ? 256 : MaxLength?.DeepClone(), ["min"] = Min?.DeepClone(), ["max"] = Max?.DeepClone(),
        };
    }
}
