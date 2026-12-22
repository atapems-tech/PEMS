namespace PEMS.Application.Interfaces;

/// <summary>
/// SCRUM-1250 (wave 2g): code outside the engines that needs one number from a data source a definition ships (an aggregate source), by its key and the request parameters of its <c>where</c>
/// (<c>param:name</c> takes the property <c>name</c> of <paramref name="filters"/>). The source decides what is counted and for whom (its permission, its row access or <c>allRows</c>); the
/// caller names no table. Implemented over the data-source engine of the web project.
/// </summary>
public interface IDefinedCounts
{
    /// <summary>The <c>count</c> column of the first row of the aggregate source <paramref name="key"/>, asked with the properties of <paramref name="filters"/>; 0 when the source gives no row.</summary>
    Task<int> CountFilteredAsync(string key, object? filters, CancellationToken ct = default);

    /// <summary>As <see cref="CountFilteredAsync"/>, for the source a module ships for <paramref name="role"/> (<c>settings.roles</c> of the module definitions).</summary>
    Task<int> CountRoleAsync(string role, object? filters, CancellationToken ct = default);
}
