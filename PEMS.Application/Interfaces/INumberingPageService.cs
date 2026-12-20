namespace PEMS.Application.Interfaces;

public class NumberingSchemeFormRowDto
{
    public string DocumentType { get; set; } = string.Empty;
    public string Pattern { get; set; } = string.Empty;
    public int PadWidth { get; set; }
    public string Calendar { get; set; } = string.Empty;
    public string ResetPeriod { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public bool AllowManualEntry { get; set; }
}

public class NumberingPreviewRowDto
{
    public string DocumentType { get; set; } = string.Empty;
    public string Pattern { get; set; } = string.Empty;
    public int PadWidth { get; set; }
    public string Calendar { get; set; } = string.Empty;
    public string ResetPeriod { get; set; } = string.Empty;
    public string? Number { get; set; }
    public string? Error { get; set; }
}

public sealed record NumberingActionResult(bool Success, string? Error);

/// <summary>SCRUM-638: the Admin document numbering page as operations: the schemes, one save, and the live preview. The two VDR numbers are actions of the vdr module (record.number).</summary>
public interface INumberingPageService
{
    [PEMS.Application.Common.PemsOperation("Numbering", "Schemes", Roles = "SystemAdmin")]
    Task<List<NumberingSchemeView>> SchemesAsync();

    [PEMS.Application.Common.PemsOperation("Numbering", "SchemeOf", Roles = "SystemAdmin")]
    Task<List<NumberingSchemeFormRowDto>> SchemeOfAsync(string documentType);

    /// <summary>Success carries the key Num_Saved (the message); a refusal carries the key of the service.</summary>
    [PEMS.Application.Common.PemsOperation("Numbering", "Save", Roles = "SystemAdmin")]
    Task<NumberingActionResult> SaveAsync(NumberingSchemeInput input);

    [PEMS.Application.Common.PemsOperation("Numbering", "Preview", Roles = "SystemAdmin")]
    Task<List<NumberingPreviewRowDto>> PreviewAsync(string documentType, string pattern, int padWidth, string calendar, string resetPeriod);
}
