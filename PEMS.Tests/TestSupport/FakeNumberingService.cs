using PEMS.Application.Interfaces;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// A light INumberingService for tests in memory, where the "UPDATE ... OUTPUT" of the real one does not work. For tests that only need a certain,
/// unique number; that the numbering itself is atomic is tested on a real SQL Server.
/// </summary>
public class FakeNumberingService : INumberingService
{
    private readonly Dictionary<string, int> _scoped = new(StringComparer.OrdinalIgnoreCase);

    public Task<int> GetNextValueAsync(string documentType, string scopeKey)
    {
        var key = documentType + "|" + scopeKey;
        _scoped[key] = _scoped.TryGetValue(key, out var v) ? v + 1 : 1;
        return Task.FromResult(_scoped[key]);
    }

    public Task RaiseValueAsync(string documentType, string scopeKey, int floor)
    {
        var key = documentType + "|" + scopeKey;
        if (_scoped.TryGetValue(key, out var v) && v < floor) _scoped[key] = floor;
        return Task.CompletedTask;
    }
}
