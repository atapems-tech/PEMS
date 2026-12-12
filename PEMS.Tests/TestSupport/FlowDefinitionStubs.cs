using PEMS.Application.Definitions;

namespace PEMS.Tests.TestSupport;

// SCRUM-1287: the definition services a model flow reads (ModelFlows.ForAsync, RecordAccess.CanWriteAsync), shared by the light and the heavy separation-of-duties tests.

/// <summary>A definition store over a fixed list of published definitions.</summary>
public sealed class StubDefinitionStore(params PublishedDefinition[] definitions) : IDefinitionStore
{
    public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
        => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));

    public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
}

/// <summary>Definition access that lets every permission through (the roles of a transition are still checked by the flow).</summary>
public sealed class OpenDefinitionAccess : IDefinitionAccess
{
    public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
}
