using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;

namespace PEMS.Persistence.Definitions;

/// <summary>Words of the definitions that have a new name, and parts that went: one entry of <c>moved-words.json</c>, a name and its lines
/// (<see cref="MovedWord"/>), read in every version of the definitions a customer made or changed. What a line takes from the product comes from the package
/// this version ships.</summary>
public sealed class MovedWordsStep(string name, IReadOnlyList<MovedWord> words, IReadOnlyList<ShippedDefinition> package) : ConversionStep(name)
{
    /// <summary>The steps of this version with their words, in their order.</summary>
    public static readonly IReadOnlyList<KeyValuePair<string, List<MovedWord>>> Words = Shipped();

    public static IReadOnlyList<MovedWordsStep> All(IReadOnlyList<ShippedDefinition> package)
        => Words.Select(step => new MovedWordsStep(step.Key, step.Value, package)).ToList();

    private static List<KeyValuePair<string, List<MovedWord>>> Shipped()
    {
        using var stream = typeof(MovedWordsStep).Assembly.GetManifestResourceStream("PEMS.Persistence.moved-words.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, List<MovedWord>>>(stream, JsonSerializerOptions.Web)!.ToList();
    }

    protected override async Task<string> ConvertAsync(CancellationToken ct)
    {
        var rows = await Db.Definitions.Include(d => d.Versions).Where(d => d.IsCustomized || d.Origin == DefinitionOrigin.Customer
            || d.Versions.Any(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated)).ToListAsync(ct);
        var changed = 0;
        foreach (var def in rows)
        {
            var product = package.FirstOrDefault(d => d.Kind == def.Kind && d.Key == def.Key && d.AppKey == def.AppKey) is { } shipped
                ? ServedDefinitions.Parse(shipped.PayloadJson) : null;
            foreach (var version in def.Versions)
            {
                if (ServedDefinitions.Parse(version.PayloadJson) is not { } payload) continue;
                var lost = new List<string>();
                if (!Write(version, MovedWord.Read(payload, words, product, lost).ToJsonString())) continue;
                changed++;
                if (version.DefinitionVersionId == def.PublishedVersionId)
                    foreach (var line in lost) Log?.LogWarning("Conversion {Step}: {Kind} {Key}: {Line}", Name, def.Kind, def.Key, line);
            }
        }
        await SaveAsync(ct);
        return $"{rows.Count} definition(s) read, {changed} version(s) changed.";
    }
}
