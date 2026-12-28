using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1397: what an administrator changed in a page or form moves along when the product holds it in another container (<see cref="MovedMembers"/>).</summary>
public sealed class MovedMembersTests
{
    [Fact]
    public async Task A_changed_page_moves_along_into_the_container_that_holds_it_now_and_stays_the_customers()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        await EditScreenAsync(world, "list-page", "detail-page");

        // the next version: the model holds the page and the forms of the screen, and the screen ships no longer
        var package = MovedPackage("""{"layout":"list-page","form":"board.new","route":"new"}""");
        Assert.True((await world.New().Definitions.ShipAsync(package, "system")).Ok);
        var moved = await world.New().Definitions.CarryMovedAsync(package, "system");
        Assert.Equal(["screen desk.board: page desk-board (now in model desk.item)"], moved.Carried);
        Assert.Empty(moved.Left);

        var after = world.New();
        Assert.Contains("detail-page", (await after.Store.GetPublishedAsync("page", "desk-board"))!.PayloadJson);
        Assert.Contains("Newer", (await after.Store.GetPublishedAsync("form", "board.new"))!.PayloadJson);   // what nobody changed is the product's of now
        Assert.True((await after.Db.Definitions.SingleAsync(d => d.Kind == "model" && d.Key == "desk.item")).IsCustomized);
        Assert.Null((await after.Db.Definitions.SingleAsync(d => d.Kind == "screen" && d.Key == "desk.board")).PublishedVersionId);   // nothing is left of it

        var again = await world.New().Definitions.CarryMovedAsync(package, "system");
        Assert.Equal((0, 0), (again.Carried.Count, again.Left.Count));
        // the version after that changes the page once more: the customer's stays, by the rule of a customized container
        Assert.True((await world.New().Definitions.ShipAsync(MovedPackage("""{"layout":"list-page","route":"newer"}"""), "system")).Ok);
        Assert.Contains("detail-page", (await world.New().Store.GetPublishedAsync("page", "desk-board"))!.PayloadJson);
    }

    [Fact]
    public async Task A_changed_place_in_the_menu_moves_along_with_the_page_it_opens()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        static JsonObject Place(int order) => new() { ["in"] = "admin", ["order"] = order };
        await EditAsync(world, "screen", "desk.board", p => p["menu"] = Place(77));
        var screen = HeldMemberWorld.Screen();   // the same page in a screen of another key
        screen["screen"]!["slug"] = "wall";
        screen["menu"] = Place(1);
        var package = HeldMemberWorld.Package().Select(p => p.Kind == "screen" ? p with { Key = "desk.wall", PayloadJson = screen.ToJsonString() } : p).ToList();
        Assert.True((await world.New().Definitions.ShipAsync(package, "system")).Ok);

        var moved = await world.New().Definitions.CarryMovedAsync(package, "system");
        Assert.Equal(["screen desk.board: menu desk.board-screen-menu (now in screen desk.wall)"], moved.Carried);
        Assert.Empty(moved.Left);
        Assert.Contains("77", (await world.New().Store.GetPublishedAsync("menu", "desk.wall-screen-menu"))!.PayloadJson);
    }

    [Fact]
    public async Task A_changed_form_moves_along_and_what_was_changed_in_the_new_container_too_is_named()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        await EditScreenAsync(world, "\"en\":\"New\"", "\"en\":\"My new\"");
        await EditScreenAsync(world, "\"en\":\"Edit\"", "\"en\":\"My edit\"");
        var package = MovedPackage("""{"layout":"list-page"}""");
        Assert.True((await world.New().Definitions.ShipAsync(package, "system")).Ok);
        await EditAsync(world, "model", "desk.item", p => p["forms"]!["board.edit"]!["payload"] = JsonNode.Parse(HeldMemberWorld.Form("Changed there")));

        var moved = await world.New().Definitions.CarryMovedAsync(package, "system");
        Assert.Equal(["screen desk.board: form board.new (now in model desk.item)"], moved.Carried);
        Assert.StartsWith("screen desk.board: form board.edit (now in model desk.item): it was changed in its new container too", Assert.Single(moved.Left));
        var after = world.New();
        Assert.Contains("My new", (await after.Store.GetPublishedAsync("form", "board.new"))!.PayloadJson);
        Assert.Contains("Changed there", (await after.Store.GetPublishedAsync("form", "board.edit"))!.PayloadJson);
        Assert.Contains(await after.Db.DefinitionVersions.Select(v => v.PayloadJson).ToListAsync(), p => p.Contains("My edit", StringComparison.Ordinal));   // in the history
    }

    [Fact]
    public async Task A_component_a_customer_changed_in_a_row_of_its_own_moves_into_the_module_that_holds_it_now()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var definitions = world.New().Definitions;
        var row = (await definitions.CreateAsync(new CreateDefinition("component", "desk-table", "core", """{"en":"Table","fa":"جدول"}""", null, """{"parameters":{},"instances":["mine"]}""", null), "customer")).Value!.Summary;
        var valid = (await definitions.ValidateAsync(row.Id, row.Revision, "customer")).Value!;
        Assert.True((await definitions.PublishAsync(row.Id, valid.Info.Revision, "customer")).Success);
        var module = HeldMemberWorld.Module();
        module["components"] = new JsonObject { ["desk-table"] = HeldMemberWorld.Member("""{"parameters":{"url":{"type":"string","required":true}},"instances":["product"]}""", "Table", "جدول") };
        var package = HeldMemberWorld.Package().Select(p => p.Kind == "module" ? p with { PayloadJson = module.ToJsonString() } : p).ToList();
        Assert.True((await world.New().Definitions.ShipAsync(package, "system")).Ok);

        var moved = await world.New().Definitions.CarryMovedAsync(package, "system");
        Assert.Equal(["component desk-table: component desk-table (now in module desk)"], moved.Carried);
        Assert.Empty(moved.Left);
        Assert.Equal(1, await world.New().Definitions.ArchiveHeldAsync("system"));
        var served = JsonNode.Parse((await world.New().Store.GetPublishedAsync("component", "desk-table"))!.PayloadJson)!;
        Assert.Equal("mine", (string?)served["instances"]![0]);
        Assert.Equal("""{"type":"string"}""", served["parameters"]!["url"]!.ToJsonString());   // what a page of the product may pass now, never required
    }

    /// <summary>SCRUM-1446: every kind of container, the flow too, takes a product update when it was changed in the database: the change stays, and the new version is kept beside it.</summary>
    [Theory]
    [InlineData("flow", "desk.item", "statuses", "label")]
    [InlineData("model", "desk.item", "fields", "title")]
    [InlineData("model", "desk.task", "fields", "title")]
    public async Task A_container_changed_in_the_database_takes_an_update_and_keeps_the_change(string kind, string key, string section, string text)
    {
        var world = await HeldMemberWorld.ShippedAsync();
        await EditAsync(world, kind, key, p => p[section]![0]![text]!["en"] = "Mine");
        var package = HeldMemberWorld.Package().Select(p =>
        {
            if (p.Kind != kind || p.Key != key) return p;
            var next = (JsonObject)JsonNode.Parse(p.PayloadJson)!;
            next[section]![0]![text]!["en"] = "Product";
            return p with { PayloadJson = next.ToJsonString() };
        }).ToList();

        var shipped = await world.New().Definitions.ShipAsync(package, "system");
        Assert.Equal((0, 1, 0), (shipped.Problems.Count, shipped.KeptCustomized, shipped.Upgraded));
        var after = world.New();
        Assert.Equal("Mine", (string)(await after.PublishedAsync(kind, key))[section]![0]![text]!["en"]!);
        Assert.Contains(await after.Db.DefinitionVersions.Where(v => v.IsShipped).Select(v => v.PayloadJson).ToListAsync(), p => p.Contains("Product", StringComparison.Ordinal));
        Assert.Equal(package.Count, (await world.New().Definitions.ShipAsync(package, "system")).Unchanged);   // the next start has nothing to do
    }

    /// <summary>SCRUM-1399: a definition changed outside the definition tables goes the same way: once, and never over a change made in the container.</summary>
    [Fact]
    public async Task A_definition_changed_elsewhere_is_carried_once_and_not_over_a_change_in_its_container()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        Task<MovedMembersResult> CarryAsync(string title) => world.New().Definitions.CarryAsync(new StoredContainer("workflow", "Desk/Item", "core", 2, "{}", null),
            new MovedMember("form", "item.edit", new SectionedDefinition("form", "item.edit", HeldMemberWorld.Form(title), null, null, null, ""),
                new HeldDefinition(new PublishedDefinition("form", "item.edit", "core", 1, "{}", ""), "model", "desk.item", "core", null)), "system");

        Assert.Equal(["workflow Desk/Item: form item.edit (now in model desk.item)"], (await CarryAsync("Mine")).Carried);
        Assert.Contains("Mine", (await world.New().Store.GetPublishedAsync("form", "item.edit"))!.PayloadJson);
        var again = await CarryAsync("Mine");
        Assert.Equal((0, 0), (again.Carried.Count, again.Left.Count));
        Assert.Contains("it was changed in its new container too", Assert.Single((await CarryAsync("Another")).Left));
    }

    /// <summary>The package of <see cref="HeldMemberWorld"/> after its screen moved into the model.</summary>
    private static List<ShippedDefinition> MovedPackage(string page)
    {
        var (model, screen) = (HeldMemberWorld.Model(), HeldMemberWorld.Screen());
        model["pages"] = new JsonObject { ["desk-board"] = HeldMemberWorld.Member(page, "Board", "تابلو") };
        foreach (var (key, form) in (JsonObject)screen["forms"]!) model["forms"]![key] = JsonNode.Parse(form!.ToJsonString().Replace("\"New\"", "\"Newer\"", StringComparison.Ordinal));
        return HeldMemberWorld.Package().Where(p => p.Kind != "screen").Select(p => p.Key == "desk.item" && p.Kind == "model" ? p with { PayloadJson = model.ToJsonString() } : p).ToList();
    }

    private static Task EditScreenAsync(HeldMemberWorld world, string from, string to) => EditAsync(world, "screen", "desk.board", p =>
    {
        foreach (var section in new[] { "pages", "forms" })
            foreach (var entry in ((JsonObject)p[section]!).Select(e => e.Value!).ToList()) entry["payload"] = JsonNode.Parse(entry["payload"]!.ToJsonString().Replace(from, to, StringComparison.Ordinal));
    });

    /// <summary>An administrator changes a container and publishes it.</summary>
    private static async Task EditAsync(HeldMemberWorld world, string kind, string key, Action<JsonNode> change)
    {
        var s = world.New().Definitions;
        var row = (await s.FindAsync("core", kind, key))!;
        var draft = (await s.CreateDraftAsync(row.Id, null, row.Revision, HeldMemberWorld.User)).Value!;
        var payload = JsonNode.Parse(draft.PayloadJson)!;
        change(payload);
        var saved = await s.SaveDraftAsync(row.Id, payload.ToJsonString(), "edit", draft.Info.Revision, HeldMemberWorld.User);
        var published = await s.PublishAsync(row.Id, saved.Value!.Info.Revision, HeldMemberWorld.User);
        Assert.True(published.Success, published.Code);
    }
}
