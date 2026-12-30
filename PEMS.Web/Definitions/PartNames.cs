using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>What the parts of a definition are called for a person who does not read the definition itself.</summary>
public static class PartNames
{
    private static readonly string[] Texts = ["title", "label", "header", "name", "message"], Keys = ["slug", "key", "field", "id", "as"];

    /// <summary>The name an item gives itself: a text for people first (also the one of its component), else its slug or key, else what it is; null when it
    /// has none.</summary>
    public static string? Of(JsonNode? item, bool persian)
    {
        if (item is not JsonObject part) return null;
        var (culture, inputs) = (CultureInfo.GetCultureInfo(persian ? "fa" : "en"), part["inputs"] as JsonObject);
        var texts = Texts.Select(name => part[name]).Append(inputs?["label"]).Append(inputs?["title"])
            .Append((part["blocks"] as JsonArray)?.OfType<JsonObject>().Select(block => block["text"]).FirstOrDefault(text => text is not null));
        return texts.Concat(Keys.Select(name => part[name])).Select(text => PageRenderer.TextOf(text, culture)).FirstOrDefault(text => !string.IsNullOrWhiteSpace(text))
            ?? What(part, persian);
    }

    /// <summary>What an item is: its component, handler, kind or type; null when it does not say.</summary>
    public static string? What(JsonNode? item, bool persian) => item is not JsonObject part ? null
        : DefinitionCatalog.Discriminators.Where(name => Str(part[name]) is not null)
            .Select(name => DefaultTexts.In(ChoiceName(name, Str(part[name])!), persian ? "fa" : "en")).FirstOrDefault();

    /// <summary>Every part on the way down to a place, with its pointer: the names of its inputs, and what an item is called.</summary>
    public static IReadOnlyList<(string Pointer, string Title)> Way(JsonNode? root, string at, bool persian)
    {
        var names = JsonPointer.Segments(at);
        return Enumerable.Range(0, names.Count).Where(i => names[i] != "payload").Select(i =>
        {
            var here = JsonPointer.Of(names.Take(i + 1));
            var own = i == 0 ? null : Of(JsonPointer.Resolve(root, here), persian);
            return (here, own ?? (int.TryParse(names[i], NumberStyles.None, CultureInfo.InvariantCulture, out var place) ? $"{place + 1}"
                : DefaultTexts.In(InputName(names[i]), persian ? "fa" : "en")));
        }).ToList();
    }
}
