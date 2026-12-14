using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1320: a read or write operation moves to a named query or a named function of the function home and keeps what it did: the floor its code set (a permission or none, ICodePermission),
/// the arguments taken from the grid filters (param:x), the filtering of the rows by the other filters and the quick search (filterRows), the choices of a query, the posted values of a write
/// (field:, literal:, context:) run by function.call (train 7: the one action handler; W1-D's named-action joined it), and the refusals with their messages. Synthetic names (shop.*).
/// </summary>
public sealed class NamedActionTests
{
    /// <summary>The product's access: no permission (null or empty) opens; any other needs a grant of one of the roles.</summary>
    private sealed class Grants(params (string Role, string Permission)[] grants) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
            => Task.FromResult(string.IsNullOrWhiteSpace(permission) || grants.Any(g => g.Permission == permission && roles.Contains(g.Role)));
    }

    private sealed record Order(int OrderId, string Customer, string Status, decimal Amount);

    private sealed class Orders(string name, string? permission) : INamedQuery, ICodePermission
    {
        public string Name => name;
        public string? Permission(IReadOnlyDictionary<string, object?> input) => permission;
        public NamedQueryCall? Last { get; private set; }

        public Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        {
            Last = call;
            var rows = NamedRows.Rows(new List<Order> { new(1, "Ada", "Open", 10m), new(2, "Bea", "Closed", 20m), new(3, "Adam", "Open", 30m) });
            return Task.FromResult((rows, rows.Count));
        }
    }

    private sealed class Close(string? permission) : NamedCommand
    {
        public override string Name => "shop.close-order";
        protected override string? Right => permission;
        public IReadOnlyDictionary<string, string?>? Last { get; private set; }

        public override Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        {
            Last = Texts(call);
            var id = NamedArgs.Value<int>(Last, "orderId");
            if (id == 99) throw new InvalidOperationException("The order is already closed.");
            return Task.FromResult(id == 7 ? NamedFunctionResult.Refused("Not yours.", "مال شما نیست.") : NamedFunctionResult.Done);
        }
    }

    private static IServiceScopeFactory Scopes(IDefinitionAccess access, params INamedFunction[] functions)
    {
        var services = new ServiceCollection().AddSingleton(access).AddDbContext<PEMSDbContext>(o => o.UseInMemoryDatabase("named-call-" + Guid.NewGuid().ToString("N")));
        foreach (var function in functions) services.AddSingleton(function);
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private static GridDataRequest Read(string name, IReadOnlyList<GridFilter>? filters = null, string? search = null, string? args = null, bool filterRows = false, string role = "Shop.Clerk")
    {
        var parameters = new Dictionary<string, string?> { ["query"] = name };
        if (args is not null) parameters["args"] = args;
        if (filterRows) parameters["filterRows"] = "true";
        return new GridDataRequest(new GridRequest(1, 50, [], filters ?? [], search), "en", [role], "clerk", parameters);
    }

    private static IReadOnlyList<string?> Customers(IReadOnlyList<object> items) => items.Cast<IReadOnlyDictionary<string, object?>>().Select(r => (string?)r["customer"]).ToList();

    [Fact]
    public async Task A_query_with_no_permission_of_its_own_is_read_by_any_signed_in_user()
    {
        var provider = new ComputedGridProvider(Scopes(new Grants()), [new Orders("shop.orders", "")]);

        var (items, total) = await provider.QueryAsync(Read("shop.orders"), CancellationToken.None);

        Assert.Equal(3, total);
        Assert.Equal(["Ada", "Bea", "Adam"], Customers(items));
    }

    [Fact]
    public async Task A_query_that_names_a_permission_is_read_with_it_and_not_with_its_own_read_permission()
    {
        var query = new Orders("shop.orders", "Shop.View");
        var holder = new ComputedGridProvider(Scopes(new Grants(("Shop.Clerk", "Shop.View"))), [query]);
        var other = new ComputedGridProvider(Scopes(new Grants(("Shop.Clerk", "shop.orders.read"))), [query]);

        Assert.True(await holder.MayAsync(Read("shop.orders"), CancellationToken.None));
        Assert.False(await other.MayAsync(Read("shop.orders"), CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => other.QueryAsync(Read("shop.orders"), CancellationToken.None));
    }

    [Fact]
    public async Task A_param_argument_takes_the_value_of_its_grid_filter_and_the_other_filters_and_the_search_filter_the_rows()
    {
        var query = new Orders("shop.orders", "");
        var provider = new ComputedGridProvider(Scopes(new Grants()), [query]);

        var (items, total) = await provider.QueryAsync(Read("shop.orders", [new GridFilter("status", "eq", "Open"), new GridFilter("orderNo", "eq", "5")], "ad",
            """{ "orderNo": "param:orderNo", "top": 10 }""", filterRows: true), CancellationToken.None);

        Assert.Equal("5", query.Last!.Args["orderNo"]);
        Assert.Equal("10", query.Last.Args["top"]);
        Assert.Equal(["Ada", "Adam"], Customers(items));
        Assert.Equal(2, total);
    }

    [Fact]
    public async Task Without_filterRows_a_filter_that_is_not_an_argument_and_not_listed_is_still_refused()
    {
        var provider = new ComputedGridProvider(Scopes(new Grants()), [new Orders("shop.orders", "")]);

        await Assert.ThrowsAsync<GridQueryException>(() => provider.QueryAsync(Read("shop.orders", [new GridFilter("status", "eq", "Open")]), CancellationToken.None));
        var (items, _) = await provider.QueryAsync(Read("shop.orders", [new GridFilter("orderNo", "eq", "5")], args: """{ "orderNo": "param:orderNo" }"""), CancellationToken.None);
        Assert.Equal(3, items.Count);
    }

    [Fact]
    public void The_rows_of_an_answer_are_its_items_by_property_with_the_first_letter_lower_case_and_a_text_is_a_value_row()
    {
        var rows = NamedRows.Rows(new List<Order> { new(1, "Ada", "Open", 10m) });

        Assert.Equal(1, rows[0]["orderId"]);
        Assert.Equal("Ada", rows[0]["customer"]);
        Assert.Equal("x", NamedRows.Rows("x")[0]["value"]);
        Assert.Empty(NamedRows.Rows(null));
    }

    [Fact]
    public async Task The_choices_of_a_query_are_its_rows_by_value_and_label_and_a_refused_caller_gets_none()
    {
        var query = new Orders("shop.orders", "Shop.View");
        var parameters = new Dictionary<string, string?> { ["query"] = "shop.orders", ["value"] = "orderId", ["label"] = "customer", ["args"] = """{ "status": "param:status" }""" };

        var options = await new ComputedOptionsProvider(Scopes(new Grants(("Shop.Clerk", "Shop.View"))), [query])
            .LoadAsync(new DataSourceRequest("en", ["Shop.Clerk"], "clerk", parameters, new Dictionary<string, string?> { ["status"] = "Open" }), CancellationToken.None);
        var none = await new ComputedOptionsProvider(Scopes(new Grants()), [query]).LoadAsync(new DataSourceRequest("en", ["Shop.Clerk"], "clerk", parameters), CancellationToken.None);

        Assert.Equal(["1", "2", "3"], options.Select(o => o.Value));
        Assert.Equal("Open", query.Last!.Args["status"]);
        Assert.Empty(none);
    }

    private static ActionInvocation Post(IReadOnlyDictionary<string, string?> values, string args = """{ "orderId": "field:id", "reason": "literal:done", "who": "context:userName" }""")
        => new(values, "en", ["Shop.Clerk"], "clerk", new System.Text.Json.Nodes.JsonObject { ["function"] = "shop.close-order", ["args"] = System.Text.Json.Nodes.JsonNode.Parse(args) });

    [Fact]
    public async Task A_named_function_called_by_an_action_runs_with_the_values_its_args_name()
    {
        var action = new Close("Shop.Edit");
        var handler = new FunctionCallAction(Scopes(new Grants(("Shop.Clerk", "Shop.Edit")), action));

        var outcome = await handler.ExecuteAsync(Post(new Dictionary<string, string?> { ["id"] = "۱۲" }), CancellationToken.None);

        Assert.True(outcome.Ok);
        Assert.Equal(12, NamedArgs.Value<int>(action.Last!, "orderId"));
        Assert.Equal("done", action.Last!["reason"]);
        Assert.Equal("clerk", action.Last["who"]);
    }

    [Fact]
    public async Task A_named_function_called_by_an_action_refuses_a_caller_without_its_permission_and_shows_the_refusals_of_its_rules()
    {
        var action = new Close("Shop.Edit");
        var refused = new FunctionCallAction(Scopes(new Grants(), action));
        var allowed = new FunctionCallAction(Scopes(new Grants(("Shop.Clerk", "Shop.Edit")), action));

        Assert.False(await refused.MayAsync(Post(new Dictionary<string, string?> { ["id"] = "1" }), CancellationToken.None));
        var denied = await refused.ExecuteAsync(Post(new Dictionary<string, string?> { ["id"] = "1" }), CancellationToken.None);
        Assert.Null(action.Last);   // refused before it ran
        var notYours = await allowed.ExecuteAsync(Post(new Dictionary<string, string?> { ["id"] = "7" }), CancellationToken.None);
        var closed = await allowed.ExecuteAsync(Post(new Dictionary<string, string?> { ["id"] = "99" }), CancellationToken.None);
        var invalid = await allowed.ExecuteAsync(Post(new Dictionary<string, string?> { ["id"] = "x" }), CancellationToken.None);

        Assert.False(denied.Ok);
        Assert.Equal("You may not do this.", denied.FormError!.Resolve(new CultureInfo("en")));
        Assert.Equal("مال شما نیست.", notYours.FormError!.Resolve(new CultureInfo("fa")));
        Assert.Equal("The order is already closed.", closed.FormError!.Resolve(new CultureInfo("en")));
        Assert.Equal("مقدار «orderId» معتبر نیست.", invalid.FormError!.Resolve(new CultureInfo("fa")));
    }

    [Fact]
    public async Task An_action_that_names_no_registered_function_is_refused_as_not_set_up_and_a_file_argument_is_a_source()
    {
        var handler = new FunctionCallAction(Scopes(new Grants(), new Close(null)));

        Assert.Empty(handler.ValidateParameters(System.Text.Json.Nodes.JsonNode.Parse("""{ "function": "shop.close-order", "args": { "doc": "file:doc" }, "upload": { "profile": "attachment", "maxFileMb": 20 } }""")!.AsObject()));
        Assert.Contains(handler.ValidateParameters(new System.Text.Json.Nodes.JsonObject { ["action"] = "shop.close-order" }), e => e.Pointer == "/function");
        var outcome = await handler.ExecuteAsync(new ActionInvocation(new Dictionary<string, string?>(), "en", ["Shop.Clerk"], "clerk",
            new System.Text.Json.Nodes.JsonObject { ["function"] = "shop.open-order" }), CancellationToken.None);
        Assert.Equal("The action is not set up.", outcome.FormError!.Resolve(new CultureInfo("en")));
    }
}
