using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Services;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-767: a definition has one container. A draft that brings in a definition another container holds is refused, unless the same change set takes it out there; a form the product ships keeps
/// its platform fields wherever it is put; and a container without a document of its own never loses what it holds to a flat one. Synthetic definitions only.
/// </summary>
public sealed class OneOwnerPerDefinitionTests
{
    private const string User = HeldMemberWorld.User;

    private static ChangeSetService Sets(HeldMemberWorld.Request r)
        => new(new ServiceCollection().BuildServiceProvider(), r.Db, r.Definitions, r.Impact, r.Store, NullLogger<ChangeSetService>.Instance);

    private static ChangeSetItem Item(string kind, string key) => ShippedPackageWorld.Item(kind, key);

    /// <summary>Changes the open draft of a container (opened when there is none); answers its id.</summary>
    private static async Task<int> DraftAsync(HeldMemberWorld.Request r, string kind, string key, Action<JsonObject> change)
    {
        var row = await r.RowAsync(kind, key);
        var draft = await r.Definitions.GetDraftAsync(row.Id);
        if (!draft.Success) draft = await r.Definitions.CreateDraftAsync(row.Id, null, row.Revision, User);
        var payload = (JsonObject)JsonNode.Parse(draft.Value!.PayloadJson)!;
        change(payload);
        Assert.True((await r.Definitions.SaveDraftAsync(row.Id, payload.ToJsonString(), "edit", draft.Value.Info.Revision, User)).Success);
        return row.Id;
    }

    private static JsonObject Forms(JsonObject container) => (JsonObject)container["forms"]!;

    private static List<ChangeSetFinding> Blocked(DraftsCheck check) => check.Findings.Where(f => f.Severity == ChangeSetSeverities.Blocked).ToList();

    private static async Task<DefinitionOutcome<DefinitionDetail>> PublishAsync(HeldMemberWorld.Request r, int id)
        => await r.Definitions.PublishAsync(id, (await r.Definitions.GetDraftAsync(id)).Value!.Info.Revision, User);

    [Fact]
    public async Task A_definition_of_another_container_is_refused_by_the_check_the_validation_and_the_publish()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var r = world.New();
        var id = await DraftAsync(r, "module", "desk", c => Forms(c)["board.edit"] = HeldMemberWorld.Member(HeldMemberWorld.Form("Mine")));

        var found = Assert.Single((await r.Definitions.CheckDraftAsync(id)).Errors!);
        Assert.Equal(("duplicate-key", "/forms/board.edit"), (found.Code, found.Pointer));
        Assert.Contains("screen desk.board", found.Message, StringComparison.Ordinal);
        Assert.NotEqual(found.Message, found.MessageFa);
        Assert.Equal(found, Assert.Single((await r.Definitions.ValidateAsync(id, (await r.Definitions.GetDraftAsync(id)).Value!.Info.Revision, User)).Errors!));
        Assert.Equal(found, Assert.Single((await PublishAsync(r, id)).Errors!));

        var blocked = Assert.Single(Blocked(await Sets(r).CheckDraftsAsync([Item("module", "desk")])));
        Assert.Contains(found.MessageFa!, blocked.Message.Fa, StringComparison.Ordinal);
        var told = await r.Workbench.PublishAsync("core:module:desk", User);
        Assert.False(told.Success);
        Assert.Contains(found.MessageFa!, told.MessageFa, StringComparison.Ordinal);

        // a head too: a model that says it comes from the record type another model holds
        var copy = HeldMemberWorld.Model();
        copy.Remove("forms");
        var made = await r.Definitions.CreateAsync(new CreateDefinition("model", "desk.copy", "core", """{"en":"Copy","fa":"رونوشت"}""", null, copy.ToJsonString(), null), User);
        var head = Assert.Single((await r.Definitions.CheckDraftAsync(made.Value!.Summary.Id)).Errors!);
        Assert.Equal(("duplicate-key", "/model"), (head.Code, head.Pointer));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_definition_moves_when_one_set_takes_it_out_there_and_puts_it_in_here_in_any_order(bool takerFirst)
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var r = world.New();
        JsonNode? moved = null;
        var screen = await DraftAsync(r, "screen", "desk.board", c => { moved = Forms(c)["board.edit"]!.DeepClone(); Forms(c).Remove("board.edit"); });
        var module = await DraftAsync(r, "module", "desk", c => Forms(c)["board.edit"] = moved);
        ChangeSetItem[] set = takerFirst ? [Item("module", "desk"), Item("screen", "desk.board")] : [Item("screen", "desk.board"), Item("module", "desk")];

        Assert.Single((await r.Definitions.CheckDraftAsync(module)).Errors!, e => e.Code == "duplicate-key");   // alone it is still there
        Assert.True((await r.Definitions.CheckDraftAsync(module, [screen])).Success);
        Assert.Empty(Blocked(await Sets(r).CheckDraftsAsync(set)).Where(f => f.Section == ChangeSetSections.Validation && f.Item == "module desk" && f.Message.En.Contains("board.edit", StringComparison.Ordinal)));

        var failure = await Sets(r).InTransactionAsync(7, User, (scope, _, changed) => Sets(r).PublishDraftsAsync(set, User, scope, changed), CancellationToken.None);
        Assert.True(failure is null, failure?.Message.En);
        var after = world.New();
        var holder = (await after.Definitions.HolderAsync("core", "form", "board.edit"))!;
        Assert.Equal(("module", "desk"), (holder.ContainerKind, holder.ContainerKey));
        Assert.Equal("screen", (await after.Definitions.HolderAsync("core", "form", "board.new"))!.ContainerKind);
    }

    [Fact]
    public async Task Two_drafts_of_a_set_cannot_bring_in_the_same_definition_and_an_undo_is_not_stopped()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var r = world.New();
        var screen = await DraftAsync(r, "screen", "desk.board", c => Forms(c)["both"] = HeldMemberWorld.Member(HeldMemberWorld.Form("One")));
        var module = await DraftAsync(r, "module", "desk", c => Forms(c)["both"] = HeldMemberWorld.Member(HeldMemberWorld.Form("Two")));
        Assert.True((await r.Definitions.CheckDraftAsync(screen)).Success);
        Assert.Equal("duplicate-key", Assert.Single((await r.Definitions.CheckDraftAsync(screen, [screen, module])).Errors!).Code);
        Assert.Equal("duplicate-key", Assert.Single((await r.Definitions.CheckDraftAsync(module, [screen, module])).Errors!).Code);

        Assert.True((await PublishAsync(r, screen)).Success);
        Assert.Equal("duplicate-key", Assert.Single((await PublishAsync(r, module)).Errors!).Code);
        using var scope = DefinitionPublishScope.Begin(7);
        scope.Undoing = true;   // what an undo puts back was published before; the other container gives it up in the same transaction
        Assert.True((await r.Definitions.CheckDraftAsync(module)).Success);
    }

    [Fact]
    public async Task A_shipped_form_keeps_its_platform_fields_in_the_container_it_moves_to()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var form = (JsonObject)JsonNode.Parse(HeldMemberWorld.Form("Loose"))!;
        form["fields"]![0]!["owner"] = "platform";
        Assert.True((await world.New().Definitions.ShipAsync([new("form", "loose", "core", """{"en":"Loose","fa":"آزاد"}""", null, form.ToJsonString())], "system")).Ok);
        static JsonObject Field(JsonObject c) => (JsonObject)Forms(c)["loose"]!["payload"]!["fields"]![0]!;
        var r = world.New();

        var id = await DraftAsync(r, "module", "desk", c => { Forms(c)["loose"] = HeldMemberWorld.Member(form.ToJsonString()); Field(c).Remove("owner"); });
        Assert.Equal("/forms/loose/payload/fields/0", Assert.Single((await r.Definitions.CheckDraftAsync(id)).Errors!, e => e.Code == "platform-field-changed").Pointer);
        await DraftAsync(r, "module", "desk", c => Field(c)["owner"] = "platform");
        var published = await PublishAsync(r, id);
        Assert.True(published.Success, published.Errors?.FirstOrDefault()?.Message);

        // and later: the container that holds it now does not ship it, the field is still the product's
        await DraftAsync(r, "module", "desk", c => Field(c)["label"] = new JsonObject { ["en"] = "Mine", ["fa"] = "من" });
        Assert.Contains((await r.Definitions.CheckDraftAsync(id)).Errors!, e => e.Code == "platform-field-changed");
    }

    [Fact]
    public async Task A_rollback_to_a_flat_version_is_refused_for_a_shipped_container_without_a_head_and_allowed_for_an_own_one()
    {
        var world = new HeldMemberWorld();
        const string title = """{"en":"Desk","fa":"میز"}""", flat = """{"enabled":true}""";
        Assert.True((await world.New().Definitions.ShipAsync([new("module", "desk", "core", title, null, flat)], "system")).Ok);   // as before the containers
        Assert.True((await world.New().Definitions.ShipAsync(HeldMemberWorld.Package(), "system")).Ok);
        var r = world.New();
        var row = await r.RowAsync("module", "desk");
        var refused = await r.Definitions.RollbackAsync(row.Id, 1, row.Revision, User);
        Assert.Equal("flat-over-container", Assert.Single(refused.Errors!).Code);
        Assert.Equal("module", (await world.New().Definitions.HolderAsync("core", "form", "desk.new"))!.ContainerKind);

        var made = (await r.Definitions.CreateAsync(new CreateDefinition("module", "own", "core", title, null, flat, null), User)).Value!.Summary.Id;
        Assert.True((await PublishAsync(r, made)).Success);
        await DraftAsync(r, "module", "own", c => { c.Clear(); c["forms"] = new JsonObject { ["own.form"] = HeldMemberWorld.Member(HeldMemberWorld.Form("Own")) }; });
        Assert.True((await PublishAsync(r, made)).Success);
        // the check before it names what it takes out
        Assert.Contains((await world.New().Impact.PrecheckRollbackAsync(made, 1)).Items, i => i.Path == "/forms/own.form");
        Assert.True((await r.Definitions.RollbackAsync(made, 1, (await r.RowAsync("module", "own")).Revision, User)).Success);
    }
}
