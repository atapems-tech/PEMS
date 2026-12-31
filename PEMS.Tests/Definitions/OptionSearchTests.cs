using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1384: a <c>searched</c> field holds no list: its choices come a page at a time from its own source, under the rights of the form and of the source, and a post may name only one of them.</summary>
public sealed class OptionSearchTests
{
    private const string Form = """{"id":"order","permission":"Orders.Create","fields":[{"name":"vendor","label":"V","kind":"select","optionsFrom":"vendors","searched":true},{"name":"site","label":"S","kind":"select","optionsFrom":"vendors"}]}""";

    private sealed class Store(string source) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<PublishedDefinition?>((kind, key) switch
            {
                ("form", "order") => new(kind, key, appKey, 1, Form, "h"),
                ("data-source", "vendors") => new(kind, key, appKey, 1, source, "h"),
                _ => null
            });
    }

    private sealed class Access(params string[] held) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(permission is null || held.Contains(permission));
    }

    /// <summary>Vendor 1 to 45; with <paramref name="database"/> it answers the search itself, as the record and entity options do.</summary>
    private sealed class Vendors(bool database) : IDataSourceProvider
    {
        public DataSourceRequest? Last;
        public string Key => "vendors";
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public bool Searches(IReadOnlyDictionary<string, string?> parameters) => database;
        public Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
        {
            Last = request;
            var all = Enumerable.Range(1, 45).Select(i => new FieldOption { Value = i.ToString(), Label = TranslatableText.Literal($"Vendor {i:00} Steel") }).ToList();
            return Task.FromResult<IReadOnlyList<FieldOption>>(request.Search is { } search ? all.Take(search.Rows).ToList() : all);
        }
    }

    private const string Source = """{"kind":"provider","provider":"vendors","permission":"Vendors.View"}""";

    private static async Task<IActionResult> AskAsync(Vendors vendors, string field, string? q, int page, params string[] held)
    {
        var (store, access) = (new Store(Source), new Access(held));
        var options = new FormOptionsHydrator(store, access, [vendors]);
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Buyer")], "test")) };
        return await new FormOptionsController(new DefinitionPipeline(store, access, [options]), options, new FakeCurrentUserService { UserName = "hamid" }) { ControllerContext = new ControllerContext { HttpContext = http } }
            .Index("order", field, q, page);
    }

    private static JsonObject Answer(IActionResult result) => (JsonObject)JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(Assert.IsType<JsonResult>(result).Value))!;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_choices_come_a_page_at_a_time(bool database)
    {
        var vendors = new Vendors(database);
        var last = Answer(await AskAsync(vendors, "vendor", null, 3, "Orders.Create", "Vendors.View"));
        Assert.Equal(["41", "42", "43", "44", "45"], last["items"]!.AsArray().Select(i => (string)i!["value"]!));
        Assert.False((bool)last["hasMore"]!);
        Assert.Equal(database, vendors.Last!.Search is not null);
        Assert.True((bool)Answer(await AskAsync(vendors, "vendor", null, 1, "Orders.Create", "Vendors.View"))["hasMore"]!);
    }

    [Fact]
    public async Task Every_typed_word_is_in_the_label()
        => Assert.Equal("17", (string?)Assert.Single(Answer(await AskAsync(new Vendors(false), "vendor", "steel 17", 1, "Orders.Create", "Vendors.View"))["items"]!.AsArray())!["value"]);

    [Fact]
    public async Task Only_who_may_open_the_form_and_read_the_source_gets_choices_and_only_of_a_searched_field()
    {
        var vendors = new Vendors(true);
        Assert.IsType<ForbidResult>(await AskAsync(vendors, "vendor", null, 1, "Vendors.View"));
        Assert.Empty(Answer(await AskAsync(vendors, "vendor", null, 1, "Orders.Create"))["items"]!.AsArray());
        Assert.IsType<NotFoundResult>(await AskAsync(vendors, "site", null, 1, "Orders.Create", "Vendors.View"));
        Assert.Null(vendors.Last);
    }

    [Fact]
    public async Task The_form_knows_the_chosen_value_only_and_a_value_the_source_does_not_give_is_no_choice()
    {
        var hydrator = new FormOptionsHydrator(new Store(Source), new Access("Vendors.View"), [new Vendors(false)]);
        var form = new ResolvedDefinition(new PublishedDefinition("form", "order", "core", 1, Form, "h"), JsonNode.Parse(Form)!);
        var request = new PipelineRequest("form", "order", "core", "en", ["Buyer"]);
        await hydrator.HydrateAsync(form, request);
        var options = (IReadOnlyDictionary<string, IReadOnlyList<FieldOption>>)form.Hydrated[FormOptionsHydrator.OptionsKey]!;
        Assert.Empty(options["vendor"]);
        Assert.Equal(45, options["site"].Count);
        var field = new FieldDescriptor { Name = "vendor", Label = TranslatableText.Literal("V"), Kind = FieldKind.Select, OptionsFrom = "vendors", Searched = true };
        async Task<IReadOnlyList<FieldOption>> Chosen(string value) => (await hydrator.ChosenAsync("order", [field], request, options, new Dictionary<string, string?> { ["vendor"] = value }, default))["vendor"];
        Assert.Equal("Vendor 44 Steel", Assert.Single(await Chosen("44")).Label.ToString());
        Assert.Empty(await Chosen("99"));
    }

    [Fact]
    public async Task A_searched_field_that_depends_on_another_asks_its_source_with_the_value_of_that_one()
    {
        var vendors = new Vendors(false);
        var hydrator = new FormOptionsHydrator(new Store(Source), new Access("Vendors.View"), [vendors]);
        var field = new FieldDescriptor { Name = "vendor", Label = TranslatableText.Literal("V"), Kind = FieldKind.Select, OptionsFrom = "vendors", Searched = true, DependsOn = "site", DependsArg = "of" };
        var request = new PipelineRequest("form", "order", "core", "en", ["Buyer"], null, new Dictionary<string, string> { ["of"] = "7" });
        await hydrator.SearchAsync("order", field, request, new OptionSearch("steel"), default);
        Assert.Equal("7", vendors.Last!.Query["of"]);
        await hydrator.ChosenAsync("order", [field], request, new Dictionary<string, IReadOnlyList<FieldOption>>(), new Dictionary<string, string?> { ["vendor"] = "4", ["site"] = "9" }, default);
        Assert.Equal("9", vendors.Last!.Query["of"]);   // a post is checked with the value it sends
    }

    [Fact]
    public void The_search_over_a_model_and_an_entity_is_part_of_the_query_with_the_words_as_parameters()
    {
        var type = ModelRecords.Parse("core", "item", """{ "fields": [ { "slug": "name", "type": "text" } ] }""");
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        new OptionSearch("pump 100%").Narrow(filter, type, "id", ["[a]", "[b]"]);
        Assert.Contains("(CAST([a] AS nvarchar(4000)) LIKE @p0 ESCAPE '\\' OR CAST([b] AS nvarchar(4000)) LIKE @p0 ESCAPE '\\') AND (", filter.Sql, StringComparison.Ordinal);
        Assert.Equal(2, parameters.Count);
        var chosen = new RecordFilter(type, []);
        new OptionSearch(null, 1, ["7", "x"]).Narrow(chosen, type, "id", []);
        Assert.EndsWith("IN (@p0)", chosen.Sql, StringComparison.Ordinal);   // a value that is no key is not asked

        using var db = new TestTables(new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer("Server=none;Database=none").Options);
        var sql = new OptionSearch("steel").Narrow(db.Set<Vendor>().Where(v => v.IsActive), "VendorId", "{Name} - {Country}").ToQueryString();
        Assert.Contains("[IsActive]", sql, StringComparison.Ordinal);
        Assert.Contains("[Country] LIKE @", sql, StringComparison.Ordinal);
        Assert.Contains("[Name] LIKE @", sql, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("mdb-create", "equipmentId", "vendorId", "poId")]
    [InlineData("work-request-create", "functionalLocationId")]
    [InlineData("letter-compose", "contractId", "relatedDocumentId", "relatedMRId")]
    [InlineData("irn-create", "purchaseOrderId", "vendorId")]
    [InlineData("transmittal-create", "documentIds")]
    public void A_shipped_choice_out_of_a_growing_table_is_searched_and_has_no_number(string form, params string[] fields)
    {
        var descriptors = ShippedDefinitions.Payload("form", form)["fields"]!.AsArray();
        foreach (var field in fields)
        {
            var descriptor = descriptors.Single(f => (string?)f!["name"] == field)!;
            Assert.True((bool)descriptor["searched"]!);
            var parameters = (JsonObject)ShippedDefinitions.Payload("data-source", (string)descriptor["optionsFrom"]!)["parameters"]!;
            Assert.Null(parameters["limit"] ?? parameters["maxRows"]);
            Assert.True(OptionSearch.InDatabase(parameters.ToDictionary(p => p.Key, p => p.Value?.ToString())));
        }
    }
}
