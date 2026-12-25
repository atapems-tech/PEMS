using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>What the parameter checks of the entity providers and handlers share: one line per kind of error, and the entries of a list with their place.</summary>
internal static class EntityChecks
{
    public static DefinitionFieldError Wrong(string at, string message) => new(at, "wrong-type", "Def_Err_Type", message);
    public static DefinitionFieldError Required(string at, string message) => new(at, "required", "Def_Err_Required", message);
    public static DefinitionFieldError NotReadable(string at, string message) => new(at, "not-readable", "Def_Err_NotReadable", message);
    public static DefinitionFieldError NotExposed(string at, string message) => new(at, "not-exposed", "Def_Err_NotReadable", message);
    public static DefinitionFieldError NotWritable(string at, string message) => new(at, "not-writable", "Def_Err_NotWritable", message);
    public static DefinitionFieldError UnknownField(string at, string message) => new(at, "unknown-field", "Def_Err_UnknownField", message);
    public static DefinitionFieldError UnknownEntity(string at, string message) => new(at, "unknown-entity", "Def_Err_UnknownEntity", message);

    /// <summary>The error of parameters whose <c>entity</c> is not registered.</summary>
    public static DefinitionFieldError NoEntity(EntityCatalog catalog) => UnknownEntity("/entity", $"parameters.entity must be one of: {string.Join(", ", catalog.Names)}.");

    /// <summary>The objects of a list, each with its place; an entry that is no object is an error (<paramref name="message"/>). Nothing for a node that is no list.</summary>
    public static IEnumerable<(JsonObject Item, string At)> Objects(JsonNode? list, string at, string message, List<DefinitionFieldError> errors)
    {
        if (list is not JsonArray entries) yield break;
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i] is JsonObject item) yield return (item, $"{at}/{i}");
            else errors.Add(Wrong($"{at}/{i}", message));
        }
    }

    /// <summary>Whether a definition may set the property of this name: it exists, is no secret and its type can be read from a text.</summary>
    public static bool Settable(EntityRegistration entity, string name) => entity.ClrType.GetProperty(name) is { } property && !property.IsSecret() && EntityJson.Supported(property.PropertyType);
}
