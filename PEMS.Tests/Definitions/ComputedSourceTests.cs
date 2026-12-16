using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1303 (redesign C5, E1-C2): the computed data source reads the rows of a named query by its name, after the query's read permission <c>{name}.read</c>; a filter the definition does not
/// list is refused; the grid's sort and paging apply to the rows; an unknown name is refused at validation, and two queries with one name stop the start. Synthetic names (shop.*).
/// </summary>
public sealed class ComputedSourceTests
{
    private const string Name = "shop.top-customers";

    private sealed class TopCustomers(string name = Name) : INamedQuery
    {
        public string Name => name;
        public NamedQueryCall? Last { get; private set; }

        public Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        {
            Last = call;
            IReadOnlyList<IReadOnlyDictionary<string, object?>> rows =
            [
                Row("north", "Ada", 30m), Row("south", "Bea", 50m), Row("north", "Cid", 10m), Row("east", "Dan", 40m), Row("south", "Eve", null),
            ];
            return Task.FromResult((rows, rows.Count));
        }

        private static IReadOnlyDictionary<string, object?> Row(string region, string customer, decimal? amount)
            => new Dictionary<string, object?> { ["region"] = region, ["customer"] = customer, ["amount"] = amount };
    }

    /// <summary>The permission service: a role reads the query when it holds the permission.</summary>
    private sealed class Grants(params (string Role, string Permission)[] grants) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
            => Task.FromResult(permission is null || grants.Any(g => g.Permission == permission && roles.Contains(g.Role)));
    }

    private static ComputedGridProvider Provider(IDefinitionAccess access, params INamedQuery[] queries)
    {
        var services = new ServiceCollection().AddSingleton(access).BuildServiceProvider();
        return new ComputedGridProvider(services.GetRequiredService<IServiceScopeFactory>(), queries);
    }

    private static GridDataRequest Request(GridRequest grid, string role, string? filterable = null, string? args = null)
    {
        var parameters = new Dictionary<string, string?> { ["query"] = Name };
        if (filterable is not null) parameters["filterable"] = filterable;
        if (args is not null) parameters["args"] = args;
        return new GridDataRequest(grid, "en", [role], "analyst", parameters);
    }

    private static readonly Grants Analyst = new(("Shop.Analyst", Name + ".read"));

    private static GridRequest Grid(int page = 1, int size = 50, IReadOnlyList<GridSort>? sort = null, IReadOnlyList<GridFilter>? filters = null)
        => new(page, size, sort ?? [], filters ?? [], null);

    [Fact]
    public async Task A_registered_query_answers_with_its_rows()
    {
        var query = new TopCustomers();
        var (items, total) = await Provider(Analyst, query).QueryAsync(Request(Grid(), "Shop.Analyst", args: """{ "top": 10, "period": "year" }"""), CancellationToken.None);

        Assert.Equal(5, total);
        Assert.Equal(["Ada", "Bea", "Cid", "Dan", "Eve"], items.Cast<IReadOnlyDictionary<string, object?>>().Select(r => (string?)r["customer"]));
        Assert.Equal("10", query.Last!.Args["top"]);
        Assert.Equal("year", query.Last.Args["period"]);
        Assert.Equal(["Shop.Analyst"], query.Last.Roles);
    }

    [Fact]
    public void An_unknown_query_is_refused_at_validation()
    {
        var provider = Provider(Analyst, new TopCustomers());

        Assert.Empty(provider.ValidateParameters(new JsonObject { ["query"] = Name, ["args"] = new JsonObject { ["top"] = 10 }, ["filterable"] = new JsonArray("region") }));
        Assert.Contains(provider.ValidateParameters(new JsonObject { ["query"] = "shop.nothing" }), e => e.Pointer == "/query");
        Assert.Contains(provider.ValidateParameters(new JsonObject()), e => e.Pointer == "/query");
        Assert.Contains(provider.ValidateParameters(new JsonObject { ["query"] = Name, ["args"] = new JsonArray(1) }), e => e.Pointer == "/args");
    }

    [Fact]
    public async Task A_filter_not_listed_in_filterable_is_refused()
    {
        var query = new TopCustomers();
        var provider = Provider(Analyst, query);

        await Assert.ThrowsAsync<GridQueryException>(() => provider.QueryAsync(
            Request(Grid(filters: [new GridFilter("customer", "eq", "Ada")]), "Shop.Analyst", filterable: """[ "region" ]"""), CancellationToken.None));
        Assert.Null(query.Last);   // refused before the query runs

        await provider.QueryAsync(Request(Grid(filters: [new GridFilter("region", "eq", "north")]), "Shop.Analyst", filterable: """[ "region" ]"""), CancellationToken.None);
        Assert.Equal("region", Assert.Single(query.Last!.Filters).Field);   // a listed filter goes to the query
    }

    [Fact]
    public async Task Sorting_and_paging_apply_to_the_result()
    {
        var provider = Provider(Analyst, new TopCustomers());

        var (items, total) = await provider.QueryAsync(Request(Grid(page: 2, size: 2, sort: [new GridSort("amount", true)]), "Shop.Analyst"), CancellationToken.None);

        Assert.Equal(5, total);   // every row of the answer
        // amount descending: Bea 50, Dan 40, Ada 30, Cid 10, Eve (empty, last); page 2 of 2 rows
        Assert.Equal(["Ada", "Cid"], items.Cast<IReadOnlyDictionary<string, object?>>().Select(r => (string?)r["customer"]));

        var (byRegion, _) = await provider.QueryAsync(Request(Grid(sort: [new GridSort("region", false), new GridSort("customer", true)]), "Shop.Analyst"), CancellationToken.None);
        Assert.Equal(["Dan", "Cid", "Ada", "Eve", "Bea"], byRegion.Cast<IReadOnlyDictionary<string, object?>>().Select(r => (string?)r["customer"]));
    }

    [Fact]
    public async Task A_user_without_m_query_read_gets_401()
    {
        var query = new TopCustomers();
        var provider = Provider(Analyst, query);

        Assert.True(await provider.MayAsync(Request(Grid(), "Shop.Analyst"), CancellationToken.None));
        Assert.False(await provider.MayAsync(Request(Grid(), "Shop.Clerk"), CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => provider.QueryAsync(Request(Grid(), "Shop.Clerk"), CancellationToken.None));   // the executor answers it as Forbidden
        Assert.Null(query.Last);   // nothing was read
        Assert.Equal("shop.top-customers.read", ComputedSources.Permission(Name));
    }

    [Fact]
    public async Task Two_queries_with_one_name_are_a_start_problem()
    {
        INamedQuery[] twice = [new TopCustomers(), new TopCustomers()];

        var start = await Assert.ThrowsAsync<InvalidOperationException>(() => new ComputedQueryStartCheck(twice).StartAsync(CancellationToken.None));
        Assert.Contains(Name, start.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => Provider(Analyst, twice));
        Assert.Throws<InvalidOperationException>(() => ComputedSources.Index([new TopCustomers("TopCustomers")]));   // not module.query
        await new ComputedQueryStartCheck([new TopCustomers(), new TopCustomers("shop.top-regions")]).StartAsync(CancellationToken.None);   // distinct names start
    }
}
