using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>Conversion of an existing customer database: the published record types no model took over. The engine reads models only.</summary>
public static class OldRecordTypes
{
    public static async Task<IReadOnlyList<string>> UnconvertedAsync(IDefinitionStore store, Func<Task<IReadOnlySet<string>>> converted, CancellationToken ct)
    {
        var published = await store.ListPublishedAsync(DerivedDataSources.RecordTypeKind, "core", ct);
        if (published.Count == 0) return [];
        var taken = await converted();
        return published.Where(d => !taken.Contains(d.Key))
            .Select(d => $"record-type {d.Key}: it is not read, because only models are. Its table and rows are kept; a model with legacy.recordType "
                + $"\"{d.Key}\" takes them over.").ToList();
    }
}
