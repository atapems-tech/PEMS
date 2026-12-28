using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using DefaultTexts = PEMS.UI.Abstractions.DefaultTexts;
using TranslatableText = PEMS.UI.Abstractions.TranslatableText;

namespace PEMS.Persistence.Services;

/// <summary>Counters of the definition cache since the process started: shown in the storage report so a cache that does not work is visible. Thread safe, no
/// I/O.</summary>
public static class DefinitionCacheStats
{
    private static long _hits, _misses, _stampReads, _evictions;
    public static long Hits => Interlocked.Read(ref _hits);
    public static long Misses => Interlocked.Read(ref _misses);
    public static long StampReads => Interlocked.Read(ref _stampReads);
    public static long Evictions => Interlocked.Read(ref _evictions);
    internal static void Hit() => Interlocked.Increment(ref _hits);
    internal static void Miss() => Interlocked.Increment(ref _misses);
    internal static void StampRead() => Interlocked.Increment(ref _stampReads);
    internal static void Evict() => Interlocked.Increment(ref _evictions);
}

/// <summary>Runtime read side of the definition store (ADR-0010 section 5): the published version only, cached per (kind, key). A cached entry is trusted
/// while the per-kind stamp is unchanged; the stamp itself is read at most once per second, so another instance sees a publish within about 2 seconds, and
/// the instance that published evicts at once.</summary>
public sealed class DefinitionStore : IDefinitionStore
{
    private static readonly TimeSpan StampLifetime = TimeSpan.FromSeconds(1);
    private readonly PEMSDbContext _db;
    private readonly IMemoryCache _cache;

    public DefinitionStore(PEMSDbContext db, IMemoryCache cache)
    {
        _db = db;
        _cache = cache;
    }

    private sealed record Entry(long Stamp, PublishedDefinition? Value);

    private const string GenerationKey = "defgeneration";
    private static readonly object GenerationGate = new();

    /// <summary>The token of everything this instance caches of the definitions; <see cref="Forget"/> cancels it, which drops every entry made with it. A
    /// read takes it before it reads the stamp, so an entry that another request was still building while a set was rolled back is dropped too.</summary>
    private CancellationToken Generation()
    {
        if (_cache.TryGetValue(GenerationKey, out CancellationTokenSource? now)) return now!.Token;
        lock (GenerationGate)
        {
            if (!_cache.TryGetValue(GenerationKey, out now))
                _cache.Set(GenerationKey, now = new CancellationTokenSource(), new MemoryCacheEntryOptions { Priority = CacheItemPriority.NeverRemove });
            return now!.Token;
        }
    }

    private void Keep<T>(string key, T value, TimeSpan life, CancellationToken generation)
        => _cache.Set(key, value,
            new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = life }.AddExpirationToken(new CancellationChangeToken(generation)));

    public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
    {
        var generation = Generation();
        var stamp = await StampAsync(kind, ct);
        var cacheKey = $"def:{appKey}:{kind}:{key}";
        if (_cache.TryGetValue(cacheKey, out Entry? hit) && hit!.Stamp == stamp) { DefinitionCacheStats.Hit(); return hit.Value; }
        DefinitionCacheStats.Miss();

        // An old (kind, key) a stored container holds is served from that container (the four kinds are the stored source of truth); the rows below are the
        // fallback
        var row = (await SectionsAsync(ct)).Find(kind, key, appKey)?.Definition;
        // A module, model, screen or workflow is read from its [admin] table first; the old definition tables are the fallback
        row ??= appKey == "core" && AdminDefinitionTables.Holds(kind) ? (await AdminDefinitionTables.ReadAsync(_db, kind, key, ct))?.ToPublished() : null;
        row ??= await _db.Definitions.AsNoTracking()
            .Where(d => d.AppKey == appKey && d.Kind == kind && d.Key == key && d.PublishedVersionId != null)
            .Select(d => new PublishedDefinition(d.Kind, d.Key, d.AppKey, d.PublishedVersion!.VersionNumber, d.PublishedVersion.PayloadJson,
                d.PublishedVersion.ContentHash, d.TitleJson))
            .FirstOrDefaultAsync(ct);
        // A container is never served as itself
        if (row is not null && DefinitionSections.IsStoredContainer(row.Kind, row.PayloadJson)) row = null;
        if (row is not null) row = FixedModels.Shipped.Over(row);   // a model with fixed access is read as the package gives it
        Keep(cacheKey, new Entry(stamp, row), TimeSpan.FromHours(1), generation);
        return row;
    }

    /// <summary>All published definitions of a kind, cached by the same per-kind stamp as a single read (the route table and the entity registry read whole
    /// kinds).</summary>
    public async Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
    {
        var generation = Generation();
        var stamp = await StampAsync(kind, ct);
        var cacheKey = $"deflist:{appKey}:{kind}";
        if (_cache.TryGetValue(cacheKey, out ListEntry? hit) && hit!.Stamp == stamp) { DefinitionCacheStats.Hit(); return hit.Value; }
        DefinitionCacheStats.Miss();

        var rows = await _db.Definitions.AsNoTracking()
            .Where(d => d.AppKey == appKey && d.Kind == kind && d.PublishedVersionId != null)
            .OrderBy(d => d.Key)
            .Select(d => new PublishedDefinition(d.Kind, d.Key, d.AppKey, d.PublishedVersion!.VersionNumber, d.PublishedVersion.PayloadJson,
                d.PublishedVersion.ContentHash, d.TitleJson))
            .ToListAsync(ct);
        if (appKey == "core" && AdminDefinitionTables.Holds(kind) && await AdminDefinitionTables.ListAsync(_db, kind, ct) is { Count: > 0 } admin)
        {
            // The [admin] rows first; an old row of the same key is the fallback only
            var keys = admin.Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
            rows = admin.Select(a => a.ToPublished()).Concat(rows.Where(r => !keys.Contains(r.Key))).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
        }
        // The definitions the stored containers give come first; a container is never listed as itself
        var held = (await SectionsAsync(ct)).List(kind, appKey);
        var heldKeys = held.Select(h => h.Key).ToHashSet(StringComparer.Ordinal);
        rows = held.Concat(rows.Where(r => !heldKeys.Contains(r.Key) && !DefinitionSections.IsStoredContainer(r.Kind, r.PayloadJson)))
            .OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
        if (kind == FixedModels.Kind) rows = rows.Select(FixedModels.Shipped.Over).ToList();
        Keep(cacheKey, new ListEntry(stamp, rows), TimeSpan.FromHours(1), generation);
        return rows;
    }

    private sealed record ListEntry(long Stamp, IReadOnlyList<PublishedDefinition> Value);

    /// <summary>
    /// The stamp a cached entry of <paramref name="kind"/> is checked against: the kind's own, plus the four container kinds' (an old key may
    /// be served from a container, so a publish of a container makes every cached entry stale). The stamps only grow, so the sum moves whenever one of them
    /// does.
    /// </summary>
    private async Task<long> StampAsync(string kind, CancellationToken ct)
    {
        var value = await OwnStampAsync(kind, ct);
        foreach (var container in DefinitionSections.ContainerKinds)
            if (container != kind) value += await OwnStampAsync(container, ct);
        return value;
    }

    private async Task<long> OwnStampAsync(string kind, CancellationToken ct)
    {
        var stampKey = "defstamp:" + kind;
        if (_cache.TryGetValue(stampKey, out long cached)) return cached;
        DefinitionCacheStats.StampRead();
        var generation = Generation();
        var value = await _db.DefinitionStamps.AsNoTracking().Where(s => s.Kind == kind).Select(s => s.Value).FirstOrDefaultAsync(ct);
        Keep(stampKey, value, StampLifetime, generation);
        return value;
    }

    private sealed record SectionsEntry(long Stamp, DefinitionSectionIndex Value);

    /// <summary>The index of the old definitions the published containers give (<see cref="DefinitionSectionIndex"/>), built on the first read and again when
    /// a container kind's stamp moves.</summary>
    public async Task<DefinitionSectionIndex> SectionsAsync(CancellationToken ct = default)
    {
        var generation = Generation();
        var stamp = 0L;
        foreach (var container in DefinitionSections.ContainerKinds) stamp += await OwnStampAsync(container, ct);
        stamp += await OwnStampAsync(MenuSection.Kind, ct);   // a menu row of its own may win over a module's menu section
        if (_cache.TryGetValue(SectionsKey, out SectionsEntry? hit) && hit!.Stamp == stamp) return Served(hit.Value);
        var index = await BuildSectionsAsync(_db, ct);
        // the standard titles a definition leaves out are engine texts too: read again with the words this index changes
        if (Tell(index.Texts)) index = await BuildSectionsAsync(_db, ct);
        Keep(SectionsKey, new SectionsEntry(stamp, index), TimeSpan.FromHours(1), generation);
        return Served(index);
    }

    private const string SectionsKey = "defsections";
    private static IReadOnlyDictionary<string, (string? En, string? Fa)>? _texts;   // the changed engine texts as last told

    /// <summary>Only the index that is served says which module pieces and changed engine texts are published, also after a change that was rolled
    /// back.</summary>
    private static DefinitionSectionIndex Served(DefinitionSectionIndex index)
    {
        index.Pieces.Publish();
        Tell(index.Texts);
        return index;
    }

    /// <summary>The engine texts are these from now on; false when they were already.</summary>
    private static bool Tell(IReadOnlyDictionary<string, (string? En, string? Fa)> texts)
    {
        var told = Interlocked.Exchange(ref _texts, texts);
        if (told == texts || (told?.Count ?? 0) == texts.Count && texts.All(t => told!.TryGetValue(t.Key, out var was) && was == t.Value)) return false;
        DefaultTexts.Change(texts.ToDictionary(t => t.Key, t => TranslatableText.Of(("en", t.Value.En), ("fa", t.Value.Fa)), StringComparer.Ordinal));
        return true;
    }

    /// <summary>The index built from the published container rows of the database (no cache; the start-up archive and the impact check read it
    /// once, with the containers of <paramref name="last"/> behind the others).</summary>
    public static async Task<DefinitionSectionIndex> BuildSectionsAsync(PEMSDbContext db, CancellationToken ct = default,
        IReadOnlySet<(string AppKey, string Kind, string Key)>? last = null)
    {
        var kinds = DefinitionSections.ContainerKinds.ToList();
        var rows = await db.Definitions.AsNoTracking()
            .Where(d => kinds.Contains(d.Kind) && d.PublishedVersionId != null)
            .Select(d => new StoredContainer(d.Kind, d.Key, d.AppKey, d.PublishedVersion!.VersionNumber, d.PublishedVersion.PayloadJson,
                d.TitleJson, d.DescriptionJson))
            .ToListAsync(ct);
        // A module's menu section is served as its menu definition, except where a published menu row an administrator changed (or made) holds the same key:
        // that row stays served
        var own = await db.Definitions.AsNoTracking()
            .Where(d => d.Kind == MenuSection.Kind && d.PublishedVersionId != null && (d.IsCustomized || d.Origin == DefinitionOrigin.Customer))
            .Select(d => new { d.AppKey, d.Kind, d.Key }).ToListAsync(ct);
        return DefinitionSectionIndex.Build(rows, own.Select(d => (d.AppKey, d.Kind, d.Key)).ToHashSet(), last);
    }

    /// <summary>
    /// Every published definition of <paramref name="kinds"/> (old kinds; every appKey) as the engines are served them: the ones the stored
    /// containers give (<paramref name="index"/>), then the published rows of their own that no container holds; a container is never one of them. The
    /// workbench tools (translations, counts, the editor's examples) and the impact check enumerate definitions through this, so an old row archived into
    /// its container is still seen, by its old kind and key.
    /// </summary>
    public static async Task<IReadOnlyList<PublishedDefinition>> PublishedOfKindsAsync(PEMSDbContext db, DefinitionSectionIndex index,
        IReadOnlyCollection<string> kinds, CancellationToken ct = default)
    {
        var wanted = kinds.Distinct(StringComparer.Ordinal).ToList();
        var held = index.All.Select(h => h.Definition).Where(d => wanted.Contains(d.Kind)).ToList();
        var heldIds = held.Select(d => (d.AppKey, d.Kind, d.Key)).ToHashSet();
        var rows = await db.Definitions.AsNoTracking()
            .Where(d => wanted.Contains(d.Kind) && d.PublishedVersionId != null)
            .Select(d => new PublishedDefinition(d.Kind, d.Key, d.AppKey, d.PublishedVersion!.VersionNumber, d.PublishedVersion.PayloadJson,
                d.PublishedVersion.ContentHash, d.TitleJson))
            .ToListAsync(ct);
        return held.Concat(rows.Where(r => !heldIds.Contains((r.AppKey, r.Kind, r.Key)) && !DefinitionSections.IsStoredContainer(r.Kind, r.PayloadJson)))
            .OrderBy(d => d.Kind, StringComparer.Ordinal).ThenBy(d => d.AppKey, StringComparer.Ordinal).ThenBy(d => d.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>Called by the writer after a publish: the next read sees the new stamp immediately.</summary>
    public void Evict(string kind)
    {
        DefinitionCacheStats.Evict();
        _cache.Remove("defstamp:" + kind);
    }

    /// <summary>Forgets what this instance cached of the definitions. After the one transaction of a change set, committed or rolled back, an entry read
    /// inside it could carry a stamp the database no longer has (a rolled-back stamp comes back with the next publish), so it is dropped, not trusted. Every
    /// entry, not the keys of the set alone: a container gives many old keys, before and after the draft, and the stamp of any key counts the container
    /// kinds, so an entry of a definition outside the set carries the rolled-back stamp too. After a commit nothing is lost by it: the moved stamps made
    /// every entry stale already.</summary>
    public void Forget()
    {
        DefinitionCacheStats.Evict();
        lock (GenerationGate)
        {
            if (!_cache.TryGetValue(GenerationKey, out CancellationTokenSource? now)) return;
            _cache.Remove(GenerationKey);
            now!.Cancel();
        }
    }
}
