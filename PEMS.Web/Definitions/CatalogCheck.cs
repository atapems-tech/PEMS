using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// The parameters of a part held against what the catalog declares for it: every name is declared, the required ones are there, and each value has its declared
/// type or is one of its listed values. It goes as deep as the catalog does. A part checks only what its own rules add.
/// </summary>
public static class CatalogCheck
{
    private const int MaxDepth = 12;

    /// <summary>What a handler or provider says about its parameters, then what the catalog adds at places it did not name.</summary>
    public static IReadOnlyList<DefinitionFieldError> With(IReadOnlyList<DefinitionFieldError> own, string key, JsonObject? parameters)
    {
        if (!DefinitionCatalog.InputKeys.Contains(key) || parameters is null) return own;
        var errors = new List<DefinitionFieldError>();
        Check(DefinitionCatalog.Root["inputs"]![key], parameters, "", errors, 0);
        var named = own.Select(e => e.Pointer).ToHashSet(StringComparer.Ordinal);
        return [.. own, .. errors.Where(e => named.Add(e.Pointer))];
    }

    private static void Check(JsonNode? declared, JsonNode? value, string at, List<DefinitionFieldError> errors, int depth)
    {
        if (value is null || depth > MaxDepth || Followed(declared) is not { } schema) return;
        if (Types(schema["type"]) is { Count: > 0 } types && !types.Any(t => Is(value, t)))
        {
            errors.WrongType(at, $"A value of type {string.Join(" or ", types)} is expected.");
            return;
        }
        if (schema["enum"] is JsonArray values && !values.Any(v => JsonNode.DeepEquals(v, value)))
            errors.WrongType(at, "One of these values is expected: " + string.Join(", ", values) + ".");
        if (value is JsonObject given) Members(schema, given, at, errors, depth);
        else if (value is JsonArray list && schema["items"] is { } item)
            for (var i = 0; i < list.Count; i++) Check(item, list[i], $"{at}/{i}", errors, depth + 1);
    }

    private static void Members(JsonObject schema, JsonObject given, string at, List<DefinitionFieldError> errors, int depth)
    {
        var properties = schema["properties"] as JsonObject;
        var others = schema["additionalProperties"];
        if (properties is null && others is not JsonObject) return;   // the catalog does not say what is in it
        foreach (var (name, value) in given)
        {
            var place = $"{at}/{JsonPointer.Escape(name)}";
            if (properties?[name] is { } line) Check(line, value, place, errors, depth + 1);
            else if (others is JsonObject any) Check(any, value, place, errors, depth + 1);
            else if (!On(others)) errors.Unknown(place, $"'{name}' is not an input here.");
        }
        var required = EntityJson.Names(schema["required"])
            .Concat((properties ?? []).Where(p => p.Value is JsonObject line && On(line["required"])).Select(p => p.Key));
        foreach (var name in required.Where(n => given[n] is null)) errors.Required($"{at}/{name}", $"{name} is required.");
    }

    private static JsonObject? Followed(JsonNode? schema)
    {
        for (var hop = 0; hop < 8 && schema is JsonObject o && Str(o["$ref"]) is { } reference; hop++)
            schema = JsonPointer.Resolve(DefinitionCatalog.Root, reference[1..]);
        return schema as JsonObject;
    }

    private static List<string> Types(JsonNode? type) => type is JsonArray several ? EntityJson.Names(several).ToList() : Str(type) is { } one ? [one] : [];

    private static bool Is(JsonNode value, string type) => (value.GetValueKind(), type) switch
    {
        (JsonValueKind.Object, "object") or (JsonValueKind.Array, "array") or (JsonValueKind.String, "string") or (JsonValueKind.Number, "number") => true,
        (JsonValueKind.True or JsonValueKind.False, "boolean") => true,
        (JsonValueKind.Number, "integer") => WholeNumber(value) is not null,
        _ => false,
    };
}
