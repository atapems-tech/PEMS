using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.Application.Definitions;

/// <summary>
/// what a lookup field may point to, and its name for a reader: a model by its key (<c>supply.contract</c>), or a table of the platform
/// (<c>entity:WorkOrder</c>), which has the title of the model of the same name (<c>work.work-order</c>) when there is one, else its own name in words.
/// </summary>
public static partial class ModelTargets
{
    public const string Platform = "entity:";

    [GeneratedRegex(@"""target""\s*:\s*""(entity:[A-Za-z0-9]+)""")]
    private static partial Regex Written();

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")]
    private static partial Regex WordEnd();

    public static bool IsPlatform(string? target) => target is not null && target.StartsWith(Platform, StringComparison.Ordinal)
        && target.Length > Platform.Length;

    public static bool IsTarget(string? target) => IsPlatform(target) || Slug.TryParseKey(SlugKinds.Model, target, out _, out _, out _);

    /// <summary>The platform tables the lookups of <paramref name="models"/> point to, each once.</summary>
    public static IEnumerable<string> PlatformTargets(IEnumerable<PublishedDefinition> models)
        => models.SelectMany(m => Written().Matches(m.PayloadJson).Select(w => w.Groups[1].Value)).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

    /// <summary>The title of a target, as the definitions write it: { en, fa }.</summary>
    public static JsonNode Title(string target, IEnumerable<PublishedDefinition> models)
    {
        var words = IsPlatform(target) ? WordEnd().Replace(target[Platform.Length..], " ") : target;
        var ending = "." + Slug.FromName(words);
        var model = models.FirstOrDefault(m => IsPlatform(target) ? m.Key.EndsWith(ending, StringComparison.Ordinal) : m.Key == target);
        try { if (model?.TitleJson is { } title && JsonNode.Parse(title) is JsonObject named) return named; }
        catch (JsonException) { /* a title that is no JSON: the name in words */ }
        return JsonValue.Create(words)!;
    }
}
