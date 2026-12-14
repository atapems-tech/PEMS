using PEMS.Application.Grids;

namespace PEMS.Application.Interfaces;

/// <summary>
/// SCRUM-1303 (redesign C5, E1-C2): a <b>named query</b>, the escape hatch for rows that no model, aggregate or entity grid can give (a Pareto, a reliability curve, a dashboard figure worked
/// out in code). Queries are registered in one list (<c>AddSingleton&lt;INamedQuery, ...&gt;</c>; a query reads through <see cref="NamedQueryCall.Services"/>, the request's scope) and a
/// data source reads one by its name with the provider <c>computed</c>: <c>{ "kind": "grid", "provider": "computed", "parameters": { "query": "shop.top-customers", "args": { "top": 10 } } }</c>.
/// The provider checks the read permission <c>{name}.read</c> first, then pages and sorts the rows the query returns. A named function (<see cref="INamedFunction"/>) is bound to a transition;
/// a named query is not.
/// </summary>
public interface INamedQuery
{
    /// <summary>The name a data source reads: lowercase slugs joined by a dot, the module first (<c>shop.top-customers</c>).</summary>
    string Name { get; }

    /// <summary>
    /// SCRUM-1320: the permission that reads the query, as the code sets it (a definition cannot widen it): null (the default) is the query's own <c>{name}.read</c>; an empty text is no
    /// extra permission (any signed-in user, as a read operation that named none); any other text is an existing permission <c>Module.Action</c>, kept from the read it replaces.
    /// </summary>
    string? Permission => null;

    /// <summary>SCRUM-1320: roles one of which the caller must hold as well (null = none required), as a read operation's roles; a definition cannot widen it.</summary>
    IReadOnlyCollection<string>? Roles => null;

    /// <summary>Every row of the answer (the provider pages and sorts them) and the count of the rows.</summary>
    Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct);
}

/// <summary>
/// What a named query is given: the data source's <c>args</c> (name to value as text), the grid's filters (only names the data source lists in <c>filterable</c>), the quick search, and who asks
/// (roles, user name, culture). <paramref name="Services"/> is the scope of the request.
/// </summary>
public sealed record NamedQueryCall(IReadOnlyDictionary<string, string?> Args, IReadOnlyList<GridFilter> Filters, string? Search, IReadOnlyCollection<string> Roles, string? UserName,
    string Culture, IServiceProvider Services);
