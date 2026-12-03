using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1030 (ADR-0017): the switch of a module as a definition: <c>module/core/{module}.json</c>, key = the module key, payload <c>{ "enabled": true | false }</c>.
/// <see cref="ModuleSwitch"/> reads the published ones; an administrator switches a module by publishing its definition (no setting in env).
/// </summary>
public sealed class ModuleDefinitionKind : IDefinitionKind
{
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal) { "enabled" };

    public string Key => ModuleSwitch.Kind;

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A module definition is an object.")];
        var errors = new List<DefinitionFieldError>();
        KindChecks.UnknownProperties(root, "", Properties, errors);
        if (root["enabled"] is not JsonValue v || !v.TryGetValue<bool>(out _)) errors.Add(new("/enabled", "required", "Def_Err_Required", "enabled is true (the module is on) or false (its definitions are hidden)."));
        return errors;
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];
}
