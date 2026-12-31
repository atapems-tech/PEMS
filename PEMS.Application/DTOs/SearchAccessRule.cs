namespace PEMS.Application.DTOs;

/// <summary>How a <see cref="SearchAccessRule"/> decides who may see a provider's results.</summary>
public enum SearchAccessKind
{
    /// <summary>Any signed-in user: the target page has no module check (row scope may still apply inside the provider).</summary>
    AnyUser,
    /// <summary>The user needs a permission-matrix grant (module + action), the same check the target page makes.</summary>
    Permission,
}

/// <summary>The security contract of an <c>ISearchableEntityProvider</c>. Every provider states the rule of the page its results open (list or details page),
/// and the central <c>GlobalSearchService</c> checks it before the provider runs, so a module the user cannot open never answers a search.</summary>
public sealed record SearchAccessRule
{
    public SearchAccessKind Kind { get; private init; }
    public string? Module { get; private init; }
    public string? Action { get; private init; }

    /// <summary>The row-level filter the provider applies itself (null = none); shown in tests and docs.</summary>
    public string? RowScope { get; private init; }

    public static SearchAccessRule AnyUser(string? rowScope = null) =>
        new() { Kind = SearchAccessKind.AnyUser, RowScope = rowScope };

    public static SearchAccessRule Permission(string module, string action = "View", string? rowScope = null) =>
        new() { Kind = SearchAccessKind.Permission, Module = module, Action = action, RowScope = rowScope };

    public override string ToString() => Kind switch
    {
        SearchAccessKind.Permission => $"{Module}/{Action}",
        _ => "any user",
    } + (RowScope == null ? "" : $" + row scope: {RowScope}");
}
