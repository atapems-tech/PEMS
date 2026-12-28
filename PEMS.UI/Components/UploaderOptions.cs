using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// The uploader. It is a real <input type="file"> inside the page's form, so it posts and works without scripting; pems-upload.js adds
// drag and drop, a list of the chosen files with their sizes, and the same size and type check the server guard makes (UploadOptions), so a user learns
// before the post and not after it.

/// <summary>The texts of the uploader; <see cref="Default"/> is used when a page gives none, so the 30 import and attachment inputs do not each repeat
/// them.</summary>
public sealed record UploaderTexts
{
    public required TranslatableText Drop { get; init; }
    public required TranslatableText Choose { get; init; }
    /// <summary>"{0}" is the file name, "{1}" the limit in MB.</summary>
    public required TranslatableText TooBig { get; init; }
    /// <summary>"{0}" is the file name, "{1}" the allowed types.</summary>
    public required TranslatableText WrongType { get; init; }
    public required TranslatableText Remove { get; init; }
    public TranslatableText Preview { get; init; } = DefaultTexts.Text("ui.uploader.preview");
    /// <summary>What stands in the preview of a file the browser cannot show, with the link that downloads it.</summary>
    public TranslatableText NoPreview { get; init; } = DefaultTexts.Text("ui.uploader.noPreview");
    public TranslatableText Download { get; init; } = DefaultTexts.Text("ui.uploader.download");
    public TranslatableText Close { get; init; } = DefaultTexts.Text("ui.uploader.close");

    public static UploaderTexts Default => new()
    {
        Drop = DefaultTexts.Text("ui.uploader.drop"),
        Choose = DefaultTexts.Text("ui.uploader.choose"),
        TooBig = DefaultTexts.Text("ui.uploader.tooBig"),
        WrongType = DefaultTexts.Text("ui.uploader.wrongType"),
        Remove = DefaultTexts.Text("ui.uploader.remove")
    };
}

/// <summary>Inputs of <see cref="PemsUploader"/> (rendered only by pems-field for <c>FieldDescriptor.Upload</c>).</summary>
public sealed record UploaderOptions : FrameOptions
{
    public required string Name { get; init; }
    public string? Id { get; init; }
    /// <summary>The allowed extensions and types as in the HTML <c>accept</c> attribute (<c>.xlsx,.xlsm</c>); empty allows any type the server
    /// allows.</summary>
    public string? Accept { get; init; }
    public bool Multiple { get; init; }
    public bool Required { get; init; }
    /// <summary>The shared size setting: sm for the compact inputs of tables and modals, md (default) or lg.</summary>
    public Size Size { get; init; } = Size.Medium;
    /// <summary>The largest single file in MB; the page leaves it out and the tag helper fills it from the upload setting.</summary>
    public int? MaxMb { get; init; }
    public UploaderTexts? Texts { get; init; }
    public string? Css { get; init; }
}

/// <summary>The upload limits the uploader shows; implemented by the host from its upload setting (<c>Uploads__MaxFileSizeMb</c>).</summary>
public interface IUploadLimits
{
    int MaxFileSizeMb { get; }
}
