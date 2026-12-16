using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Web.Functions.Correspondence;

// SCRUM-1320 (W1-D, area LetterTemplate): the preview of a letter template with sample values and the token check of its save (design §4 correspondence.render-template-tokens), as a
// named query and a named action of the module correspondence. The code moved unchanged from LetterTemplateOperations (SCRUM-717, SCRUM-830); the floor of both is Correspondence.Approve,
// as the controller had it. The entity save of the templates runs the check as its validate (a named action), as it ran the operation.

public sealed record LetterTemplatePreviewRow(int Id, string Name, string Type, string Priority, string Confidentiality, string Subject, string Body);

public static class LetterTemplateReads
{
    public const string Permission = "Correspondence.Approve";

    /// <summary>The template with sample values (not the data of a real letter) put in its tokens; the body is rich text that was sanitized when saved, the values are encoded.</summary>
    public static async Task<List<LetterTemplatePreviewRow>> PreviewAsync(ILetterTemplateService templates, int id)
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

    /// <summary>A token that is not a known placeholder (in the subject or the body) refuses the save, with the list of the allowed ones; null when every token is known.</summary>
    public static NamedFunctionResult CheckTokens(string? subject, string? body)
    {
        var unknown = LetterTemplatePlaceholders.Unknown(subject).Concat(LetterTemplatePlaceholders.Unknown(body)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (unknown.Count == 0) return NamedFunctionResult.Done;
        var found = string.Join(", ", unknown.Select(u => "{{" + u + "}}"));
        var allowed = string.Join(", ", LetterTemplatePlaceholders.All.Select(a => "{{" + a + "}}"));
        return NamedFunctionResult.Refused($"Unknown placeholder: {found} - allowed placeholders: {allowed}", $"نشانه‌ی جایگزینی ناشناخته: {found} - نشانه‌های مجاز: {allowed}");
    }
}

/// <summary>The template preview (old LetterTemplatePage.Preview); no id, no row.</summary>
public sealed class LetterTemplatePreviewQuery : INamedQuery, ICodePermission
{
    public string Name => "correspondence.template-preview";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => LetterTemplateReads.Permission;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
    {
        if (NamedArgs.Value<int?>(call.Args, "id") is not { } id) return ([], 0);
        var rows = NamedRows.Rows(await LetterTemplateReads.PreviewAsync(call.Services.GetRequiredService<ILetterTemplateService>(), id));
        return (rows, rows.Count);
    }
}

/// <summary>The token check of the template save (old LetterTemplatePage.CheckTokens), run as the validate of the entity save.</summary>
public sealed class LetterTemplateCheckTokensAction : NamedCommand
{
    public override string Name => "correspondence.check-template-tokens";
    protected override string? Right => LetterTemplateReads.Permission;
    public override Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        => Task.FromResult(LetterTemplateReads.CheckTokens(Texts(call).GetValueOrDefault("subject"), Texts(call).GetValueOrDefault("body")));
}
