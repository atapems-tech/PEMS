using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1259 (W2-B of SCRUM-1250, design §3.1a): a screen names the fields of its model by slug (lookups followed with dots) and owns only the arrangement; a property that belongs to the model,
/// a name that is not a slug path and a field the model does not have are refused.
/// </summary>
public sealed class ScreenFieldsTests
{
    private const string User = "tester";

    private const string Order = """
        { "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" }, "maxLength": 20 },
                      { "slug": "customer", "type": "lookup", "title": { "en": "Customer", "fa": "مشتری" }, "target": "shop.customer" },
                      { "slug": "old-note", "type": "text", "title": { "en": "Old note", "fa": "یادداشت کهنه" }, "retired": true } ] }
        """;

    private const string Customer = """{ "fields": [ { "slug": "name", "type": "text", "title": { "en": "Name", "fa": "نام" }, "maxLength": 100 } ] }""";

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ScreenDefinitionKind().Validate(payload, new DefinitionLimits());

    [Fact]
    public void A_screen_that_only_arranges_fields_by_slug_is_valid()
    {
        Assert.Empty(Check("""
            { "purpose": "detail", "fields": [ "code", { "field": "customer.name", "width": 200 } ], "sort": "-created-at", "columns": 2, "filters": [ "code" ],
              "sections": [ { "slug": "main", "title": { "en": "Main", "fa": "اصلی" }, "fields": [ "code" ] } ],
              "tabs": [ { "slug": "more", "title": { "en": "More", "fa": "بیشتر" }, "sections": [ { "slug": "who", "fields": [ "customer" ] } ] } ] }
            """));
        Assert.Empty(Check("""{ "purpose": "dashboard", "page": { "layout": "dashboard", "regions": { "main": [ { "label": "inside a whole page is not read" } ] } } }"""));
    }

    [Theory]
    [InlineData("""{ "fields": [ { "field": "code", "label": { "en": "Code", "fa": "کد" } } ] }""", "/fields/0/label")]
    [InlineData("""{ "fields": [ { "field": "code", "required": true } ] }""", "/fields/0/required")]
    [InlineData("""{ "fields": [ { "field": "code", "title": "Code" } ] }""", "/fields/0/title")]
    [InlineData("""{ "sections": [ { "slug": "main", "fields": [ { "field": "code", "type": "number" } ] } ] }""", "/sections/0/fields/0/type")]
    [InlineData("""{ "rules": [ ], "fields": [ "code" ] }""", "/rules")]
    [InlineData("""{ "fields": [ "Code" ] }""", "/fields/0")]
    [InlineData("""{ "fields": [ "customer..name" ] }""", "/fields/0")]
    [InlineData("""{ "fields": [ 5 ] }""", "/fields/0")]
    [InlineData("""{ "fields": "code" }""", "/fields")]
    [InlineData("""{ "sort": "Created At" }""", "/sort")]
    [InlineData("""{ "columns": 7 }""", "/columns")]
    [InlineData("""{ "tabs": [ { "slug": "t", "sections": [ { "slug": "s", "fields": [ { "field": "code", "rule": "x > 1" } ] } ] } ] }""", "/tabs/0/sections/0/fields/0/rule")]
    public void A_screen_property_of_the_model_or_a_name_that_is_not_a_slug_path_is_refused(string payload, string pointer)
        => Assert.Contains(Check(payload), e => e.Pointer == pointer);

    [Fact]
    public async Task The_fields_of_a_screen_are_checked_against_its_model_following_lookups()
    {
        var (_, service, workbench, check) = await DefinitionDesignerTests.CheckedWorldAsync(("model", "shop.order", Order), ("model", "shop.customer", Customer));

        Assert.Empty(await check.CheckAsync("core", "shop.order.list", """{ "fields": [ "code", "customer.name", "id" ], "sort": "-created-at" }"""));

        var found = await check.CheckAsync("core", "shop.order.list", """
            { "fields": [ "total", "customer.phone", "code.name", "old-note" ], "sections": [ { "slug": "s", "fields": [ { "field": "customer.name" } ] } ] }
            """);
        Assert.Equal(["/fields/0", "/fields/1", "/fields/2", "/fields/3"], found.Select(e => e.Pointer));
        Assert.Equal(["unknown-field", "unknown-field", "not-a-lookup", "retired-field"], found.Select(e => e.Code));
        Assert.Equal("unknown-model", Assert.Single(await check.CheckAsync("core", "shop.invoice.list", """{ "fields": [ "code" ] }""")).Code);

        // the workbench refuses to publish a screen that names a field its model does not have
        Assert.True((await service.CreateAsync(new CreateDefinition("screen", "shop.order.list", "core", """{"en":"List","fa":"فهرست"}""", null,
            """{ "screen": { "purpose": "list", "fields": [ "code", "total" ] } }""", "first"), User)).Success);
        var published = await workbench.PublishAsync("core:screen:shop.order.list", User);
        Assert.False(published.Success);
        Assert.Contains("'total' is not a field of the model shop.order", published.Error);
        Assert.False((await workbench.ValidateAsync("core:screen:shop.order.list", User)).Success);

        // SCRUM-1262: the definition service itself refuses it (the REST API, the migrator and the change sets publish through it)
        var id = (await service.ListAsync(new DefinitionListQuery("screen", "core", "shop.order.list", null, [], 1, 20))).Items.Single(d => d.Key == "shop.order.list").Id;
        var draft = await service.GetDraftAsync(id);
        var direct = await service.PublishAsync(id, draft.Value!.Info.Revision, User);
        Assert.False(direct.Success);
        Assert.Contains(direct.Errors!, e => e.Code == "unknown-field");
        Assert.False((await service.ValidateAsync(id, draft.Value.Info.Revision, User)).Success);
    }

    [Fact]
    public async Task A_module_screen_holds_a_whole_page_or_form_and_arranges_no_fields()
    {
        // SCRUM-1262 (decision): a module screen m.s has no model, so it names no field (not even model.field); its slug is not one of a model of the module
        var (_, _, _, check) = await DefinitionDesignerTests.CheckedWorldAsync(("model", "shop.order", Order));

        Assert.Empty(await check.CheckAsync("core", "shop.home", """{ "purpose": "dashboard", "page": { "layout": "dashboard", "regions": { "main": [ ] } } }"""));
        Assert.Empty(await check.CheckAsync("core", "shop.request", """{ "purpose": "form", "form": { "fields": [ ] } }"""));

        var arranged = await check.CheckAsync("core", "shop.home", """{ "purpose": "dashboard", "fields": [ "order.code" ], "sort": "order.code" }""");
        Assert.Equal(["module-screen-arrangement", "module-screen-arrangement", "module-screen-empty"], arranged.Select(e => e.Code));
        Assert.Equal(["/fields", "/sort", ""], arranged.Select(e => e.Pointer));

        Assert.Equal("slug-taken", Assert.Single(await check.CheckAsync("core", "shop.order", """{ "purpose": "dashboard", "page": { "layout": "dashboard" } }""")).Code);
        Assert.Empty(ScreenFields.ModuleScreen(new JsonObject { ["form"] = new JsonObject() }));
    }
}
