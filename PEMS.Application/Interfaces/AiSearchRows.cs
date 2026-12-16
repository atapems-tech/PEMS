namespace PEMS.Application.Interfaces;

/// <summary>One document found by the AI search; <c>Relevance</c> is the similarity in percent.</summary>
public sealed record AiSearchRow(int DocumentId, string DocumentNumber, string Title, string Reason, int Relevance);

/// <summary>A choice of a filter of the AI search page (the value is what the search takes).</summary>
public sealed record AiSearchChoice(string Value);
