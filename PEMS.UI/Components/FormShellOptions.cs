using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>Inputs of <see cref="PemsFormSection"/>: a titled group of fields inside a form. Values and error texts come from the form state.</summary>
public sealed record FormSectionOptions
{
    public required TranslatableText Title { get; init; }
    public TranslatableText? Description { get; init; }
    public required IReadOnlyList<FieldDescriptor> Fields { get; init; }
    public int Columns { get; init; } = 1;
    public FormSectionPresentation Presentation { get; init; }
}
