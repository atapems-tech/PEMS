using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>The pieces a module writes once for all its models, flows and screens (the section <c>shared</c> of the module): any container says <c>{ "use":
/// "module.name" }</c>. A reader that has the modules at hand gives them; else the published ones count, and a piece no published module has is the one the
/// program ships, so an update may bring a piece and its first use together.</summary>
public sealed class ModulePieces
{
    /// <summary>The section of a module, and of a model, that says who may do what.</summary>
    public const string Access = "access";

    public const string Models = "models";

    private static readonly ConcurrentDictionary<string, string> Shipped = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, string?> ShippedAccess = new(StringComparer.Ordinal);
    private static volatile ModulePieces _published = new();
    private readonly Dictionary<string, string?> _access = new(StringComparer.Ordinal);   // by the key of the model; null: its module leaves it out
    private readonly HashSet<string> _deciding = new(StringComparer.Ordinal);   // the modules that say an access for their models
    private readonly Dictionary<string, string> _pieces = new(StringComparer.Ordinal);   // as text: a parsed node is not safe for several readers

    public void Add(string module, JsonObject payload)
    {
        foreach (var (name, piece) in payload[SharedPieces.Section] as JsonObject ?? [])
            if (piece is not null) _pieces[module + "." + name] = piece.ToJsonString();
        if (payload[Access] is not JsonObject groups) return;
        _deciding.Add(module);
        foreach (var group in groups.Select(g => g.Value).OfType<JsonObject>())
        {
            var access = new JsonObject(group.Where(p => p.Key != Models).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))).ToJsonString();
            foreach (var model in ModelsOf(group).Where(m => Has(module, payload, m))) _access.TryAdd(model, access);
        }
        foreach (var model in (payload["contents"]?[Models] as JsonArray ?? []).Select(Str).OfType<string>()) _access.TryAdd(model, null);
    }

    /// <summary>What a definition written out with these pieces depends on, as one short text: these, the published and the shipped ones.</summary>
    public string Basis()
    {
        var all = new StringBuilder();
        foreach (var pieces in new[] { this, _published })
        {
            foreach (var module in pieces._deciding.Order(StringComparer.Ordinal)) all.Append(module).Append('\n');
            Say(all, pieces._access);
            Say(all, pieces._pieces!);
        }
        Say(all, ShippedAccess);
        Say(all, Shipped!);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString())));
    }

    private static void Say(StringBuilder all, IEnumerable<KeyValuePair<string, string?>> texts)
    {
        foreach (var (name, text) in texts.OrderBy(t => t.Key, StringComparer.Ordinal)) all.Append(name).Append('=').Append(text ?? "-").Append('\n');
        all.Append('\n');
    }

    /// <summary>These are the pieces of the published modules from now on.</summary>
    public void Publish() => _published = this;

    /// <summary>These pieces are shipped with the program.</summary>
    public void Ship()
    {
        foreach (var (name, piece) in _pieces) Shipped[name] = piece;
        foreach (var (model, access) in _access) ShippedAccess[model] = access;
    }

    /// <summary>The piece <paramref name="name"/> (<c>module.name</c>): of <paramref name="given"/>, else published, else shipped; null when no module has
    /// it.</summary>
    public static JsonNode? Find(string name, ModulePieces? given)
        => (given?._pieces.GetValueOrDefault(name) ?? _published._pieces.GetValueOrDefault(name) ?? Shipped.GetValueOrDefault(name)) is { } text
            ? JsonNode.Parse(text) : null;

    /// <summary>The access the module gives the model whose container has the sections <paramref name="payload"/>; null when the container is no model, writes
    /// an access itself or is named by no group.</summary>
    public static JsonNode? AccessOf(JsonObject payload, ModulePieces? given)
    {
        if (payload.ContainsKey(Access) || payload[DefinitionSections.Model] is not JsonObject head) return null;
        var (module, model) = (Str(head["module"]) ?? "", $"{Str(head["module"])}.{Str(head["slug"])}");
        string? access = null;
        if (given?.Decides(module, model, out access) != true && !_published.Decides(module, model, out access))
            access = ShippedAccess.GetValueOrDefault(model);
        return access is null ? null : JsonNode.Parse(access);
    }

    /// <summary>The models a module container gives an access, those of other modules too (<see cref="Problems"/> refuses them).</summary>
    public static IEnumerable<string> ModelsIn(JsonObject payload)
        => (payload[Access] as JsonObject ?? []).Select(g => g.Value).OfType<JsonObject>().SelectMany(ModelsOf);

    /// <summary>What is wrong with the <see cref="Access"/> of a module container.</summary>
    public static IEnumerable<DefinitionFieldError> Problems(string module, JsonObject payload)
    {
        if (payload[Access] is not { } section) yield break;
        if (section is not JsonObject groups)
        {
            yield return Wrong("", "access gives each group a name: { name: { models, ...access } }.");
            yield break;
        }
        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, value) in groups)
        {
            var at = "/" + DefinitionSections.Escape(name);
            if (value is not JsonObject group || group[Models] is not JsonArray { Count: > 0 } list || list.Any(m => Str(m) is null) || group.Count == 1)
            {
                yield return Wrong(at, "A group is { models: [keys], ...access }: the models and what a model writes in its access.");
                continue;
            }
            foreach (var model in ModelsOf(group))
                if (!Has(module, payload, model)) yield return Wrong($"{at}/{Models}", $"'{model}' is not a model of this module.");
                else if (!named.Add(model)) yield return Wrong($"{at}/{Models}", $"'{model}' stands in two groups.");
        }
    }

    private bool Decides(string module, string model, out string? access) => _access.TryGetValue(model, out access) || _deciding.Contains(module);

    // a module gives an access to its own models only: those whose key starts with it, and those it lists
    private static bool Has(string module, JsonObject payload, string model)
        => model.StartsWith(module + ".", StringComparison.Ordinal) || (payload["contents"]?[Models] as JsonArray ?? []).Any(m => Str(m) == model);

    private static IEnumerable<string> ModelsOf(JsonObject group) => (group[Models] as JsonArray ?? []).Select(Str).OfType<string>();

    private static DefinitionFieldError Wrong(string at, string message) => new($"/{Access}{at}", "wrong-type", "Def_Err_Type", message);
}
