using System.Collections.Concurrent;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// The pieces a module writes once for all its models, flows and screens (the section <c>shared</c> of the module): any container says
/// <c>{ "use": "module.name" }</c>. Inside such a piece another piece is named with its module too. A reader that has the modules at hand gives them; else the
/// published ones count, and a piece no published module has is the one the program ships, so an update may bring a piece and its first use together.
/// </summary>
public sealed class ModulePieces
{
    private static readonly ConcurrentDictionary<string, string> Shipped = new(StringComparer.Ordinal);
    private static volatile ModulePieces _published = new();
    private readonly Dictionary<string, string> _pieces = new(StringComparer.Ordinal);   // as text: a parsed node is not safe for several readers

    /// <summary>The pieces of the <paramref name="payload"/> of a module container.</summary>
    public void Add(string module, JsonObject payload)
    {
        if (payload[SharedPieces.Section] is not JsonObject shared) return;
        foreach (var (name, piece) in shared)
            if (piece is not null) _pieces[module + "." + name] = piece.ToJsonString();
    }

    /// <summary>These are the pieces of the published modules from now on.</summary>
    public void Publish() => _published = this;

    /// <summary>These pieces are shipped with the program.</summary>
    public void Ship()
    {
        foreach (var (name, piece) in _pieces) Shipped[name] = piece;
    }

    /// <summary>The piece <paramref name="name"/> (<c>module.name</c>): of <paramref name="given"/>, else published, else shipped; null when no module
    /// has it.</summary>
    public static JsonNode? Find(string name, ModulePieces? given)
        => (given?._pieces.GetValueOrDefault(name) ?? _published._pieces.GetValueOrDefault(name) ?? Shipped.GetValueOrDefault(name)) is { } text
            ? JsonNode.Parse(text) : null;
}
