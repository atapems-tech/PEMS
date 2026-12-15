namespace PEMS.Application.Interfaces;

/// <summary>One card of the import center as a row: the title and texts are in the language of the user, <c>Url</c> is the page or form that starts the import.</summary>
public sealed record ImportCenterRow(string Key, string Category, string Title, string Description, string FileTypes, string Flow, string Url);

/// <summary>The answer of a direct import: on success <c>Error</c> carries the summary text shown to the user.</summary>
public sealed record ImportCenterResult(bool Success, string? Error);
