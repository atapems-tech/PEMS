using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-438: a page definition is rendered through its layout definition and the component registry; visible expressions decide, a problem hides the part and never breaks the page.</summary>
public sealed class PageRendererTests
{
    private static FileDefinitionStore Files => ShippedFiles.Store;
    private readonly PageRenderer _renderer;

    public PageRendererTests()
    {
        var provider = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider;
        var registry = provider.GetRequiredService<IPemsComponentRegistry>();
        var catalog = provider.GetRequiredService<ComponentManifestCatalog>();
        _renderer = new PageRenderer(provider.GetRequiredService<IPemsComponentRenderer>(), catalog, Files);
    }

    [Fact]
    public void A_figure_takes_the_value_of_its_row_without_a_map()
    {
        var catalog = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider
            .GetRequiredService<ComponentManifestCatalog>();
        var options = new JsonObject { ["label"] = "Cost" };

        PageRenderer.ApplyRecord(options, new JsonObject { ["source"] = "/d/totals" }, new JsonObject { ["field"] = "cost", ["value"] = "12" }, catalog.Get("kpi-tile"), En);

        Assert.Equal("""{"label":"Cost","value":"12"}""", options.ToJsonString());
    }

    private static readonly CultureInfo Fa = new("fa");
    private static readonly CultureInfo En = new("en");

    private static string Alert(string id, string en, string fa, string? visible = null, string extra = "")
        => "{\"id\":\"" + id + "\"," + (visible is null ? "" : "\"visible\":" + System.Text.Json.JsonSerializer.Serialize(visible) + ",")
           + "\"component\":\"alert\",\"settings\":{\"tone\":\"info\"" + extra + "},\"inputs\":{\"title\":{\"en\":\"" + en + "\",\"fa\":\"" + fa + "\"}}}";

    private static ResolvedDefinition Page(string regions, string layout = "list-page", string? titleJson = "{\"fa\":\"فهرست\",\"en\":\"List\"}")
        => new(new PublishedDefinition("page", "demo", "core", 1, "", "h", titleJson), JsonNode.Parse("{\"layout\":\"" + layout + "\",\"regions\":" + regions + "}")!);

    private static PipelineRequest Request(params string[] roles) => new("page", "demo", "core", "fa", roles, "hamid");

    [Fact]
    public async Task Regions_are_written_in_the_order_of_the_layout_inside_its_containers_whatever_the_order_in_the_page()
    {
        var page = Page("{\"content\":[" + Alert("a", "First", "اول") + "," + Alert("b", "Second", "دوم") + "],\"header\":[" + Alert("h", "Head", "سر") + "]}");
        var result = await _renderer.RenderAsync(page, Request(), En);
        Assert.Empty(result.Problems);
        Assert.StartsWith("<div class=\"lp-page\">", result.Html);
        Assert.Contains("<section class=\"lp-panel\">", result.Html);
        Assert.True(result.Html.IndexOf("Head", StringComparison.Ordinal) < result.Html.IndexOf("First", StringComparison.Ordinal));
        Assert.True(result.Html.IndexOf("First", StringComparison.Ordinal) < result.Html.IndexOf("Second", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_texts_of_the_definition_and_the_title_follow_the_language_of_the_request()
    {
        var page = Page("{\"content\":[" + Alert("a", "Hello", "سلام") + "]}");
        var en = await _renderer.RenderAsync(page, Request(), En);
        var fa = await _renderer.RenderAsync(page, Request(), Fa);
        Assert.Contains("Hello", en.Html);
        Assert.DoesNotContain("سلام", System.Net.WebUtility.HtmlDecode(en.Html));
        Assert.Contains("سلام", System.Net.WebUtility.HtmlDecode(fa.Html));   // the markup may write Persian letters as character references
        Assert.Equal(("List", "فهرست"), (en.Title, fa.Title));
        Assert.Null(PageRenderer.TitleOf(null, En));
        Assert.Equal("فهرست", PageRenderer.TitleOf("{\"fa\":\"فهرست\"}", new CultureInfo("de")));   // no German: Persian, then English
    }

    [Fact]
    public async Task A_visible_expression_decides_with_the_user_the_request_and_the_values_of_the_page()
    {
        var page = Page("{\"content\":["
            + Alert("admin", "OnlyAdmin", "x", visible: "'Admin' in user.roles") + ","
            + Alert("fa", "OnlyFa", "x", visible: "request.culture == 'fa'") + ","
            + Alert("never", "Never", "x", visible: "false") + ","
            + Alert("always", "Always", "x") + "]}");
        var admin = await _renderer.RenderAsync(page, Request("Admin"), En);
        var other = await _renderer.RenderAsync(page, Request("Viewer"), En);
        Assert.Contains("OnlyAdmin", admin.Html);
        Assert.DoesNotContain("OnlyAdmin", other.Html);
        Assert.Contains("OnlyFa", other.Html);          // the request says fa
        Assert.DoesNotContain("Never", admin.Html);
        Assert.Contains("Always", other.Html);

        page.Hydrated["flag"] = true;
        var valued = Page("{\"content\":[" + Alert("v", "Valued", "x", visible: "values.flag") + "]}");
        valued.Hydrated["flag"] = true;
        Assert.Contains("Valued", (await _renderer.RenderAsync(valued, Request(), En)).Html);
    }

    [Fact]
    public async Task A_broken_instance_is_hidden_and_reported_and_the_rest_of_the_page_still_renders()
    {
        var page = Page("{\"content\":["
            + Alert("typeerr", "TypeErr", "x", visible: "values.n + 'a'") + ","
            + Alert("badopt", "BadOption", "x", extra: ",\"nonsense\":1") + ","
            + Alert("good", "Good", "x") + "]}");
        page.Hydrated["n"] = 5d;
        var result = await _renderer.RenderAsync(page, Request(), En);
        Assert.Contains("Good", result.Html);
        Assert.DoesNotContain("TypeErr", result.Html);
        Assert.DoesNotContain("BadOption", result.Html);
        Assert.Contains(result.Problems, p => p.Contains("typeerr") && p.Contains("type"));
        Assert.Contains(result.Problems, p => p.Contains("badopt"));
    }

    [Fact]
    public async Task Unknown_regions_empty_required_regions_and_a_missing_layout_are_reported()
    {
        var withUnknown = await _renderer.RenderAsync(Page("{\"nowhere\":[" + Alert("a", "A", "x") + "],\"content\":[" + Alert("b", "B", "x") + "]}"), Request(), En);
        Assert.Contains(withUnknown.Problems, p => p.Contains("\"nowhere\""));
        Assert.Contains("B", withUnknown.Html);

        var emptyRequired = await _renderer.RenderAsync(Page("{\"header\":[" + Alert("h", "H", "x") + "]}"), Request(), En);
        Assert.Contains(emptyRequired.Problems, p => p.Contains("required region \"content\""));

        var missing = await _renderer.RenderAsync(Page("{}", layout: "no-such-layout"), Request(), En);
        Assert.Equal("", missing.Html);
        Assert.Contains(missing.Problems, p => p.Contains("no-such-layout"));
    }

    [Fact]
    public async Task A_part_whose_component_the_program_does_not_have_is_left_out_and_reported()
    {
        var page = Page("{\"content\":[{\"id\":\"old\",\"component\":\"no-such\",\"inputs\":{}}," + Alert("b", "Rest", "x") + "]}");
        var result = await _renderer.RenderAsync(page, Request(), En);
        Assert.Contains("Rest", result.Html);
        Assert.Contains(result.Problems, p => p.Contains("no-such"));
    }

    [Fact]
    public async Task A_tab_marked_default_opens_first_and_without_one_the_first_tab_opens()
    {
        string Tabs(string extra) => "{\"content\":["
            + "{\"id\":\"t1\",\"component\":\"alert\",\"tab\":{\"key\":\"overview\",\"label\":{\"en\":\"Overview\",\"fa\":\"o\"}},\"inputs\":{\"message\":{\"en\":\"A\",\"fa\":\"A\"}}},"
            + "{\"id\":\"t2\",\"component\":\"alert\",\"tab\":{\"key\":\"workflow\",\"label\":{\"en\":\"Workflow\",\"fa\":\"w\"}" + extra + "},\"inputs\":{\"message\":{\"en\":\"B\",\"fa\":\"B\"}}}"
            + "]}";
        var marked = await _renderer.RenderAsync(Page(Tabs(",\"default\":true")), Request(), En);
        Assert.Empty(marked.Problems);
        Assert.Matches("data-tab-key=\"workflow\" aria-controls=\"[^\"]+\" aria-selected=\"true\"", marked.Html);
        Assert.Matches("data-tab-key=\"overview\" aria-controls=\"[^\"]+\" aria-selected=\"false\"", marked.Html);
        var plain = await _renderer.RenderAsync(Page(Tabs("")), Request(), En);
        Assert.Matches("data-tab-key=\"overview\" aria-controls=\"[^\"]+\" aria-selected=\"true\"", plain.Html);
    }

    [Fact]
    public async Task Parts_with_col_share_a_registered_row_a_new_row_starts_on_request_and_a_card_frames_a_part_with_its_heading()
    {
        // SCRUM-944 (R6): the baseline reports laid KPI tiles and charts out in rows of columns, each chart in a card with a small heading
        string Col(string id, string col, string extra = "") => Alert(id, id + "-en", id + "-fa")[..^1] + ",\"col\":" + col + extra + "}";   // only the instance's closing brace (TrimEnd took the options' one too)
        var page = Page("{\"content\":["
            + Alert("top", "Top", "بالا") + ","
            + Col("a", "{\"sm\":6,\"md\":2}") + ","
            + Col("b", "{\"lg\":8}") + ","
            + Col("c", "{\"lg\":4}", ",\"row\":\"new\",\"card\":{\"title\":{\"en\":\"By Priority\",\"fa\":\"بر اساس اولویت\"}}") + ","
            + Col("gone", "{\"lg\":4}", ",\"visible\":\"false\"")
            + "]}");
        var en = await _renderer.RenderAsync(page, Request(), En);
        Assert.Empty(en.Problems);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(en.Html, "class=\"row g-3 mb-3\"").Count);   // a, b in one row; c starts the second
        Assert.Contains("class=\"col-sm-6 col-md-2\"", en.Html);
        Assert.Contains("class=\"col-lg-8\"", en.Html);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(en.Html, "class=\"col-lg-4\"").Count);       // the hidden part leaves no empty column
        Assert.True(en.Html.IndexOf("Top", StringComparison.Ordinal) < en.Html.IndexOf("class=\"row g-3", StringComparison.Ordinal));
        Assert.Contains("<h6 class=\"mb-3\">By Priority</h6>", en.Html);
        Assert.Contains("class=\"content-card\"", en.Html);
        Assert.Contains("<h6 class=\"mb-3\">بر اساس اولویت</h6>", (await _renderer.RenderAsync(page, Request(), Fa)).Html);

        var plain = await _renderer.RenderAsync(Page("{\"content\":[" + Alert("x", "X", "ایکس") + "]}"), Request(), En);
        Assert.DoesNotContain("class=\"row", plain.Html);                                                             // without col nothing changes
        Assert.DoesNotContain("content-card", plain.Html);
    }

    [Fact]
    public async Task Tabbed_instances_in_a_region_render_as_a_pems_tabs_group()
    {
        var page = Page("{\"content\":["
            + Alert("head", "Header", "top") + ","
            + "{\"id\":\"t1\",\"component\":\"alert\",\"tab\":{\"key\":\"files\",\"label\":{\"en\":\"Files\",\"fa\":\"فایل‌ها\"}},\"inputs\":{\"title\":{\"en\":\"F\",\"fa\":\"ف\"},\"message\":{\"en\":\"FileBody\",\"fa\":\"متن فایل\"}}},"
            + "{\"id\":\"t2\",\"component\":\"alert\",\"tab\":{\"key\":\"revs\",\"label\":{\"en\":\"Revisions\",\"fa\":\"ویرایش‌ها\"}},\"inputs\":{\"title\":{\"en\":\"R\",\"fa\":\"و\"},\"message\":{\"en\":\"RevBody\",\"fa\":\"متن ویرایش\"}}}"
            + "]}");
        var en = await _renderer.RenderAsync(page, Request(), En);
        Assert.Empty(en.Problems);
        Assert.Contains("data-pems-tabs", en.Html);
        Assert.Contains("role=\"tablist\"", en.Html);
        Assert.Contains(">Files</button>", en.Html);
        Assert.Contains(">Revisions</button>", en.Html);
        Assert.Contains("FileBody", en.Html);
        Assert.Contains("RevBody", en.Html);
        Assert.Contains("region-tabs-content-panel-revs\" class=\"pems-tabs__panel\" aria-labelledby=\"region-tabs-content-tab-revs\" hidden>", en.Html);

        var fa = System.Net.WebUtility.HtmlDecode((await _renderer.RenderAsync(page, Request(), Fa)).Html);
        Assert.Contains(">فایل‌ها</button>", fa);
        Assert.Contains(">ویرایش‌ها</button>", fa);
    }

    [Fact]
    public async Task A_tab_group_has_the_baseline_look_and_no_counters_unless_a_tab_asks_for_them()
    {
        // SCRUM-938, Typed Baseline: the SCRUM-846 tab restyle is tab.variant "minimal" (SCRUM-1024) and the live counter badge is tab.showCount true (F-03)
        string Tabs(string first, string second) => "{\"content\":["
            + "{\"id\":\"t1\",\"component\":\"alert\",\"tab\":{\"key\":\"files\",\"label\":\"Files\"" + first + "},\"inputs\":{\"message\":\"A\"}},"
            + "{\"id\":\"t2\",\"component\":\"alert\",\"tab\":{\"key\":\"revs\",\"label\":\"Revisions\"" + second + "},\"inputs\":{\"message\":\"B\"}}"
            + "]}";
        var plain = await _renderer.RenderAsync(Page(Tabs("", "")), Request(), En);
        Assert.Empty(plain.Problems);
        Assert.Contains("id=\"region-tabs-content\" data-pems-tabs>", plain.Html);
        Assert.DoesNotContain("data-show-count", plain.Html);
        Assert.DoesNotContain("data-hide-count", plain.Html);

        var typed = await _renderer.RenderAsync(Page(Tabs(",\"showCount\":true", ",\"variant\":\"minimal\",\"showCount\":false")), Request(), En);
        Assert.Empty(typed.Problems);
        Assert.Contains("id=\"region-tabs-content\" data-pems-tabs data-pems-variant=\"minimal\">", typed.Html);
        Assert.Matches("data-tab-key=\"files\"[^>]* data-show-count=\"1\"", typed.Html);
        Assert.DoesNotMatch("data-tab-key=\"revs\"[^>]* data-show-count", typed.Html);

        var screenName = await _renderer.RenderAsync(Page(Tabs(",\"variant\":\"Eng Doc Details\"", "")), Request(), En);
        Assert.DoesNotContain("data-pems-variant", screenName.Html);

        // SCRUM-1024: the base variant default is the baseline group; a tab written before the rename (type) keeps its look
        var baseVariant = await _renderer.RenderAsync(Page(Tabs(",\"variant\":\"default\"", "")), Request(), En);
        Assert.Contains("id=\"region-tabs-content\" data-pems-tabs>", baseVariant.Html);
        var legacy = await _renderer.RenderAsync(Page(Tabs(",\"type\":\"minimal\"", "")), Request(), En);
        Assert.Contains("id=\"region-tabs-content\" data-pems-tabs data-pems-variant=\"minimal\">", legacy.Html);
    }

    private sealed class OneDefinition(PublishedDefinition? d) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(kind == "page" && d is not null && key == d.Key ? d : null);
    }

    private sealed class Allow(bool yes) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(yes);
    }

    private PageHostController Host(bool allowed, string? permissionInPayload = null)
    {
        var payload = "{\"layout\":\"list-page\"," + (permissionInPayload is null ? "" : "\"permission\":\"" + permissionInPayload + "\",") + "\"regions\":{\"content\":[" + Alert("a", "Shown", "نمایش") + "]}}";
        var definition = new PublishedDefinition("page", "demo", "core", 1, payload, "h", "{\"fa\":\"فهرست\",\"en\":\"List\"}");
        var pipeline = new DefinitionPipeline(new OneDefinition(definition), new Allow(allowed), []);
        var controller = new PageHostController(pipeline, _renderer, new FakeCurrentUserService { UserName = "hamid" }, Microsoft.Extensions.Logging.Abstractions.NullLogger<PageHostController>.Instance)
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, "hamid")], "test")) } }
        };
        return controller;
    }

    [Fact]
    public async Task The_host_serves_a_page_definition_at_its_key_and_answers_404_and_403_from_the_pipeline()
    {
        var ok = Assert.IsType<Microsoft.AspNetCore.Mvc.ViewResult>(await Host(allowed: true).Index("demo", CancellationToken.None));
        var model = Assert.IsType<RenderedPage>(ok.Model);
        Assert.Contains("lp-page", model.Html);
        Assert.Equal("Index", ok.ViewName);

        Assert.IsType<Microsoft.AspNetCore.Mvc.NotFoundResult>(await Host(true).Index("other-page", CancellationToken.None));
        Assert.IsType<Microsoft.AspNetCore.Mvc.NotFoundResult>(await Host(true).Index("../secret", CancellationToken.None));   // a key has a fixed shape
        Assert.IsType<Microsoft.AspNetCore.Mvc.ForbidResult>(await Host(allowed: false, permissionInPayload: "Equipment.View").Index("demo", CancellationToken.None));
    }

    [Fact]
    public async Task An_anonymous_visitor_is_challenged()
    {
        var anonymous = Host(allowed: true);
        anonymous.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() };
        Assert.IsType<Microsoft.AspNetCore.Mvc.ChallengeResult>(await anonymous.Index("demo", CancellationToken.None));
    }

    [Fact]
    public async Task A_variant_only_adds_data_pems_variant_on_its_root()   // SCRUM-936, SCRUM-1024
    {
        var plain = await _renderer.RenderAsync(Page("{\"content\":[" + Alert("a", "Hello", "x") + "]}"), Request(), En);
        var moded = await _renderer.RenderAsync(Page("{\"content\":[" + Alert("a", "Hello", "x", extra: ",\"variant\":\"outline\"") + "]}"), Request(), En);
        var baseVariant = await _renderer.RenderAsync(Page("{\"content\":[" + Alert("a", "Hello", "x", extra: ",\"variant\":\"default\"") + "]}"), Request(), En);
        var legacy = await _renderer.RenderAsync(Page("{\"content\":[" + Alert("a", "Hello", "x", extra: ",\"type\":\"outline\"") + "]}"), Request(), En);
        Assert.Empty(plain.Problems);
        Assert.Empty(moded.Problems);
        Assert.Empty(baseVariant.Problems);
        Assert.Empty(legacy.Problems);
        Assert.DoesNotContain("data-pems-variant", plain.Html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(moded.Html, "data-pems-variant=\"outline\""));
        Assert.Equal(plain.Html, moded.Html.Replace(" data-pems-variant=\"outline\"", ""));
        Assert.Equal(plain.Html, baseVariant.Html);   // the base variant is the baseline, byte for byte
        Assert.Equal(moded.Html, legacy.Html);   // a definition written before the rename keeps its look
    }

    /// <summary>SCRUM-1270: grants a permission to the roles named for it.</summary>
    private sealed class Grants(Dictionary<string, string[]> byPermission) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
            => Task.FromResult(permission is null || byPermission.TryGetValue(permission, out var allowed) && allowed.Any(roles.Contains));
    }

    [Fact]
    public async Task A_part_and_a_row_action_that_name_a_permission_are_shown_only_to_who_has_it()   // SCRUM-1270
    {
        var provider = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider;
        var renderer = new PageRenderer(provider.GetRequiredService<IPemsComponentRenderer>(), provider.GetRequiredService<ComponentManifestCatalog>(), Files,
            access: new Grants(new() { ["m.x.write"] = ["Manager"], ["m.x.delete"] = ["Manager"] }));
        var gated = "{\"id\":\"new\",\"permission\":\"m.x.write\",\"component\":\"alert\",\"settings\":{\"tone\":\"info\"},\"inputs\":{\"title\":{\"en\":\"NewButton\",\"fa\":\"x\"}}}";
        var grid = "{\"id\":\"grid\",\"component\":\"data-grid\",\"inputs\":{\"id\":\"g\",\"url\":\"/d/m.x\",\"columns\":[{\"key\":\"name\",\"header\":{\"en\":\"Name\",\"fa\":\"x\"}},"
            + "{\"key\":\"_actions\",\"type\":\"actions\",\"actions\":[{\"key\":\"look-at-it\",\"url\":\"/m/x/{id}\"},{\"key\":\"remove-it\",\"url\":\"/a/m.x.delete\",\"method\":\"post\",\"permission\":\"m.x.delete\"}]}]}}";
        var page = Page("{\"content\":[" + gated + "," + grid + "]}");
        var manager = await renderer.RenderAsync(page, Request("Manager"), En);
        var analyst = await renderer.RenderAsync(page, Request("Analyst"), En);
        Assert.Empty(manager.Problems);
        Assert.Empty(analyst.Problems);
        Assert.Contains("NewButton", manager.Html);
        Assert.Contains("remove-it", manager.Html);
        Assert.DoesNotContain("NewButton", analyst.Html);
        Assert.DoesNotContain("remove-it", analyst.Html);
        Assert.Contains("look-at-it", analyst.Html);   // an action without a permission is shown to everyone who sees the page
        Assert.DoesNotContain("NewButton", (await _renderer.RenderAsync(page, Request("Manager"), En)).Html);   // no access service: a gated part is left out
    }

    [Fact]
    public async Task A_shared_list_a_page_draws_shows_the_choices_it_names_by_a_field()
    {
        var provider = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider;
        var models = new ServiceCollection().AddSingleton<IDefinitionStore>(Files).AddSingleton<RecordModelRegistry>().BuildServiceProvider();
        var renderer = new PageRenderer(provider.GetRequiredService<IPemsComponentRenderer>(), provider.GetRequiredService<ComponentManifestCatalog>(), Files,
            choices: new ParameterSettings(models));
        var list = Page("""{ "content": [ { "id": "list", "component": "def:equipment-by-location" } ] }""");
        var shown = await renderer.RenderAsync(list, Request("SystemAdmin"), En);
        Assert.Empty(shown.Problems);
        Assert.Contains("Under Maintenance", shown.Html);   // the title of the choice, which the list itself does not hold
    }

    /// <summary>SCRUM-1270: grants a permission to the roles named for it, and denies the definitions named (the per-definition grants).</summary>
    private sealed class DefinitionGrants(Dictionary<string, string[]> byPermission, params (string Kind, string Key)[] denied) : IDefinitionAccess
    {
        public List<(string Kind, string Key)> Asked { get; } = [];
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
            => Task.FromResult(permission is null || byPermission.TryGetValue(permission, out var allowed) && allowed.Any(roles.Contains));
        public async Task<bool> CanOpenAsync(string kind, string key, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
        {
            Asked.Add((kind, key));
            return !denied.Contains((kind, key)) && await CanOpenAsync(permission, roles, ct);
        }
    }

    [Fact]
    public async Task A_button_asks_with_the_kind_and_key_of_what_it_leads_to_so_the_definition_grants_count()   // SCRUM-1270
    {
        var provider = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider;
        var access = new DefinitionGrants(new() { ["m.x.write"] = ["Manager"], ["m.x.delete"] = ["Manager"] }, ("action", "m.x.delete"), ("form", "m.x"));
        var renderer = new PageRenderer(provider.GetRequiredService<IPemsComponentRenderer>(), provider.GetRequiredService<ComponentManifestCatalog>(), Files, access: access);
        var gated = "{\"id\":\"new\",\"permission\":\"m.x.write\",\"component\":\"button\",\"inputs\":{\"label\":{\"en\":\"NewButton\",\"fa\":\"x\"},\"href\":\"/f/m.x\"}}";
        var grid = "{\"id\":\"grid\",\"component\":\"data-grid\",\"inputs\":{\"id\":\"g\",\"url\":\"/d/m.x\",\"columns\":[{\"key\":\"name\",\"header\":{\"en\":\"Name\",\"fa\":\"x\"}},"
            + "{\"key\":\"_actions\",\"type\":\"actions\",\"actions\":[{\"key\":\"remove-it\",\"url\":\"/a/m.x.delete\",\"method\":\"post\",\"permission\":\"m.x.delete\"},"
            + "{\"key\":\"archive-it\",\"url\":\"/a/m.x.archive?id={id}\",\"method\":\"post\",\"permission\":\"m.x.delete\"}]}]}}";
        var manager = await renderer.RenderAsync(Page("{\"content\":[" + gated + "," + grid + "]}"), Request("Manager"), En);
        Assert.Empty(manager.Problems);
        Assert.DoesNotContain("NewButton", manager.Html);   // the form m.x is denied to the role: so is its button, as the form host would refuse it
        Assert.DoesNotContain("remove-it", manager.Html);   // the action m.x.delete is denied: so is its row button, as the action would refuse it
        Assert.Contains("archive-it", manager.Html);
        Assert.Contains(("form", "m.x"), access.Asked);
        Assert.Contains(("action", "m.x.delete"), access.Asked);
        Assert.Contains(("action", "m.x.archive"), access.Asked);
    }

    /// <summary>SCRUM-1294: a handler whose own gate lets only the Editor role run it.</summary>
    private sealed class EditorOnlyGate : IActionHandler, IAccessGate<ActionInvocation>
    {
        public string Key => "test.pin-save";
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct) => Task.FromResult(invocation.Roles.Contains("Editor"));
        public Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct) => Task.FromResult(ActionOutcome.Done());
    }

    /// <summary>SCRUM-1294: the stored actions the executor resolves (the page itself comes from the files).</summary>
    private sealed class ActionsOnly(params PublishedDefinition[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(items.FirstOrDefault(i => i.Kind == kind && i.Key == key));
    }

    /// <summary>SCRUM-1294: what the renderer gave each part it rendered.</summary>
    private sealed class Rendered : IPagePartObserver
    {
        public List<(string Component, JsonObject Options)> Parts { get; } = [];
        public void Part(string id, string component, JsonObject instance, JsonObject options, string? hiddenBy) { if (hiddenBy is null) Parts.Add((component, options)); }
    }

    [Fact]
    public async Task A_preview_offers_its_pin_save_and_delete_only_to_a_user_who_may_run_those_actions()   // SCRUM-1294 IB6b
    {
        var provider = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider;
        var access = new DefinitionGrants(new() { ["m.x.edit"] = ["Editor"] });
        var actions = new ActionExecutor(new ActionsOnly(
            new PublishedDefinition("action", "pin-save", "core", 1, "{\"kind\":\"handler\",\"handler\":\"test.pin-save\"}", "h1"),
            new PublishedDefinition("action", "pin-delete", "core", 1, "{\"kind\":\"handler\",\"handler\":\"test.pin-save\",\"permission\":\"m.x.edit\"}", "h2")), access, [new EditorOnlyGate()]);
        var renderer = new PageRenderer(provider.GetRequiredService<IPemsComponentRenderer>(), provider.GetRequiredService<ComponentManifestCatalog>(), Files, access: access, actionExecutor: actions);
        var direct = "{\"id\":\"pv\",\"component\":\"file-preview\",\"inputs\":{\"id\":\"pv\",\"src\":\"/Files/Preview/1\",\"fileId\":\"1\",\"annotationsUrl\":\"/d/file-pins?f.fileId=1\","
            + "\"saveUrl\":\"/a/pin-save\",\"deleteUrl\":\"/a/pin-delete\"}}";
        var derived = "{\"id\":\"screen-view\",\"component\":\"def:entity-file-preview\",\"inputs\":{\"id\":\"m-x-files-preview\",\"url\":\"/d/m.x.files?f.id={{params.id|url}}&f.part=file\","
            + "\"idField\":\"id\",\"srcField\":\"src\",\"titleField\":\"title\",\"annotationsUrl\":\"/d/m.x.files?f.id={{params.id|url}}&f.part=pins\",\"saveUrl\":\"/a/pin-save\"}}";
        var page = Page("{\"content\":[" + direct + "," + derived + "]}");

        var editorParts = new Rendered();
        var editor = await renderer.RenderAsync(page, Request("Editor"), En, editorParts);
        var readerParts = new Rendered();
        var reader = await renderer.RenderAsync(page, Request("Reader"), En, readerParts);

        var editorPreviews = editorParts.Parts.Where(p => p.Component == "file-preview").Select(p => p.Options).ToList();
        var readerPreviews = readerParts.Parts.Where(p => p.Component == "file-preview").Select(p => p.Options).ToList();
        Assert.Equal(2, editorPreviews.Count);
        Assert.Equal(2, readerPreviews.Count);
        Assert.All(editorPreviews, o => Assert.Equal("/a/pin-save", (string?)o["saveUrl"]));   // the editor may save a pin, so the preview offers it
        Assert.Equal("/a/pin-delete", (string?)editorPreviews[0]["deleteUrl"]);
        Assert.All(readerPreviews, o => Assert.Null(o["saveUrl"]));   // the handler's gate refuses the reader: read-only pins
        Assert.Null(readerPreviews[0]["deleteUrl"]);   // the action's permission refuses the reader
        Assert.All(readerPreviews, o => Assert.NotNull(o["annotationsUrl"]));   // a data address is not an action: the reader still sees the pins
        Assert.Contains("pin-save", System.Net.WebUtility.HtmlDecode(editor.Html));
        Assert.DoesNotContain("pin-save", System.Net.WebUtility.HtmlDecode(reader.Html));
        Assert.DoesNotContain("pin-delete", System.Net.WebUtility.HtmlDecode(reader.Html));
        Assert.Contains("file-pins", System.Net.WebUtility.HtmlDecode(reader.Html));
    }

    private sealed class Beside(IDefinitionStore under, params PublishedDefinition[] items) : IDefinitionStore
    {
        public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => items.FirstOrDefault(i => i.Kind == kind && i.Key == key) ?? await under.GetPublishedAsync(kind, key, appKey, ct);
    }

    [Fact]
    public async Task A_button_without_a_right_of_its_own_is_offered_to_who_may_use_the_form_or_action_it_opens()   // SCRUM-1469
    {
        var provider = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider;
        static PublishedDefinition Given(string kind, string key, string payload) => new(kind, key, "core", 1, payload, key);
        const string Step = "\"handler\":\"test.pin-save\",\"parameters\":{}";
        var store = new Beside(Files,
            Given("form", "order", "{\"permission\":\"m.x.edit\",\"actionKey\":\"order-note\",\"fields\":[]}"),
            Given("form", "order-close", "{\"actionKey\":\"order-shut\",\"fields\":[]}"),   // its action has the right
            Given("form", "order-say", "{\"actionKey\":\"order-shut\",\"submitActions\":[{\"key\":\"note\",\"actionKey\":\"order-note\"}],\"fields\":[]}"),   // one of its buttons is open
            Given("action", "order-shut", "{\"kind\":\"handler\",\"handler\":\"test.pin-save\"}"),
            Given("action", "order-note", "{\"kind\":\"handler\",\"handler\":\"action.steps\",\"parameters\":{\"steps\":[{" + Step + ",\"when\":\"values.shut == 'yes'\"}]}}"),   // the run may skip the step
            Given("action", "order-mark", "{\"kind\":\"handler\",\"handler\":\"action.steps\",\"parameters\":{\"steps\":[{" + Step + "}]}}"));
        var access = new DefinitionGrants(new() { ["m.x.edit"] = ["Editor"], ["m.x.read"] = ["Editor", "Reader"] });
        var gate = new EditorOnlyGate();
        var steps = new StepsAction(new ServiceCollection().AddSingleton<IActionHandler>(gate).BuildServiceProvider(), null!);
        var renderer = new PageRenderer(provider.GetRequiredService<IPemsComponentRenderer>(), provider.GetRequiredService<ComponentManifestCatalog>(), store, access: access,
            actionExecutor: new ActionExecutor(store, access, [gate, steps]));
        static string Button(string url, string own = "") => "{\"key\":\"b\",\"url\":\"" + url + "\"" + own + "}";
        var page = Page("{\"content\":[{\"id\":\"grid\",\"component\":\"data-grid\",\"inputs\":{\"id\":\"g\",\"url\":\"/d/m.x\",\"columns\":[{\"key\":\"_actions\",\"type\":\"actions\",\"actions\":["
            + string.Join(",", Button("/f/order/{id}"), Button("/f/order?id={id}&own=1", ",\"permission\":\"m.x.read\""), Button("/f/order-say"), Button("/a/order-mark?id={id}"), Button("/a/order-note"), Button("/p/orders"))
            + "]}]}},"
            + "{\"id\":\"links\",\"component\":\"content-blocks\",\"inputs\":{\"id\":\"l\",\"blocks\":[{\"type\":\"link\",\"href\":\"/f/order-close\",\"text\":{\"en\":\"Close\",\"fa\":\"x\"}}]}},"
            + "{\"id\":\"new\",\"component\":\"button\",\"inputs\":{\"label\":{\"en\":\"NewButton\",\"fa\":\"x\"},\"href\":\"/f/order\"}}]}");

        async Task<(string Html, List<string?> Buttons)> OfAsync(string role)
        {
            var parts = new Rendered();
            var html = (await renderer.RenderAsync(page, Request(role), En, parts)).Html;
            return (html, parts.Parts.Single(p => p.Component == "data-grid").Options["columns"]![0]!["actions"]!.AsArray().Select(a => (string?)a!["url"]).ToList());
        }

        var editor = await OfAsync("Editor");
        Assert.Equal(6, editor.Buttons.Count);
        Assert.Contains("NewButton", editor.Html);
        Assert.Contains("/f/order-close", editor.Html);
        var reader = await OfAsync("Reader");
        Assert.Equal(["/f/order?id={id}&own=1", "/f/order-say", "/a/order-note", "/p/orders"], reader.Buttons);
        Assert.DoesNotContain("NewButton", reader.Html);
        Assert.DoesNotContain("/f/order-close", reader.Html);
    }
}
