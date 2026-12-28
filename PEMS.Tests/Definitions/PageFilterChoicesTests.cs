using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1384: a list a page or a template shows is whole or searched, never cut: a searched filter of a page is asked under the rights of the page and of its source, the rows of a grid are read to the last one.</summary>
public sealed class PageFilterChoicesTests
{
    private const string Bar = """{"id":"filters","component":"page-filters","inputs":{"fields":[{"name":"site","label":"S"},{"name":"part","label":"P"}]},"bindings":{"filterOptions":[{"field":"site","source":"/d/sites","valueField":"value","searched":true},{"field":"part","source":"/d/parts","valueField":"id","labelField":"code"}]}}""";
    private const string Page = """{"layout":"list-page","permission":"Orders.View","template":"list-with-filters"}""";   // the bar comes with the template
    private const int Parts = 20_600;

    private sealed class Store : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult((kind, key) switch
            {
                ("page", "orders") => new PublishedDefinition(kind, key, appKey, 1, Page, "h"),
                ("component", "list-with-filters") => new(kind, key, appKey, 1, """{"regions":{"content":[""" + Bar + "]}}", "h"),
                ("data-source", "sites") => new(kind, key, appKey, 1, """{"kind":"provider","provider":"sites","permission":"Sites.View"}""", "h"),
                ("data-source", "parts") => new(kind, key, appKey, 1, """{"kind":"grid","provider":"parts","permission":"Parts.View"}""", "h"),
                ("model", "shop.order") => new(kind, key, appKey, 1, """{"permissions":{"create":"Orders.View"},"fields":[{"slug":"code","type":"text","maxLength":30,"title":{"fa":"کد","en":"Code"}}]}""", "h"),
                _ => null,
            });
    }

    private sealed class Access(params string[] held) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(permission is null || held.Contains(permission));
    }

    private sealed class Sites : IDataSourceProvider
    {
        public string Key => "sites";
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<FieldOption>>(Enumerable.Range(1, 45).Select(i => new FieldOption { Value = i.ToString(), Label = TranslatableText.Literal($"Site {i:00}") }).ToList());
    }

    private sealed class PartRows : IGridDataProvider
    {
        public string Key => "parts";
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
            => Task.FromResult(((IReadOnlyList<object>)Enumerable.Range(1, Parts).Skip((request.Grid.Page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize)
                .Select(i => (object)new Dictionary<string, object?> { ["id"] = i, ["code"] = $"P-{i}" }).ToList(), Parts));
    }

    private static async Task<(string? Problem, JsonArray Fields)> FillAsync(string? site, bool searches, params string[] held)
    {
        var bar = (JsonObject)JsonNode.Parse(Bar)!;
        var options = (JsonObject)bar["inputs"]!;
        options["fields"]![0]!["value"] = site;
        var (store, access) = (new Store(), new Access(held));
        var problem = await PageFilterChoices.ApplyAsync(new DataSourceExecutor(store, access, [new PartRows()]), new FormOptionsHydrator(store, access, [new Sites()]), (JsonArray)bar["bindings"]!["filterOptions"]!,
            options, new PipelineRequest("page", "orders", "core", "en", ["Buyer"]), searches, default);
        return (problem, (JsonArray)options["fields"]!);
    }

    [Fact]
    public async Task A_searched_filter_holds_the_value_on_the_page_only_and_a_grid_gives_every_row()
    {
        var (problem, fields) = await FillAsync("44", true, "Sites.View", "Parts.View");
        Assert.Null(problem);
        Assert.Equal("44", (string?)Assert.Single(fields[0]!["options"]!.AsArray())!["value"]);
        Assert.Equal("/p/orders/options/site", (string?)fields[0]!["searchUrl"]);
        Assert.Equal(Parts, fields[1]!["options"]!.AsArray().Count);
        Assert.Null(fields[1]!["searchUrl"]);

        Assert.Empty((await FillAsync("", true, "Sites.View", "Parts.View")).Fields[0]!["options"]!.AsArray());
        var whole = (await FillAsync("44", false, "Sites.View", "Parts.View")).Fields[0]!;   // a part the page itself does not hold has no address to search
        Assert.Equal(45, whole["options"]!.AsArray().Count);
        Assert.Null(whole["searchUrl"]);
        Assert.NotNull((await FillAsync("44", true, "Parts.View")).Problem);
    }

    private static async Task<IActionResult> AskAsync(string field, string? q, params string[] held)
    {
        var (store, access) = (new Store(), new Access(held));
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Buyer")], "test")) };
        var ui = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider;
        var renderer = new PageRenderer(ui.GetRequiredService<PEMS.UI.Rendering.IPemsComponentRenderer>(), ui.GetRequiredService<PEMS.UI.Manifest.ComponentManifestCatalog>(), store);
        return await new PageOptionsController(new DefinitionPipeline(store, access, []), renderer, new FormOptionsHydrator(store, access, [new Sites()]), new FakeCurrentUserService { UserName = "hamid" })
            { ControllerContext = new ControllerContext { HttpContext = http } }.Index("orders", field, q);
    }

    [Fact]
    public async Task Only_who_may_open_the_page_and_read_the_source_searches_and_only_a_searched_filter()
    {
        var found = (JsonObject)JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(Assert.IsType<JsonResult>(await AskAsync("site", "17", "Orders.View", "Sites.View")).Value))!;
        Assert.Equal("Site 17", (string?)Assert.Single(found["items"]!.AsArray())!["text"]);
        Assert.IsType<ForbidResult>(await AskAsync("site", null, "Sites.View"));
        Assert.IsType<ForbidResult>(await AskAsync("site", null, "Orders.View"));
        Assert.IsType<NotFoundResult>(await AskAsync("part", null, "Orders.View", "Sites.View", "Parts.View"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_reference_sheet_of_a_template_holds_every_row_or_the_headers_only_without_the_right(bool open)
    {
        string[] held = open ? ["Orders.View", "Parts.View"] : ["Orders.View"];
        using var services = new ServiceCollection().AddSingleton<IDefinitionStore>(new Store()).AddSingleton<IDefinitionAccess>(new Access(held)).AddScoped<RecordTypeRegistry>()
            .AddScoped<IGridDataProvider, PartRows>().AddScoped<DataSourceExecutor>().BuildServiceProvider();
        var profile = """{"recordType":"shop.order","columns":{"code":["Code"]},"template":{"references":[{"name":"Ref-Parts","source":"parts","columns":[{"field":"code","header":"Part"}]}]}}""";
        var outcome = await new StagedImportTemplateAction(services.GetRequiredService<IServiceScopeFactory>())
            .ExecuteAsync(new ActionInvocation(new Dictionary<string, string?>(), "en", ["Buyer"], "hamid", (JsonObject)JsonNode.Parse(profile)!), default);
        Assert.True(outcome.Ok);
        using var book = new XLWorkbook(new MemoryStream(outcome.File!.Bytes));
        var sheet = book.Worksheet("Ref-Parts");
        Assert.Equal("Part", sheet.Cell(1, 1).GetString());
        Assert.Equal(open ? $"P-{Parts}" : "", sheet.Cell(Parts + 1, 1).GetString());
    }

    [Theory]
    [InlineData("purchase-orders-grid")]
    [InlineData("inventory-ledger")]
    [InlineData("inspection-fleet")]
    [InlineData("eng-doc-comments")]
    [InlineData("permit-rows")]
    public void A_shipped_list_goes_on_to_its_last_row(string source) => Assert.Null(ShippedDefinitions.Payload("data-source", source)["parameters"]!["limit"]);

    [Fact]
    public void The_document_filter_of_the_revisions_is_searched_in_the_database_and_has_no_number()
    {
        Assert.Equal("document-revisions-documents-filter", PageFilterChoices.SearchedSource(ShippedDefinitions.Payload("page", "document-revisions"), "documentId"));
        var parameters = (JsonObject)ShippedDefinitions.Payload("data-source", "document-revisions-documents-filter")["parameters"]!;
        Assert.Null(parameters["maxRows"]);
        Assert.True(OptionSearch.InDatabase(parameters.ToDictionary(p => p.Key, p => p.Value?.ToString())));
    }
}
