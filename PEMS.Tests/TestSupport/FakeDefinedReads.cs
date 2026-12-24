using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1250 (wave 2g): a stand-in for the shipped data sources and actions a service reads through IDefinedReads / IDefinedCounts (the sources are checked on a running main;
/// here the service is checked against the rows and the refusal the test hands it). Every call is kept in <see cref="Runs"/> / <see cref="Asked"/>.
/// </summary>
public sealed class FakeDefinedReads : IDefinedReads, IDefinedCounts
{
    public Dictionary<string, List<IReadOnlyDictionary<string, object?>>> Rows { get; } = new();
    public Dictionary<string, int> Counts { get; } = new();
    public string? Refusal { get; set; }
    public List<(string Key, object Values)> Runs { get; } = new();
    public List<(string Key, string Query)> Asked { get; } = new();

    public Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> RowsAsync(string key, IEnumerable<KeyValuePair<string, string?>>? query = null, int take = 200, CancellationToken ct = default)
    {
        Asked.Add((key, string.Join("&", (query ?? []).Select(q => q.Key + "=" + q.Value))));
        return Task.FromResult<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(Rows.TryGetValue(key, out var r) ? r : []);
    }

    /// <summary>The rows of <see cref="Rows"/> under the name of the role.</summary>
    public Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> RowsOfRoleAsync(string role, IEnumerable<KeyValuePair<string, string?>>? query = null, int take = 200, CancellationToken ct = default) => RowsAsync(role, query, take, ct);

    public Task<List<T>> RowsAsync<T>(string key, object? filters = null, int take = 200, CancellationToken ct = default) => Task.FromResult(new List<T>());

    public Task<int> CountAsync(string key, CancellationToken ct = default) => Task.FromResult(Counts.TryGetValue(key, out var n) ? n : 0);

    /// <summary>The count of a filtered source, by the filter values as text (for example <c>employee=2</c>); a key without such an entry counts <see cref="Counts"/> or 0.</summary>
    public Dictionary<string, int> FilteredCounts { get; } = new();

    public Task<int> CountFilteredAsync(string key, object? filters, CancellationToken ct = default)
    {
        var text = string.Join("&", (filters?.GetType().GetProperties() ?? []).Select(p => p.Name + "=" + p.GetValue(filters)));
        return Task.FromResult(FilteredCounts.TryGetValue(key + "?" + text, out var f) ? f : Counts.TryGetValue(key, out var n) ? n : 0);
    }

    /// <summary>The key each role stands for, as the shipped module definitions name it (settings.roles).</summary>
    public Dictionary<string, string> Roles { get; } = new() { ["overdue-work-count"] = "task-overdue-count" };

    public Task<int> CountRoleAsync(string role, object? filters, CancellationToken ct = default) => CountFilteredAsync(Roles[role], filters, ct);

    public Task<string?> RunAsync(string key, object values, CancellationToken ct = default)
    {
        Runs.Add((key, values));
        return Task.FromResult(Refusal);
    }
}
