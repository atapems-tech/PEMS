using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The published models as the record engine reads them, through the definition store (cached there and refreshed by its stamp).</summary>
public sealed class RecordModelRegistry(IDefinitionStore store)
{
    public async Task<RecordModel?> GetAsync(string? key, CancellationToken ct)
    {
        if (!RecordSql.IsModelKey(key, out var module, out var model) || await store.GetPublishedAsync(SlugKinds.Model, key!, "core", ct) is not { } definition)
            return null;
        var title = definition.TitleJson is { } json ? JsonSerializer.Deserialize<TranslatableText>(json, PemsJson.Options) : null;
        return ModelRecords.Parse(module, model, definition.PayloadJson) with { Title = title };
    }

    /// <summary>Every published model as the engine reads it; the admin module's own models included.</summary>
    public async Task<IReadOnlyList<RecordModel>> ModelsAsync(CancellationToken ct)
        => (await store.ListPublishedAsync(SlugKinds.Model, "core", ct))
            .Select(d => RecordSql.IsModelKey(d.Key, out var m, out var x) ? ModelRecords.Parse(m, x, d.PayloadJson) : null).OfType<RecordModel>().ToList();
}
