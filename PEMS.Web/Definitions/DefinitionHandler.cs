using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>What every registered action handler, grid provider and options provider has: its key, who may use it and the check of its parameters.</summary>
public abstract class DefinitionHandler(string key)
{
    public string Key { get; } = key;

    /// <summary>Any signed-in user, unless a handler names roles; the permission of the definition and the handler's own access gate still decide.</summary>
    public virtual IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>What the handler itself asks of its parameters (<see cref="Check"/>), then what the catalog says about them (names, types, words,
    /// limits).</summary>
    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
        => CatalogCheck.With(OwnErrors(parameters), (this is IActionHandler ? "action:" : "source:") + Key, parameters);

    /// <summary>What the handler itself asks: for one that is built on it, and for a run, which takes what was published before the catalog said
    /// more.</summary>
    internal IReadOnlyList<DefinitionFieldError> OwnErrors(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        Check(parameters, errors);
        return errors;
    }

    protected virtual void Check(JsonObject? parameters, List<DefinitionFieldError> errors) { }
}
