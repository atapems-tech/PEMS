namespace PEMS.Application.Interfaces;

/// <summary>هیچ Controller/Service دیگری نباید مستقیماً شماره تولید کند - همه از اینجا می‌گیرند.</summary>
public interface INumberingService
{
    Task<int> GetNextValueAsync(string documentType, string scopeKey) =>
        throw new NotSupportedException("GetNextValueAsync is not supported by this numbering implementation.");

    /// <summary>Lifts the counter <paramref name="documentType"/> of <paramref name="scopeKey"/> to <paramref name="floor"/> when it is below it, so the next
    /// value is above numbers made outside the counter (typed by hand, imported). The counter is never lowered.</summary>
    Task RaiseValueAsync(string documentType, string scopeKey, int floor) => Task.CompletedTask;

    Task<string> ResolveNumberAsync(string documentType, string? enteredNumber, int? projectId = null, int? disciplineId = null) =>
        Task.FromResult(enteredNumber?.Trim() ?? string.Empty);
}
