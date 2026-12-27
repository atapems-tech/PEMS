using System.Globalization;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>A place of a definition that is read-only: a pointer into the container, where <c>*</c> is every entry of a list (by its slug) or of an object
/// (by its name).</summary>
/// <param name="Platform">True: only in a model of the platform (<c>access.fixed</c>, or the admin module), false: in every definition once it is
/// published.</param>
public sealed record ReadOnlyPart(string Kind, string At, bool Platform, string En, string Fa)
{
    /// <summary>What a change of the part is refused with, and what the editor shows beside it.</summary>
    public string Reason(bool? persian = null)
        => persian ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? $"این بخش تغییر نمی‌کند: {Fa}" : $"This part cannot be changed: {En}";
}

/// <summary>
/// SCRUM-1455: the basics the engines rely on, declared once in <c>readOnly</c> of the definition catalog with the reason in both languages. They are the
/// same in every version of a definition: a draft that changes one is refused with the reason (<see cref="Changed"/>), and a platform model is served with
/// them as the product gives them (<see cref="Over"/>). Everything else is edited and served as stored.
/// </summary>
public static class ReadOnlyParts
{
    private const string Every = "*", Slug = "slug";

    public static IReadOnlyList<ReadOnlyPart> All { get; } = (DefinitionCatalog.Root["readOnly"] as JsonArray ?? []).OfType<JsonObject>()
        .Select(p => new ReadOnlyPart(Text(p["kind"]), Text(p["at"]), p["platform"] is not null, Text(p["reason"]?["en"]), Text(p["reason"]?["fa"]))).ToList();

    /// <summary>The same between two versions of one row, in the shape both have; an old flat document of the head is compared as that.</summary>
    public static IEnumerable<DefinitionFieldError> Changed(string kind, string key, string publishedJson, string draftJson)
    {
        static JsonObject? Of(string? json) => json is null ? null : JsonNode.Parse(json) as JsonObject;
        var (given, draft) = (Of(publishedJson), Of(draftJson));
        if (given is null || draft is null || !DefinitionSections.IsContainerKind(kind)) return [];
        if (DefinitionSections.IsSectioned(kind, given) != DefinitionSections.IsSectioned(kind, draft))
            (given, draft) = (Of(DefinitionSections.FlatOf(kind, key, publishedJson)), Of(DefinitionSections.FlatOf(kind, key, draftJson)));
        return given is null || draft is null ? [] : Changed(kind, given, draft, platform: false);
    }

    /// <summary>What <paramref name="draft"/> says otherwise than <paramref name="given"/> in a read-only place: the published version for a part of every
    /// definition, the product's for one of a platform model.</summary>
    public static IEnumerable<DefinitionFieldError> Changed(string kind, JsonObject given, JsonObject draft, bool platform)
        => from part in All
           where part.Kind == kind && part.Platform == platform
           from at in Places(part, given)
           from place in platform ? Entries(given, at) : Entries(given, at).Concat(Entries(draft, at)).DistinctBy(p => string.Join('/', p))
           where !JsonNode.DeepEquals(At(given, place), At(draft, place))
           select new DefinitionFieldError(Pointer(draft, place), "read-only", "Def_Err_Type", part.Reason(persian: false), part.Reason(persian: true));

    /// <summary>
    /// Where the read-only parts stand in <paramref name="document"/> (pointers as the editor has them), also those it leaves out.
    /// <paramref name="sectioned"/>: it has the container's sections, otherwise it is the old document of the head. <paramref name="platform"/> is the
    /// product's document of a platform model, null for any other definition: a field that was added stays free.
    /// </summary>
    public static IEnumerable<(string Pointer, ReadOnlyPart Part)> In(string kind, JsonObject document, bool sectioned, JsonObject? platform)
        => from part in All
           where part.Kind == kind && (platform is not null || !part.Platform)
           from at in Places(part, sectioned)
           from place in Entries(part.Platform ? platform! : document, at)
           where place.Length == 1 || At(document, place[..^1]) is not null
           select (Pointer(document, place), part);

    /// <summary>The stored document with every read-only part of a platform definition as <paramref name="given"/> has it.</summary>
    public static JsonObject Over(string kind, JsonObject stored, JsonObject given)
    {
        var served = (JsonObject)stored.DeepClone();
        foreach (var place in All.Where(p => p.Kind == kind && p.Platform).SelectMany(p => Places(p, given)).SelectMany(at => Entries(given, at)))
            Put(served, given, place);
        return served;
    }

    /// <summary>The place in the shape the document has: the container's own, or for the old flat document of its head the properties the mapping table
    /// keeps there.</summary>
    private static IEnumerable<string[]> Places(ReadOnlyPart part, JsonObject document) => Places(part, DefinitionSections.IsSectioned(part.Kind, document));

    private static IEnumerable<string[]> Places(ReadOnlyPart part, bool sectioned)
    {
        var names = part.At.Split('/')[1..];
        if (sectioned) return [names];
        if (DefinitionSections.Heads[DefinitionSections.DefaultOrigin[part.Kind]] is not { } rows) return [names[1..]];
        return rows.Where(r => r.Value.Section == names[0] && (r.Value.Property is null || names.Length == 1 || r.Value.Property == names[1]))
            .Select(r => (string[])[r.Key, .. names.Skip(r.Value.Property is null ? 1 : 2)]);
    }

    /// <summary>The place once for every entry <paramref name="given"/> has where the place says <c>*</c>.</summary>
    private static IEnumerable<string[]> Entries(JsonObject given, string[] at)
    {
        var star = Array.IndexOf(at, Every);
        if (star < 0) return [at];
        var names = At(given, at[..star]) switch
        {
            JsonArray list => list.Select(i => Text(i?[Slug])),
            JsonObject entries => entries.Select(e => e.Key),
            _ => [],
        };
        return names.Select(name => (string[])[.. at[..star], name, .. at[(star + 1)..]]);
    }

    private static JsonNode? At(JsonNode? node, IEnumerable<string> place) => place.Aggregate(node, Step);

    /// <summary>One step of a place: a property, or the entry of a list with that slug.</summary>
    private static JsonNode? Step(JsonNode? node, string name) => node switch
    {
        JsonObject o => o[name],
        JsonArray list => list.FirstOrDefault(i => Text((i as JsonObject)?[Slug]) == name),
        _ => null,
    };

    /// <summary>Writes the given value of a place into <paramref name="served"/>; what is not there on the way is taken whole from
    /// <paramref name="given"/>, and what it does not have is removed.</summary>
    private static void Put(JsonObject served, JsonObject given, string[] place)
    {
        JsonNode node = served;
        for (var i = 0; i < place.Length; i++)
        {
            var value = At(given, place[..(i + 1)]);
            var there = Step(node, place[i]);
            if (there is not null && value is not null && i < place.Length - 1) { node = there; continue; }
            if (node is JsonArray list) { if (there is null && value is not null) list.Add(value.DeepClone()); }
            else if (node is JsonObject o && value is null) o.Remove(place[i]);
            else if (node is JsonObject into) into[place[i]] = value!.DeepClone();
            return;
        }
    }

    /// <summary>The pointer of a place as the editor finds it: an entry of a list by its number. An entry that is gone is told at its list.</summary>
    private static string Pointer(JsonObject draft, string[] place)
    {
        JsonNode? node = draft;
        var found = new List<string>();
        foreach (var name in place)
        {
            var next = Step(node, name);
            if (node is JsonArray list && next is null) break;
            found.Add(node is JsonArray items ? items.IndexOf(next).ToString(CultureInfo.InvariantCulture) : name);
            node = next;
        }
        return JsonPointer.Of(found);
    }

    private static string Text(JsonNode? node) => node is JsonValue value ? value.ToString() : "";
}
