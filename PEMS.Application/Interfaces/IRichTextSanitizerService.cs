namespace PEMS.Application.Interfaces;

/// <summary>Cleans the HTML of the rich text editor before it is saved, against XSS.</summary>
public interface IRichTextSanitizerService
{
    string Sanitize(string? html);

    // for a PDF or an export without rich text: plain text without HTML tags
    string ToPlainText(string? html);
}
