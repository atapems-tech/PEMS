using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1467, SCRUM-1465: what a definition shows and the program would lose is said when it is published (the same cases as
/// tools/unify/test_lost_parts.py).</summary>
public sealed class LostPartsTests
{
    private static JsonObject Module(string field, string action = "save", string form = "") => (JsonObject)JsonNode.Parse($$"""
        { "module": { "slug": "shop" },
          "forms": { "order-edit": { "version": 1, "title": { "en": "Order", "fa": "سفارش" }, "payload":
            { "id": "order-edit", "actionKey": "{{action}}", "fields": [ { "name": "name", "kind": "text" }, {{field}} ]{{form}} } } },
          "actions": {
            "save": { "version": 1, "title": { "en": "Save", "fa": "ذخیره" }, "payload": { "kind": "handler", "handler": "action.steps",
              "parameters": { "steps": [ { "handler": "record.save", "parameters": { "model": "shop.order", "fields": [ "name" ] } } ] } } },
            "run": { "version": 1, "title": { "en": "Run", "fa": "اجرا" }, "payload": { "kind": "handler", "handler": "action.run",
              "parameters": { "action": "save" } } },
            "own": { "version": 1, "title": { "en": "Own", "fa": "خود" }, "payload": { "kind": "handler", "handler": "shop.save", "parameters": {} } } } }
        """)!;

    private static async Task<IReadOnlyList<DefinitionFieldError>> FindAsync(JsonObject payload, JsonObject? published = null, JsonObject? elsewhere = null)
        => await LostParts.FindAsync("module", "shop", payload, published,
            (kind, key) => Task.FromResult(kind == "layout" ? TestSupport.ShippedDefinitions.Find(kind, key)?.PayloadJson
                : elsewhere?[kind + "s"]?[key]?["payload"]?.ToJsonString()));

    [Theory]
    [InlineData("save")]
    [InlineData("run")]
    public async Task A_field_no_step_reads_is_named_in_both_languages(string action)
    {
        var error = Assert.Single(await FindAsync(Module("""{ "name": "note", "kind": "text" }""", action)));
        Assert.Equal(("unread-field", "/forms/order-edit/payload/fields/1"), (error.Code, error.Pointer));
        Assert.Contains("'note'", error.Message, StringComparison.Ordinal);
        Assert.Contains("«note»", error.MessageFa, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "name": "note", "kind": "text", "readOnly": true }""", "save")]
    [InlineData("""{ "name": "note", "kind": "text", "hidden": true }""", "save")]
    [InlineData("""{ "name": "sure", "kind": "checkbox", "required": true }""", "save")]
    [InlineData("""{ "name": "note", "kind": "text" }, { "name": "more", "kind": "text", "readOnly": true, "visibleWhen": "values.note == 1" }""", "save")]
    [InlineData("""{ "name": "note", "kind": "text" }""", "own")]
    [InlineData("""{ "name": "note", "kind": "text" }""", "elsewhere")]
    public async Task A_field_that_is_shown_or_steers_or_that_an_unknown_step_may_read_is_not(string field, string action)
        => Assert.Empty(await FindAsync(Module(field, action)));

    [Fact]
    public async Task What_the_published_version_loses_too_is_not_named()
    {
        var published = Module("""{ "name": "note", "kind": "text" }""");
        Assert.Empty(await FindAsync(published, published));
        var error = Assert.Single(await FindAsync(Module("""{ "name": "note", "kind": "text" }, { "name": "more", "kind": "text" }"""), published));
        Assert.Contains("'more'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_a_form_loses_where_it_is_served_today_is_not_refused_when_it_moves()
    {
        var today = Module("""{ "name": "note", "kind": "text" }""");
        Assert.Empty(await FindAsync(today, elsewhere: today));
        var error = Assert.Single(await FindAsync(Module("""{ "name": "note", "kind": "text" }, { "name": "more", "kind": "text" }"""), elsewhere: today));
        Assert.Contains("'more'", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("kpis", 0)]
    [InlineData("content", 1)]
    public async Task A_part_in_a_region_the_layout_does_not_have_is_named(string region, int expected)
    {
        var payload = (JsonObject)JsonNode.Parse($$"""
            { "module": { "slug": "shop" }, "pages": { "shop-home": { "version": 1, "title": { "en": "Shop", "fa": "فروشگاه" }, "payload":
              { "layout": "dashboard-page", "regions": { "{{region}}": [ { "id": "a", "component": "data-grid", "inputs": { "url": "/d/a" } } ] } } } } }
            """)!;
        var found = await FindAsync(payload);
        Assert.Equal(expected, found.Count);
        Assert.All(found, e => Assert.Equal(("unknown-region", "/pages/shop-home/payload/regions/content"), (e.Code, e.Pointer)));

        // the page of a screen too, at its place in the module
        var page = payload["pages"]!["shop-home"]!["payload"]!.DeepClone();
        var screen = new JsonObject { ["module"] = new JsonObject { ["slug"] = "shop" }, ["screens"] = new JsonObject { ["shop.home"] = new JsonObject {
            ["title"] = new JsonObject { ["en"] = "Shop", ["fa"] = "فروشگاه" }, ["payload"] = new JsonObject { ["screen"] = new JsonObject { ["page"] = page } } } } };
        found = await FindAsync(screen);
        Assert.Equal(expected, found.Count);
        Assert.All(found, e => Assert.Equal(("unknown-region", "/screens/shop.home/payload/screen/page/regions/content"), (e.Code, e.Pointer)));
    }
}
