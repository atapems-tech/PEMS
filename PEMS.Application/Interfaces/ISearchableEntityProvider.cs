using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>An entity the global search can find: implement this and register it (AddScoped&lt;ISearchableEntityProvider, XProvider&gt;). IGlobalSearchService finds the provider by its EntityType
/// and knows nothing else about the entity.</summary>
public interface ISearchableEntityProvider
{
    // شناسه‌ی یکتای نوع موجودیت - همونی که Frontend توی data-search-type="..." می‌فرسته
    string EntityType { get; }

    // نام قابل‌نمایش برای فهرست انواع موجودیت‌های قابل‌جستجو (مثلاً برای UI انتخاب دامنه‌ی جستجو)
    string DisplayName { get; }

    // SCRUM-64: the security contract - the rule of the page the results open. GlobalSearchService checks it before
    // SearchAsync runs; the provider itself only applies its row-level scope. No default: a new provider must decide.
    SearchAccessRule Access { get; }

    Task<(List<GlobalSearchResultItemDto> Items, int TotalCount)> SearchAsync(
        string query, int page, int pageSize, int? projectId);
}
