using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>A table that stands among the parts of a page of a model: its columns at <paramref name="Pointer"/>, the part, the page it stands in, and
/// the source of its rows when the model holds it.</summary>
public sealed record PartTable(string Pointer, JsonObject Part, JsonObject Page, JsonArray Columns, JsonObject? Rows)
{
    private const string Parts = "parts", Inputs = "inputs", List = "columns";
    private static readonly string[] Pages = ["list", "detail", "views"];

    /// <summary>The tables in the pages of the model, in the order they stand.</summary>
    public static IEnumerable<PartTable> Of(JsonObject model)
        => Pages.SelectMany(section => (model[section] as JsonObject ?? []).Where(page => page.Value is JsonObject).SelectMany(page =>
            (page.Value![Parts] as JsonObject ?? []).Where(region => region.Value is JsonArray).SelectMany(region =>
                ((JsonArray)region.Value!).Select((part, at) => At(model, (JsonObject)page.Value!, part as JsonObject,
                    JsonPointer.Of([section, page.Key, Parts, region.Key, $"{at}"])))))).OfType<PartTable>();

    /// <summary>The table whose columns stand there; null for any other place.</summary>
    public static PartTable? At(JsonObject model, string pointer) => Of(model).FirstOrDefault(t => t.Pointer == pointer);

    /// <summary>What its reader calls it: its title, else that of its rows; null when it says none.</summary>
    public JsonNode? Title => Part["title"] ?? (Part[Inputs] as JsonObject)?["title"] ?? Rows?["title"];

    /// <summary>Whether its rows are records of the model itself (<paramref name="model"/>: its address), so they can give any field of it.</summary>
    public bool ShowsRecordsOf(string model) => Rows is { } rows && ModelSections.ProviderOf(rows) == "record"
        && (Word((rows["parameters"] as JsonObject ?? rows)["model"]) ?? model) == model;

    // its columns stand on the part, or among its inputs in the long way to write it
    private static PartTable? At(JsonObject model, JsonObject page, JsonObject? part, string pointer)
    {
        var inputs = part?[Inputs] as JsonObject;
        var (holder, place) = part?[List] is JsonArray ? (part, pointer) : (inputs, JsonPointer.Append(pointer, Inputs));
        return holder?[List] is not JsonArray columns ? null
            : new(JsonPointer.Append(place, List), part!, page, columns, RowsAt(model, Word(part!["table"]) ?? Word(part["grid"]) ?? Word(inputs?["url"])));
    }

    private static JsonObject? RowsAt(JsonObject model, string? address) => address?.StartsWith("/d/", StringComparison.Ordinal) != true ? null
        : ModelSections.WrittenSources(model).Where(s => s.Key == address[3..].Split('?', '/')[0]).Select(s => s.Written).FirstOrDefault();
}
