namespace PEMS.Application.Interfaces;

/// <summary>One article of the help center list (Url opens the article page).</summary>
public sealed record HelpArticleRow(string Code, string Title, string Category, string ArticleType, string Summary);

/// <summary>One category of the help center (the choice of the category filter, the label carries the article count).</summary>
public sealed record HelpCategoryRow(string Value, string Label);
