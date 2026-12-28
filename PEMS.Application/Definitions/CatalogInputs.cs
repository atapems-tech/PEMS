using System.Collections;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>One input as the catalog declares it: its name, its editor type (<see cref="DefinitionValueTypes"/>; empty when the catalog leaves it open),
/// whether it is required, its default and its description in en and fa.</summary>
public sealed record CatalogInput(string Name, string Type, bool Required, JsonNode? Default, string DescriptionEn, string DescriptionFa);

/// <summary>The inputs of one engine part, read from <c>inputs</c> of the definition catalog (<see cref="DefinitionCatalog"/>).</summary>
public sealed class CatalogInputs : IReadOnlyCollection<string>
{
    private readonly Dictionary<string, CatalogInput> _byName;
    private readonly List<string> _names;

    internal CatalogInputs(string key, IEnumerable<CatalogInput> inputs)
    {
        Key = key;
        _byName = new Dictionary<string, CatalogInput>(StringComparer.Ordinal);
        _names = [];
        foreach (var input in inputs)
            if (_byName.TryAdd(input.Name, input)) _names.Add(input.Name);
    }

    /// <summary>The inputs of <paramref name="key"/>; an <see cref="InvalidOperationException"/> when the catalog does not declare the key (a part must declare
    /// its inputs before it reads them).</summary>
    public static CatalogInputs Of(string key) => DefinitionCatalog.Inputs(key);

    public string Key { get; }
    public int Count => _names.Count;

    /// <summary>Whether the catalog declares <paramref name="name"/> for this part (names are case sensitive).</summary>
    public bool Contains(string? name) => name is not null && _byName.ContainsKey(name);

    public CatalogInput? this[string name] => _byName.GetValueOrDefault(name);

    /// <summary>Every declared line, in the catalog's order.</summary>
    public IEnumerable<CatalogInput> Lines => _names.Select(n => _byName[n]);

    /// <summary>The names in <paramref name="node"/> the catalog does not declare for this part, in the node's order.</summary>
    public IEnumerable<string> Unknown(JsonObject node) => node.Select(p => p.Key).Where(k => !_byName.ContainsKey(k));

    /// <summary>An error for each of them; <paramref name="what"/> names what it is not ("a property of a page").</summary>
    public IEnumerable<DefinitionFieldError> Refused(JsonObject? node, string at, string what = "a property here")
        => Unknown(node ?? []).Select(name => DefinitionFieldError.Unknown($"{at}/{name}", $"'{name}' is not {what}."));

    public IEnumerator<string> GetEnumerator() => _names.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
