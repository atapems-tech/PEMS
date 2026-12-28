using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>An entity the global search can find: implement this and register it (AddScoped&lt;ISearchableEntityProvider, XProvider&gt;).</summary>
public interface ISearchableEntityProvider
{
    // شناسه‌ی یکتای نوع موجودیت - همونی که Frontend توی data-search-type="..." می‌فرسته
    string EntityType { get; }

    // نام قابل‌نمایش برای فهرست انواع موجودیت‌های قابل‌جستجو (مثلاً برای UI انتخاب دامنه‌ی جستجو)
    string DisplayName { get; }

    // The security contract - the rule of the page the results open.
    SearchAccessRule Access { get; }

    Task<(List<GlobalSearchResultItemDto> Items, int TotalCount)> SearchAsync(
        string query, int page, int pageSize, int? projectId);
}
