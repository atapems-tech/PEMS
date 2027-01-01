using System.Globalization;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>A place of a definition that is read-only: a pointer into the container, where <c>*</c> is every entry of a list (by its slug) or of an object (by
/// its name). <c>When</c> is a flag inside the place: only the entries that carry it are read-only, as a whole.</summary>
public sealed record ReadOnlyPart(string Kind, string At, bool Platform, string En, string Fa, string? When = null)
{
    /// <summary>What a change of the part is refused with, and what the editor shows beside it.</summary>
    public string Reason(bool? persian = null)
    {
        var fa = persian ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";
        return Say(fa, "definition.readOnly", fa ? Fa : En);
    }
}

/// <summary>The basics the engines rely on, declared once in <c>readOnly</c> of the definition catalog with the reason in both languages.</summary>
public static class ReadOnlyParts
{
    private const string Every = "*", Slug = "slug";

    public static IReadOnlyList<ReadOnlyPart> All { get; } = (DefinitionCatalog.Root["readOnly"] as JsonArray ?? []).OfType<JsonObject>()
        .Select(p => new ReadOnlyPart(Str(p["kind"])!, Str(p["at"])!, p["platform"] is not null, Str(p["reason"]?["en"])!, Str(p["reason"]?["fa"])!,
            Str(p["when"]))).ToList();

    /// <summary>Where the definition holds what the program shows itself: the entries that carry the flag of their part.</summary>
    public static IEnumerable<string> OfProgram(string kind, JsonObject payload)
        => from part in All
           where part.Kind == kind && part.When is not null
           from place in Entries(payload, part.At.Split('/')[1..])
           where Holds(part, payload, place)
           select JsonPointer.Of(place);

    private static bool Holds(ReadOnlyPart part, JsonObject document, string[] place)
        => part.When is null || At(document, [.. place, .. part.When.Split('/')]) is JsonValue flag && flag.TryGetValue<bool>(out var on) && on;

    /// <summary>The same between two versions of one row, with the definitions it holds.</summary>
    public static IEnumerable<DefinitionFieldError> Changed(string kind, string publishedJson, string draftJson)
    {
        return ServedDefinitions.Parse(publishedJson) is { } given && ServedDefinitions.Parse(draftJson) is { } draft
            ? ChangedInside(kind, given, draft) : [];
    }

    private static IEnumerable<DefinitionFieldError> ChangedInside(string kind, JsonObject given, JsonObject draft)
        => Changed(kind, given, draft, platform: false).Concat(
            from held in NestedDefinitions.In(kind, given)
            let now = NestedDefinitions.PayloadIn(draft, held.Nest)
            where now is not null
            from error in ChangedInside(held.Nest.Kind, held.Payload, now)
            select error with { Pointer = held.Nest.At + error.Pointer });

    /// <summary>What <paramref name="draft"/> says otherwise than <paramref name="given"/> in a read-only place: the published version for a part of every
    /// definition, the product's for the head of a platform model. A shared piece or a short form and what it means are the same.</summary>
    public static IEnumerable<DefinitionFieldError> Changed(string kind, JsonObject given, JsonObject draft, bool platform)
        => Differ(kind, Whole(given), Whole(draft), platform);

    private static JsonObject Whole(JsonObject document)
    {
        var whole = SharedPieces.Whole(document, []);
        AdoptedColumns.WriteSystem((whole["storage"] as JsonObject)?["adopt"] as JsonObject);
        return whole;
    }

    private static IEnumerable<DefinitionFieldError> Differ(string kind, JsonObject given, JsonObject draft, bool platform)
        => from part in All
           where part.Kind == kind && part.Platform == platform
           from at in Places(part, sectioned: !platform)
           from place in platform ? Entries(given, at) : Entries(given, at).Concat(Entries(draft, at)).DistinctBy(p => string.Join('/', p))
           where Holds(part, given, place) && !JsonNode.DeepEquals(At(given, place), At(draft, place))
           select new DefinitionFieldError(Pointer(draft, place), "read-only", "Def_Err_Type", part.Reason(persian: false), part.Reason(persian: true));

    /// <summary>Where the read-only parts stand in <paramref name="document"/> (pointers as the editor has them), also those it leaves out.
    /// <paramref name="sectioned"/>: it has the sections of the definition, otherwise it is the head.</summary>
    public static IEnumerable<(string Pointer, ReadOnlyPart Part)> In(string kind, JsonObject document, bool sectioned, JsonObject? platform)
        => from part in All
           where part.Kind == kind && (platform is not null || !part.Platform)
           from at in Places(part, sectioned)
           from place in Entries(part.Platform ? platform! : document, at)
           where (place.Length == 1 || At(document, place[..^1]) is not null) && Holds(part, part.Platform ? platform! : document, place)
           select (Pointer(document, place), part);

    /// <summary>The stored head with every read-only part of a platform definition as <paramref name="given"/> has it.</summary>
    public static JsonObject Over(string kind, JsonObject stored, JsonObject given)
    {
        var served = (JsonObject)stored.DeepClone();
        foreach (var place in All.Where(p => p.Kind == kind && p.Platform).SelectMany(p => Places(p, sectioned: false)).SelectMany(at => Entries(given, at)))
            Put(served, given, place);
        return served;
    }

    private static IEnumerable<string[]> Places(ReadOnlyPart part, bool sectioned)
    {
        var names = part.At.Split('/')[1..];
        if (sectioned) return [names];
        if (DefinitionSections.Heads[part.Kind] is not { } rows) return [names[1..]];
        return rows.Where(r => r.Value.Section == names[0] && (r.Value.Property is null || names.Length == 1 || r.Value.Property == names[1]))
            .Select(r => (string[])[r.Key, .. names.Skip(r.Value.Property is null ? 1 : 2)]);
    }

    private static IEnumerable<string[]> Entries(JsonObject given, string[] at)
    {
        var star = Array.IndexOf(at, Every);
        if (star < 0) return [at];
        var names = At(given, at[..star]) switch
        {
            JsonArray list => list.Select(i => AsText(i?[Slug]) ?? ""),
            JsonObject entries => entries.Select(e => e.Key),
            _ => [],
        };
        return names.Select(name => (string[])[.. at[..star], name, .. at[(star + 1)..]]);
    }

    private static JsonNode? At(JsonNode? node, IEnumerable<string> place) => place.Aggregate(node, Step);

    private static JsonNode? Step(JsonNode? node, string name) => node switch
    {
        JsonObject o => o[name],
        JsonArray list => list.FirstOrDefault(i => AsText((i as JsonObject)?[Slug]) == name),
        _ => null,
    };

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
}
