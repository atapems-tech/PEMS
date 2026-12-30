using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Services;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-767: a definition has one container. A draft that brings in a definition another container holds is refused, unless the same change set takes it out there. Synthetic definitions only.
/// </summary>
public sealed class OneOwnerPerDefinitionTests
{
    private const string User = HeldMemberWorld.User;

    private static ChangeSetService Sets(HeldMemberWorld.Request r)
        => new(new ServiceCollection().BuildServiceProvider(), r.Db, r.Definitions, r.Impact, r.Store, NullLogger<ChangeSetService>.Instance);

    private static ChangeSetItem Item(string kind, string key) => ShippedPackageWorld.ItemOf(kind, key);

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
}
