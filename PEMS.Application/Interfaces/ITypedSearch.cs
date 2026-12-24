using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>SCRUM-1087: a search type a model declares (<c>search.type</c>): its title in the reader's language, its icon, and whether the command palette and the search page show it (else form pickers only).</summary>
public sealed record TypedSearch(string Type, string Title, string? Icon, bool Palette);

/// <summary>SCRUM-1087: the searches with a type of their own that the published models declare.</summary>
public interface ITypedSearch
{
    Task<IReadOnlyList<TypedSearch>> TypesAsync(CancellationToken ct = default);

    /// <summary>The rows of one type. <paramref name="pick"/>: a form's picker asks, so a type with <c>pick</c> answers every signed-in user; else the model's read right and row access hold.</summary>
    Task<(List<GlobalSearchResultItemDto> Items, int TotalCount)> SearchTypeAsync(string type, string query, int page, int pageSize, int? projectId, bool pick, CancellationToken ct = default);
}
