using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>Which module a definition belongs to: the one its key starts with, or the one that lists it.</summary>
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
                if (Str(item) is { } key) _listed.TryAdd((kind, key), module);
    }

    public string ModuleOf(string containerKind, string containerKey) => _listed.GetValueOrDefault((containerKind, containerKey)) ?? containerKey.Split('.')[0];
}
