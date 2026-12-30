using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>An entity the global search can find: implement this and register it (AddScoped&lt;ISearchableEntityProvider, XProvider&gt;).</summary>
public interface ISearchableEntityProvider
{
    // the unique id of the kind of record, which the page sends in data-search-type="..."
    string EntityType { get; }

    // the name shown in the list of kinds that can be searched
    string DisplayName { get; }

    // The security contract - the rule of the page the results open.
    SearchAccessRule Access { get; }

    Task<(List<GlobalSearchResultItemDto> Items, int TotalCount)> SearchAsync(
        string query, int page, int pageSize, int? projectId);
}
