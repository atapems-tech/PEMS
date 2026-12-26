using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1417: which module a definition belongs to. A module lists its models, flows and screens in its <c>contents</c> section, wherever their keys start (the module of the letters lists the
/// screen <c>core.letters</c>); a container no module lists belongs to the module its key starts with. What a container holds belongs to the module of the container.
/// </summary>
public sealed class ModuleContents
{
    private readonly Dictionary<(string Kind, string Key), string> _listed = [];

    /// <summary>Each list of the section and the kind of the containers it names.</summary>
    public static readonly IReadOnlyDictionary<string, string> Lists = new Dictionary<string, string>(StringComparer.Ordinal)
        { ["models"] = DefinitionSections.Model, ["flows"] = DefinitionSections.Flow, ["screens"] = DefinitionSections.Screen };

    /// <summary>Reads the <c>contents</c> of a module container; the first module that lists a container has it.</summary>
    public void Add(string module, JsonObject payload)
    {
        if (payload["contents"] is not JsonObject contents) return;
        foreach (var (list, kind) in Lists)
            foreach (var item in contents[list] as JsonArray ?? [])
                if (item is JsonValue value && value.TryGetValue<string>(out var key)) _listed.TryAdd((kind, key), module);
    }

    /// <summary>The module of a container.</summary>
    public string ModuleOf(string containerKind, string containerKey) => _listed.GetValueOrDefault((containerKind, containerKey)) ?? containerKey.Split('.')[0];
}
