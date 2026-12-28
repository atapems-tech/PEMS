using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>The texts of the annotation bar and note form of <see cref="PemsFilePreview"/> (inputs, ADR-0008); the defaults are the platform's
/// two languages.</summary>
public sealed record FilePreviewTexts
{
    /// <summary>The name of the frame when the file gives none.</summary>
    public TranslatableText Title { get; init; } = DefaultTexts.Text("ui.filePreview.title");
    /// <summary>The button that opens the preview in a window (the look "modal").</summary>
    public TranslatableText Open { get; init; } = DefaultTexts.Text("ui.filePreview.open");
    public TranslatableText Annotate { get; init; } = DefaultTexts.Text("ui.filePreview.annotate");
    public TranslatableText Previous { get; init; } = DefaultTexts.Text("ui.filePreview.previous");
    public TranslatableText Next { get; init; } = DefaultTexts.Text("ui.filePreview.next");
    public TranslatableText Page { get; init; } = DefaultTexts.Text("ui.filePreview.page");
    public TranslatableText Pin { get; init; } = DefaultTexts.Text("ui.filePreview.pin");
    public TranslatableText Note { get; init; } = DefaultTexts.Text("ui.filePreview.note");
    public TranslatableText Save { get; init; } = DefaultTexts.Text("ui.filePreview.save");
    public TranslatableText Remove { get; init; } = DefaultTexts.Text("ui.filePreview.remove");
    public TranslatableText Cancel { get; init; } = DefaultTexts.Text("ui.filePreview.cancel");
    public TranslatableText Loading { get; init; } = DefaultTexts.Text("ui.filePreview.loading");
    public TranslatableText Error { get; init; } = DefaultTexts.Text("ui.filePreview.error");
}
