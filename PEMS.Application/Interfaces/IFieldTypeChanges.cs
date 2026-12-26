namespace PEMS.Application.Interfaces;

/// <summary>
/// SCRUM-1418: what a type change of a published model field does to its values: the field types <paramref name="From"/> and <paramref name="To"/>, the <paramref name="Rows"/> of the table, how many
/// values fit the new type and how many do not (the other rows are empty), up to ten of the values that do not fit (none, and <paramref name="SamplesHidden"/>, when the user may not read every value
/// of the field), the places that name the field (<c>kind key /pointer</c>) and the reason the change cannot be made (<c>en | fa</c>), if there is one.
/// </summary>
public sealed record FieldTypeChange(string From, string To, int Rows, int Fitting, int NotFitting, IReadOnlyList<string> Samples, bool SamplesHidden, IReadOnlyList<string> UsedIn, string? Problem);

/// <summary>SCRUM-1418: asks what a type change of a model field would do, before it is made; reads only.</summary>
public interface IFieldTypeChanges
{
    /// <summary>
    /// One row for the published field <paramref name="field"/> of the model <paramref name="reference"/> (<c>appKey:kind:key</c>) as a field of another <paramref name="type"/> (or size, or lookup
    /// target); no row for a field that is not published, whose type changes freely. A choice field takes the choices the draft gives it.
    /// </summary>
    [PEMS.Application.Common.PemsOperation("Designer", "TypeChange", "Definitions.View")]
    Task<List<FieldTypeChange>> TypeChangeAsync(string reference, string field, string type, string? maxLength = null, string? precision = null, string? scale = null, string? target = null);
}
