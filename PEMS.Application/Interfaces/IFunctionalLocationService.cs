using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>
/// The three reads of the functional location tree other modules still call from code (SCRUM-1250, ERP round 1): the list, its choices and its write rules are the model
/// assets.functional-location. They go when their callers read the tree through the model (source asset-location-options, lookup <c>path</c>, where <c>inTree</c>).
/// </summary>
public interface IFunctionalLocationService
{
    /// <summary>The active locations with their path, in the order of the path (the location choices of the permit and the work request).</summary>
    Task<List<FunctionalLocationPickerItemDto>> GetPickerListAsync();

    /// <summary>The codes of the location and of its ancestors, root first ("A / B / C"); null when the id is empty or unknown.</summary>
    Task<string?> GetBreadcrumbAsync(int? functionalLocationId);

    /// <summary>The ids of the descendants of the given locations, by the real parent links; with <paramref name="includeSelf"/> the given ids too.</summary>
    Task<List<int>> GetDescendantIdsAsync(IEnumerable<int> functionalLocationIds, bool includeSelf);
}
