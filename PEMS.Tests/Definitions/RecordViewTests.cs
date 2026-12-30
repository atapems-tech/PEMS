using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-600: the details page is data: the entity-details component definition, a record read through the permission-checked data source for params.id, a record-view that shows the fields.</summary>
public sealed class RecordViewTests
{
    private static FileDefinitionStore Files => ShippedFiles.Store;
    private readonly PageRenderer _renderer;
    private readonly PageDefinitionPart _pageKind;
    private readonly Dictionary<string, string> _store = new();
    private readonly FakeRows _rows = new();

    private sealed class FakeRows : IGridDataProvider
    {
        public string Key => "fake";
        public IReadOnlyCollection<string>? AllowedRoles { get; set; }
        public List<GridDataRequest> Requests { get; } = [];
        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            var wanted = request.Grid.Filters.FirstOrDefault(f => f.Field == "thingId")?.Value;
            IReadOnlyList<object> items = wanted is null or "7" ? [new Dictionary<string, object?> { ["thingId"] = 7, ["code"] = "T-7", ["name"] = "<b>Pump</b>", ["isActive"] = true, ["created"] = new DateTime(2026, 11, 10) }] : [];
            return Task.FromResult((items, items.Count));
        }
    }

    /// <summary>SCRUM-1012: the rows of record-workflow for record 7: a running flow at Review with an approve and a reject, one history step.</summary>
    private sealed class FakeWorkflow : IGridDataProvider
    {
        public string Key => "fake-wf";
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public string Status { get; set; } = "review";
        public bool ByRule { get; set; }
        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
        {
            if (request.Grid.Filters.FirstOrDefault(f => f.Field == "id")?.Value != "7") return Task.FromResult(((IReadOnlyList<object>)[], 0));
            var flow = ModelFlow.Parse("shop.thing", """
                { "slug": "thing", "statuses": [ { "slug": "draft", "initial": true, "title": { "en": "Draft", "fa": "پیش‌نویس" } }, { "slug": "review", "title": { "en": "Review", "fa": "بررسی" } }, { "slug": "approved", "final": true, "title": { "en": "Approved", "fa": "تأییدشده" } } ],
                  "transitions": [ { "slug": "submit", "from": ["draft"], "to": "review", "action": "Submit", "title": { "en": "Submit", "fa": "ارسال" } }, { "slug": "approve", "from": ["review"], "to": "approved", "action": "Approve", "title": { "en": "Approve", "fa": "تأیید" } },
                                   { "slug": "reject", "from": ["review"], "to": "draft", "action": "Reject", "title": { "en": "Reject", "fa": "رد" } } ] }
                """)!;
            var checks = flow.Leaving(Status).Select(t => (t, t.Slug == "approve" ? new FlowCheck(true, true, null) : new FlowCheck(false, true, TranslatableText.Of(("en", "Not yours"), ("fa", "از آن شما نیست"))) { ByRule = ByRule })).ToList();
            var submitted = new Dictionary<string, object?> { ["transition"] = "submit", ["from-status"] = "draft", ["to-status"] = "review", ["created-by"] = "sara", ["created-at"] = new DateTime(2026, 11, 10), ["comment"] = "<i>ready</i>" };
            IReadOnlyList<object> rows = ModelWorkflowProvider.Rows(flow, 7, Status, "en", request.Grid.Filters.FirstOrDefault(f => f.Field == "part")?.Value, checks, [submitted], new Dictionary<string, string> { ["sara"] = "Sara Ahmadi" });
            return Task.FromResult((rows, rows.Count));
        }
    }

    private readonly FakeWorkflow _workflow = new();

    /// <summary>SCRUM-1384: more rows than one page of a source holds.</summary>
    private sealed class ManyRows : IGridDataProvider
    {
        public string Key => "many";
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public int Reads { get; private set; }
        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
        {
            Reads++;
            IReadOnlyList<object> page = Enumerable.Range(1, 1201).Skip((request.Grid.Page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize)
                .Select(n => (object)new Dictionary<string, object?> { ["name"] = $"Row {n}.", ["count"] = 1 }).ToList();
            return Task.FromResult((page, 1201));
        }
    }

    private readonly ManyRows _many = new();

    /// <summary>The colours of a heat map as a source works them out from settings.</summary>
    private sealed class Bands : IGridDataProvider
    {
        public string Key => "bands";
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
        {
            IReadOnlyList<object> rows = [new Dictionary<string, object?> { ["from"] = 7m, ["tone"] = "warning" }, new Dictionary<string, object?> { ["from"] = null, ["tone"] = "success" }];
            return Task.FromResult((rows, 2));
        }
    }

    private sealed class Allow(bool open) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(open);
    }

    private sealed class Overlay(IDefinitionStore inner, Dictionary<string, string> extra) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => extra.TryGetValue(kind + "/" + key, out var p) ? Task.FromResult<PublishedDefinition?>(new PublishedDefinition(kind, key, appKey, 1, p, "h")) : inner.GetPublishedAsync(kind, key, appKey, ct);
    }

    public RecordViewTests() : this(true) { }

    private RecordViewTests(bool open)
    {
        var provider = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider;
        var registry = provider.GetRequiredService<IPemsComponentRegistry>();
        var catalog = provider.GetRequiredService<ComponentManifestCatalog>();
        _pageKind = new PageDefinitionPart(registry, catalog);
        var overlay = new Overlay(Files, _store);
        _store["component/entity-details"] = ShippedComponents.Payload("entity-details");
        _store["data-source/things-grid"] = "{\"kind\":\"grid\",\"provider\":\"fake\",\"parameters\":{}}";
        _store["data-source/many-grid"] = "{\"kind\":\"grid\",\"provider\":\"many\",\"parameters\":{}}";
        _store["data-source/bands-grid"] = "{\"kind\":\"grid\",\"provider\":\"bands\",\"parameters\":{}}";
        _store["data-source/thing-workflow"] = "{\"kind\":\"grid\",\"provider\":\"fake-wf\",\"parameters\":{}}";
        _renderer = new PageRenderer(provider.GetRequiredService<IPemsComponentRenderer>(), catalog, overlay, new DataSourceExecutor(overlay, new Allow(open), [_rows, _workflow, _many, new Bands()]));
    }

    private static readonly CultureInfo En = new("en");
    private const string Details = "{\"layout\":\"detail-page\",\"template\":\"entity-details\",\"args\":{\"id\":\"thing\",\"url\":\"/d/things-grid\",\"idField\":\"thingId\"," +
        "\"fields\":[{\"key\":\"code\",\"label\":{\"en\":\"Code\",\"fa\":\"کد\"},\"mono\":true},{\"key\":\"name\",\"label\":{\"en\":\"Name\",\"fa\":\"نام\"}}," +
        "{\"key\":\"isActive\",\"label\":{\"en\":\"Active\",\"fa\":\"فعال\"},\"type\":\"bool\"},{\"key\":\"created\",\"label\":{\"en\":\"Created\",\"fa\":\"ایجاد\"},\"type\":\"date\"}]," +
        "\"editUrl\":\"/f/things-edit\",\"editLabel\":{\"en\":\"Edit\",\"fa\":\"ویرایش\"}}}";

    private static ResolvedDefinition Page(string payload = Details) => new(new PublishedDefinition("page", "thing-details", "core", 1, "", "h", "{\"en\":\"Thing\",\"fa\":\"چیز\"}"), JsonNode.Parse(payload)!);
    private static PipelineRequest Request(string? id, params string[] roles) => new("page", "thing-details", "core", "en", roles, "hamid", id is null ? null : new Dictionary<string, string> { ["id"] = id });

    [Fact]
    public async Task The_page_shows_the_fields_of_the_record_of_the_request_with_the_edit_button_for_that_id()
    {
        var result = await _renderer.RenderAsync(Page(), Request("7", "Admin"), En);
        Assert.Empty(result.Problems);
        Assert.Contains("T-7", result.Html);
        Assert.Contains("Yes", result.Html);                              // the bool in the language of the request
        Assert.Contains("&lt;b&gt;Pump&lt;/b&gt;", result.Html);          // a value is text, never markup
        Assert.Contains("/f/things-edit/7", result.Html);
        var asked = Assert.Single(_rows.Requests);
        Assert.Equal(1, asked.Grid.PageSize);
        Assert.Contains(asked.Grid.Filters, f => f.Field == "thingId" && f.Value == "7");
    }

    [Fact]
    public async Task A_record_that_does_not_exist_or_a_request_without_an_id_shows_not_found_and_reads_nothing_it_should_not()
    {
        var missing = await _renderer.RenderAsync(Page(), Request("999"), En);
        Assert.Empty(missing.Problems);
        Assert.Contains("The record was not found.", missing.Html);

        var noId = await _renderer.RenderAsync(Page(), Request(null), En);
        Assert.Contains("The record was not found.", noId.Html);
        Assert.Single(_rows.Requests);                                   // only the first request read; no id, no read
    }

    // SCRUM-767: eight shipped pages name a list of options (as a form field does) for a filter; the filter bar was hidden, because only grid rows were read
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SCRUM_767_a_filter_takes_its_choices_from_a_list_of_options_and_is_hidden_without_the_right(bool open)
    {
        const string page = "{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"filters\",\"component\":\"page-filters\",\"inputs\":{\"id\":\"things-filters\",\"resetUrl\":\"/p/things\"," +
            "\"fields\":[{\"name\":\"unitId\",\"label\":{\"en\":\"Unit\",\"fa\":\"واحد\"},\"kind\":\"select\"}]},\"bindings\":{\"filterOptions\":[{\"field\":\"unitId\",\"source\":\"/d/unit-options\",\"valueField\":\"value\",\"labelField\":\"label\"}]}}]}}";
        _store["data-source/unit-options"] = "{\"kind\":\"static\",\"items\":[{\"value\":\"u1\",\"label\":{\"en\":\"North unit\",\"fa\":\"واحد شمال\"}}]}";
        var ui = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider;
        var store = new Overlay(Files, _store);
        var access = new Allow(open);
        var renderer = new PageRenderer(ui.GetRequiredService<IPemsComponentRenderer>(), ui.GetRequiredService<ComponentManifestCatalog>(), store, new DataSourceExecutor(store, access, [_rows]),
            optionLists: new FormOptionsHydrator(store, access, []));

        var english = await renderer.RenderAsync(Page(page), Request(null), En);
        var persian = await renderer.RenderAsync(Page(page), Request(null) with { Culture = "fa" }, new CultureInfo("fa"));

        if (!open) { Assert.DoesNotContain("North unit", english.Html); Assert.NotEmpty(english.Problems); return; }
        Assert.Empty(english.Problems);
        Assert.Contains("North unit", english.Html);
        Assert.Contains("value=\"u1\"", english.Html);
        Assert.Contains("واحد شمال", WebUtility.HtmlDecode(persian.Html));
    }

    private const string ChartPage = "{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"c\",\"component\":\"def:entity-chart\",\"inputs\":{\"url\":\"/d/things-grid\",\"labelField\":\"code\"," +
                                    "\"series\":[{\"field\":\"thingId\"}],\"ariaLabel\":\"Chart\"}}]}}";
    private const string MatrixPage = "{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"m\",\"component\":\"def:entity-matrix\",\"inputs\":{\"id\":\"fmea\",\"url\":\"/d/things-grid\"," +
                                      "\"rowField\":\"code\",\"columnField\":\"name\",\"valueField\":\"thingId\"}}]}}";

    // one rule for every part that reads a data source (record view, chart, matrix): no permission, no row, the part is hidden and a problem says why
    [Theory]
    [InlineData("details")]
    [InlineData("chart")]
    [InlineData("matrix")]
    public async Task A_user_who_may_not_read_the_data_source_gets_no_row_and_the_part_is_hidden_with_a_problem(string part)
    {
        var closed = new RecordViewTests(false);
        closed.Ship("entity-chart"); closed.Ship("entity-matrix");
        var page = Page(part switch { "chart" => ChartPage, "matrix" => MatrixPage, _ => Details });
        var result = await closed._renderer.RenderAsync(page, Request("7"), En);
        Assert.DoesNotContain("T-7", result.Html);
        Assert.DoesNotContain("data-bk-chart", result.Html);
        Assert.DoesNotContain("pems-matrix", result.Html);
        Assert.Contains(result.Problems, p => p.Contains("not allowed"));
        Assert.Empty(closed._rows.Requests);
    }

    [Fact]
    public async Task A_crafted_id_cannot_widen_the_read_it_is_one_equality_filter_on_one_field()
    {
        await _renderer.RenderAsync(Page(), Request("7&f.name=like:x"), En);
        var asked = Assert.Single(_rows.Requests);
        Assert.Single(asked.Grid.Filters);
    }

    [Fact]
    public void The_binding_is_validated_and_tracked_as_a_reference_to_its_data_source()
    {
        const string page = "{\"layout\":\"detail-page\",\"regions\":{\"content\":[{\"id\":\"r\",\"component\":\"record-view\",\"inputs\":{\"fields\":[]}," +
                            "\"bindings\":{\"record\":{\"source\":\"/d/things-grid\",\"idField\":\"thingId\",\"id\":\"{{params.id}}\"}}}]}}";
        Assert.Empty(_pageKind.Validate(page, new DefinitionLimits()));
        Assert.Contains(_pageKind.References(page), r => r is { ToKind: "data-source", ToKey: "things-grid" });

        const string bad = "{\"layout\":\"detail-page\",\"regions\":{\"content\":[{\"id\":\"r\",\"component\":\"record-view\",\"inputs\":{\"fields\":[]},\"bindings\":{\"record\":{\"idField\":7,\"source\":\"http://x/y\"},\"other\":{}}}]}}";
        var errors = _pageKind.Validate(bad, new DefinitionLimits());
        Assert.Contains(errors, e => e.Pointer.EndsWith("/bindings/record/source"));
        Assert.Contains(errors, e => e.Pointer.EndsWith("/bindings/record/idField"));
        Assert.Contains(errors, e => e.Pointer.EndsWith("/bindings/other"));
    }

    [Fact]
    public async Task Request_values_can_be_put_into_any_option_text_and_an_unknown_one_is_empty()
    {
        var page = Page("{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"a\",\"component\":\"alert\",\"settings\":{\"tone\":\"info\"},\"inputs\":{\"title\":{\"en\":\"Item {{params.id}} / {{params.missing}} / {{params.id|url}}\",\"fa\":\"x\"}}}]}}");
        var result = await _renderer.RenderAsync(page, Request("a b"), En);
        Assert.Empty(result.Problems);
        Assert.Contains("Item a b /  / a%20b", result.Html);
    }

    [Fact]
    public async Task A_binding_with_a_map_feeds_named_options_from_row_properties_so_any_component_can_show_a_value()
    {
        var page = Page("{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"b\",\"component\":\"badge\",\"inputs\":{\"label\":\"x\"}," +
                        "\"bindings\":{\"record\":{\"source\":\"/d/things-grid\",\"idField\":\"thingId\",\"id\":\"{{params.id}}\",\"map\":{\"label\":\"code\"}}}}]}}");
        var result = await _renderer.RenderAsync(page, Request("7"), En);
        Assert.Empty(result.Problems);
        Assert.Contains("T-7", result.Html);
        Assert.Empty(_pageKind.Validate(page.Payload.ToJsonString(), new DefinitionLimits()));
        Assert.Contains(_pageKind.Validate("{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"b\",\"component\":\"badge\",\"inputs\":{\"label\":\"x\"},\"bindings\":{\"record\":{\"source\":\"/d/a\",\"idField\":\"i\",\"id\":\"1\",\"map\":{\"label\":1},\"zzz\":1}}}]}}", new DefinitionLimits()), e => e.Pointer.EndsWith("/map"));
    }

    private void Ship(string key) => _store["component/" + key] = ShippedComponents.Payload(key);

    [Fact]
    public async Task The_entity_dashboard_repeats_a_tile_per_item_and_each_number_comes_from_the_row_the_user_may_read()
    {
        Ship("entity-dashboard");
        var page = Page("{\"layout\":\"dashboard-page\",\"template\":\"entity-dashboard\",\"args\":{\"url\":\"/d/things-grid\",\"idField\":\"thingId\",\"rowId\":\"7\"," +
                        "\"tiles\":[{\"key\":\"code\",\"label\":\"Code tile\",\"icon\":\"bi-tools\"},{\"key\":\"name\",\"label\":\"Name tile\"}]}}");
        var result = await _renderer.RenderAsync(page, Request(null), En);
        Assert.Empty(result.Problems);
        Assert.Contains("Code tile", result.Html);
        Assert.Contains("Name tile", result.Html);
        Assert.Contains("T-7", result.Html);
        Assert.Equal(2, _rows.Requests.Count);                              // one read per tile, each through the permission-checked source
    }

    private const string Views = "{\"layout\":\"list-page\",\"template\":\"entity-views\",\"args\":{\"id\":\"jobs\",\"url\":\"/d/things-grid\",\"fields\":{\"id\":\"thingId\",\"title\":\"name\",\"group\":\"code\",\"date\":\"created\"},\"kanban\":true,\"calendarView\":true}}";

    [Fact]
    public async Task The_entity_views_show_cards_by_default_and_the_view_of_the_request_otherwise_with_a_switcher_for_the_enabled_views_only()
    {
        _store["component/entity-views"] = EntityViewsFixture.Payload;   // SCRUM-1245: no longer a product template
        var def = await _renderer.RenderAsync(Page(Views), Request(null), En);
        Assert.Empty(def.Problems);
        Assert.Contains("pems-view--cards", def.Html);
        Assert.DoesNotContain("pems-view--kanban", def.Html);
        Assert.Contains("?view=kanban", def.Html);
        Assert.Contains("?view=calendar", def.Html);
        Assert.DoesNotContain("?view=gantt", def.Html);                       // not enabled: no view, no button

        var kanban = await _renderer.RenderAsync(Page(Views), new PipelineRequest("page", "x", "core", "en", [], "hamid", new Dictionary<string, string> { ["view"] = "kanban" }), En);
        Assert.Empty(kanban.Problems);
        Assert.Contains("pems-view--kanban", kanban.Html);
        Assert.DoesNotContain("pems-view--cards", kanban.Html);
    }

    [Fact]
    public async Task The_entity_chart_draws_the_rows_of_a_data_source()
    {
        Ship("entity-chart");
        var page = Page("{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"c\",\"component\":\"def:entity-chart\",\"inputs\":{\"url\":\"/d/things-grid\",\"labelField\":\"code\"," +
                        "\"series\":[{\"field\":\"thingId\",\"name\":{\"en\":\"Things\",\"fa\":\"چیزها\"}}],\"ariaLabel\":{\"en\":\"Things chart\",\"fa\":\"نمودار\"}}}]}}");
        // the fake source answers only for thingId=7: ask for the row through a sort-less read; the chart reads page 1 and gets nothing, so it shows the empty chart without a problem
        var open = await _renderer.RenderAsync(page, Request(null), En);
        Assert.Empty(open.Problems);
        Assert.Contains("data-bk-chart", open.Html);
        Assert.Contains("Things chart", open.Html);

    }

    [Fact]
    public async Task Each_repeats_a_part_per_row_with_mapped_options_and_url_encoded_templates()
    {
        // SCRUM-944 (R6, R3): one KPI tile or chip per row of a data source, with a link built from the row
        var page = Page("{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"tiles\",\"component\":\"kpi-tile\",\"inputs\":{\"label\":\"-\"}," +
                        "\"bindings\":{\"each\":{\"source\":\"/d/things-grid\",\"top\":4,\"map\":{\"label\":\"code\",\"value\":\"thingId\",\"href\":\"/p/things?f.code={code}\",\"sub\":\"{code} ({thingId})\"}}}}]}}");
        Assert.Empty(_pageKind.Validate(page.Payload.ToJsonString(), new DefinitionLimits()));
        var result = await _renderer.RenderAsync(page, Request(null), En);
        Assert.Empty(result.Problems);
        Assert.Contains(">T-7<", result.Html);
        Assert.Contains("href=\"/p/things?f.code=T-7\"", result.Html);
        Assert.Contains("T-7 (7)", result.Html);                                                                         // a text template is not encoded
        Assert.Equal(4, Assert.Single(_rows.Requests).Grid.PageSize);
        Assert.Contains(_pageKind.Validate("{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"t\",\"component\":\"kpi-tile\",\"bindings\":{\"each\":{\"source\":\"/d/a\"}}}]}}", new DefinitionLimits()), e => e.Pointer.EndsWith("/each/map"));
    }

    [Fact]
    public async Task A_part_shows_every_row_of_its_source_and_Other_adds_up_all_the_rest()   // SCRUM-1384
    {
        string Part(string component, string binding) => "{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"a\",\"component\":\"" + component + "\",\"inputs\":{\"label\":\"-\"},\"bindings\":{" + binding + "}}]}}";
        var tiles = await _renderer.RenderAsync(Page(Part("kpi-tile", "\"each\":{\"source\":\"/d/many-grid\",\"map\":{\"label\":\"name\",\"value\":\"count\"}}")), Request(null), En);
        Assert.Empty(tiles.Problems);
        Assert.Contains("Row 1201.", tiles.Html);
        Assert.Equal(3, _many.Reads);                                              // pages of 500
        var chart = Part("chart", "\"chart\":{\"source\":\"/d/many-grid\",\"labelField\":\"name\",\"series\":[{\"field\":\"count\"}],\"top\":2,\"othersLabel\":\"Other\",\"ariaLabel\":\"Many\"}").Replace("\"inputs\":{\"label\":\"-\"},", "");
        var drawn = await _renderer.RenderAsync(Page(chart), Request(null), En);
        Assert.Empty(drawn.Problems);
        Assert.Contains("1199", drawn.Html);
    }

    [Fact]
    public async Task Each_with_a_col_puts_every_row_in_its_own_column_and_card()
    {
        // R6 (D-944-09): the executive KPI tiles were a grid, one column per tile
        var page = Page("{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"tiles\",\"component\":\"kpi-tile\",\"inputs\":{\"label\":\"-\"},\"col\":{\"md\":3},\"card\":{\"title\":\"Tile\"}," +
                        "\"bindings\":{\"each\":{\"source\":\"/d/things-grid\",\"map\":{\"label\":\"code\",\"value\":\"thingId\"}}}}]}}");
        Assert.Empty(_pageKind.Validate(page.Payload.ToJsonString(), new DefinitionLimits()));
        var result = await _renderer.RenderAsync(page, Request(null), En);
        Assert.Empty(result.Problems);
        var col = result.Html.IndexOf("class=\"col-md-3\"", StringComparison.Ordinal);
        var card = result.Html.IndexOf("content-card", StringComparison.Ordinal);
        var tile = result.Html.IndexOf(">T-7<", StringComparison.Ordinal);
        Assert.True(col >= 0 && col < card && card < tile, "the row is a column holding a card holding the tile");
        Assert.Contains("class=\"row g-3 mb-3\"", result.Html);
    }

    [Fact]
    public async Task A_record_binding_with_no_row_sets_the_inputs_of_empty_in_the_request_language()
    {
        // SCRUM-1185: my-profile showed "no employee is linked" when the account had no employee; an entity grid gives no row, so the binding carries the message
        string Part(string filter) => "{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"a\",\"component\":\"button\",\"inputs\":{\"label\":\"Open\"}," +
            "\"bindings\":{\"record\":{\"source\":\"/d/things-grid" + filter + "\",\"first\":true,\"map\":{\"label\":\"code\"},\"empty\":{\"label\":{\"en\":\"No thing yet\",\"fa\":\"هنوز چیزی نیست\"}}}}}]}}";
        var found = await _renderer.RenderAsync(Page(Part("")), Request(null), En);
        Assert.Empty(found.Problems);
        Assert.Contains("T-7", found.Html);
        Assert.DoesNotContain("No thing yet", found.Html);
        var none = await _renderer.RenderAsync(Page(Part("?f.thingId=eq:9")), Request(null), En);
        Assert.Empty(none.Problems);
        Assert.Contains("No thing yet", none.Html);
        Assert.Contains("هنوز چیزی نیست", System.Net.WebUtility.HtmlDecode((await _renderer.RenderAsync(Page(Part("?f.thingId=eq:9")), Request(null), new CultureInfo("fa"))).Html));
        Assert.Empty(_pageKind.Validate(Part(""), new DefinitionLimits()));
        Assert.Contains(_pageKind.Validate(Part("").Replace("\"fa\":\"هنوز چیزی نیست\"", "\"de\":\"x\""), new DefinitionLimits()), e => e.Pointer.Contains("/empty/label"));
    }

    [Fact]
    public async Task ShowWhen_without_a_map_shows_a_part_that_takes_no_values_and_gives_it_no_row()
    {
        // R6: the My Work "no SLA" notice is a content block shown by its record, not fed by it
        string Part(string when) => "{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"n\",\"component\":\"content-blocks\",\"inputs\":{\"blocks\":[{\"type\":\"alert\",\"text\":\"No SLA\"}]}," +
            "\"bindings\":{\"record\":{\"source\":\"/d/things-grid\",\"first\":true,\"showWhen\":" + System.Text.Json.JsonSerializer.Serialize(when) + "}}}]}}";
        var shown = await _renderer.RenderAsync(Page(Part("record.isActive")), Request(null), En);
        Assert.Empty(shown.Problems);
        Assert.Contains("No SLA", shown.Html);
        var hidden = await _renderer.RenderAsync(Page(Part("record.thingId > 9")), Request(null), En);
        Assert.Empty(hidden.Problems);
        Assert.DoesNotContain("No SLA", hidden.Html);
    }

    [Fact]
    public async Task ShowWhen_hides_a_record_part_by_its_record_and_templates_in_map_build_links_from_it()
    {
        // SCRUM-944 (R6 D-944-06, D-945-01; R3): the baseline hid a card when its record said so, and linked a button to the record
        string Part(string when) => "{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"a\",\"component\":\"button\",\"inputs\":{\"label\":\"Open\"}," +
            "\"bindings\":{\"record\":{\"source\":\"/d/things-grid\",\"first\":true,\"showWhen\":" + System.Text.Json.JsonSerializer.Serialize(when) + ",\"map\":{\"href\":\"/p/thing-details?id={thingId}\"}}}}]}}";
        var shown = await _renderer.RenderAsync(Page(Part("record.thingId > 5 && record.isActive")), Request(null), En);
        Assert.Empty(shown.Problems);
        Assert.Contains("href=\"/p/thing-details?id=7\"", shown.Html);
        var hidden = await _renderer.RenderAsync(Page(Part("record.thingId > 9")), Request(null), En);
        Assert.Empty(hidden.Problems);
        Assert.DoesNotContain("thing-details", hidden.Html);
        Assert.Empty(_pageKind.Validate(Part("record.thingId > 9"), new DefinitionLimits()));
        Assert.Contains(_pageKind.Validate(Part("nope.x > 1"), new DefinitionLimits()), e => e.Pointer.EndsWith("/showWhen"));
    }

    [Fact]
    public async Task The_chart_binding_takes_a_gauge_month_names_colours_by_label_and_a_centre_caption()
    {
        // SCRUM-944 (R6): the baseline report charts used BkChartSpec's monthly labels, priority colours, the donut caption and gauges
        Ship("entity-chart");
        string Chart(string args) => "{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"c\",\"component\":\"def:entity-chart\",\"inputs\":{\"url\":\"/d/things-grid\",\"ariaLabel\":\"Chart\"," + args + "}}]}}";
        var gauge = await _renderer.RenderAsync(Page(Chart("\"kind\":\"gauge\",\"valueField\":\"thingId\",\"unit\":\"%\",\"decimals\":1,\"centerLabel\":{\"en\":\"Compliance\",\"fa\":\"انطباق\"}")), Request(null), En);
        Assert.Empty(gauge.Problems);
        var g = System.Net.WebUtility.HtmlDecode(gauge.Html);
        Assert.Contains("\"kind\":\"gauge\"", g); Assert.Contains("\"value\":7", g); Assert.Contains("\"centerLabel\":\"Compliance\"", g); Assert.Contains("\"decimals\":1", g);

        var donut = await _renderer.RenderAsync(Page(Chart("\"kind\":\"donut\",\"labelField\":\"code\",\"series\":[{\"field\":\"thingId\"}],\"monthly\":true,\"colors\":{\"T-7\":\"negative\"},\"centerLabel\":\"Total\"")), Request(null), En);
        Assert.Empty(donut.Problems);
        var d = System.Net.WebUtility.HtmlDecode(donut.Html);
        Assert.Contains("\"monthly\":true", d); Assert.Contains("var(--pems-chart-negative", d); Assert.Contains("\"centerLabel\":\"Total\"", d);

        string Bound(string chart) => "{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"c\",\"component\":\"chart\",\"inputs\":{},\"bindings\":{\"chart\":" + chart + "}}]}}";
        Assert.Contains(_pageKind.Validate(Bound("{\"source\":\"/d/a\",\"kind\":\"gauge\"}"), new DefinitionLimits()), e => e.Pointer.EndsWith("/valueField"));
        Assert.Contains(_pageKind.Validate(Bound("{\"source\":\"/d/a\",\"labelField\":\"l\",\"series\":[{\"field\":\"n\"}],\"colors\":{\"Low\":\"red\"}}"), new DefinitionLimits()), e => e.Pointer.EndsWith("/colors"));
    }

    [Fact]
    public async Task The_entity_matrix_builds_cells_from_the_source_and_posts_edits_only_with_an_action()
    {
        Ship("entity-matrix");
        string Matrix(string extra) => "{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"m\",\"component\":\"def:entity-matrix\",\"inputs\":{\"id\":\"fmea\",\"url\":\"/d/things-grid\",\"rowField\":\"code\",\"columnField\":\"name\",\"valueField\":\"thingId\",\"idField\":\"thingId\"" + extra + "}}]}}";
        var editable = await _renderer.RenderAsync(Page(Matrix(",\"actionUrl\":\"/a/fmea-cell\",\"cellType\":\"number\"")), Request(null), En);
        Assert.Empty(editable.Problems);
        Assert.Contains("data-pems-matrix=\"/a/fmea-cell\"", editable.Html);
        Assert.Contains("T-7", editable.Html);
        Assert.Contains("data-row=\"T-7\"", editable.Html);

        var readOnly = await _renderer.RenderAsync(Page(Matrix("")), Request(null), En);
        Assert.Empty(readOnly.Problems);
        Assert.DoesNotContain("data-row=", readOnly.Html);

        // SCRUM-1008: a heat map keeps the rows the definition fixes (an empty row still shows), tones a cell by its band and links it; it never posts
        var heat = await _renderer.RenderAsync(Page(Matrix(",\"actionUrl\":\"/a/fmea-cell\",\"variant\":\"heatmap\",\"bands\":[{\"from\":5,\"to\":10,\"tone\":\"danger\"},{\"to\":4,\"tone\":\"success\"}]," +
            "\"cellUrl\":\"/p/things?f.code={row}\",\"rows\":[{\"key\":\"T-7\",\"label\":\"T-7\"},{\"key\":\"T-8\",\"label\":\"T-8\"}]")), Request(null), En);
        Assert.Empty(heat.Problems);
        Assert.Contains("pems-matrix--heatmap", heat.Html);
        Assert.Contains("text-bg-danger", heat.Html);                      // 7 is in 5..10
        Assert.Contains("T-8", heat.Html);                                 // a fixed row without data
        Assert.Contains("/p/things?f.code=T-7", System.Net.WebUtility.HtmlDecode(heat.Html));
        Assert.DoesNotContain("data-row=", heat.Html);
        Assert.Contains("data-pems-matrix=\"\"", heat.Html);

        var toned = await _renderer.RenderAsync(Page(Matrix(",\"variant\":\"heatmap\",\"bandsUrl\":\"/d/bands-grid\"")), Request(null), En);
        Assert.Empty(toned.Problems);
        Assert.Contains("text-bg-warning", toned.Html);                    // 7 is from the first row of the source
    }

    [Fact]
    public async Task The_layered_diagram_takes_its_boxes_from_a_source_and_encodes_their_labels()   // SCRUM-1010
    {
        Ship("entity-layered-diagram");
        var page = Page("{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"d\",\"component\":\"def:entity-layered-diagram\",\"inputs\":{\"id\":\"map\"," +
            "\"layers\":[{\"key\":\"T-7\",\"title\":{\"en\":\"Things\",\"fa\":\"چیزها\"}}],\"url\":\"/d/things-grid\",\"idField\":\"thingId\",\"layerField\":\"code\",\"labelField\":\"name\"," +
            "\"nodeUrl\":\"/p/thing-details?id={thingId}\"}}]}}");
        var result = await _renderer.RenderAsync(page, Request(null), En);
        Assert.Empty(result.Problems);
        Assert.Contains("pems-ld__svg", result.Html);
        Assert.Contains("Things", result.Html);
        Assert.DoesNotContain("<b>Pump", result.Html);                     // a label is text, never markup
        Assert.Contains("/p/thing-details?id=7", System.Net.WebUtility.HtmlDecode(result.Html));
    }

    private const string WorkflowPage = "{\"layout\":\"detail-page\",\"regions\":{\"content\":[{\"id\":\"w\",\"component\":\"def:entity-workflow\",\"inputs\":{\"id\":\"wf\"," +
        "\"url\":\"/d/thing-workflow?f.id={{params.id|url}}\",\"action\":\"/a/thing-workflow-execute\"}}]}}";

    [Fact]
    public async Task The_workflow_of_a_record_shows_its_stages_its_buttons_and_its_history()   // SCRUM-1012
    {
        Ship("entity-workflow");
        var result = await _renderer.RenderAsync(Page(WorkflowPage), Request("7"), En);
        Assert.Empty(result.Problems);
        var html = System.Net.WebUtility.HtmlDecode(result.Html);
        Assert.Contains("Review", html);                                           // the stepper
        Assert.Contains("action=\"/a/thing-workflow-execute\"", html);
        Assert.Contains("name=\"instanceId\" value=\"7\"", html);
        Assert.Contains("name=\"returnUrl\" value=\"/p/thing-details?id=7\"", html);
        Assert.Contains("value=\"approve\"", html);
        Assert.Contains("Not yours", html);                                        // a denied action says why
        Assert.Contains("Submitted", html);                                        // the history
        Assert.Contains("Sara Ahmadi", html);
        Assert.DoesNotContain("<i>ready", result.Html);                            // a comment is text, never markup
    }

    [Fact]
    public async Task A_finished_workflow_offers_no_button_and_a_record_without_one_shows_no_stage()   // SCRUM-1012
    {
        Ship("entity-workflow");
        _workflow.Status = "approved";
        var done = await _renderer.RenderAsync(Page(WorkflowPage), Request("7"), En);
        Assert.Empty(done.Problems);
        Assert.DoesNotContain("value=\"approve\"", done.Html);
        Assert.Contains("No action is waiting for you", done.Html);
        var none = await _renderer.RenderAsync(Page(WorkflowPage), Request("8"), En);
        Assert.Empty(none.Problems);
        Assert.DoesNotContain("instanceId", none.Html);
    }

    [Fact]
    public async Task A_link_of_a_step_is_shown_open_or_with_its_reason_and_an_unknown_step_is_told()   // SCRUM-1469
    {
        _store["data-source/shop.thing.workflow"] = _store["data-source/thing-workflow"];
        _store["flow/shop.thing"] = "{\"transitions\":[{\"slug\":\"approve\"},{\"slug\":\"reject\"}]}";
        var page = Page("{\"layout\":\"detail-page\",\"regions\":{\"content\":[{\"id\":\"a\",\"component\":\"content-blocks\",\"bindings\":{\"openSteps\":{\"source\":\"/d/shop.thing.workflow?f.id={{params.id|url}}\"}}," +
            "\"inputs\":{\"blocks\":[{\"href\":\"/f/yes\",\"text\":\"Yes\",\"step\":\"approve\"},{\"href\":\"/f/no\",\"text\":\"No\",\"step\":\"reject\"},{\"href\":\"/f/lost\",\"text\":\"Lost\",\"step\":\"aprove\"}]}}]}}");

        var hidden = await _renderer.RenderAsync(page, Request("7"), En);
        _workflow.ByRule = true;
        var shown = await _renderer.RenderAsync(page, Request("7"), En);

        Assert.Contains("href=\"/f/yes\"", hidden.Html);
        Assert.DoesNotContain("Not yours", hidden.Html);
        Assert.Contains("No: Not yours", shown.Html);
        Assert.DoesNotContain("/f/no", shown.Html);
        Assert.Contains("aprove", Assert.Single(shown.Problems));
        Assert.DoesNotContain("/f/lost", shown.Html);
    }

    [Theory]
    [InlineData("[]", "/bindings")]
    [InlineData("\"/d/things-grid\"", "/bindings")]
    [InlineData("{\"each\":\"/d/things-grid\"}", "/bindings/each")]
    [InlineData("{\"openSteps\":[]}", "/bindings/openSteps")]
    public void Bindings_that_are_no_object_are_a_finding(string bindings, string at)
        => Assert.Contains(_pageKind.Validate("{\"layout\":\"list-page\",\"regions\":{\"content\":[{\"id\":\"t\",\"component\":\"kpi-tile\",\"bindings\":" + bindings + "}]}}", new DefinitionLimits()),
            e => e.Pointer == "/regions/content/0" + at);
}
