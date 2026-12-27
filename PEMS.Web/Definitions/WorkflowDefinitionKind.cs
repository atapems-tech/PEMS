using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// The <c>workflow</c> definition kind: the flow of a model, or one beside a record (statuses and transitions by slug, <see cref="SlugWorkflowShape"/>). SCRUM-1399: the document of the engine
/// before it (stages and transitions by key) is refused; one that is stored does not run (<see cref="Runs"/>).
/// </summary>
public sealed class WorkflowDefinitionKind : IDefinitionKind
{
    public string Key => "workflow";

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
        => JsonNode.Parse(payloadJson) is not JsonObject root ? [new("", "wrong-type", "Def_Err_Type", "A workflow is an object.")]
            : SlugWorkflowShape.IsSlugShape(root) ? SlugWorkflowShape.Validate((JsonObject)ParameterSettings.Filled(root, (_, _) => 1))
            : [new("/statuses", "required", "Def_Err_Required", "A workflow has its statuses and transitions by slug.")];

    /// <summary>SCRUM-1255: the models the effects of a workflow create records of.</summary>
    public IReadOnlyList<DefinitionRef> References(string payloadJson)
        => JsonNode.Parse(payloadJson) is JsonObject root && SlugWorkflowShape.IsSlugShape(root) ? SlugWorkflowShape.References(root) : [];

    public bool Runs(string key, string payloadJson)
        => JsonNode.Parse(payloadJson) is JsonObject root && root["statuses"] is JsonArray statuses && statuses.OfType<JsonObject>().Any(s => s.ContainsKey("slug"));
}
