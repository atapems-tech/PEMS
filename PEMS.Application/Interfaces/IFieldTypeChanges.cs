namespace PEMS.Application.Interfaces;

/// <summary>What a type change of a published model field does to its values.</summary>
public sealed record FieldTypeChange(string From, string To, int Rows, int Fitting, int NotFitting, IReadOnlyList<string> Samples, bool SamplesHidden,
    IReadOnlyList<string> UsedIn, string? Problem);

/// <summary>Asks what a type change of a model field would do, before it is made; reads only.</summary>
public interface IFieldTypeChanges
{
    /// <summary>One row for the published field <paramref name="field"/> of the model <paramref name="reference"/> (<c>appKey:kind:key</c>) as a field of
    /// another <paramref name="type"/> (or size, or lookup target).</summary>
    Task<List<FieldTypeChange>> TypeChangeAsync(string reference, string field, string type, string? maxLength = null, string? precision = null,
        string? scale = null, string? target = null);
}
