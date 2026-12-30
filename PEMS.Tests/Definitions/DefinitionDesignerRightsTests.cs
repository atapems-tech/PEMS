using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-81: the module page lists every right of a module and gives it to roles in the draft of the module; what no role has is closed.</summary>
public sealed class DefinitionDesignerRightsTests
{
    private const string User = "tester";
    private const string Model = """{ "access": { "rights": ["create"] }, "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } } ] }""";
    private const string Flow = """{ "statuses": [], "transitions": [ { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" } } ] }""";
    private static readonly string[] Everything = ["help-desk.ticket.read", "help-desk.ticket.write", "help-desk.ticket.delete", "help-desk.ticket.create", "help-desk.ticket.approve", "help-desk.board.read"];

    private static async Task<(DefinitionDesigner Designer, DefinitionService Service)> WorldAsync(string module)
    {
        var (designer, service, _) = await DefinitionDesignerTests.WorldAsync(("module", "help-desk", module), ("model", "help-desk.ticket", Model), ("flow", "help-desk.ticket", Flow),
            ("screen", "help-desk.board", """{ "screen": { "purpose": "page" } }"""), ("model", "shop.order", Model));
        return (designer, service);
    }

    private static async Task<JsonObject> DraftAsync(DefinitionService service)
    {
        var item = (await service.ListAsync(new DefinitionListQuery("module", "core", "help-desk", null, [], 1, 20))).Items.Single(d => d.Key == "help-desk");
        return (JsonObject)JsonNode.Parse((await service.GetDraftAsync(item.Id)).Value!.PayloadJson)!;
    }

    [Fact]
    public async Task A_new_module_gives_nothing_to_anybody()
    {
        var (designer, _) = await WorldAsync("""{ "module": { "enabled": true } }""");
        var rows = await designer.ModuleRightsAsync("help-desk", culture: "en");
        Assert.Equal(Everything, rows.Select(r => r.Permission));
        Assert.All(rows, r => Assert.Equal("", r.Roles));
        Assert.Empty(await designer.ModuleRightsAsync("nowhere"));
    }

    [Fact]
    public async Task A_submenu_of_a_draft_can_be_chosen_at_once()
    {
        var (designer, _) = await WorldAsync("""
            { "module": { "enabled": true }, "menu": { "title": { "en": "Help desk", "fa": "میز کمک" },
              "items": [ { "key": "help-more", "kind": "subheading", "title": { "en": "More", "fa": "بیشتر" } }, { "key": "help-link", "url": "/x", "title": { "en": "A link", "fa": "پیوند" } } ] } }
            """);
        Assert.Equal(["help-desk", "help-more"], (await designer.MenuOptionsAsync("en")).Select(o => o.Value));
    }

    [Fact]
    public async Task A_right_is_given_changed_and_taken_out_in_the_draft_and_the_settings_stay()
    {
        var (designer, service) = await WorldAsync("""{ "module": { "enabled": true, "order": 7 } }""");
        Assert.True((await designer.SaveRightAsync("help-desk", "help-desk.ticket.read", "Agent, Lead", User)).Success);
        Assert.True((await designer.SaveRightAsync("help-desk", "help-desk.ticket.approve", "Lead", User)).Success);
        Assert.Equal("Agent, Lead", Assert.Single(await designer.ModuleRightsAsync("help-desk", "help-desk.ticket.read")).Roles);
        Assert.Equal("true", Assert.Single(await designer.SlugItemAsync("core:flow:help-desk.ticket", "transitions", "approve")).Named);   // another slug would lose the right

        var draft = await DraftAsync(service);
        Assert.Equal(7, (int)draft["module"]!["order"]!);
        var set = draft["permissions"]!["help-desk-rights"]!["payload"]!;
        Assert.Equal("HelpDesk", (string?)set["module"]);
        Assert.Empty(new PermissionSetPart().Validate(set.ToJsonString(), new DefinitionLimits()));

        Assert.True((await designer.SaveRightAsync("help-desk", "help-desk.ticket.read", "Lead", User)).Success);
        Assert.Equal(2, ((JsonArray)(await DraftAsync(service))["permissions"]!["help-desk-rights"]!["payload"]!["grants"]!).Count);   // changed where it is, not written twice
        foreach (var right in new[] { "help-desk.ticket.read", "help-desk.ticket.approve" }) Assert.True((await designer.SaveRightAsync("help-desk", right, "", User)).Success);
        Assert.False((await DraftAsync(service)).ContainsKey("permissions"));
    }

    [Fact]
    public async Task A_right_that_is_given_together_with_others_is_shown_and_changed_alone()   // SCRUM-1446
    {
        var (designer, _) = await WorldAsync("""
            { "module": { "slug": "help-desk", "enabled": true }, "permissions": { "help-desk-rights": { "version": 1, "title": { "en": "Rights", "fa": "دسترسی‌ها" }, "payload": { "module": "HelpDesk",
              "grants": [ { "roles": [ "Agent" ], "permissions": [ "help-desk.ticket.read", "help-desk.ticket.approve" ] } ] } } } }
            """);
        Assert.Equal("Agent", Assert.Single(await designer.ModuleRightsAsync("help-desk", "help-desk.ticket.read")).Roles);
        var (saved, error) = await designer.SaveRightAsync("help-desk", "help-desk.ticket.read", "Lead", User);
        Assert.True(saved, error);
        Assert.Equal("Lead", Assert.Single(await designer.ModuleRightsAsync("help-desk", "help-desk.ticket.read")).Roles);
        Assert.Equal("Agent", Assert.Single(await designer.ModuleRightsAsync("help-desk", "help-desk.ticket.approve")).Roles);
    }

    [Fact]
    public async Task The_rights_a_module_names_decide_for_the_models_that_name_them()   // SCRUM-1516
    {
        const string module = """
            { "module": { "slug": "help-desk", "enabled": true }, "permissions": { "desk-access": { "payload": { "module": "HelpDesk",
              "permissions": [ { "name": "Desk.View", "title": { "en": "See the desk", "fa": "دیدن میز" } } ] } } } }
            """;
        const string named = """{ "access": { "permissions": { "read": "Desk.View", "create": "Desk.View", "edit": "Desk.View", "delete": "Desk.View" } }, "fields": [] }""";
        const string open = """{ "access": { "everyone": [ "read" ] }, "fields": [] }""";
        var (designer, service, _) = await DefinitionDesignerTests.WorldAsync(("module", "help-desk", module), ("model", "help-desk.ticket", named),
            ("flow", "help-desk.ticket", Flow), ("model", "help-desk.note", open));
        var rows = await designer.ModuleRightsAsync("help-desk", culture: "en");
        Assert.Equal(["Desk.View", "help-desk.note.read", "help-desk.note.write", "help-desk.note.delete"], rows.Select(r => r.Permission));
        Assert.Equal("See the desk (Desk.View)", rows[0].Right);   // the title and the name of the right
        Assert.Contains("open to everyone", rows[1].Right);
        Assert.DoesNotContain("everyone", rows[2].Right);

        var (saved, error) = await designer.SaveRightAsync("help-desk", "Desk.View", "Agent", User);
        Assert.True(saved, error);
        var set = (await DraftAsync(service))["permissions"]!["desk-access"]!["payload"]!;
        Assert.Equal("Desk.View", (string?)set["grants"]![0]!["permission"]);   // given where it is named
    }

    [Fact]
    public async Task A_module_that_is_its_settings_alone_keeps_every_one_of_them_when_it_gets_a_right()   // SCRUM-1412
    {
        var (designer, service) = await WorldAsync("""{ "module": { "slug": "help-desk", "enabled": false, "enabledFrom": "Features:HelpDesk:Enabled", "order": 7, "license": "desk" } }""");
        var (saved, error) = await designer.SaveRightAsync("help-desk", "help-desk.ticket.read", "Agent", User);
        Assert.True(saved, error);
        var draft = await DraftAsync(service);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"slug":"help-desk","enabled":false,"enabledFrom":"Features:HelpDesk:Enabled","order":7,"license":"desk"}"""), draft["module"]), draft["module"]!.ToJsonString());
        Assert.Equal("desk", Assert.Single(await designer.ModuleValuesAsync("help-desk")).License);
    }

    [Theory]
    [InlineData("part-2", "Part2")]   // the name the slug maker gives a second module
    [InlineData("x", "X")]
    public async Task The_set_of_a_module_has_a_name_its_check_takes(string module, string name)   // SCRUM-1412
    {
        var (designer, service, _) = await DefinitionDesignerTests.WorldAsync(("module", module, """{ "module": { "enabled": true } }"""), ("model", module + ".item", Model));
        Assert.True((await designer.SaveRightAsync(module, module + ".item.read", "Agent", User)).Success);
        var item = (await service.ListAsync(new DefinitionListQuery("module", "core", null, null, [], 1, 20))).Items.Single(d => d.Key == module);
        var draft = (JsonObject)JsonNode.Parse((await service.GetDraftAsync(item.Id)).Value!.PayloadJson)!;
        var set = draft["permissions"]![module + "-rights"]!["payload"]!;
        Assert.Equal(name, (string?)set["module"]);
        Assert.Empty(new PermissionSetPart().Validate(set.ToJsonString(), new DefinitionLimits()));
    }

    [Fact]
    public async Task A_right_the_module_does_not_have_is_refused()
    {
        var (designer, _) = await WorldAsync("""{ "module": { "enabled": true } }""");
        foreach (var other in new[] { "shop.order.read", "help-desk.ticket.fly", "", "Users.Edit" })
            Assert.False((await designer.SaveRightAsync("help-desk", other, "Agent", User)).Success);
    }
}
