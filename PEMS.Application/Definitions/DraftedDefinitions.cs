namespace PEMS.Application.Definitions;

/// <summary>One row whose open draft is checked: the payload it is served with now (null: nothing is published) and the payload that would be
/// published.</summary>
public sealed record DraftedRow(string Kind, string Key, string AppKey, int Version, string? TitleJson, string? CurrentJson, string DraftJson,
    string DraftHash = "");

/// <summary>
/// the definitions as they will be once some drafts are published together: what the drafts give (a container's every member and head, by old kind and key) and
/// what they no longer give. The impact check asks "is it there" through this, so a new form and the page that uses it pass in one draft (or in two drafts of
/// one change set), and a member the draft removed counts as missing. Pure.
/// </summary>
public sealed class DraftedDefinitions
{
    public static DraftedDefinitions None { get; } = new([]);

    private readonly Dictionary<(string AppKey, string Kind, string Key), PublishedDefinition> _given = new();
    private readonly Dictionary<(string Kind, string Key), PublishedDefinition> _byKey = new();
    private readonly HashSet<(string Kind, string Key)> _removed = new();
    private readonly HashSet<(string AppKey, string Kind, string Key)> _rows = new();

    public DraftedDefinitions(IEnumerable<DraftedRow> rows)
    {
        foreach (var row in rows)
        {
            _rows.Add((row.AppKey, row.Kind, row.Key));
            var given = Given(row, row.DraftJson, row.DraftHash);
            foreach (var d in given)
            {
                _given[(d.AppKey, d.Kind, d.Key)] = d;
                _byKey[(d.Kind, d.Key)] = d;
            }
            foreach (var gone in row.CurrentJson is null ? [] : DefinitionMembers.Removed(row.Kind, row.Key, row.CurrentJson, row.DraftJson))
                _removed.Add((gone.Kind, gone.Key));
        }
        _removed.ExceptWith(_byKey.Keys);   // another draft gives it: it moved, it is not gone
    }

    /// <summary>The definitions the drafts give.</summary>
    public IReadOnlyCollection<PublishedDefinition> All => _given.Values;

    /// <summary>The definition a draft gives for (kind, key), or null.</summary>
    public PublishedDefinition? Find(string kind, string key) => _byKey.GetValueOrDefault((kind, key));

    /// <summary>The definition a draft gives for (appKey, kind, key), or null.</summary>
    public PublishedDefinition? Find(string kind, string key, string appKey) => _given.GetValueOrDefault((appKey, kind, key));

    /// <summary>True when a draft no longer gives (kind, key), which its row is served with now, and no other draft gives it.</summary>
    public bool Removes(string kind, string key) => _removed.Contains((kind, key));

    /// <summary>True when the row itself is one of the drafts.</summary>
    public bool IsRow(string kind, string key, string appKey = "core") => _rows.Contains((appKey, kind, key));

    /// <summary>What the payload gives, hashed as the section index hashes it, so an unchanged draft is the same definition as the published one.</summary>
    private static IEnumerable<PublishedDefinition> Given(DraftedRow row, string payloadJson, string hash)
        => DefinitionSections.IsStoredContainer(row.Kind, payloadJson)
            ? DefinitionSectionIndex.Build([new StoredContainer(row.Kind, row.Key, row.AppKey, row.Version, payloadJson, row.TitleJson)])
                .All.Select(h => h.Definition).ToList()
            : [new PublishedDefinition(row.Kind, row.Key, row.AppKey, row.Version, payloadJson, hash, row.TitleJson)];
}

/// <summary>The read side with the drafts of <paramref name="drafts"/> standing over <paramref name="inner"/>: what they give wins, what they removed is not
/// there.</summary>
public sealed class DraftedDefinitionStore(IDefinitionStore inner, DraftedDefinitions drafts) : IDefinitionStore
{
    public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
    {
        var stored = drafts.Removes(kind, key) ? null : await inner.GetPublishedAsync(kind, key, appKey, ct);
        return drafts.Find(kind, key, appKey) is { } given ? Of(given, stored?.Module) : stored;
    }

    /// <summary>A draft alone does not know which module lists its container: the published definition does.</summary>
    private static PublishedDefinition Of(PublishedDefinition given, string? module) => module is null ? given : given with { Module = module };

    public async Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
    {
        var published = await inner.ListPublishedAsync(kind, appKey, ct);
        var given = drafts.All.Where(d => d.Kind == kind && d.AppKey == appKey).Select(d => Of(d, published.FirstOrDefault(p => p.Key == d.Key)?.Module))
            .ToList();
        var stored = published.Where(d => drafts.Find(d.Kind, d.Key, d.AppKey) is null && !drafts.Removes(d.Kind, d.Key));
        return stored.Concat(given).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
    }
}

/// <summary>
/// the definitions the engines derive at run time and nothing stores (the pages, forms, data sources and actions of a model, the conventional actions of a
/// record type or a model). The impact check asks it before it calls a reference missing; the engines that derive them implement it, so the check knows what
/// run time knows. A module that is switched off is still there.
/// </summary>
public interface IDerivedDefinitions
{
    /// <summary>True when (kind, key) is derived from the published definitions with <paramref name="drafts"/> over them (a key derived only while a form or
    /// page uses it counts the drafts' forms and pages).</summary>
    Task<bool> ExistsAsync(string kind, string key, DraftedDefinitions drafts, CancellationToken ct = default);
}
