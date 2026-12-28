using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>What the parameter checks of the entity providers and handlers share, beside <see cref="DefinitionChecks"/>.</summary>
internal static class EntityChecks
{
    public static void NotReadable(this List<DefinitionFieldError> errors, string at, string message)
        => errors.Add(new(at, "not-readable", "Def_Err_NotReadable", message));
    public static void NotWritable(this List<DefinitionFieldError> errors, string at, string message)
        => errors.Add(new(at, "not-writable", "Def_Err_NotWritable", message));

    /// <summary>The error of parameters whose <c>entity</c> is not registered.</summary>
    public static DefinitionFieldError NoEntity(EntityCatalog catalog)
        => new("/entity", "unknown-entity", "Def_Err_UnknownEntity", $"parameters.entity must be one of: {string.Join(", ", catalog.Names)}.");

    /// <summary>Whether a definition may set the property of this name: it exists, is no secret and its type can be read from a text.</summary>
    public static bool Settable(EntityRegistration entity, string name) => entity.ClrType.GetProperty(name) is { } property && !property.IsSecret()
        && EntityJson.Supported(property.PropertyType);
}
