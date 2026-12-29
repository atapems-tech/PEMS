namespace PEMS.Application.Interfaces;

/// <summary>The answer of <see cref="IRecordCreator.CreateAsync"/>: the id of the new record, or why it was refused (the text in the language of the
/// request).</summary>
public sealed record RecordCreateResult(int? Id, string? Refusal)
{
    public bool Ok => Id.HasValue;
}

/// <summary>One record of a model written by server code, through the same pipeline a form action and a flow effect use (field defaults, computed fields,
/// required, rules, unique, numbering, rich-text cleaning, the knowledge-base index, rollups). For code that still runs a step of its own (an old service) and
/// must not write a model's table itself.</summary>
public interface IRecordCreator
{
    Task<RecordCreateResult> CreateAsync(string recordModel, IReadOnlyDictionary<string, object?> values, string? userName = null,
        IReadOnlyCollection<string>? roles = null, CancellationToken ct = default);
}
