using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: what a live module names of a switched-off one gives no rows and is not drawn, and is no fault; a name that is nowhere stays one. The module "away" is off.</summary>
public sealed class SwitchedOffTests
{
    private sealed class Store(params (string Kind, string Key, string Payload)[] items) : IDefinitionStore
    {
        public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => items.Where(i => i.Kind == kind && i.Key == key).Select(i => new PublishedDefinition(kind, key, "core", 1, i.Payload, "h")).FirstOrDefault()
                ?? (kind == "layout" ? await ShippedFiles.Store.GetPublishedAsync(kind, key, appKey, ct) : null);
    }

    private sealed class Everyone : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    private sealed class Rows : IGridDataProvider
    {
        public string Key => "rows";
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
            => Task.FromResult<(IReadOnlyList<object>, int)>((new object[] { new Dictionary<string, object?> { ["id"] = 1 } }, 1));
    }

    private static string Pipeline(string source, string stage)
        => $$"""{ "kind": "grid", "provider": "rows-pipeline", "parameters": { "source": "{{source}}", "stages": [ {{stage}} ] } }""";

    private static string Join(string source) => $$"""{ "join": { "source": "{{source}}", "match": { "id": "id" }, "columns": { "more": "id" }, "default": 0 } }""";

    private static readonly IDefinitionStore Definitions = new ModuleSwitchDefinitionStore(new Store(
        ("data-source", "rows", """{ "kind": "grid", "provider": "rows" }"""),
        ("data-source", "away-rows", """{ "kind": "grid", "provider": "rows" }"""),
        ("data-source", "of-model", """{ "kind": "grid", "provider": "rows", "parameters": { "model": "away.thing" } }"""),
        ("data-source", "joined", Pipeline("rows", Join("away-rows"))),
        ("data-source", "united", Pipeline("rows", """{ "union": { "source": "of-model" } }""")),
        ("data-source", "over", Pipeline("away-rows", """{ "sort": [ "id" ] }""")),
        ("data-source", "misspelt", Pipeline("rows", Join("rosw")))), new ModuleSwitch("away"));

    private static ServiceProvider Services()
        => new ServiceCollection().AddSingleton(Definitions).AddSingleton<IDefinitionAccess>(new Everyone()).AddSingleton<RecordModelRegistry>()
            .AddSingleton<IGridDataProvider>(new Rows()).AddSingleton<IGridDataProvider>(sp => new RowsPipelineProvider(sp.GetRequiredService<IServiceScopeFactory>()))
            .AddScoped<ParameterSettings>().AddScoped<DataSourceExecutor>().BuildServiceProvider();

    [Fact]
    public async Task A_stage_that_reads_a_switched_off_module_has_no_rows_and_a_misspelt_source_is_refused()
    {
        await using var services = Services();
        var data = services.GetRequiredService<DataSourceExecutor>();
        async Task<List<Dictionary<string, object?>>> Read(string key)
        {
            var result = await data.QueryAsync(key, [], "en", ["R"], "sara");
            Assert.Equal((key, DataStatus.Ok), (key, result.Status));
            Assert.Equal(DataStatus.Ok, await data.AccessAsync(key, "en", ["R"], "sara"));
            return result.Items!.Cast<Dictionary<string, object?>>().ToList();
        }

        Assert.Equal("0", Convert.ToString(Assert.Single(await Read("joined"))["more"], CultureInfo.InvariantCulture));   // the default of the join
        Assert.Single(await Read("united"));
        Assert.Empty(await Read("over"));
        Assert.NotEqual(DataStatus.Ok, await data.AccessAsync("misspelt", "en", ["R"], "sara"));
        Assert.IsType<NotFoundResult>(await new DataHostController(data, null!, store: Definitions).Rows("away-rows", CancellationToken.None));   // its own address stays closed
    }

    [Fact]
    public async Task A_record_read_that_names_a_switched_off_model_goes_on_without_its_rows()
    {
        await using var services = Services();
        var type = ModelRecords.Parse("live", "item", """
            { "fields": [ { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } },
                { "slug": "thing", "type": "lookup", "target": "away.thing", "title": { "fa": "چیز", "en": "Thing" } } ] }
            """);
        async Task<string> Where(string where)
        {
            var filter = new RecordFilter(type, []);
            filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, JsonNode.Parse(where)!.AsObject(), _ => null, CancellationToken.None), "sara");
            return filter.Sql;
        }

        Assert.Equal(" WHERE 1 = 0", await Where("""{ "thing.name": "A" }"""));
        Assert.Equal(" WHERE 1 = 0", await Where("""{ "thing": { "inRows": { "model": "away.thing" } } }"""));
        Assert.DoesNotContain("1 = 0", await Where("""{ "$or": [ { "title": "A" }, { "thing.name": "A" } ] }"""));

        var row = new Dictionary<string, object?> { ["id"] = 1, ["thing"] = 7 };
        await RecordLookups.ApplyAsync(services, null!, type, [row], """[ { "name": "thingName", "field": "thing", "label": "name", "columns": { "thingCode": "code" } } ]""",
            ["R"], "sara", "en", CancellationToken.None);
        Assert.Null(row["thingName"]);
        Assert.Null(row["thingCode"]);
    }

    private const string Heading = """{ "id": "head", "component": "content-blocks", "inputs": { "id": "h", "blocks": [ { "type": "heading", "level": 2, "text": { "en": "AwayHeading", "fa": "x" } } ] } }""";

    private static string Grid(string id, string source, string rest = "")
        => $$"""{ "id": "{{id}}", {{rest}} "component": "data-grid", "inputs": { "id": "{{id}}", "url": "/d/{{source}}", "columns": [ { "key": "id", "header": { "en": "No", "fa": "x" } }, { "key": "_actions", "type": "actions", "actions": [ { "key": "{{id}}-away", "url": "/f/away-form/{id}" }, { "key": "{{id}}-stay", "url": "/p/here?id={id}" } ] } ] } }""";

    private static string Tab(string key) => "\"tab\": { \"key\": \"" + key + "\", \"label\": { \"en\": \"Tab-" + key + "\", \"fa\": \"x\" } },";

    [Fact]
    public async Task A_part_a_tab_and_a_button_of_a_switched_off_module_are_not_drawn_and_are_no_problem()
    {
        await using var services = Services();
        var ui = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider;
        var renderer = new PageRenderer(ui.GetRequiredService<IPemsComponentRenderer>(), ui.GetRequiredService<ComponentManifestCatalog>(), Definitions,
            services.GetRequiredService<DataSourceExecutor>(), access: new Everyone());
        async Task<string> Draw(params string[] parts)
        {
            var page = new PublishedDefinition("page", "demo", "core", 1, "", "h", """{ "fa": "x", "en": "Demo" }""");
            var payload = JsonNode.Parse("{ \"layout\": \"list-page\", \"regions\": { \"content\": [" + string.Join(",", parts) + "] } }")!;
            var drawn = await renderer.RenderAsync(new ResolvedDefinition(page, payload), new PipelineRequest("page", "demo", "core", "en", ["R"], "sara"), new CultureInfo("en"));
            Assert.Empty(drawn.Problems);
            return drawn.Html;
        }

        var plain = await Draw(Grid("live-list", "rows"), Heading, Grid("away-list", "of-model"));
        Assert.Contains("live-list-stay", plain);
        Assert.DoesNotContain("live-list-away", plain);
        Assert.DoesNotContain("away-list", plain);
        Assert.DoesNotContain("AwayHeading", plain);   // it stood over the list alone

        var tabs = await Draw(Grid("one", "rows", Tab("first")), Grid("two", "rows", Tab("second")), Grid("three", "away-rows", Tab("third")));
        Assert.Contains("Tab-second", tabs);
        Assert.DoesNotContain("Tab-third", tabs);
    }

    [Fact]
    public async Task A_field_whose_choices_are_of_a_switched_off_module_is_hidden_and_a_required_one_says_why_it_has_none()
    {
        var form = new ResolvedDefinition(new PublishedDefinition("form", "order", "core", 1, "", "h"), JsonNode.Parse("""
            { "id": "order", "fields": [ { "name": "extra", "kind": "select", "optionsFrom": "away-rows" }, { "name": "must", "kind": "select", "required": true, "optionsFrom": "of-model" } ] }
            """)!);
        await new FormOptionsHydrator(Definitions, new Everyone(), []).HydrateAsync(form, new PipelineRequest("form", "order", "core", "en", ["R"]));

        var fields = form.Payload["fields"]!.AsArray();
        Assert.True((bool)fields[0]!["hidden"]!);
        Assert.Null(fields[1]!["hidden"]);
        Assert.Contains("switched off", (string)fields[1]!["helpText"]!["en"]!);
        Assert.Contains("خاموش", (string)fields[1]!["helpText"]!["fa"]!);
        Assert.Empty((List<string>)form.Hydrated[FormOptionsHydrator.ProblemsKey]!);
    }
}
