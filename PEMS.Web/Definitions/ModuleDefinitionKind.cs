using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1030 (ADR-0017): the switch of a module as a definition: <c>module/core/{module}.json</c>, key = the module key, payload <c>{ "enabled": true | false }</c>.
/// <see cref="ModuleSwitch"/> reads the published ones; an administrator switches a module by publishing its definition (no setting in env).
/// SCRUM-1252 (design §3.4c): a module of the redesign keeps the same kind and key (its slug) and may also carry <c>order</c> (its place in the menu) and <c>license</c> (the licence key that
/// switches it on); publishing it creates its SQL schema (<see cref="ModelSchemaOnPublish"/>).
/// </summary>
public sealed class ModuleDefinitionKind : IDefinitionKind
{
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal) { "enabled", "order", "license" };

    public string Key => ModuleSwitch.Kind;

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A module definition is an object.")];
        var errors = new List<DefinitionFieldError>();
        KindChecks.UnknownProperties(root, "", Properties, errors);
        if (root["enabled"] is not JsonValue v || !v.TryGetValue<bool>(out _)) errors.Add(new("/enabled", "required", "Def_Err_Required", "enabled is true (the module is on) or false (its definitions are hidden)."));
        if (root["order"] is { } order && (order is not JsonValue o || !o.TryGetValue<int>(out var n) || n < 0)) errors.Add(new("/order", "wrong-type", "Def_Err_Type", "order is a whole number, 0 or more."));
        if (root["license"] is { } license && (KindChecks.Str(license) is not { Length: > 0 and <= 100 })) errors.Add(new("/license", "wrong-type", "Def_Err_Type", "license is the licence key of the module (at most 100 characters)."));
        return errors;
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];
}
