namespace PEMS.Application.Interfaces;

public sealed record HelpRelatedLink(string Code, string Title);

/// <summary>The answer of the contextual help panel: <c>Found</c> is false when no article belongs to the page key.</summary>
public sealed record HelpContextAnswer(bool Found, string? Code = null, string? Title = null, string? Summary = null, string? Content = null, string? LanguageCode = null,
    IReadOnlyList<HelpRelatedLink>? RelatedArticles = null, string? ArticleUrl = null, bool HasVisual = false);

public sealed record HelpArticleViewRow(int Id, string Code, string Title, string Category, int CategoryId, string Type, string Summary, string Content, DateTime Modified);
public sealed record HelpRelatedRow(string Id, string Code, string Title, string Type);

/// <summary>The answer of the AI question: the answer is a value shown once on its own page (the secret page of the form host) with a way back to the article.</summary>
public sealed record HelpAskResult(bool Success, string? Error, string SecretValue, string SecretTitle, string SecretLabel, string? SecretNote, string BackUrl, string BackLabel);
