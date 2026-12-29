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

/// <summary>SCRUM-1419: the shipped pages of the graphical editor, drawn through the page engine over a synthetic model and flow, and the binding that fills their parts.</summary>
public sealed class DesignerStudioPagesTests : IDisposable
{
    private static readonly CultureInfo En = new("en");
    private readonly FileDefinitionStore _files;
    private readonly IServiceProvider _ui = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider;
    private readonly ComponentManifestCatalog _catalog;
    private readonly PageDefinitionPart _pages;

    public DesignerStudioPagesTests()
    {
        var registry = _ui.GetRequiredService<IPemsComponentRegistry>();
        _catalog = _ui.GetRequiredService<ComponentManifestCatalog>();
        _pages = new PageDefinitionPart(registry, _catalog);
        var kinds = ShippedKinds.Build(registry, _catalog);
        _files = new FileDefinitionStore(kinds, new DefinitionLimits(), new DefinitionFileOptions { Folder = Path.Combine(AppContext.BaseDirectory, "definitions-system"), Watch = false });
    }

    public void Dispose() => _files.Dispose();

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

    private async Task<string> DrawAsync(string page, Dictionary<string, string> asked, params (string Kind, string Payload)[] definitions)
    {
        var world = await DefinitionStudioTests.NewAsync(definitions);
        IGridDataProvider[] providers = [new DefinitionStateProvider(world.Scopes), new FlowDiagramProvider(world.Scopes), new DefinitionCardsProvider(world.Scopes), new DefinitionLinesProvider(world.Scopes),
            new OperationGridProvider(new OperationReader(world.Scopes, OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly)))];
        var renderer = new PageRenderer(_ui.GetRequiredService<IPemsComponentRenderer>(), _catalog, _files, new DataSourceExecutor(_files, new Allow(), providers), access: new Allow());
        var published = (await _files.GetPublishedAsync("page", page))!;
        var drawn = await renderer.RenderAsync(new(published, JsonNode.Parse(published.PayloadJson)!), new PipelineRequest("page", page, "core", "en", ["SystemAdmin"], "tester", asked), En);
        Assert.Empty(drawn.Problems);
        return System.Net.WebUtility.HtmlDecode(drawn.Html);
    }

    private static Dictionary<string, string> Asked(string? part = null)
    {
        var asked = new Dictionary<string, string> { ["key"] = "shop.order", ["module"] = "shop" };
        if (part is not null) asked["part"] = part;
        return asked;
    }

    [Fact]
    public async Task The_workflow_page_is_the_picture_with_a_panel_beside_it()
    {
        var html = await DrawAsync("designer-workflow", Asked(), ("model", Model), ("flow", Life));
        Assert.Contains("/f/designer-workflow-status?ref=core%3Aflow%3Ashop.order&slug=draft", html);
        Assert.Contains("/f/designer-workflow-transition?ref=core%3Aflow%3Ashop.order&slug=finish", html);
        Assert.Contains("/f/designer-next-status?ref=core%3Aflow%3Ashop.order&after=draft", html);
        Assert.Contains("data-pems-side-panel=", html);
        Assert.Contains("Not published yet", html);
        Assert.DoesNotContain("Everything the workflow is made of", html);                       // stands behind Advanced
        Assert.Contains("Everything the workflow is made of", await DrawAsync("designer-workflow", Asked("advanced"), ("model", Model), ("flow", Life)));
    }

    [Fact]
    public async Task The_model_page_has_the_basic_fields_closed_with_a_lock_and_the_model_its_access_comes_from()
    {
        var fields = await DrawAsync("designer-model", Asked(), ("model", Model));
        Assert.Matches("<details class=\"pems-cards__group\">\\s*<summary class=\"pems-cards__heading\">Basic fields</summary>", fields);
        Assert.Equal(Slug.SystemColumns.Count, Regex.Matches(fields, "bi bi-lock\"").Count);
        Assert.DoesNotContain("Access of another model", await DrawAsync("designer-model", Asked("access"), ("model", Model)));
        var borrowed = Model.Replace("{ \"fields\"", "{ \"access\": { \"of\": \"shop.customer\" }, \"fields\"", StringComparison.Ordinal);
        Assert.Matches("href=\"/p/designer-model\\?key=shop.customer&module=shop&part=access\"", await DrawAsync("designer-model", Asked("access"), ("model", borrowed)));
    }

    [Fact]
    public async Task A_model_without_a_flow_offers_to_make_one()
        => Assert.Contains("/f/designer-workflow-create?ref=core:model:shop.order", await DrawAsync("designer-workflow", Asked(), ("model", Model)));

    [Theory]
    [InlineData(null, "/f/designer-model-field?ref=core%3Amodel%3Ashop.order&slug=amount", "id=\"studio-list-lines\"")]
    [InlineData("fields", "id=\"studio-fields\"", "id=\"studio-list-lines\"")]
    [InlineData("list", "/f/designer-line?row=core%3Amodel%3Ashop.order%40stored", "id=\"studio-fields\"")]
    [InlineData("form", "it stands on a page of its own", "id=\"studio-fields\"")]
    [InlineData("rules", "id=\"studio-rules\"", "id=\"studio-fields\"")]
    [InlineData("access", "Who may do what", "id=\"studio-fields\"")]
    [InlineData("advanced", "Where the model is used", "id=\"studio-fields\"")]
    public async Task Every_tab_of_the_model_page_shows_its_part_alone(string? part, string shown, string other)
    {
        var html = await DrawAsync("designer-model", Asked(part), ("model", Model));
        Assert.Contains(shown, html);
        Assert.DoesNotContain(other, html);
        Assert.Matches($"class=\"nav-link active\"[^>]*part={part ?? "fields"}\"", html);
    }

    [Theory]
    [InlineData("designer-workflow")]
    [InlineData("designer-workflow-effects")]
    [InlineData("designer-model")]
    [InlineData("designer-module")]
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

    private static IEnumerable<JsonObject> Parts(JsonNode? node) => node switch
    {
        JsonObject o => (o.ContainsKey("component") ? [o] : Enumerable.Empty<JsonObject>()).Concat(o.SelectMany(p => Parts(p.Value))),
        JsonArray a => a.SelectMany(Parts),
        _ => [],
    };

    [Theory]
    [InlineData("designer-publish")]
    [InlineData("designer-remove")]
    [InlineData("designer-next-status")]
    [InlineData("designer-workflow-status")]
    [InlineData("designer-workflow-transition")]
    [InlineData("designer-workflow-status")]
    [InlineData("designer-workflow-effect")]
    [InlineData("designer-next-status")]
    [InlineData("designer-model-field")]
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
}
