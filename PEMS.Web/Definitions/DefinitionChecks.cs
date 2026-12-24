global using static PEMS.Web.Definitions.DefinitionChecks;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1379: what every engine needs to read and check a part of a definition: a text in both languages, a yes/no value, the shapes of a value and the refusals of a wrong one at its pointer.</summary>
internal static class DefinitionChecks
{
    public static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    /// <summary>True only for the value true; a missing value or another one is off.</summary>
    public static bool On(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var on) && on;

    public static int? WholeNumber(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var number) ? number : null;

    public static decimal? Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<decimal>(out var number) ? number : null;

    public static bool IsYesNo(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out _);

    public static bool IsTextList(JsonNode? node) => node is JsonArray a && a.All(x => !string.IsNullOrWhiteSpace(EntityJson.Str(x)));

    public static bool IsTextMap(JsonNode? node) => node is JsonObject o && o.All(x => EntityJson.Str(x.Value) is not null);

    public static bool IsLocalPath(JsonNode? node) => EntityJson.Str(node) is { } path && path.StartsWith('/') && !path.StartsWith("//");

    public static void WrongType(this List<DefinitionFieldError> errors, string at, string message) => errors.Add(new(at, "wrong-type", "Def_Err_Type", message));

    public static void Required(this List<DefinitionFieldError> errors, string at, string message) => errors.Add(new(at, "required", "Def_Err_Required", message));

    public static void OutOfRange(this List<DefinitionFieldError> errors, string at, string message) => errors.Add(new(at, "range", "Def_Err_Range", message));

    public static void Unknown(this List<DefinitionFieldError> errors, string at, string message) => errors.Add(new(at, "unknown-property", "Def_Err_UnknownProperty", message));

    public static void NotExposed(this List<DefinitionFieldError> errors, string at, string message) => errors.Add(new(at, "not-exposed", "Def_Err_NotReadable", message));

    /// <summary>Refuses a value that is given and is not <paramref name="right"/>; a missing one is fine.</summary>
    public static void Expect(this List<DefinitionFieldError> errors, JsonNode? node, Func<JsonNode, bool> right, string at, string message)
    {
        if (node is not null && !right(node)) errors.WrongType(at, message);
    }

    /// <summary>Refuses a whole number that is given and is not between <paramref name="min"/> and <paramref name="max"/>.</summary>
    public static void ExpectRange(this List<DefinitionFieldError> errors, JsonNode? node, int min, int max, string at, string message)
    {
        if (node is not null && !(WholeNumber(node) is { } number && number >= min && number <= max)) errors.OutOfRange(at, message);
    }

    /// <summary>The value is the name of one field.</summary>
    public static void ExpectField(this List<DefinitionFieldError> errors, JsonNode? node, string at)
    {
        if (EntityJson.Str(node) is { } name) RecordFields.CheckNames([name], at, errors);
        else errors.WrongType(at, "This is a field name.");
    }

    /// <summary>The value is a list of field names.</summary>
    public static void ExpectFields(this List<DefinitionFieldError> errors, JsonNode? node, string at)
    {
        if (node is JsonArray) RecordFields.CheckNames(EntityJson.Names(node), at, errors);
        else errors.WrongType(at, "This is a list of field names.");
    }

    /// <summary>The name of one field, when it is given.</summary>
    public static void ExpectOptionalField(this List<DefinitionFieldError> errors, JsonNode? node, string at)
    {
        if (node is not null) errors.ExpectField(node, at);
    }

    /// <summary>A list of field names, when it is given.</summary>
    public static void ExpectOptionalFields(this List<DefinitionFieldError> errors, JsonNode? node, string at)
    {
        if (node is not null) errors.ExpectFields(node, at);
    }

    public static void ExpectRedirect(this List<DefinitionFieldError> errors, JsonObject parameters)
    {
        if (parameters["redirect"] is { } node && !IsLocalPath(node)) errors.Add(new("/redirect", "invalid-redirect", "Def_Err_Redirect", "redirect must be a local path."));
    }
}
