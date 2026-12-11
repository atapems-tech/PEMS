using System.Text.Json.Nodes;
using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1259 (W2-B of SCRUM-1250): the designers of the redesign kinds edit the draft by slug: a name gives its slug, the slug is unique among its siblings only, a published item keeps its
/// slug (and a field its type), and the rows and form values the stored pages read. Real definition service over the in-memory database with the redesign kinds.
/// </summary>
public sealed class KindDesignerTests
{
    private const string User = "tester";
    private const string Model = "core:model:shop.order";

    internal static async Task<(KindDesigner Designer, DefinitionService Service, DefinitionWorkbench Workbench)> WorldAsync(params (string Kind, string Key, string Payload)[] definitions)
    {
        var world = new DefinitionTestWorld();
        var db = world.NewContext();
        var store = new DefinitionStore(db, new MemoryCache(new MemoryCacheOptions()));
        var kinds = new IDefinitionKind[] { new ModelDefinitionKind(), new ScreenDefinitionKind(), new ModuleDefinitionKind(), new WorkflowDefinitionKind() };
        var service = new DefinitionService(db, kinds, new DefinitionLimits(), store);
        foreach (var (kind, key, payload) in definitions)
            Assert.True((await service.CreateAsync(new CreateDefinition(kind, key, "core", """{"en":"Item","fa":"مورد"}""", null, payload, "first"), User)).Success);
        return (new KindDesigner(service), service, new DefinitionWorkbench(service, new DefinitionImpactService(db, [])));
    }

    private static async Task<JsonObject> DraftAsync(DefinitionService service, string key, string kind = "model")
    {
        var item = (await service.ListAsync(new DefinitionListQuery(kind, "core", key, null, [], 1, 20))).Items.Single(d => d.Key == key);
        return (JsonObject)JsonNode.Parse((await service.GetDraftAsync(item.Id)).Value!.PayloadJson)!;
    }

    private static JsonObject Field(JsonObject model, string slug) => ((JsonArray)model["fields"]!).OfType<JsonObject>().Single(f => (string?)f["slug"] == slug);

    private const string Order = """{ "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" }, "maxLength": 20 } ] }""";

    [Fact]
    public async Task A_new_field_takes_its_slug_from_the_English_name_and_the_values_of_its_type()
    {
        var (designer, service, _) = await WorldAsync(("model", "shop.order", Order));
        var done = await designer.SaveModelFieldAsync(Model, null, null, "Due Date", "سررسید", "date", "12", null, null, "true", null, null, null, "Shop.Clerk, Shop.Manager", null, null, null, User);
        Assert.True(done.Success, done.Error);
        var field = Field(await DraftAsync(service, "shop.order"), "due-date");
        Assert.Equal("date", (string?)field["type"]);
        Assert.Equal("سررسید", (string?)field["title"]!["fa"]);
        Assert.True((bool)field["required"]!);
        Assert.False(field.ContainsKey("maxLength"));                       // a size belongs to a text
        Assert.Equal(["Shop.Clerk", "Shop.Manager"], ((JsonArray)field["read"]!).Select(r => (string)r!));

        var lookup = await designer.SaveModelFieldAsync(Model, null, "customer", "Customer", "مشتری", "lookup", null, null, null, null, null, "shop.customer", null, null, null, null, null, User);
        Assert.True(lookup.Success, lookup.Error);
        Assert.Equal("shop.customer", (string?)Field(await DraftAsync(service, "shop.order"), "customer")["target"]);
        Assert.Empty(new ModelDefinitionKind().Validate((await DraftAsync(service, "shop.order")).ToJsonString(), new DefinitionLimits()));
    }

    [Theory]
    [InlineData("code", "already used", "code-2")]
    [InlineData("created-at", "reserved", "created-at-2")]
    public async Task A_taken_or_reserved_slug_is_refused_with_the_free_one(string slug, string reason, string free)
    {
        var (designer, service, _) = await WorldAsync(("model", "shop.order", Order));
        var result = await designer.SaveModelFieldAsync(Model, null, slug, "Name", "نام", "text", null, null, null, null, null, null, null, null, null, null, null, User);
        Assert.False(result.Success);
        Assert.Contains(reason, result.Error);
        Assert.Contains(free, result.Error);
        Assert.Single((JsonArray)(await DraftAsync(service, "shop.order"))["fields"]!);
    }

    [Fact]
    public async Task An_edit_keeps_the_slug_removes_what_the_form_left_empty_and_a_published_field_keeps_its_type()
    {
        var (designer, service, workbench) = await WorldAsync(("model", "shop.order", Order));
        Assert.True((await workbench.PublishAsync(Model, User)).Success);
        var edit = await designer.SaveModelFieldAsync(Model, "code", "other", "Order code", "کد سفارش", "text", "", null, null, null, "A-", null, "upper(code)", null, null, "Help", "راهنما", User);
        Assert.True(edit.Success, edit.Error);
        var field = Field(await DraftAsync(service, "shop.order"), "code");
        Assert.Equal("Order code", (string?)field["title"]!["en"]);
        Assert.False(field.ContainsKey("maxLength"));
        Assert.Equal("A-", (string?)field["default"]);
        Assert.Equal("upper(code)", (string?)field["formula"]);

        var retype = await designer.SaveModelFieldAsync(Model, "code", null, "Code", "کد", "number", null, null, null, null, null, null, null, null, null, null, null, User);
        Assert.False(retype.Success);
        Assert.Contains("keeps its type", retype.Error);
    }

    [Fact]
    public async Task Choices_are_unique_within_their_field_and_the_rows_say_what_is_published()
    {
        var (designer, service, workbench) = await WorldAsync(("model", "shop.order", Order));
        Assert.True((await designer.SaveModelFieldAsync(Model, null, null, "Kind", "نوع", "choice", null, null, null, null, null, null, null, null, null, null, null, User)).Success);
        Assert.True((await designer.SaveModelChoiceAsync(Model, "kind", null, null, "Express", "فوری", User)).Success);
        var twice = await designer.SaveModelChoiceAsync(Model, "kind", null, null, "Express", "فوری", User);
        Assert.False(twice.Success);
        Assert.Contains("express-2", twice.Error);
        Assert.True((await designer.SaveModelChoiceAsync(Model, "kind", null, "code", "Code", "کد", User)).Success);   // a choice may share a slug with a field

        var rows = await designer.SlugItemsAsync(Model, "fields");
        Assert.Equal(["code", "kind"], rows.Select(r => r.Slug));
        Assert.Equal("core:model:shop.order|/fields|1", rows[1].RowId);
        Assert.Equal(2, rows[1].Choices);
        Assert.All(rows, r => Assert.False(r.Published));
        Assert.True((await workbench.PublishAsync(Model, User)).Success);
        Assert.All(await designer.SlugItemsAsync(Model, "fields"), r => Assert.True(r.Published));
        Assert.Equal(["express", "code"], (await designer.SlugItemsAsync(Model, "choices", "kind")).Select(r => r.Slug));

        var values = Assert.Single(await designer.SlugItemAsync(Model, "choices", "express", "kind"));
        Assert.Equal(("shop", "order", "kind", "express", "Express", "code"), (values.Module, values.Model, values.Item, values.Self, values.TitleEn, values.Taken));
        var fresh = Assert.Single(await designer.SlugItemAsync(Model, "fields"));
        Assert.Equal(("", "", "code,kind"), (fresh.Self, fresh.Slug, fresh.Taken));
    }

    [Fact]
    public async Task A_row_is_retired_and_restored()
    {
        var (designer, service, _) = await WorldAsync(("model", "shop.order", Order));
        Assert.True((await designer.RetireRowAsync(Model + "|/fields|0", User)).Success);
        Assert.True((bool)Field(await DraftAsync(service, "shop.order"), "code")["retired"]!);
        Assert.True((await designer.RetireRowAsync(Model + "|/fields|0", User)).Success);
        Assert.False(Field(await DraftAsync(service, "shop.order"), "code").ContainsKey("retired"));
        Assert.False((await designer.RetireRowAsync(Model + "|/fields|9", User)).Success);
    }

    [Fact]
    public void The_model_kind_takes_a_formula_and_the_roles_of_a_field()
    {
        var kind = new ModelDefinitionKind();
        Assert.Empty(kind.Validate("""{ "fields": [ { "slug": "total", "type": "decimal", "title": { "en": "Total", "fa": "جمع" }, "formula": "price * quantity", "read": [ "Shop.Clerk" ], "write": [ "Shop.Manager" ] } ] }""", new DefinitionLimits()));
        Assert.Contains(kind.Validate("""{ "fields": [ { "slug": "total", "type": "decimal", "title": { "en": "Total", "fa": "جمع" }, "read": "Shop.Clerk" } ] }""", new DefinitionLimits()), e => e.Pointer == "/fields/0/read");
        Assert.Contains(kind.Validate("""{ "fields": [ { "slug": "total", "type": "decimal", "title": { "en": "Total", "fa": "جمع" }, "formula": "" } ] }""", new DefinitionLimits()), e => e.Pointer == "/fields/0/formula");
    }
}
