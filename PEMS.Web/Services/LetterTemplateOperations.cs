using System.Globalization;
using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Services;

/// <summary>SCRUM-717: the letter template operations. SCRUM-1068: the list, load, save and switch moved to the generic entity provider and handlers; the preview and the token check stay.</summary>
public sealed class LetterTemplateOperations(ILetterTemplateService templates) : ILetterTemplateOperations
{
    public async Task<List<LetterTemplatePreviewRow>> PreviewAsync(int id)
    {
        var t = await templates.GetAsync(id);
        if (t == null) return [];
        var sample = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Date"] = DateTime.Today.ToString("yyyy-MM-dd"), ["UserName"] = "Sample User", ["LetterType"] = t.LetterType ?? "Outgoing", ["ParentNumber"] = "LTR-0001", ["ParentSubject"] = "Sample subject",
            ["ParentDate"] = DateTime.Today.ToString("yyyy-MM-dd"), ["Counterparty"] = "Sample Company", ["ParentProject"] = "Sample Project"
        };
        return [new LetterTemplatePreviewRow(t.LetterTemplateId, t.Name, t.LetterType ?? "", t.Priority, t.ConfidentialityLevel, LetterTemplatePlaceholders.Apply(t.Subject, sample, htmlEncode: false), LetterTemplatePlaceholders.Apply(t.Body, sample, htmlEncode: true) ?? "")];
    }

    public Task<(bool Success, string? Error)> CheckTokensAsync(string? subject, string? body, string? culture = null)
    {
        var unknown = LetterTemplatePlaceholders.Unknown(subject).Concat(LetterTemplatePlaceholders.Unknown(body)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (unknown.Count == 0) return Task.FromResult<(bool, string?)>((true, null));
        var found = string.Join(", ", unknown.Select(u => "{{" + u + "}}"));
        var allowed = string.Join(", ", LetterTemplatePlaceholders.All.Select(a => "{{" + a + "}}"));
        var message = TranslatableText.Of(("en", $"Unknown placeholder: {found} - allowed placeholders: {allowed}"), ("fa", $"نشانه‌ی جایگزینی ناشناخته: {found} - نشانه‌های مجاز: {allowed}"));
        return Task.FromResult<(bool, string?)>((false, message.Resolve(CultureInfo.InvariantCulture, string.IsNullOrWhiteSpace(culture) ? "fa" : culture)));
    }
}
