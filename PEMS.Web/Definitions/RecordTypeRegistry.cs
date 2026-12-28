using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The published models as the record engine reads them, through the definition store (cached there and refreshed by its stamp).</summary>
public sealed class RecordTypeRegistry(IDefinitionStore store)
{
    public async Task<RecordType?> GetAsync(string? key, CancellationToken ct)
    {
        if (RecordSql.IsModelKey(key, out var module, out var model))
        {
            var definition = await store.GetPublishedAsync(SlugKinds.Model, key!, "core", ct);
            if (definition is null) return null;
            var title = definition.TitleJson is { } json ? JsonSerializer.Deserialize<TranslatableText>(json, PemsJson.Options) : null;
            return ModelRecords.Parse(module, model, definition.PayloadJson) with { Title = title };
        }
        // the old key of a converted record type is its model
        return await ConvertedKeys.ModelOfRecordTypeAsync(store, key, ct) is { } converted ? await GetAsync(converted.Key, ct) : null;
    }

    /// <summary>Every published model as the engine reads it; the admin module's own models included.</summary>
    public async Task<IReadOnlyList<RecordType>> ModelsAsync(CancellationToken ct)
        => (await store.ListPublishedAsync(SlugKinds.Model, "core", ct))
            .Select(d => RecordSql.IsModelKey(d.Key, out var m, out var x) ? ModelRecords.Parse(m, x, d.PayloadJson) : null).OfType<RecordType>().ToList();
}
