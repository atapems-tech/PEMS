using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>The one search service all modules use.</summary>
public interface IGlobalSearchService
{
    Task<GlobalSearchResponseDto> SearchAsync(
        string entityType, string query, int page = 1, int pageSize = 20, int? projectId = null);

    // every kind of record that can be searched
    Task<IReadOnlyList<SearchEntityTypeDto>> TypesAsync(CancellationToken ct = default);

    // Searches every navigable provider whose access rule the current user passes, page 1 each, and keeps only results that open a page.
    Task<IReadOnlyList<GlobalSearchGroupDto>> SearchEverywhereAsync(string query, int perType = 5, CancellationToken ct = default);

    // true when the current user passes the rule (module permission, role or signed in).
    Task<bool> IsAllowedAsync(SearchAccessRule rule);
}
