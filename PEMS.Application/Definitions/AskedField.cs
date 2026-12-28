using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>A line of a form that asks a field of its model, by the name it posts. A write of the form on the rows of its model that says no <c>map</c>, or
/// <c>"*"</c> in it, saves all of them; tools/unify/section_sources.py holds the same rules.</summary>
public sealed record AskedField(string Name, string Slug, bool ReadOnly)
{
    /// <summary>The word in a list of names for every field the form asks.</summary>
    public const string All = "*";

    private const string Map = "map", Create = "record.create";

    /// <summary>The fields one way of the form asks, with what its mode differs in.</summary>
    public static IReadOnlyList<AskedField> In(IEnumerable<AskedField> asked, JsonObject? differs)
        => asked.Where(a => differs?.ContainsKey(a.Name) != true || differs[a.Name] is not null)
            .Select(a => (differs?[a.Name] as JsonObject)?["readOnly"] is { } own ? a with { ReadOnly = On(own) } : a).DistinctBy(a => a.Name).ToList();

    /// <summary>True for a write that saves what the form asks: <c>map</c> is not said, or names <see cref="All"/>.</summary>
    public static bool SavedBy(string? handler, JsonObject parameters, JsonNode? writes = null)
        => handler is Create or "record.update" or "record.save" && writes is null && (parameters[Map] is JsonArray names ? names.Any(n => Word(n) == All)
            : new[] { parameters, parameters["create"], parameters["update"] }.All(p => (p as JsonObject)?[Map] is null));

    /// <summary>Writes the map of a write out; answers the names it took from the form. A line that is only shown is saved in a new record alone.</summary>
    public static IReadOnlyList<string> WriteMap(JsonObject parameters, string? handler, IReadOnlyList<AskedField> asked, Lines model)
    {
        var own = asked.Where(a => !a.ReadOnly || handler == Create).Select(a => KeyValuePair.Create(a.Name, (JsonNode?)a.Slug)).ToList();
        if (own.Count == 0 || Word(parameters["recordType"]) != model.Model || !SavedBy(handler, parameters))
        {
            model.WriteMap(parameters);
            return [];
        }
        parameters[Map] = new JsonArray((parameters[Map] as JsonArray ?? []).Where(n => Word(n) != All).Select(n => n?.DeepClone()).ToArray());
        model.WriteMap(parameters);
        if (parameters[Map] is not JsonObject said) return [];
        var map = Lines.Over(new JsonObject(own), said);
        parameters[Map] = map;
        return own.Select(o => o.Key).Where(map.ContainsKey).ToList();
    }
}
