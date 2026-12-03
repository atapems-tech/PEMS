namespace PEMS.Application.Interfaces;

public sealed record LetterTemplatePreviewRow(int Id, string Name, string Type, string Priority, string Confidentiality, string Subject, string Body);

/// <summary>
/// SCRUM-717: the letter templates as operations. SCRUM-1068 (Robust DEC B4): the list, the edit form, the save and the switch run on the generic entity provider and handlers
/// (entity <c>LetterTemplate</c>); two reads have no generic home yet and stay here: the token check the save runs (<c>validate</c>) and the preview with sample values (SCRUM-830).
/// Managing templates belongs to the reviewers: Correspondence.Approve is the floor of every operation, as the controller had it.
/// </summary>
public interface ILetterTemplateOperations
{
    /// <summary>The template with sample values (not the data of a real letter) put in its tokens; the body is rich text that was sanitized when saved, the values are encoded.</summary>
    [PEMS.Application.Common.PemsOperation("LetterTemplatePage", "Preview", "Correspondence.Approve")]
    Task<List<LetterTemplatePreviewRow>> PreviewAsync(int id);

    /// <summary>The save refuses a token that is not a known placeholder (in the subject or the body), with the list of the allowed ones; the entity handlers run it as their <c>validate</c>.</summary>
    [PEMS.Application.Common.PemsOperation("LetterTemplatePage", "CheckTokens", "Correspondence.Approve")]
    Task<(bool Success, string? Error)> CheckTokensAsync(string? subject, string? body, string? culture = null);
}
