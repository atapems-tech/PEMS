using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;

namespace PEMS.Persistence.Definitions;

/// <summary>
/// SCRUM-1456: where the read-only parts (<see cref="ReadOnlyParts"/>) stand in one definition as the editor shows it: in the sections of a container, in
/// the old document of its head, or in a definition the container holds. The basics of every definition are fixed once it is published; those of a platform
/// model (<see cref="FixedModels.PlatformOf"/>) always.
/// </summary>
public sealed class ReadOnlyPlaces
{
    public static readonly ReadOnlyPlaces None = new([]);

    private readonly IReadOnlyList<(string Pointer, ReadOnlyPart Part)> _places;

    private ReadOnlyPlaces(IEnumerable<(string Pointer, ReadOnlyPart Part)> places) => _places = places.ToList();

    /// <summary>The places in the document <paramref name="shown"/> has of <paramref name="served"/>.</summary>
    public static ReadOnlyPlaces Of(ServedDefinition served, ServedPayload? shown)
    {
        var (row, stored) = (served.Row, ServedDefinitions.Parse(shown?.RowPayload));
        var held = served.Held is { Definition: var old } && stored is not null && DefinitionSections.IsSectioned(row.Kind, stored)
            ? DefinitionSections.Locate(row.Kind, row.Key, stored, old.Kind, old.Key) : null;
        var member = held is { Own: false } ? held : null;
        if (!DefinitionSections.IsContainerKind(row.Kind) || (served.IsMember && member is null) || (member is null ? shown?.Root : stored) is not { } document)
            return None;
        var sectioned = held is not { Own: true } && DefinitionSections.IsSectioned(row.Kind, document);
        var places = ReadOnlyParts.In(row.Kind, document, sectioned, PlatformOf(row.AppKey, row.Kind, held is { Own: true } ? held.Key : row.Key))
            .Where(p => p.Part.Platform || row.PublishedVersion is not null);
        return new(member is null ? places : places.Where(p => Under(p.Pointer, member.Pointer)).Select(p => (Pointer: member.Inside(p.Pointer), p.Part)));
    }

    /// <summary>The read-only part a pointer is or stands in; null when it can be changed.</summary>
    public ReadOnlyPart? At(string pointer) => _places.FirstOrDefault(p => p.Pointer == pointer || Under(pointer, p.Pointer)).Part;

    /// <summary>
    /// The parts to show at <paramref name="at"/> of <paramref name="document"/>: that place itself when it is fixed, otherwise each fixed part under it
    /// once, without those left out and those of an item of a list (they are shown where the item is opened).
    /// </summary>
    public IEnumerable<(string Pointer, ReadOnlyPart Part)> Under(JsonObject document, string at)
    {
        var depth = JsonPointer.Segments(at).Count;
        if (depth > 0 && At(at) is { } whole) return [(at, whole)];
        return _places.Where(p => (depth == 0 || Under(p.Pointer, at)) && JsonPointer.Resolve(document, p.Pointer) is not null
            && !_places.Any(o => Under(p.Pointer, o.Pointer)) && !InItem(document, p.Pointer, Math.Max(1, depth)));
    }

    /// <summary>The same parts as text for a form that shows JSON: a line for each reason with the places it is about.</summary>
    public string Told(JsonObject document, string at) => string.Join("\n", Under(document, at)
        .GroupBy(p => p.Part.Reason(), p => p.Pointer).Select(g => $"{string.Join(", ", g)}: {g.Key}"));

    /// <summary>What a draft changes in a read-only part and the draft before it did not yet: an old fault does not stop another change, the publish still
    /// tells it.</summary>
    public static IReadOnlyList<DefinitionFieldError> Refused(Definition definition, string before, string draft)
    {
        var known = Changed(definition, before).Select(e => e.Pointer).ToHashSet(StringComparer.Ordinal);
        return Changed(definition, draft).Where(e => !known.Contains(e.Pointer)).ToList();
    }

    private static IEnumerable<DefinitionFieldError> Changed(Definition definition, string payloadJson)
    {
        var (kind, key) = (definition.Kind, definition.Key);
        var errors = definition.PublishedVersion is { } published ? ReadOnlyParts.Changed(kind, key, published.PayloadJson, payloadJson) : [];
        return PlatformOf(definition.AppKey, kind, key) is { } product
            && ServedDefinitions.Parse(DefinitionSections.FlatOf(kind, key, payloadJson)) is { } document
            ? errors.Concat(ReadOnlyParts.Changed(kind, product, document, platform: true)) : errors;
    }

    /// <summary>The product's document of a platform model; null for any other definition.</summary>
    private static JsonObject? PlatformOf(string appKey, string kind, string key)
        => kind == FixedModels.Kind && appKey == "core" ? FixedModels.Shipped.PlatformOf(key) : null;

    private static bool Under(string pointer, string place) => pointer.StartsWith(place + "/", StringComparison.Ordinal);

    private static bool InItem(JsonObject document, string pointer, int from)
    {
        var names = JsonPointer.Segments(pointer);
        return Enumerable.Range(from, names.Count - from).Any(n => JsonPointer.Resolve(document, JsonPointer.Of(names.Take(n))) is JsonArray);
    }
}
