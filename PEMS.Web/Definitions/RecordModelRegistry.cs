using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The published models as the record engine reads them, through the definition store (cached there and refreshed by its stamp).</summary>
public sealed class RecordModelRegistry(IDefinitionStore store)
{
    public async Task<RecordModel?> GetAsync(string? key, CancellationToken ct)
        => RecordSql.IsModelKey(key, out _, out _) && await store.GetPublishedAsync(SlugKinds.Model, key!, "core", ct) is { } definition ? Of(definition) : null;

    private static RecordModel? Of(PublishedDefinition definition)
        => !RecordSql.IsModelKey(definition.Key, out var module, out var model) ? null : ModelRecords.Parse(module, model, definition.PayloadJson) with
        {
            Title = definition.TitleJson is { } json ? JsonSerializer.Deserialize<TranslatableText>(json, PemsJson.Options) : null,
        };

    /// <summary>Whether the model belongs to a module that is switched off: a read that names it has no rows of it, and no fault.</summary>
    public bool IsOff(string? key) => store.IsOffModel(key);

    /// <summary>Every published model as the engine reads it; the admin module's own models included.</summary>
    public async Task<IReadOnlyList<RecordModel>> ModelsAsync(CancellationToken ct)
        => (await store.ListPublishedAsync(SlugKinds.Model, "core", ct)).Select(Of).OfType<RecordModel>().ToList();
}
