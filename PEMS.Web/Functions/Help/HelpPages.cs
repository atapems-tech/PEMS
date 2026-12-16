using PEMS.Web.Security;
using System.Globalization;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Help;

/// <summary>
/// SCRUM-1340 (W5-D): in the named-function home of the module help: the operations of the area HelpPages, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-832: the contextual help panel read.
/// Contract: SCRUM-832: the contextual help panel's read (served as JSON at /x/help-context?key=...), in the language of the request, with the same content rules as HelpController.Context.
/// </summary>
public sealed class HelpPagesFunctions(IHelpService help, IHelpVisualService visuals, IHelpAiExplainerService explainer, ICurrentUserService currentUser)
{
    private static string Language => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? "fa" : "en";

    [PEMS.Application.Common.PemsOperation("Help", "Context")]
    public async Task<HelpContextAnswer> ContextAsync(string? key = null)
    {
        if (string.IsNullOrWhiteSpace(key)) return new HelpContextAnswer(false);
        var article = await help.GetArticleByContextAsync(key, Language);
        if (article == null) return new HelpContextAnswer(false);

        // the panel is text only (the chart stays in the full article); only the link says whether the article has a visual
        var hasVisual = (await visuals.GetVisualsForArticleAsync(article.HelpArticleId, Language)).Any();
        return new HelpContextAnswer(true, article.Code, article.Title, article.Summary, article.Content, article.LanguageCode,
            article.RelatedArticles.Select(r => new HelpRelatedLink(r.Code, r.Title)).ToList(), "/Help/Article?code=" + Uri.EscapeDataString(article.Code), hasVisual);
    }

    /// <summary>SCRUM-841: the article of the Help Center (what HelpController.Article showed), in the language of the request; nothing for an unknown or unpublished code.</summary>
    [PEMS.Application.Common.PemsOperation("Help", "Article")]
    public async Task<List<HelpArticleViewRow>> ArticleAsync(string? code = null)
        => string.IsNullOrWhiteSpace(code) || await help.GetArticleByCodeAsync(code, Language) is not { } a ? [] : [new HelpArticleViewRow(a.HelpArticleId, a.Code, a.Title, a.CategoryName, a.HelpCategoryId, a.ArticleType, a.Summary, a.Content, a.ModifiedDate)];

    [PEMS.Application.Common.PemsOperation("Help", "Related")]
    public async Task<List<HelpRelatedRow>> RelatedAsync(string? code = null)
        => string.IsNullOrWhiteSpace(code) || await help.GetArticleByCodeAsync(code, Language) is not { } a ? [] : a.RelatedArticles.Select(r => new HelpRelatedRow(r.Code, r.Code, r.Title, r.ArticleType)).ToList();

    /// <summary>"Ask PEMS AI about this page": the answer is limited to the real content of the article.</summary>
    [PEMS.Application.Common.PemsOperation("Help", "Ask")]
    public async Task<HelpAskResult> AskAsync(string? articleCode, string? question)
    {
        var back = string.IsNullOrWhiteSpace(articleCode) ? "/p/help" : "/p/help-article-view?code=" + Uri.EscapeDataString(articleCode);
        if (string.IsNullOrWhiteSpace(question)) return new(false, "Write a question.", "", "", "", null, back, "");
        var answer = await explainer.ExplainAsync(articleCode, question, Language, currentUser.UserId);
        return new(true, null, answer, "Ask PEMS AI", "Answer", "The answer is based only on the content of the article.", back, "Back to the article");
    }
}
