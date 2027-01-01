using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1536: the one page for a module and its models, drawn through the page engine over a synthetic model and flow, and the binding that fills their parts.</summary>
public sealed class DesignerStudioPagesTests
{
    private static readonly CultureInfo En = new("en");
    private static FileDefinitionStore Files => ShippedFiles.Store;
    private readonly IServiceProvider _ui = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider;
    private readonly ComponentManifestCatalog _catalog;
    private readonly PageDefinitionPart _pages;

    public DesignerStudioPagesTests()
    {
        var registry = _ui.GetRequiredService<IPemsComponentRegistry>();
        _catalog = _ui.GetRequiredService<ComponentManifestCatalog>();
        _pages = new PageDefinitionPart(registry, _catalog);
    }

    private sealed class Allow : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    private const string Model = """
        { "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } }, { "slug": "amount", "type": "decimal", "title": { "en": "Amount", "fa": "مبلغ" } } ],
          "list": { "orders": { "columns": [ "code" ] } } }
        """;

    private const string Life = """
        { "flow": { "slug": "order-life", "model": "order" },
          "statuses": [ { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true }, { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" }, "final": true } ],
          "transitions": [ { "slug": "finish", "title": { "en": "Finish", "fa": "پایان" }, "from": [ "draft" ], "to": "done" } ] }
        """;

    private async Task<string> DrawAsync(Dictionary<string, string> asked, params (string Kind, string Payload)[] definitions)
    {
        const string page = "definition-studio";
        var world = await DefinitionStudioTests.NewAsync(definitions);
        IGridDataProvider[] providers = [new DefinitionStateProvider(world.Scopes), new FlowDiagramProvider(world.Scopes), new DefinitionCardsProvider(world.Scopes), new DefinitionLinesProvider(world.Scopes), new DefinitionSectionsProvider(world.Scopes), new ProductLinesProvider(world.Scopes),
            new OperationGridProvider(new OperationReader(world.Scopes, OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly)))];
        var renderer = new PageRenderer(_ui.GetRequiredService<IPemsComponentRenderer>(), _catalog, Files, new DataSourceExecutor(Files, new Allow(), providers), access: new Allow());
        var published = (await Files.GetPublishedAsync("page", page))!;
        var drawn = await renderer.RenderAsync(new(published, JsonNode.Parse(published.PayloadJson)!), new PipelineRequest("page", page, "core", "en", ["SystemAdmin"], "tester", asked), En);
        Assert.Empty(drawn.Problems);
        var html = System.Net.WebUtility.HtmlDecode(drawn.Html);
        Assert.DoesNotContain("href=\"/p/definition-studio?module={{", html);   // every link knows its module and model
        return html;
    }

    private static Dictionary<string, string> Asked(string? part = null, params (string Name, string Value)[] more)
    {
        var asked = new Dictionary<string, string> { ["key"] = "shop.order", ["module"] = "shop" };
        if (part is not null) asked["part"] = part;
        foreach (var (name, value) in more) asked[name] = value;
        return asked;
    }

    [Fact]
    public async Task The_workflow_of_a_model_is_the_picture_with_the_panel_beside_it()
    {
        var html = await DrawAsync(Asked("workflow"), ("model", Model), ("flow", Life));
        Assert.Contains("/f/designer-workflow-status?ref=core%3Aflow%3Ashop.order&slug=draft", html);
        Assert.Contains("/f/designer-workflow-transition?ref=core%3Aflow%3Ashop.order&slug=finish", html);
        Assert.Contains("/f/designer-next-status?ref=core%3Aflow%3Ashop.order&after=draft", html);
        Assert.Contains("data-pems-side-panel=", html);
        Assert.Contains("Not published yet", html);
        Assert.DoesNotContain("id=\"studio-effects\"", html);
    }

    [Theory]
    [InlineData("fields", "studio-fields")]
    [InlineData("views", "studio-list-lines")]
    [InlineData("workflow", "studio-statuses")]
    [InlineData("rules", "studio-rules")]
    public async Task Every_list_that_has_an_order_is_moved_by_the_grip_and_by_buttons(string part, string list)
    {
        var several = Model.Replace("\"columns\": [ \"code\" ]", "\"columns\": [ \"code\", \"amount\" ]", StringComparison.Ordinal).Replace("{ \"fields\"",
            "{ \"rules\": { \"validation\": [ { \"when\": \"record.amount > 1\", \"message\": \"One\" }, { \"when\": \"record.amount > 2\", \"message\": \"Two\" } ] }, \"fields\"", StringComparison.Ordinal);
        var html = await DrawAsync(Asked(part), ("model", several), ("flow", Life));
        Assert.Matches($"id=\"{list}\"[^>]*data-pems-card-list=\"/a/[a-z-]+\"", html);
        var cards = html[html.IndexOf($"id=\"{list}\"", StringComparison.Ordinal)..];
        Assert.Contains("pems-cards__grip", cards[..cards.IndexOf("</section>", StringComparison.Ordinal)]);
        Assert.Contains("data-card-to=\"1\"", cards[..cards.IndexOf("</section>", StringComparison.Ordinal)]);
    }

    [Fact]
    public async Task What_a_step_does_stands_over_the_picture_once_it_is_asked_for()
    {
        var html = await DrawAsync(Asked("workflow", ("flow", "core:flow:shop.order"), ("step", "finish")), ("model", Model), ("flow", Life));
        Assert.Contains("id=\"studio-effects\"", html);
        Assert.Matches("aria-current=\"page\"[^>]*>\\s*<span[^>]*>\\s*<span>Finish \\(finish\\)</span>", html);
        Assert.Contains("/f/designer-workflow-effect?ref=core%3Aflow%3Ashop.order&item=finish", html);
        Assert.True(html.IndexOf("id=\"studio-effects\"", StringComparison.Ordinal) < html.IndexOf("id=\"studio-flow\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_fields_have_the_basic_ones_closed_with_a_lock_and_the_access_names_the_model_it_comes_from()
    {
        var fields = await DrawAsync(Asked(), ("model", Model));
        Assert.Matches("<details class=\"pems-cards__group\">\\s*<summary class=\"pems-cards__heading\">Basic fields</summary>", fields);
        Assert.Equal(Slug.SystemColumns.Count, Regex.Matches(fields, "bi bi-lock\"").Count);
        Assert.DoesNotContain("Access of another model", await DrawAsync(Asked("rules"), ("model", Model)));
        var borrowed = Model.Replace("{ \"fields\"", "{ \"access\": { \"of\": \"shop.customer\" }, \"fields\"", StringComparison.Ordinal);
        Assert.Contains("href=\"/p/definition-studio?module=shop&key=shop.customer&part=rules\"", await DrawAsync(Asked("rules"), ("model", borrowed)));
    }

    [Fact]
    public async Task A_model_without_a_flow_offers_to_make_one()
        => Assert.Contains("/f/designer-workflow-create?ref=core:model:shop.order", await DrawAsync(Asked("workflow"), ("model", Model)));

    [Theory]
    [InlineData(null, "/f/designer-model-field?ref=core%3Amodel%3Ashop.order&slug=amount", "id=\"studio-list-lines\"")]
    [InlineData("fields", "id=\"studio-fields\"", "id=\"studio-list-lines\"")]
    [InlineData("views", "/f/designer-line?row=core%3Amodel%3Ashop.order%40stored", "id=\"studio-fields\"")]
    [InlineData("views", "id=\"studio-list-page\"", "id=\"studio-fields\"")]
    [InlineData("rules", "id=\"studio-rules\"", "id=\"studio-fields\"")]
    [InlineData("rules", "Who may do what", "id=\"studio-fields\"")]
    [InlineData("texts", "The model is not in the menu", "id=\"studio-fields\"")]
    [InlineData("advanced", "Where the model is used", "id=\"studio-fields\"")]
    [InlineData("advanced", "it is as the product ships it", "id=\"studio-fields\"")]
    public async Task Every_tab_of_a_model_shows_its_part_alone(string? part, string shown, string other)
    {
        var html = await DrawAsync(Asked(part), ("model", Model));
        Assert.Contains(shown, html);
        Assert.DoesNotContain(other, html);
        Assert.Matches($"class=\"nav-link active\"[^>]*part={part ?? "fields"}\"", html);
        Assert.Single(Regex.Matches(html, "id=\"studio-bar\""));
        Assert.Single(Regex.Matches(html, "class=\"btn[^\"]*btn-pems-solid[^\"]*\" href=\"/f/designer-publish"));
    }

    [Fact]
    public async Task A_part_opens_inside_the_screen_with_the_way_back_and_its_tab_marked()
    {
        var tab = await DrawAsync(Asked("workflow"), ("model", Model));
        Assert.Contains("part=inside&at=%2Freminders", tab);
        var html = await DrawAsync(Asked("inside", ("at", "/reminders")), ("model", Model));
        Assert.Contains("id=\"studio-way\"", html);
        Assert.Contains("id=\"studio-more\"", html);
        Assert.DoesNotContain("id=\"studio-fields\"", html);
        Assert.Matches("class=\"nav-link active\"[^>]*part=workflow\"", html);
    }

    [Theory]
    [InlineData(null, "id=\"studio-settings\"")]
    [InlineData("menu", "id=\"studio-menu-items\"")]
    [InlineData("screens", "id=\"studio-screens\"")]
    [InlineData("access", "id=\"studio-rights\"")]
    [InlineData("advanced", "id=\"studio-sections-advanced\"")]
    public async Task Without_a_model_the_module_itself_is_shown(string? part, string shown)
    {
        var asked = Asked(part);
        asked.Remove("key");
        var html = await DrawAsync(asked, ("module", """{ "module": { "slug": "shop" } }"""), ("model", Model));
        Assert.Contains(shown, html);
        Assert.DoesNotContain("id=\"studio-fields\"", html);
        Assert.Matches("href=\"/p/definition-studio\\?module=shop&key=shop.order\"", html);
        Assert.Contains("/f/designer-module-model?module=shop", html);
    }

    [Fact]
    public async Task Without_a_module_every_module_is_offered()
    {
        var html = await DrawAsync([], ("module", """{ "module": { "slug": "shop" } }"""));
        Assert.Contains("What do you want to change?", html);
        Assert.Contains("href=\"/p/definition-studio?module=shop&key=\"", html);
        Assert.DoesNotContain("id=\"studio-bar\"", html);
        Assert.DoesNotContain("data-pems-side-panel=", html);
    }

    [Theory]
    [InlineData("definition-studio")]
    [InlineData("definition-editor")]
    [InlineData("definition-kinds")]
    [InlineData("definition-texts")]
    [InlineData("component-catalog")]
    public void Every_address_of_the_editor_leads_to_something_that_exists(string page)
    {
        var text = ShippedDefinitions.ContainerText("screen", "core." + page);
        foreach (var (letter, kind) in new[] { ("f", "form"), ("p", "page"), ("d", "data-source"), ("a", "action") })
            foreach (var key in Regex.Matches(text, $"\"/{letter}/([a-z0-9-]+)").Select(m => m.Groups[1].Value).Distinct())
                Assert.True(ShippedDefinitions.Exists(kind, key) || kind == "page" && key == page + PageDetails.Suffix
                    && ShippedDefinitions.Payload("page", page)[PageDetails.Property] is not null, $"/{letter}/{key}");
        foreach (var panel in Parts(JsonNode.Parse(text)!).Where(p => (string?)p["component"] == "side-panel"))
            foreach (var form in (JsonArray)panel["inputs"]!["forms"]!) Assert.True(ShippedDefinitions.Exists("form", (string)form!), (string)form!);
    }

    [Fact]
    public void The_panel_reads_again_only_what_the_page_has()
    {
        var parts = Parts(SharedPieces.Whole((JsonObject)JsonNode.Parse(ShippedDefinitions.ContainerText("screen", "core.definition-studio"))!["payload"]!, [])).ToList();
        var read = ((JsonArray)parts.Single(p => (string?)p["component"] == "side-panel")["inputs"]!["refresh"]!).Select(id => (string)id!).ToHashSet();
        var shown = parts.Select(p => (string?)p["inputs"]?["id"] ?? (string?)p["inputId"]).OfType<string>().ToHashSet();
        Assert.Empty(read.Except(shown));
        // and every list with something to change is read again
        Assert.Empty(parts.Where(p => (string?)p["component"] == "card-list" && p["bindings"]?["fill"] is not null).Select(p => (string)p["inputs"]!["id"]!)
            .Except(read).Except(["studio-fixed", "studio-access-fixed", "studio-basic-fields", "studio-list-page"]));
    }

    private static IEnumerable<JsonObject> Parts(JsonNode? node) => node switch
    {
        JsonObject o => (o.ContainsKey("component") || o.ContainsKey("grid") || o.ContainsKey("inputId") ? [o] : Enumerable.Empty<JsonObject>()).Concat(o.SelectMany(p => Parts(p.Value))),
        JsonArray a => a.SelectMany(Parts),
        _ => [],
    };

    [Theory]
    [InlineData("designer-publish")]
    [InlineData("designer-reset")]
    [InlineData("designer-remove")]
    [InlineData("designer-next-status")]
    [InlineData("designer-workflow-status")]
    [InlineData("designer-workflow-transition")]
    [InlineData("designer-workflow-effect")]
    [InlineData("designer-model-field")]
    [InlineData("designer-name")]
    [InlineData("designer-module-settings")]
    [InlineData("designer-module-right")]
    [InlineData("designer-line")]
    [InlineData("designer-field-type")]
    [InlineData("designer-field-type-values")]
    public void A_form_of_the_editor_gives_its_operation_what_it_asks(string form)
    {
        var payload = ShippedDefinitions.Payload("form", form);
        var fields = ((JsonArray)payload["fields"]!).Select(f => (string)f!["name"]!).ToHashSet();
        var action = ShippedDefinitions.Payload("action", (string)payload["actionKey"]!);
        var operations = OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly);
        foreach (var call in new[] { payload["load"], action["parameters"] }.OfType<JsonNode>())
        {
            var operation = operations.Get((string)call["service"]!, (string)call["action"]!);
            Assert.NotNull(operation);
            var given = (JsonObject)call["args"]!;
            var takes = operation!.Method.GetParameters().ToDictionary(p => p.Name!);
            Assert.All(given, a => Assert.Contains(a.Key, takes.Keys));
            // an input object takes the fields of the form by their names
            var input = takes.Values.SingleOrDefault(p => p.Name == "input");
            Assert.All(takes.Values.Where(p => p != input && !p.HasDefaultValue && p.ParameterType != typeof(CancellationToken)), p => Assert.Contains(p.Name, given.Select(a => a.Key)));
            Assert.All(input?.ParameterType.GetConstructors().Single().GetParameters() ?? [], p => Assert.Contains(char.ToLowerInvariant(p.Name![0]) + p.Name[1..], fields));
            Assert.All(given.Select(a => (string)a.Value!).Where(v => v.StartsWith("field:")), v => Assert.Contains(v[6..], fields));
        }
        Assert.All(Regex.Matches((string)action["redirect"]!, @"\{(\w+)\}").Select(m => m.Groups[1].Value), name => Assert.Contains(name, fields));
    }

    [Theory]
    [InlineData("{ \"source\": \"/d/a\", \"into\": \"items\" }", null)]
    [InlineData("{ \"source\": \"https://elsewhere.example/d/a\" }", "/bindings/fill/source")]
    [InlineData("{ \"source\": \"/d/a\", \"map\": {} }", "/bindings/fill/map")]
    [InlineData("\"/d/a\"", "/bindings/fill")]
    public void A_fill_binding_names_a_source_of_this_host(string fill, string? wrong)
    {
        var page = """{ "layout": "list-page", "regions": { "content": [ { "id": "c", "component": "card-list", "inputs": { "id": "c", "label": "L", "empty": "E" }, "bindings": { "fill": FILL } } ] } }""".Replace("FILL", fill);
        var found = _pages.Validate(page, new DefinitionLimits()).Select(e => e.Pointer).Where(p => p.Contains("/bindings/")).ToList();
        if (wrong is null) Assert.Empty(found); else Assert.Contains(found, p => p.EndsWith(wrong));
    }

    /// <summary>A module has no model key: the forms that serve both let it be empty, so a module can be named, published and reset too.</summary>
    [Theory]
    [InlineData("designer-name")]
    [InlineData("designer-publish")]
    [InlineData("designer-reset")]
    public void A_form_of_the_editor_serves_a_module_too(string form)
    {
        var key = ((JsonArray)ShippedDefinitions.Payload("form", form)["fields"]!).OfType<JsonObject>().Single(f => (string?)f["name"] == "key");
        Assert.False((bool?)key["required"] ?? false);
    }
}
