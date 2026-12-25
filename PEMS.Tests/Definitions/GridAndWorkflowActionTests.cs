using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-437: a list (grid rows from a data source definition) and a button (a workflow action) from stored definitions only; the rights are checked before anything is read or run.</summary>
public sealed class GridAndWorkflowActionTests
{
    private sealed class Store(params PublishedDefinition[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(items.FirstOrDefault(i => i.Kind == kind && i.Key == key));
    }

    private sealed class Access(Func<string?, IReadOnlyCollection<string>, bool> rule) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(rule(permission, roles));
    }

    private sealed class Rows(string key = "people", IReadOnlyCollection<string>? roles = null) : IGridDataProvider
    {
        public GridDataRequest? Last;
        public int Calls;
        public bool Throw;
        public string Key => key;
        public IReadOnlyCollection<string>? AllowedRoles => roles;
        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
        {
            Calls++; Last = request;
            if (Throw) throw new GridQueryException("unknown field");
            return Task.FromResult<(IReadOnlyList<object>, int)>((new object[] { new { name = "A" }, new { name = "B" } }, 42));
        }
    }

    private static PublishedDefinition Def(string key, string payload) => new("data-source", key, "core", 1, payload, "h");
    private static KeyValuePair<string, string?>[] Q(params (string, string)[] p) => p.Select(x => new KeyValuePair<string, string?>(x.Item1, x.Item2)).ToArray();

    // ---- the kind

    [Fact]
    public void A_grid_data_source_names_a_registered_grid_provider_and_nothing_else()
    {
        var kind = new DataSourceDefinitionKind([], [new Rows("people")]);
        Assert.Empty(kind.Validate("""{"kind":"grid","provider":"people","permission":"Hr.View","parameters":{"active":"true"}}""", new DefinitionLimits()));
        Assert.Contains("unknown-provider", kind.Validate("""{"kind":"grid","provider":"ghost"}""", new DefinitionLimits()).Select(e => e.Code));
        Assert.Contains("overlap", kind.Validate("""{"kind":"grid","provider":"people","items":[]}""", new DefinitionLimits()).Select(e => e.Code));
        Assert.Contains("required", kind.Validate("""{"kind":"grid"}""", new DefinitionLimits()).Select(e => e.Code));
    }

    // ---- the executor

    [Fact]
    public async Task The_rows_come_from_the_provider_with_the_parsed_grid_query_the_user_and_the_parameters_of_the_definition()
    {
        var provider = new Rows();
        var executor = new DataSourceExecutor(new Store(Def("p", """{"kind":"grid","provider":"people","parameters":{"active":"true"}}""")), new Access((_, _) => true), [provider]);
        var result = await executor.QueryAsync("p", Q(("page", "2"), ("pageSize", "10"), ("sort", "-name"), ("q", "ali")), "fa", ["Admin"], "hamid");
        Assert.Equal((DataStatus.Ok, 42, 2), (result.Status, result.Total, result.Items!.Count));
        var grid = provider.Last!.Grid;
        Assert.Equal((2, 10, "ali"), (grid.Page, grid.PageSize, grid.Search));
        Assert.Equal(("name", true), (grid.Sort[0].Field, grid.Sort[0].Descending));
        Assert.Equal(("hamid", "fa", "true"), (provider.Last.UserName, provider.Last.Culture, provider.Last.Parameters["active"]));
    }

    [Fact]
    public async Task Without_the_permission_or_the_provider_role_nothing_is_read()
    {
        var provider = new Rows("people", ["Boss"]);
        var store = new Store(Def("p", """{"kind":"grid","provider":"people","permission":"Hr.View"}"""));
        Assert.Equal(DataStatus.Forbidden, (await new DataSourceExecutor(store, new Access((perm, _) => perm is null), [provider]).QueryAsync("p", [], "en", ["Boss"], "x")).Status);   // the definition's permission
        Assert.Equal(DataStatus.Forbidden, (await new DataSourceExecutor(store, new Access((_, _) => true), [provider]).QueryAsync("p", [], "en", ["Other"], "x")).Status);          // the provider's roles
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task An_unknown_key_a_source_of_options_and_a_bad_query_are_answered_without_reading()
    {
        var provider = new Rows();
        var executor = new DataSourceExecutor(new Store(Def("opts", """{"kind":"static","items":[{"value":"a","label":"A"}]}"""), Def("p", """{"kind":"grid","provider":"people"}""")), new Access((_, _) => true), [provider]);
        Assert.Equal(DataStatus.NotFound, (await executor.QueryAsync("nope", [], "en", [], null)).Status);
        Assert.Equal(DataStatus.NotFound, (await executor.QueryAsync("opts", [], "en", [], null)).Status);          // a list of options is not served as rows
        provider.Throw = true;
        Assert.Equal(DataStatus.Invalid, (await executor.QueryAsync("p", [], "en", [], null)).Status);              // a field the provider does not declare
    }

    [Fact]
    public async Task A_grid_source_is_not_offered_as_the_options_of_a_field()
    {
        var store = new Store(Def("p", """{"kind":"grid","provider":"people"}"""));
        var hydrator = new FormOptionsHydrator(store, new Access((_, _) => true), []);
        var form = new ResolvedDefinition(new PublishedDefinition("form", "f", "core", 1, "{}", "h"), JsonNode.Parse("""{"fields":[{"name":"x","optionsFrom":"p"}]}""")!);
        await hydrator.HydrateAsync(form, new PipelineRequest("form", "f", "core", "en", [], null));
        Assert.Empty(((IReadOnlyDictionary<string, IReadOnlyList<FieldOption>>)form.Hydrated[FormOptionsHydrator.OptionsKey]!)["x"]);
        Assert.Single((List<string>)form.Hydrated[FormOptionsHydrator.ProblemsKey]!);
    }

    // ---- the host

    private static DataHostController Host(DataSourceExecutor executor, string query = "")
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Admin")], "test")) };
        http.Request.QueryString = new QueryString(query);
        return new DataHostController(executor, new FakeCurrentUserService { UserName = "hamid" }) { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    [Fact]
    public async Task The_data_host_answers_items_and_total_403_404_and_400()
    {
        var store = new Store(Def("p", """{"kind":"grid","provider":"people","permission":"Hr.View"}"""));
        var allowed = new DataSourceExecutor(store, new Access((_, _) => true), [new Rows()]);
        var ok = Assert.IsType<JsonResult>(await Host(allowed, "?page=1&pageSize=5").Rows("p", CancellationToken.None));
        var doc = JsonNode.Parse(JsonSerializer.Serialize(ok.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
        Assert.Equal(42, (int)doc["total"]!);
        Assert.Equal("A", (string)doc["items"]![0]!["name"]!);

        Assert.IsType<NotFoundResult>(await Host(allowed).Rows("nope", CancellationToken.None));
        Assert.IsType<NotFoundResult>(await Host(allowed).Rows("../x", CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(await Host(new DataSourceExecutor(store, new Access((_, _) => true), [new Rows() { Throw = true }])).Rows("p", CancellationToken.None));   // a field the provider does not declare
        var refused = new DataSourceExecutor(store, new Access((_, _) => false), [new Rows()]);
        Assert.IsType<ForbidResult>(await Host(refused).Rows("p", CancellationToken.None));
    }

    // ---- the workflow action

    [Fact]
    public void A_step_names_the_model_and_the_flow_beside_it_and_may_leave_itself_out()
    {
        var handler = new WorkflowTransitionAction(null!);
        IEnumerable<string> Pointers(string json) => handler.ValidateParameters(JsonNode.Parse(json)!.AsObject()).Select(e => e.Pointer);
        Assert.NotEmpty(handler.ValidateParameters(null));
        Assert.Empty(Pointers("""{ "recordType": "shop.order", "flow": "shop.order-approval", "idle": "skip", "unavailable": "skip", "actAs": "Unit:{discipline}" }"""));
        Assert.Contains("/flow", Pointers("""{ "recordType": "shop.order", "flow": "order approval" }"""));
        Assert.Contains("/idle", Pointers("""{ "recordType": "shop.order", "idle": "no" }"""));
        Assert.Contains("/unavailable", Pointers("""{ "recordType": "shop.order", "unavailable": "no" }"""));
        Assert.Contains("/actAs", Pointers("""{ "recordType": "shop.order", "actAs": "Unit:3" }"""));
    }
}
