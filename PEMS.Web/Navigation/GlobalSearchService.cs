using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Security;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Web.Navigation;

/// <summary>
/// The search of the command palette, the search page and the form pickers. It knows no record type: the models declare the types
/// (<see cref="ITypedSearch"/>, SCRUM-1087), and a registered <see cref="ISearchableEntityProvider"/> may add a group with an access rule of its own.
/// </summary>
public sealed class GlobalSearchService(IEnumerable<ISearchableEntityProvider> providers, IPermissionService permissions, ICurrentUserService currentUser,
    ILogger<GlobalSearchService>? logger = null,
    ITypedSearch? typed = null) : IGlobalSearchService
{
    private readonly ILogger _logger = logger ?? NullLogger<GlobalSearchService>.Instance;

    public async Task<bool> IsAllowedAsync(SearchAccessRule rule)
    {
        if (!currentUser.UserId.HasValue) return false;   // every rule needs a signed-in user
        return rule.Kind switch
        {
            SearchAccessKind.AnyUser => true,
            SearchAccessKind.Permission => await permissions.HasPermissionAsync(currentUser.Roles, rule.Module!, rule.Action!),
            SearchAccessKind.Roles => currentUser.Roles.Any(r => rule.AnyOfRoles.Contains(r, StringComparer.OrdinalIgnoreCase)),
            _ => false,   // an unknown kind never grants access
        };
    }

    public async Task<IReadOnlyList<GlobalSearchGroupDto>> SearchEverywhereAsync(string query, int perType = 5, CancellationToken ct = default)
    {
        var groups = new List<GlobalSearchGroupDto>();
        var term = query?.Trim() ?? "";
        if (term.Length < 2 || !currentUser.UserId.HasValue) return groups;
        perType = Math.Clamp(perType, 1, 20);

        // one at a time: the searches share the request's DbContext
        async Task AddAsync(string type, string? title, string? icon, Func<Task<(List<GlobalSearchResultItemDto> Items, int TotalCount)>> find)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var (items, total) = await find();
                var linked = items.Where(i => !string.IsNullOrWhiteSpace(i.Url) && IsLocalUrl(i.Url!)).ToList();
                if (linked.Count > 0)
                    groups.Add(new GlobalSearchGroupDto { EntityType = type, Title = title, Icon = icon, TotalCount = total, Items = linked });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "The search of {EntityType} failed", type);   // one broken search must not empty the whole palette
            }
        }

        foreach (var type in typed is null ? [] : await typed.TypesAsync(ct))
            if (type.Palette) await AddAsync(type.Type, type.Title, type.Icon,
                () => typed!.SearchTypeAsync(type.Type, term, 1, perType, null, pick: false, ct));
        foreach (var provider in providers)
            if (await IsAllowedAsync(provider.Access)) await AddAsync(provider.EntityType, null, null, () => provider.SearchAsync(term, 1, perType, null));

        return groups.OrderByDescending(g => g.Items.Max(i => i.Score)).ToList();
    }

    // Results only open pages of this application (a notification link is stored data).
    private static bool IsLocalUrl(string url) => url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal)
        && !url.StartsWith("/\\", StringComparison.Ordinal);

    public async Task<GlobalSearchResponseDto> SearchAsync(string entityType, string query, int page = 1, int pageSize = 20, int? projectId = null)
    {
        page = Math.Max(page, 1);
        if (pageSize is < 1 or > 100) pageSize = 20;
        var response = new GlobalSearchResponseDto { EntityType = entityType, Query = query ?? "", Page = page, PageSize = pageSize };
        if (string.IsNullOrWhiteSpace(entityType) || string.IsNullOrWhiteSpace(query)) return response;

        var types = typed is null ? [] : await typed.TypesAsync();
        if (types.Any(t => Same(t.Type, entityType)))
            (response.Items, response.TotalCount) = await typed!.SearchTypeAsync(entityType, query.Trim(), page, pageSize, projectId, pick: true);
        else if (providers.FirstOrDefault(p => Same(p.EntityType, entityType)) is { } provider)
            (response.Items, response.TotalCount) = await provider.SearchAsync(query.Trim(), page, pageSize, projectId);
        else
        {
            // no silent failure: an unknown type is named, not answered as "nothing found"
            var known = string.Join(", ", types.Select(t => t.Type).Concat(providers.Select(p => p.EntityType)));
            throw new InvalidOperationException(
                T($"نوع «{entityType}» در جستجو تعریف نشده است. ", $"The type \"{entityType}\" is not searchable. ")
                    + T($"نوع‌های موجود: {known}", $"The types are: {known}"));
        }
        response.HasMore = page * pageSize < response.TotalCount;
        return response;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<SearchEntityTypeDto>> TypesAsync(CancellationToken ct = default)
        => (typed is null ? [] : await typed.TypesAsync(ct)).Select(t => new SearchEntityTypeDto { EntityType = t.Type, DisplayName = t.Title })
            .Concat(providers.Select(p => new SearchEntityTypeDto { EntityType = p.EntityType, DisplayName = p.DisplayName }))
                .OrderBy(t => t.DisplayName).ToList();
}
