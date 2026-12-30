using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1535: a model holds its workflows and a module its screens; each stays a definition with its own kind and key.</summary>
public sealed class NestedDefinitionsTests
{
    private const string Title = """{"en":"Desk","fa":"میز"}""";

    private static JsonObject Entry(JsonObject payload) => new() { ["title"] = JsonNode.Parse(Title), ["payload"] = payload };

    /// <summary>The model of the desk with its workflow inside, which does not say its model again.</summary>
    private static JsonObject Model(string label = "Open")
    {
        var (model, flow) = (HeldMemberWorld.Model(), HeldMemberWorld.Flow());
        flow["flow"]!.AsObject().Remove("model");
        flow["statuses"]![0]!["label"]!["en"] = label;
        model["workflows"] = new JsonObject { ["desk.item"] = Entry(flow) };
        return model;
    }

    private static JsonObject Module()
    {
        var module = HeldMemberWorld.Module();
        module["screens"] = new JsonObject { ["desk.board"] = Entry(HeldMemberWorld.Screen()) };
        return module;
    }

    private static IReadOnlyList<ShippedDefinition> Package(string label = "Open") =>
    [
        new("model", "desk.item", "core", Title, null, Model(label).ToJsonString()), new("module", "desk", "core", Title, null, Module().ToJsonString()),
    ];

    private static async Task<HeldMemberWorld> ShippedAsync(IReadOnlyList<ShippedDefinition> package)
    {
        var world = new HeldMemberWorld();
        var shipped = await world.New().Definitions.ShipAsync(package, "system");
        Assert.True(shipped.Ok, string.Join(" | ", shipped.Problems));
        return world;
    }

    [Fact]
    public void What_a_model_or_module_holds_is_served_as_if_it_stood_alone()
    {
        var held = DefinitionSections.Expand("model", "desk.item", Model());
        Assert.Empty(held.Problems);
        var flow = Assert.Single(held.Definitions, d => d.Kind == "flow");
        Assert.Equal(("desk.item", "item"), (flow.Key, (string?)JsonNode.Parse(flow.PayloadJson)!["model"]));

        var screens = DefinitionSections.Expand("module", "desk", Module()).Definitions;
        var alone = DefinitionSections.Expand("screen", "desk.board", HeldMemberWorld.Screen()).Definitions;
        Assert.All(alone, a => Assert.Equal(a.PayloadJson, Assert.Single(screens, s => (s.Kind, s.Key) == (a.Kind, a.Key)).PayloadJson));
    }

    [Fact]
    public void A_new_screen_begins_with_a_right_of_its_own()
    {
        var module = (JsonObject)JsonNode.Parse("""{ "screens": { "desk.wall": { "title": { "en": "Wall", "fa": "دیوار" } } } }""")!;
        NestedDefinitions.Begin("module", module);
        Assert.Equal("desk.wall.read", (string?)module["screens"]!["desk.wall"]!["payload"]!["screen"]!["page"]!["permission"]);
    }

    [Fact]
    public void A_screen_that_shows_nothing_yet_is_told_at_its_entry()
    {
        var module = Module();
        module["screens"]!["desk.new"] = Entry(new JsonObject { ["screen"] = new JsonObject { ["slug"] = "new" } });
        var problem = Assert.Single(DefinitionSections.Expand("module", "desk", module).Problems);
        Assert.Equal(("/screens/desk.new", "module-screen-empty"), (problem.Pointer, problem.Code));
    }

    [Fact]
    public async Task A_change_of_a_held_workflow_is_one_draft_and_one_publish_of_its_model()
    {
        var world = await ShippedAsync(Package());
        var r = world.New();
        var (saved, error) = await ServedDefinitions.EditAsync(r.Definitions, "core:flow:desk.item", HeldMemberWorld.User, null,
            (document, _) => { document["statuses"]![0]!["label"]!["en"] = "Waiting"; return null; });
        Assert.True(saved, error);

        var draft = (await r.DraftAsync("model", "desk.item"))!;
        Assert.Equal("Waiting", (string?)draft["workflows"]!["desk.item"]!["payload"]!["statuses"]![0]!["label"]!["en"]);
        Assert.Null(draft["workflows"]!["desk.item"]!["payload"]!["flow"]!["model"]);   // what the place says is not written
        Assert.Equal(["desk.item"], (await ServedDefinitions.ListAsync(r.Definitions, "flow")).Select(f => f.Key));
        Assert.Equal(["desk.board"], (await ServedDefinitions.ListAsync(r.Definitions, "screen")).Select(s => s.Key));
    }

    [Fact]
    public async Task A_held_screen_that_says_nothing_of_itself_is_found_changed_and_protected_by_its_name()
    {
        var world = await ShippedAsync(Package());
        var r = world.New();
        Assert.Null(await r.Store.GetPublishedAsync("screen", "desk.board"));   // no engine asks for it
        var found = (await ServedDefinitions.FindAsync(r.Definitions, "core:screen:desk.board"))!;
        Assert.Equal(("screen", "desk.board", "module"), (found.Summary.Kind, found.Summary.Key, found.Row.Kind));
        var (saved, error) = await ServedDefinitions.EditAsync(r.Definitions, "core:screen:desk.board", HeldMemberWorld.User, null,
            (document, _) => { document["pages"]!["desk-board"]!["title"]!["en"] = "Wall"; return null; });
        Assert.True(saved, error);
        var draft = (await r.DraftAsync("module", "desk"))!;
        Assert.Equal("Wall", (string?)draft["screens"]!["desk.board"]!["payload"]!["pages"]!["desk-board"]!["title"]!["en"]);
        Assert.Equal("screen desk.board", await TwoPersonPublish.WaitsForAsync(r.Definitions, "screen:desk.board", found.Row.Id, HeldMemberWorld.User));
        Assert.Null(await TwoPersonPublish.WaitsForAsync(r.Definitions, "screen:desk.board", found.Row.Id, "another"));
    }

    [Fact]
    public void An_update_of_the_product_keeps_a_changed_workflow_and_takes_the_rest()
    {
        var now = Model();
        now["workflows"]!["desk.item"]!["payload"]!["transitions"] = JsonNode.Parse("""[{"slug":"close"}]""");
        var up = DefinitionMembers.Upgrade("model", "desk.item", Model(), Model("Waiting"), now);
        var flow = JsonNode.Parse(up.PayloadJson)!["workflows"]!["desk.item"]!["payload"]!;
        Assert.Equal("Waiting", (string?)flow["statuses"]![0]!["label"]!["en"]);
        Assert.Contains(up.Kept, k => k.Contains("desk.item", StringComparison.Ordinal));
        Assert.Equal(now.ToJsonString(), DefinitionMembers.Upgrade("model", "desk.item", Model(), Model(), now).PayloadJson);
    }

    /// <summary>A database from before: the workflow and the screen are rows of their own, one of them changed by an administrator.</summary>
    [Fact]
    public async Task The_rows_of_an_older_database_move_into_their_model_and_module()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var r = world.New();
        var (saved, error) = await ServedDefinitions.EditAsync(r.Definitions, "core:flow:desk.item", HeldMemberWorld.User, null,
            (document, _) => { document["statuses"]![0]!["label"]!["en"] = "Mine"; return null; });
        Assert.True(saved, error);
        var row = await r.RowAsync("flow", "desk.item");
        var published = await r.Definitions.PublishAsync(row.Id, (await r.Definitions.GetDraftAsync(row.Id)).Value!.Info.Revision, HeldMemberWorld.User);
        Assert.True(published.Success, string.Join(" | ", published.Errors?.Select(e => e.Message) ?? []));

        var package = Package();
        Assert.True((await world.New().Definitions.ShipAsync(package, "system")).Ok);
        var moved = await world.New().Definitions.CarryMovedAsync(package, "system");
        Assert.Empty(moved.Left);
        var served = (await world.New().Store.GetPublishedAsync("flow", "desk.item"))!;
        Assert.Equal("Mine", (string?)JsonNode.Parse(served.PayloadJson)!["statuses"]![0]!["label"]!["en"]);
        Assert.Equal("Mine", (string?)(await world.New().PublishedAsync("model", "desk.item"))["workflows"]!["desk.item"]!["payload"]!["statuses"]![0]!["label"]!["en"]);
    }

    /// <summary>A workflow row somebody had only a draft of does not stay in front of the workflow its model holds now.</summary>
    [Fact]
    public async Task A_row_with_an_open_draft_gives_way_too_and_its_draft_stays_in_the_history()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var (saved, error) = await ServedDefinitions.EditAsync(world.New().Definitions, "core:flow:desk.item", HeldMemberWorld.User, null,
            (document, _) => { document["statuses"]![0]!["label"]!["en"] = "Mine"; return null; });
        Assert.True(saved, error);
        var package = Package();
        Assert.True((await world.New().Definitions.ShipAsync(package, "system")).Ok);
        Assert.Equal(["flow desk.item: its open draft."], (await world.New().Definitions.CarryMovedAsync(package, "system")).Left);
        var row = await world.New().RowAsync("flow", "desk.item");
        Assert.Null(row.PublishedVersion);
        Assert.False(row.HasDraft);
        Assert.NotNull(await world.New().Store.GetPublishedAsync("flow", "desk.item"));   // the one of the model
    }

    [Fact]
    public void Every_shipped_workflow_stands_in_its_model_and_every_screen_in_its_module()
    {
        Assert.False(Directory.Exists(Path.Combine(ShippedDefinitions.Folder, "flow")) || Directory.Exists(Path.Combine(ShippedDefinitions.Folder, "screen")));
        Assert.All(ShippedDefinitions.Keys("screen"), key => Assert.True(ShippedDefinitions.ContainerExists("module", key.Split('.')[0]), key));
        Assert.True(ShippedDefinitions.Keys("flow").Count > 60 && ShippedDefinitions.Keys("screen").Count > 60);
    }
}
