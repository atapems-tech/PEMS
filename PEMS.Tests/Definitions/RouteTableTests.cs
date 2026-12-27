using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-768: the route table maps a URL pattern to a generic host from definitions; it validates what it is given and never shadows a code route.</summary>
public sealed class RouteTableTests
{
    private sealed class Store(params (string Kind, string Key, string Payload)[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(items.Where(i => i.Kind == kind && i.Key == key).Select(i => (PublishedDefinition?)Def(i)).FirstOrDefault());

        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(items.Where(i => i.Kind == kind).Select(Def).ToList());

        private static PublishedDefinition Def((string Kind, string Key, string Payload) i) => new(i.Kind, i.Key, "core", 1, i.Payload, i.Payload.GetHashCode().ToString());
    }

    private static readonly RouteDefinitionKind Kind = new();
    private static IReadOnlyList<DefinitionFieldError> Validate(string payload) => Kind.Validate(payload, new DefinitionLimits());

    [Fact]
    public void A_route_with_a_pattern_and_a_generic_host_target_is_valid_and_references_its_target()
    {
        const string route = "{\"pattern\":\"WorkOrder/Details/{id}\",\"target\":\"/p/work-order-details?id={id}\"}";
        Assert.Empty(Validate(route));
        var refs = Kind.References(route);
        Assert.Equal(new DefinitionRef("page", "work-order-details", "routes-to"), Assert.Single(refs));
    }

    [Theory]
    [InlineData("{\"pattern\":\"/WorkOrder\",\"target\":\"/p/x\"}", "/pattern")]                 // leading slash
    [InlineData("{\"pattern\":\"api/users\",\"target\":\"/p/x\"}", "/pattern")]                  // reserved prefix
    [InlineData("{\"pattern\":\"a/{id\",\"target\":\"/p/x\"}", "/pattern")]                      // broken template
    [InlineData("{\"pattern\":\"WorkOrder\",\"target\":\"/Admin/Users\"}", "/target")]           // not a generic host
    [InlineData("{\"pattern\":\"WorkOrder/{id}\",\"target\":\"/p/x?id={other}\"}", "/target")]   // unknown placeholder
    [InlineData("{\"pattern\":\"WorkOrder\"}", "/target")]                                       // missing target
    [InlineData("{\"pattern\":\"WorkOrder\",\"target\":\"/p/x\",\"extra\":1}", "/extra")]        // unknown property
    public void A_bad_route_is_refused_with_the_pointer_of_the_problem(string payload, string pointer)
        => Assert.Contains(Validate(payload), e => e.Pointer == pointer);

    [Fact]
    public async Task A_url_with_values_resolves_to_the_target_with_the_captured_values_and_the_query_string()
    {
        var table = new RouteTable(new Store(("route", "wo-details", "{\"pattern\":\"WorkOrder/Details/{id}\",\"target\":\"/p/work-order-details?id={id}\"}")));
        var match = await table.MatchAsync("/WorkOrder/Details/42", "?tab=parts");
        Assert.NotNull(match);
        Assert.Equal("/p/work-order-details?id=42&tab=parts", match!.Location);
        Assert.False(match.Permanent);
    }

    [Fact]
    public async Task An_old_page_or_form_address_moves_to_the_slug_address_of_a_model()   // SCRUM-1270
    {
        const string rows = """
            { "routes": [
              { "pattern": "p/survey-campaign-details", "fromQuery": ["id"], "target": "/survey/campaign/{id}", "permanent": true },
              { "pattern": "p/survey-campaign", "target": "/survey/campaign", "permanent": true },
              { "pattern": "f/survey-campaign/{id}", "target": "/survey/campaign/{id}/edit", "permanent": true },
              { "pattern": "survey-campaign", "target": "/survey/campaign" } ] }
            """;
        Assert.Empty(Validate(rows));
        Assert.Empty(Kind.References(rows));
        var table = new RouteTable(new Store(("route", "legacy-redirects", rows)));
        Assert.Equal("/survey/campaign/7?tab=a", (await table.MatchAsync("/p/survey-campaign-details", "?id=7&tab=a", convention: false))!.Location);
        Assert.Null(await table.MatchAsync("/p/survey-campaign-details", "?tab=a", convention: false));   // no id: the row does not match
        Assert.Equal("/survey/campaign", (await table.MatchAsync("/p/survey-campaign", null))!.Location);
        Assert.Equal("/survey/campaign/3/edit", (await table.MatchAsync("/f/survey-campaign/3", null))!.Location);
        Assert.Equal("/survey/campaign", (await table.MatchAsync("/survey-campaign", null))!.Location);
        Assert.Contains(Validate("""{ "pattern": "p/{key}", "target": "/survey/campaign" }"""), e => e.Pointer == "/pattern");                 // only a literal old address
        Assert.Contains(Validate("""{ "pattern": "p/x", "target": "/api/survey/campaign" }"""), e => e.Pointer == "/target");                // not a reserved prefix
        Assert.Contains(Validate("""{ "pattern": "p/x", "target": "/survey/campaign/{id}" }"""), e => e.Pointer == "/target");             // id is neither in the pattern nor fromQuery
        Assert.Contains(Validate("""{ "pattern": "p/x", "fromQuery": [], "target": "/survey/campaign" }"""), e => e.Pointer == "/fromQuery");
    }

    [Fact]
    public async Task A_permanent_route_is_marked_and_an_unknown_url_resolves_to_nothing()
    {
        var table = new RouteTable(new Store(("route", "old", "{\"pattern\":\"OldList\",\"target\":\"/p/new-list\",\"permanent\":true}")));
        Assert.True((await table.MatchAsync("/OldList", null))!.Permanent);
        Assert.Null(await table.MatchAsync("/Nothing/here", null));
    }

    [Fact]
    public async Task A_page_that_declares_a_route_is_served_at_it_and_a_route_definition_wins_over_a_page_route()
    {
        var store = new Store(
            ("page", "departments", "{\"layout\":\"list-page\",\"route\":\"departments\",\"regions\":{}}"),
            ("page", "other", "{\"layout\":\"list-page\",\"route\":\"alias\",\"regions\":{}}"),
            ("route", "alias-route", "{\"pattern\":\"alias\",\"target\":\"/p/departments\"}"));
        var table = new RouteTable(store);
        Assert.Equal("/p/departments", (await table.MatchAsync("/departments", null))!.Location);
        Assert.Equal("/p/departments", (await table.MatchAsync("/alias", null))!.Location);
    }

    // SCRUM-1231: one route definition may hold a list of rows; each row is validated alone and its target is a reference
    [Fact]
    public void A_route_list_is_valid_row_by_row_and_references_every_target_once()
    {
        const string list = "{\"routes\":[{\"pattern\":\"Old/A\",\"target\":\"/p/a\"},{\"pattern\":\"Old/B/{id}\",\"target\":\"/f/b/{id}\"},{\"pattern\":\"Old/C\",\"target\":\"/p/a\"}]}";
        Assert.Empty(Validate(list));
        Assert.Equal(new[] { new DefinitionRef("page", "a", "routes-to"), new DefinitionRef("form", "b", "routes-to") }, Kind.References(list));
    }

    [Theory]
    [InlineData("{\"routes\":[]}", "/routes")]                                                                      // empty list
    [InlineData("{\"routes\":[{\"pattern\":\"Old\",\"target\":\"/Admin/X\"}]}", "/routes/0/target")]               // bad row, pointer of the row
    [InlineData("{\"routes\":[{\"pattern\":\"Old\",\"target\":\"/p/x\"}],\"pattern\":\"X\"}", "/pattern")]         // list and single mixed
    [InlineData("{\"routes\":[1]}", "/routes/0")]                                                                    // a row is an object
    public void A_bad_route_list_is_refused_with_the_pointer_of_the_problem(string payload, string pointer)
        => Assert.Contains(Validate(payload), e => e.Pointer == pointer);

    [Fact]
    public async Task A_row_marked_old_address_sends_to_another_old_address_of_the_site_with_the_values_and_the_query()
    {
        // SCRUM-1250 (N7): the moved warehouse controllers (WarehouseLegacyRedirects.cs before) as rows of a route definition
        const string list = "{\"routes\":[{\"pattern\":\"Stock/{action}/{id}\",\"target\":\"/Store/Stock/{action}/{id}\",\"permanent\":true,\"oldAddress\":true}]}";
        Assert.Empty(Validate(list));
        Assert.Empty(Kind.References(list));   // an old address names no definition
        var match = (await new RouteTable(new Store(("route", "legacy", list))).MatchAsync("/stock/Details/5", "?x=1"))!;
        Assert.Equal(("/Store/Stock/Details/5?x=1", true), (match.Location, match.Permanent));
    }

    [Theory]
    [InlineData("{\"pattern\":\"Old\",\"target\":\"/Store/X\"}", "/target")]                                     // an old address without oldAddress
    [InlineData("{\"pattern\":\"Old\",\"target\":\"/p/x\",\"oldAddress\":true}", "/target")]                 // a host prefix is not an old address
    [InlineData("{\"pattern\":\"Old\",\"target\":\"https://x.test/a\",\"oldAddress\":true}", "/target")]     // no other site
    [InlineData("{\"pattern\":\"Old\",\"target\":\"/Store/X?y=1\",\"oldAddress\":true}", "/target")]         // no query of its own
    [InlineData("{\"pattern\":\"Old\",\"target\":\"/Store/X\",\"oldAddress\":\"yes\"}", "/oldAddress")]     // true or false
    public void A_bad_old_address_row_is_refused_with_the_pointer_of_the_problem(string payload, string pointer)
        => Assert.Contains(Validate(payload), e => e.Pointer == pointer);

    [Fact]
    public async Task An_old_address_that_follows_the_naming_rule_needs_no_route_and_a_route_row_wins()
    {
        var store = new Store(
            ("page", "work-orders", "{}"), ("page", "work-order-details", "{}"), ("page", "users", "{}"), ("page", "category-list", "{}"), ("page", "categories", "{}"),
            ("form", "work-order", "{}"), ("form", "vendor-create", "{}"),
            ("route", "legacy", "{\"routes\":[{\"pattern\":\"Admin/Users/{*rest}\",\"target\":\"/p/users\"},{\"pattern\":\"Category\",\"target\":\"/p/category-list\"}]}"));
        var table = new RouteTable(store);
        Assert.Equal("/p/work-orders", (await table.MatchAsync("/WorkOrder", null))!.Location);                      // plural list page, case and hyphens ignored
        Assert.Equal("/p/work-orders", (await table.MatchAsync("/workorder/index", null))!.Location);
        Assert.Equal("/p/work-order-details?id=7&tab=a", (await table.MatchAsync("/WorkOrder/Details/7", "?tab=a"))!.Location);
        Assert.Equal("/f/work-order", (await table.MatchAsync("/WorkOrder/Create", null))!.Location);                // the one form with modes
        Assert.Equal("/f/work-order/7", (await table.MatchAsync("/WorkOrder/Edit/7", null))!.Location);
        Assert.Equal("/f/vendor-create", (await table.MatchAsync("/Vendor/Create", null))!.Location);               // a separate create form first
        Assert.Equal("/p/work-orders", (await table.MatchAsync("/Area/WorkOrder", null))!.Location);                 // an area before the name
        Assert.Equal("/p/users", (await table.MatchAsync("/Admin/Users/Edit/3", null))!.Location);                   // the row wins over the rule
        Assert.Equal("/p/category-list", (await table.MatchAsync("/Category", null))!.Location);
        Assert.Null(await table.MatchAsync("/Vendor/Edit/3", null));                                                   // no such form: nothing
        Assert.Null(await table.MatchAsync("/Nothing", null));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("2027-03-01", true)]    // the last day still answers
    [InlineData("2027-02-28", false)]
    public async Task Old_addresses_answer_to_the_last_day_of_the_setting(string? until, bool answers)
    {
        var store = new Store(("page", "work-orders", "{}"), ("page", "maps", """{ "route": "Old" }"""), ("route", "legacy-redirects", """{ "routes": [ { "pattern": "Old", "target": "/p/new" } ] }"""),
            ("route", "short", """{ "pattern": "w/{id}", "target": "/p/work-orders?id={id}" }"""));
        var settings = new Microsoft.Extensions.Configuration.ConfigurationManager { [RouteTable.OldAddressesUntil] = until };
        var table = new RouteTable(store, settings, new Clock(new DateTimeOffset(2027, 3, 1, 12, 0, 0, TimeSpan.Zero)));
        Assert.Equal(answers ? "/p/new" : "/p/maps", (await table.MatchAsync("/Old", null))!.Location);   // the public address of a page goes on
        Assert.Equal(answers ? "/p/work-orders" : null, (await table.MatchAsync("/WorkOrder", null))?.Location);
        Assert.Equal("/p/work-orders?id=7", (await table.MatchAsync("/w/7", null))!.Location);
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    [Fact]
    public void A_last_day_that_is_no_date_is_refused()
        => Assert.Throws<InvalidOperationException>(() => RouteTable.LastDay(new Microsoft.Extensions.Configuration.ConfigurationManager { [RouteTable.OldAddressesUntil] = "soon" }));

    [Fact]
    public async Task Values_are_escaped_so_a_crafted_segment_cannot_change_the_target()
    {
        var table = new RouteTable(new Store(("route", "r", "{\"pattern\":\"x/{id}\",\"target\":\"/p/page?id={id}\"}")));
        var match = await table.MatchAsync("/x/1%26admin%3Dtrue", null);
        Assert.NotNull(match);
        Assert.DoesNotContain("&admin", match!.Location);
    }

    [Fact]
    public void A_redirect_may_send_an_old_export_address_to_an_action_a_link_runs()   // SCRUM-1250: the letter compliance CSV is a file.export with get
    {
        Assert.Empty(Validate("""{ "pattern": "LetterCompose/ComplianceExport", "fromQuery": ["id"], "target": "/a/letter-compliance-csv?f.id={id}" }"""));
        Assert.Contains(Validate("""{ "pattern": "LetterCompose/ComplianceExport", "target": "/a/letter-compliance-csv?f.id={id}" }"""), e => e.Pointer == "/target");   // id is not read
    }

    [Fact]
    public async Task An_old_address_of_a_list_keeps_its_filters()   // SCRUM-1385
    {
        const string row = """{ "pattern": "Order/Export", "target": "/a/order-export", "filters": true }""";
        Assert.Empty(Validate(row));
        Assert.Contains(Validate("""{ "pattern": "Order/Export", "target": "/a/order-export", "filters": "yes" }"""), e => e.Pointer == "/filters");
        var table = new RouteTable(new Store(("route", "r", row)));
        Assert.Equal("/a/order-export?f.status=Open&f.kind=A%20B", (await table.MatchAsync("/Order/Export", "?status=Open&f.kind=A+B"))!.Location);
        Assert.Equal("/a/order-export", (await table.MatchAsync("/Order/Export", null))!.Location);
        Assert.True(ShippedDefinitions.ContainerPayload("module", "core").ToJsonString().Contains("""{"pattern":"Letter/Export","target":"/a/letter-export-xlsx","filters":true}""", StringComparison.Ordinal));
    }
}
