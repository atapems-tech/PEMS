using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;
using static PEMS.Persistence.Services.KindDesigner;

namespace PEMS.Persistence.Services;

/// <summary>SCRUM-1456: what the editor shows and nobody changes: the read-only parts of a definition, the fields every record has, and the model an access is
/// taken from.</summary>
public sealed partial class DefinitionStudio
{
    public async Task<List<ReadOnlyCard>> ReadOnlyPartsAsync(string reference, string? pointer = null, string? culture = null)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served
            || await ServedDefinitions.CurrentAsync(definitions, served) is not { Root: { } root } shown) return [];
        var persian = DefinitionChanges.IsPersian(culture);
        return ReadOnlyPlaces.Of(served, shown).Under(root, string.IsNullOrEmpty(pointer) ? "/" : pointer)
            .Select(p => new ReadOnlyCard(p.Pointer, Named(p.Pointer, p.Part, persian) + ValueOf(JsonPointer.Resolve(root, p.Pointer)),
                p.Part.Reason(persian))).ToList();
    }

    public Task<List<ReadOnlyCard>> BasicFieldsAsync(string? culture = null)
    {
        var persian = DefinitionChanges.IsPersian(culture);
        var reason = NameOf("always", persian);
        return Task.FromResult(Slug.SystemColumns.Select(slug => new ReadOnlyCard(slug, $"{NameOf(slug, persian)} ({slug})", reason)).ToList());
    }

    public async Task<List<BorrowedFrom>> AccessSourceAsync(string reference, string? culture = null)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served
            || (await ServedDefinitions.CurrentAsync(definitions, served))?.Root is not { } root
            || (Str(root["accessOf"]) ?? Str((root["access"] as JsonObject)?["of"])) is not { } key) return [];
        var owner = await definitions.FindAsync(served.Row.AppKey, SlugKinds.Model, key);
        return [new(key, Address(key).Module, Label(key, ParseOrNull(owner?.TitleJson), culture))];
    }

    /// <summary>The name of a part, with the entry it belongs to when the place is one of many.</summary>
    private static string Named(string pointer, ReadOnlyPart part, bool persian)
    {
        var names = JsonPointer.Segments(pointer);
        var entry = Array.IndexOf(part.At.Split('/')[1..], "*");
        return NameOf(names[^1], persian) + (entry >= 0 && entry < names.Count - 1 ? $" ({names[entry]})" : "");
    }

    private static string NameOf(string name, bool persian)
    {
        if (DefaultTexts.Find("basics." + name) is { } own) return DefaultTexts.In(own, persian ? "fa" : "en");
        if (ModelFieldLines.SystemColumns.TryGetValue(name, out var column)) return persian ? column.Fa : column.En;
        return Str(StandardTexts.Of(name)?[persian ? "fa" : "en"]) ?? name;
    }

    /// <summary>The value in a line: a text as it is, a list by its entries, an object by its properties and their simple values.</summary>
    private static string ValueOf(JsonNode? node)
    {
        IEnumerable<string> words = node switch
        {
            JsonObject o => o.Select(p => p.Value is JsonValue value ? $"{p.Key} {value}" : p.Key),
            JsonArray list => list.Select((item, at) => item is JsonValue value ? value.ToString() : $"#{at + 1}"),
            null => [],
            _ => [node.ToString()],
        };
        return string.Join(", ", words) is { Length: > 0 } text ? ": " + text : "";
    }
}
