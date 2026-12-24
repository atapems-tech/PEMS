using PEMS.Application.Interfaces;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1250 (wave 2f): the letters the document workflow makes are records of the model correspondence.letter, written through <see cref="IRecordCreator"/>. The workflow tests look at the
/// document flow, not at the model pipeline (its rules, defaults and index have their own spec tests), so this fake only records what was asked for.
/// </summary>
public sealed class FakeRecordCreator : IRecordCreator
{
    public List<(string RecordType, IReadOnlyDictionary<string, object?> Values)> Created { get; } = new();

    /// <summary>The letters made, as the workflow tests read them.</summary>
    public IEnumerable<(string LetterType, string LetterNumber, string Subject, int? RelatedDocumentId)> CreatedLetters
        => Created.Where(c => c.RecordType == "correspondence.letter").Select(c => ((string)c.Values["letter-type"]!, (string)c.Values["letter-number"]!, (string)c.Values["subject"]!, (int?)c.Values["related-document"]));

    private int _nextId = 1;

    public Task<RecordCreateResult> CreateAsync(string recordType, IReadOnlyDictionary<string, object?> values, string? userName = null, IReadOnlyCollection<string>? roles = null, CancellationToken ct = default)
    {
        Created.Add((recordType, values));
        return Task.FromResult(new RecordCreateResult(_nextId++, null));
    }

    public Task<RecordCreateResult> FindOrCreateByTitleAsync(string recordType, string title, string? userName = null, CancellationToken ct = default)
        => CreateAsync(recordType, new Dictionary<string, object?> { ["title"] = title.Trim() }, userName, null, ct);
}
