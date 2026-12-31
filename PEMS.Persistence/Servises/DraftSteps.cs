using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.Definitions;

namespace PEMS.Persistence.Services;

/// <summary>The last saves of every open draft, and the last names, so the last change can be undone. The store keeps one draft row, so the payloads are kept in memory: up to <see
/// cref="Most"/> of each draft for a working day; after a restart there is nothing to undo, and the draft itself is as it was. Every save goes through here
/// (<see cref="IDefinitionDrafted"/>), whichever editor made it.</summary>
public sealed class DraftSteps(IMemoryCache cache) : IDefinitionDrafted
{
    private const int Most = 30;
    private static readonly TimeSpan Kept = TimeSpan.FromHours(10);
    private readonly Lock _gate = new();
    private long _saves;

    private sealed record Step(long Save, string Payload);
    private sealed record Steps(int Version, List<Step> Saved);

    public Task DraftedAsync(DefinitionDraft draft, CancellationToken ct)
    {
        var key = KeyOf(draft.AppKey, draft.Kind, draft.Key);
        lock (_gate)
        {
            if (draft.Discarded) { cache.Remove(key); return Task.CompletedTask; }
            if (cache.Get<Steps>(key) is not { } steps || steps.Version != draft.Version) steps = new(draft.Version, []);
            if (steps.Saved.LastOrDefault()?.Payload != draft.PayloadJson) steps.Saved.Add(new(++_saves, draft.PayloadJson));
            if (steps.Saved.Count > Most) steps.Saved.RemoveAt(0);
            cache.Set(key, steps, new MemoryCacheEntryOptions { SlidingExpiration = Kept, Size = 1 });
        }
        return Task.CompletedTask;
    }

    /// <summary>The payload before the last save of this draft, which is forgotten; null when the draft is not the one kept here, or nothing was saved
    /// before it.</summary>
    public string? Back(DefinitionSummary row, int version, string payload)
    {
        lock (_gate)
        {
            if (cache.Get<Steps>(KeyOf(row.AppKey, row.Kind, row.Key)) is not { } steps || steps.Version != version || steps.Saved.Count < 2
                || steps.Saved[^1].Payload != payload) return null;
            steps.Saved.RemoveAt(steps.Saved.Count - 1);
            return steps.Saved[^1].Payload;
        }
    }

    /// <summary>A definition got another name: names count at once and stand in no draft, so the one before is kept beside the saves.</summary>
    public void Renamed(DefinitionSummary row)
    {
        lock (_gate)
        {
            var key = NamesOf(row);
            var names = cache.Get<List<Step>>(key) ?? [];
            names.Add(new(++_saves, row.TitleJson));
            if (names.Count > Most) names.RemoveAt(0);
            cache.Set(key, names, new MemoryCacheEntryOptions { SlidingExpiration = Kept, Size = 1 });
        }
    }

    /// <summary>The name before the last change of it, which is forgotten; null when a save of the draft came after it, which is undone first.</summary>
    public string? NameBefore(DefinitionSummary row)
    {
        lock (_gate)
        {
            if (cache.Get<List<Step>>(NamesOf(row)) is not { Count: > 0 } names) return null;
            var last = names[^1];
            if (cache.Get<Steps>(KeyOf(row.AppKey, row.Kind, row.Key)) is { Saved: { Count: > 1 } saved } && saved[^1].Save > last.Save) return null;
            names.Remove(last);
            return last.Payload;
        }
    }

    private static string NamesOf(DefinitionSummary row) => KeyOf(row.AppKey, row.Kind, row.Key) + "|names";

    private static string KeyOf(string app, string kind, string key) => $"draft-steps|{app}|{kind}|{key}";
}
