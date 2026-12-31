using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

// The render plans of the definition pipeline and the results the users of one permission set share.

/// <summary>One definition version compiled for the pipeline: parsed once, never changed; every request works on its own copy
/// (<see cref="Instantiate"/>).</summary>
public sealed record RenderPlan(string Kind, string Key, string ContentHash, JsonNode Template)
{
    public JsonNode Instantiate() => Template.DeepClone();
}

/// <summary>Definitions are compiled into <see cref="RenderPlan"/>s once per content hash instead of being parsed on every request.</summary>
public sealed class RenderPlanCache
{
    private sealed record Entry(string Hash, RenderPlan Plan);

    private readonly ConcurrentDictionary<(string Kind, string Key, string AppKey), Entry> _plans = new();
    private long _compiles;

    /// <summary>How many plans were compiled (diagnostics: after warm-up this stays flat).</summary>
    public long Compiles => Interlocked.Read(ref _compiles);

    /// <summary>The plan of this version; the last good plan when this version does not compile; null when there is none at all.</summary>
    public RenderPlan? Get(PublishedDefinition published)
    {
        var id = (published.Kind, published.Key, published.AppKey);
        if (_plans.TryGetValue(id, out var current) && current.Hash == published.ContentHash) return current.Plan;
        try
        {
            var template = JsonNode.Parse(published.PayloadJson) ?? throw new JsonException("The payload is empty.");
            var plan = new RenderPlan(published.Kind, published.Key, published.ContentHash, template);
            _plans[id] = new Entry(published.ContentHash, plan);         // one assignment: the swap is atomic
            Interlocked.Increment(ref _compiles);
            return plan;
        }
        catch (JsonException)
        {
            return _plans.TryGetValue(id, out var lastGood) ? lastGood.Plan : null;
        }
    }
}

/// <summary>Results shared by the users of one permission set (the items of the menu they see). The key is (the sorted roles, scope).</summary>
public sealed class PermissionSetCache(TimeProvider? time = null)
{
    private sealed record Entry(object Value, DateTimeOffset Expires);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>The same roles in any order and case are the same set.</summary>
    public static string Key(IEnumerable<string> roles, string scope)
        => string.Join(',', roles.Select(r => r.Trim().ToLowerInvariant()).Where(r => r.Length > 0).Distinct().OrderBy(r => r, StringComparer.Ordinal))
            + "|" + scope;

    /// <summary>The cached value, or the one <paramref name="factory"/> makes (kept for <paramref name="ttl"/>).</summary>
    public async Task<T> GetOrAddAsync<T>(string key, TimeSpan ttl, Func<Task<T>> factory) where T : class
    {
        var now = _time.GetUtcNow();
        if (_entries.TryGetValue(key, out var hit) && hit.Expires > now) return (T)hit.Value;
        var value = await factory();
        _entries[key] = new Entry(value, now + ttl);
        return value;
    }

    public void Clear() => _entries.Clear();
}
