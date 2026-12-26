using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1445: what every registered action handler, grid provider and options provider has: its key, who may use it and the check of its parameters. With <paramref name="inputs"/> a parameter the
/// catalog does not declare is refused before <see cref="Check"/> looks at the values.
/// </summary>
public abstract class DefinitionHandler(string key, CatalogInputs? inputs = null)
{
    public string Key { get; } = key;

    /// <summary>Any signed-in user, unless a handler names roles; the permission of the definition and the handler's own access gate still decide.</summary>
    public virtual IReadOnlyCollection<string>? AllowedRoles => null;

    public virtual IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (inputs is not null) errors.ExpectOnly(parameters, inputs, "", $"a parameter of {Key}");
        Check(parameters, errors);
        return errors;
    }

    protected virtual void Check(JsonObject? parameters, List<DefinitionFieldError> errors) { }
}
