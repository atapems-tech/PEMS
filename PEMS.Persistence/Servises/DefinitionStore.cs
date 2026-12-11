using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;

namespace PEMS.Persistence.Services;

/// <summary>Counters of the definition cache since the process started (SCRUM-786): shown in the storage report so a cache that does not work is visible. Thread safe, no I/O.</summary>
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

/// <summary>
/// Runtime read side of the definition store (ADR-0010 section 5): the published version only, cached per (kind, key). A cached entry is trusted while
/// the per-kind stamp is unchanged; the stamp itself is read at most once per second, so another instance sees a publish within about 2 seconds,
/// and the instance that published evicts at once.
/// </summary>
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

    public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
    {
        var stamp = await StampAsync(kind, ct);
        var cacheKey = $"def:{appKey}:{kind}:{key}";
        if (_cache.TryGetValue(cacheKey, out Entry? hit) && hit!.Stamp == stamp) { DefinitionCacheStats.Hit(); return hit.Value; }
        DefinitionCacheStats.Miss();

        // SCRUM-1252: a module, model, screen or workflow is read from its [admin] table first; the old definition tables are the fallback
        var row = appKey == "core" && AdminDefinitionTables.Holds(kind) ? (await AdminDefinitionTables.ReadAsync(_db, kind, key, ct))?.ToPublished() : null;
        row ??= await _db.Definitions.AsNoTracking()
            .Where(d => d.AppKey == appKey && d.Kind == kind && d.Key == key && d.PublishedVersionId != null)
            .Select(d => new PublishedDefinition(d.Kind, d.Key, d.AppKey, d.PublishedVersion!.VersionNumber, d.PublishedVersion.PayloadJson, d.PublishedVersion.ContentHash, d.TitleJson))
            .FirstOrDefaultAsync(ct);
        row = RegisteredDefinitions.Or(row, kind, key, appKey);   // SCRUM-1245: no row: the definition the product registers in code (a row always wins)
        _cache.Set(cacheKey, new Entry(stamp, row), TimeSpan.FromHours(1));
        return row;
    }

    /// <summary>All published definitions of a kind, cached by the same per-kind stamp as a single read (the route table and the entity registry read whole kinds).</summary>
    public async Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
    {
        var stamp = await StampAsync(kind, ct);
        var cacheKey = $"deflist:{appKey}:{kind}";
        if (_cache.TryGetValue(cacheKey, out ListEntry? hit) && hit!.Stamp == stamp) { DefinitionCacheStats.Hit(); return hit.Value; }
        DefinitionCacheStats.Miss();

        var rows = await _db.Definitions.AsNoTracking()
            .Where(d => d.AppKey == appKey && d.Kind == kind && d.PublishedVersionId != null)
            .OrderBy(d => d.Key)
            .Select(d => new PublishedDefinition(d.Kind, d.Key, d.AppKey, d.PublishedVersion!.VersionNumber, d.PublishedVersion.PayloadJson, d.PublishedVersion.ContentHash, d.TitleJson))
            .ToListAsync(ct);
        if (appKey == "core" && AdminDefinitionTables.Holds(kind) && await AdminDefinitionTables.ListAsync(_db, kind, ct) is { Count: > 0 } admin)
        {
            // SCRUM-1252: the [admin] rows first; an old row of the same key is the fallback only
            var keys = admin.Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
            rows = admin.Select(a => a.ToPublished()).Concat(rows.Where(r => !keys.Contains(r.Key))).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
        }
        var all = RegisteredDefinitions.Merge(kind, appKey, rows);   // SCRUM-1245: plus the registered definitions with no row
        _cache.Set(cacheKey, new ListEntry(stamp, all), TimeSpan.FromHours(1));
        return all;
    }

    private sealed record ListEntry(long Stamp, IReadOnlyList<PublishedDefinition> Value);

    private async Task<long> StampAsync(string kind, CancellationToken ct)
    {
        var stampKey = "defstamp:" + kind;
        if (_cache.TryGetValue(stampKey, out long cached)) return cached;
        DefinitionCacheStats.StampRead();
        var value = await _db.DefinitionStamps.AsNoTracking().Where(s => s.Kind == kind).Select(s => s.Value).FirstOrDefaultAsync(ct);
        _cache.Set(stampKey, value, StampLifetime);
        return value;
    }

    /// <summary>Called by the writer after a publish: the next read sees the new stamp immediately.</summary>
    public void Evict(string kind)
    {
        DefinitionCacheStats.Evict();
        _cache.Remove("defstamp:" + kind);
    }

    /// <summary>
    /// SCRUM-1257: forgets what this instance cached of a kind (its stamp, its list and the given keys). After the one transaction of a change set, committed or rolled back, an entry read inside
    /// it could carry a stamp the database no longer has (a rolled-back stamp comes back with the next publish), so it is dropped, not trusted.
    /// </summary>
    public void Forget(string kind, IEnumerable<string> keys, string appKey = "core")
    {
        Evict(kind);
        _cache.Remove($"deflist:{appKey}:{kind}");
        foreach (var key in keys) _cache.Remove($"def:{appKey}:{kind}:{key}");
    }
}
