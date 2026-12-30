using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-767: a part a container holds is edited, checked, published, discarded, rolled back, reset, listed, compared and exported by its own kind and key: the rest of the container stays as it is.
/// </summary>
public sealed class HeldMemberEditingTests
{
    private const string User = HeldMemberWorld.User;

    private static string Short(JsonNode? node) => node is null ? "null" : node.ToJsonString();

    /// <summary>The container with the text at the pointer of one part set; everything else as it is.</summary>
    private static JsonObject With(JsonObject container, string kind, string key, string partKind, string partKey, string pointer, string en, string fa)
    {
        var changed = (JsonObject)container.DeepClone();
        Assert.Null(DefinitionSections.Edit(kind, key, changed, partKind, partKey, d =>
        {
            var text = (JsonObject)JsonPointer.Resolve(d, pointer)!;
            (text["en"], text["fa"]) = (en, fa);
            return null;
        }));
        return changed;
    }

    private static void Same(JsonNode? expected, JsonNode? actual) => Assert.True(JsonNode.DeepEquals(expected, actual), $"expected {Short(expected)}{Environment.NewLine}but got {Short(actual)}");

    [Theory]
    [InlineData("screen", "desk.board", "form", "board.new", "/fields/0/label")]
    [InlineData("model", "desk.item", "form", "item.new", "/fields/0/label")]
    [InlineData("model", "desk.item", "model", "desk.item", "/fields/0/title")]   // the head, under the key of its row
    [InlineData("module", "desk", "form", "desk.new", "/fields/0/label")]
    [InlineData("flow", "desk.item", "flow", "desk.item", "/statuses/0/label")]
    public async Task A_part_is_edited_checked_published_and_taken_back_by_its_own_key(string kind, string key, string partKind, string partKey, string pointer)
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var reference = $"core:{partKind}:{partKey}";
        var r = world.New();
        var shipped = await r.PublishedAsync(kind, key);

        // the form opens with the value that is there, and saving it unchanged changes nothing
        var value = Assert.Single(await r.Designer.ValueAsync(reference, pointer));
        Assert.Equal(DefinitionValueTypes.Texts, value.Type);
        Assert.NotEqual("", value.TextEn);
        Assert.True((await r.Designer.SetTextAsync(reference, pointer, value.TextEn, value.TextFa, User)).Success);
        Same(shipped, await r.DraftAsync(kind, key));
        var nothing = await r.Workbench.DiscardDraftAsync(reference, User);   // a draft that changes nothing goes as a whole
        Assert.True(nothing.Success, nothing.Error);
        Assert.Null(await r.DraftAsync(kind, key));

        // a value set by its pointer
        Assert.True((await r.Designer.SetTextAsync(reference, pointer, "First", "یکم", User)).Success);
        Same(With(shipped, kind, key, partKind, partKey, pointer, "First", "یکم"), await r.DraftAsync(kind, key));

        // the document as JSON: shown under its own reference, and put back at its place
        var row = Assert.Single(await r.Workbench.DraftAsync(reference));
        Assert.Equal((reference, partKind, partKey, true), (row.Ref, row.Kind, row.Key, row.IsDraft));
        Assert.Contains("یکم", row.Payload);
        var saved = await r.Workbench.SaveDraftAsync(partKind, partKey, "core", row.Payload.Replace("First", "Second", StringComparison.Ordinal).Replace("یکم", "دوم", StringComparison.Ordinal), "as JSON", User);
        Assert.True(saved.Success, saved.Error);
        var second = With(shipped, kind, key, partKind, partKey, pointer, "Second", "دوم");
        Same(second, await r.DraftAsync(kind, key));
        Assert.False((await r.Workbench.SaveDraftAsync(partKind, partKey, "core", "[]", null, User)).Success);
        Assert.False((await r.Workbench.SaveDraftAsync(partKind, partKey, "core", "{", null, User)).Success);

        // validate and publish take the container, and say what changed in both languages
        var valid = await r.Workbench.ValidateAsync(reference, User);
        Assert.True(valid.Success, valid.Error);
        Assert.Contains($"{partKind} {partKey}", valid.Message);
        Assert.NotEqual(valid.Message, valid.MessageFa);
        var published = await r.Workbench.PublishAsync(reference, User);
        Assert.True(published.Success, published.Error);
        Assert.Null(published.Error);
        Assert.Contains((partKind, partKey) == (kind, key) ? "Desk" : $"{partKind} {partKey}", published.Message);   // a part takes its whole container along
        Same(second, await world.New().PublishedAsync(kind, key));
        Assert.Contains("Second", (await world.New().Store.GetPublishedAsync(partKind, partKey))!.PayloadJson);

        // roll back to the first version, and reset to what the product ships
        var back = world.New();
        var rolled = await back.Workbench.RollbackAsync(reference, 1, User);
        Assert.True(rolled.Success, rolled.Error);
        Same(shipped, await world.New().PublishedAsync(kind, key));
        if (kind != partKind) Assert.False((await world.New().Workbench.RollbackAsync(reference, 1, User)).Success);   // it is as in that version already
        var again = world.New();
        Assert.True((await again.Designer.SetTextAsync(reference, pointer, "Third", "سوم", User)).Success);
        Assert.True((await again.Workbench.PublishAsync(reference, User)).Success);
        var reset = await world.New().Workbench.ResetToShippedAsync(reference, User);
        Assert.True(reset.Success, reset.Error);
        Same(shipped, await world.New().PublishedAsync(kind, key));
        Assert.Contains(value.TextEn, (await world.New().Store.GetPublishedAsync(partKind, partKey))!.PayloadJson);
    }

    [Fact]
    public async Task Discard_rollback_and_reset_of_one_form_change_only_that_form()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        const string New = "core:form:board.new", Edit = "core:form:board.edit", Page = "core:page:desk-board", Label = "/fields/0/label";
        var r = world.New();
        var shipped = await r.PublishedAsync("screen", "desk.board");
        Assert.True((await r.Designer.SetTextAsync(New, Label, "N1", "ن۱", User)).Success);
        Assert.True((await r.Designer.SetTextAsync(Edit, Label, "E1", "و۱", User)).Success);

        // a member the draft does not change has nothing to discard, and the answer says so in both languages
        var refused = await r.Workbench.DiscardDraftAsync(Page, User);
        Assert.False(refused.Success);
        Assert.Contains("nothing to discard", refused.Error);
        Assert.NotEqual(refused.Message, refused.MessageFa);

        var edit = With(shipped, "screen", "desk.board", "form", "board.edit", Label, "E1", "و۱");
        Assert.True((await r.Workbench.DiscardDraftAsync(New, User)).Success);
        Same(edit, await r.DraftAsync("screen", "desk.board"));       // the change of the other form stays
        Assert.True((await r.Workbench.DiscardDraftAsync(Edit, User)).Success);
        Assert.Null(await r.DraftAsync("screen", "desk.board"));      // nothing left: the draft is gone

        // both published, then one taken back: the other keeps the customer's text
        Assert.True((await r.Designer.SetTextAsync(New, Label, "N1", "ن۱", User)).Success);
        Assert.True((await r.Designer.SetTextAsync(Edit, Label, "E1", "و۱", User)).Success);
        Assert.True((await r.Workbench.PublishAsync(New, User)).Success);
        Assert.True((await world.New().Workbench.ResetToShippedAsync(New, User)).Success);
        Same(edit, await world.New().PublishedAsync("screen", "desk.board"));
        Assert.True((await world.New().Workbench.RollbackAsync(Edit, 1, User)).Success);
        Same(shipped, await world.New().PublishedAsync("screen", "desk.board"));

        // with an open draft in the container both are refused, and the draft and the published version stay
        var open = world.New();
        Assert.True((await open.Designer.SetTextAsync(Edit, Label, "E2", "و۲", User)).Success);
        foreach (var answer in new[] { await open.Workbench.ResetToShippedAsync(New, User), await open.Workbench.RollbackAsync(New, 2, User) })
        {
            Assert.False(answer.Success);
            Assert.Contains("open draft", answer.Error);
            Assert.NotEqual(answer.Message, answer.MessageFa);
        }
        Same(shipped, await world.New().PublishedAsync("screen", "desk.board"));
        Assert.NotNull(await world.New().DraftAsync("screen", "desk.board"));
    }

    [Fact]
    public async Task A_head_is_edited_as_its_own_document_and_the_whole_container_under_the_stored_mark()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        const string reference = "core:model:desk.task";
        var r = world.New();
        var shipped = await r.PublishedAsync("model", "desk.task");
        var row = Assert.Single(await r.Workbench.DraftAsync(reference));
        Assert.False(((JsonObject)JsonNode.Parse(row.Payload)!).ContainsKey("forms"));   // the model's own document; its forms are opened by their own references
        var saved = await r.Workbench.SaveDraftAsync("model", "desk.task", "core", row.Payload.Replace("\"Name\"", "\"Task\"", StringComparison.Ordinal), "head", User);
        Assert.True(saved.Success, saved.Error);
        var draft = (await r.DraftAsync("model", "desk.task"))!;
        Same(shipped["forms"], draft["forms"]);
        Assert.Contains("\"Task\"", draft["fields"]!.ToJsonString());

        // the whole container is saved as it is
        var whole = (JsonObject)shipped.DeepClone();
        ((JsonObject)whole["forms"]!).Remove("task.edit");
        Assert.True((await r.Workbench.SaveDraftAsync("model", "desk.task" + ServedDefinitions.StoredMark, "core", whole.ToJsonString(), "whole", User)).Success);
        Same(whole, await r.DraftAsync("model", "desk.task"));

        // its draft is discarded as a whole
        Assert.True((await r.Workbench.DiscardDraftAsync(reference, User)).Success);
        Assert.Null(await r.DraftAsync("model", "desk.task"));
    }

    // ------------------------------------------------------------------ the pages of the workbench

    [Fact]
    public async Task The_list_has_the_rows_and_the_parts_that_are_asked_for()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var r = world.New();
        Task<List<Dictionary<string, object?>>> List(string? search, params (string, string)[] filters) => world.New().GridAsync(s => new DefinitionsGridProvider(s), search, filters);

        var forms = await List(null, ("kind", "form"));
        Assert.Equal(new[] { "board.edit", "board.new", "desk.edit", "desk.new", "item.edit", "item.new", "task.edit", "task.new" }, forms.Select(f => (string)f["key"]!));
        Assert.All(forms, f => Assert.Equal((1, false, false), ((int)f["publishedVersion"]!, (bool)f["hasDraft"]!, (bool)f["isCustomized"]!)));
        Assert.Equal("Edit form", forms[0]["title"]);
        Assert.Equal(new[] { "model:desk.item", "model:desk.task", "module:desk", "flow:desk.item", "screen:desk.board" }, (await List(null)).Select(d => $"{d["kind"]}:{d["key"]}"));
        Assert.Equal(4, (await List("ویرایش", ("kind", "form"))).Count);   // a Persian title, stored with escapes or not
        Assert.Equal("core:form:board.new", Assert.Single(await List(null, ("ref", "core:form:board.new")))["ref"]);
        Assert.Equal("core:model:desk.task", Assert.Single(await List("desk.task", ("kind", "model")))["ref"]);

        // a draft of the container shows on its rows; a customized container has one customized form
        Assert.True((await r.Designer.SetTextAsync("core:form:board.new", "/fields/0/label", "Mine", "من", User)).Success);
        Assert.True((bool)Assert.Single(await List(null, ("ref", "core:form:board.new")))["hasDraft"]!);
        Assert.True((await r.Workbench.PublishAsync("core:form:board.new", User)).Success);
        var board = (await List("board.", ("kind", "form"))).ToDictionary(f => (string)f["key"]!, f => ((int)f["publishedVersion"]!, (bool)f["isCustomized"]!));
        Assert.Equal((2, true), board["board.new"]);
        Assert.Equal((2, false), board["board.edit"]);
    }

    [Fact]
    public async Task The_history_of_a_member_is_the_versions_that_changed_it()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        const string New = "core:form:board.new", Edit = "core:form:board.edit", Label = "/fields/0/label";
        foreach (var (reference, text) in new[] { (New, "N2"), (Edit, "E3"), (New, "N4") })
        {
            var r = world.New();
            Assert.True((await r.Designer.SetTextAsync(reference, Label, text, "متن", User)).Success);
            var published = await r.Workbench.PublishAsync(reference, User);
            Assert.True(published.Success, published.Error);
        }
        async Task<(int, string, string)[]> History(string reference)
            => (await world.New().GridAsync(s => new DefinitionVersionsGridProvider(s), null, ("ref", reference))).Select(v => ((int)v["number"]!, (string)v["status"]!, (string)v["verdict"]!)).ToArray();

        var rows = await History(New);
        Assert.Equal(new[] { (4, "Published"), (2, "Retired"), (1, "Retired") }, rows.Select(v => (v.Item1, v.Item2)));
        Assert.Equal("", rows[0].Item3);
        Assert.All(rows.Skip(1), v => Assert.Equal("allowed", v.Item3));
        Assert.Equal(new[] { (3, "Published"), (1, "Retired") }, (await History(Edit)).Select(v => (v.Item1, v.Item2)));   // version 4 still carries it, and did not change it

        var diff = Assert.Single(await world.New().GridAsync(s => new DefinitionDiffGridProvider(s), null, ("ref", New), ("from", "2"), ("to", "4")));
        Assert.Equal((Label + "/en", "changed", "N2", "N4"), ((string)diff["pointer"]!, (string)diff["change"]!, (string)diff["from"]!, (string)diff["to"]!));

        // the open draft is in the history of the member it changes only
        var open = world.New();
        Assert.True((await open.Designer.SetTextAsync(New, Label, "N5", "متن", User)).Success);
        Assert.Equal((5, "Draft"), (await History(New)).Select(v => (v.Item1, v.Item2)).First());
        Assert.DoesNotContain(await History(Edit), v => v.Item1 == 5);
    }

    [Fact]
    public async Task The_usages_name_the_definition_that_points_there()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var row = Assert.Single(await world.New().GridAsync(s => new DefinitionUsagesGridProvider(s), null, ("ref", "core:form:board.new")));
        Assert.Equal(("page", "desk-board", "form", "page:desk-board"), ((string)row["fromKind"]!, (string)row["fromKey"]!, (string)row["role"]!, (string)row["ref"]!));
        Assert.Single(await world.New().GridAsync(s => new DefinitionUsagesGridProvider(s), null, ("toKind", "form"), ("toKey", "board.new")));
    }

    [Theory]
    [InlineData("core:form:board.new", "/")]
    [InlineData("core:form:board.new", "/fields/0")]
    [InlineData("core:flow:desk.item", "/")]
    [InlineData("core:model:desk.task", "/")]
    public async Task Every_row_of_the_editor_opens_the_value_it_shows(string reference, string pointer)
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var r = world.New();
        var rows = await r.GridAsync(s => new DefinitionPayloadGridProvider(s), null, ("ref", reference), ("pointer", pointer));
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            var value = Assert.Single(await r.Designer.ValueAsync(reference, (string)row["path"]!));
            Assert.Equal((string)row["type"]!, value.Type);
            Same(JsonNode.Parse((string)row["json"]!), JsonNode.Parse(value.Value));
        }
    }

    [Fact]
    public async Task The_difference_and_the_problems_of_a_container_open_the_part_where_it_is_edited()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        const string reference = "core:model:desk.task";
        var r = world.New();
        Assert.True((await r.Designer.SetTextAsync("core:form:task.new", "/fields/0/label", "Mine", "تگ", User)).Success);
        Assert.True((await r.Designer.SetTextAsync(reference, "/fields/0/title", "Task", "نام", User)).Success);
        Assert.True((await r.Workbench.PublishAsync(reference, User)).Success);
        var difference = (await world.New().GridAsync(s => new DefinitionUpstreamGridProvider(s), null, ("ref", reference))).ToDictionary(d => (string)d["pointer"]!, d => (string)d["openUrl"]!);
        Assert.Equal(DefinitionEditorLinks.Open("core:form:task.new", "/fields/0/label"), difference["/forms/task.new/payload/fields/0/label/en"]);
        Assert.Equal(DefinitionEditorLinks.Open(reference, "/fields/0/title"), difference["/fields/0/title/en"]);

        var broken = world.New();
        Assert.True((await broken.Designer.SetScalarAsync("core:form:task.edit", "/columns", "9", "number", User)).Success);
        var problem = (await broken.GridAsync(s => new DefinitionProblemsGridProvider(s), null, ("ref", reference))).Single(p => ((string)p["pointer"]!).EndsWith("/columns", StringComparison.Ordinal));
        Assert.Equal("/forms/task.edit/payload/columns", problem["pointer"]);
        Assert.Equal(DefinitionEditorLinks.Open("core:form:task.edit", "/"), problem["openUrl"]);
        Assert.Equal(DefinitionEditorLinks.Edit("core:form:task.edit", "/columns", DefinitionValueTypes.Number, "/"), problem["editUrl"]);
    }

    [Theory]
    [InlineData("screen", "desk.board", "form", "board.new", "/fields/0/label")]
    [InlineData("module", "desk", "form", "desk.new", "/fields/0/label")]
    public async Task A_part_leaves_and_comes_in_as_the_definition_that_holds_it(string kind, string key, string partKind, string partKey, string pointer)
    {
        var source = await HeldMemberWorld.ShippedAsync();
        var reference = $"core:{partKind}:{partKey}";
        var r = source.New();
        Assert.True((await r.Designer.SetTextAsync(reference, pointer, "Exported", "خروجی", User)).Success);
        Assert.True((await r.Workbench.PublishAsync(reference, User)).Success);
        var reader = source.New();
        var packages = new PEMS.Web.Services.DefinitionPackages(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(), reader.Definitions, reader.Db);
        var exported = await packages.CollectAsync([new(reference, null), new($"core:{kind}:{key}", null)]);
        var item = Assert.Single(exported.Items);   // once, however many of its parts are named
        Assert.Equal((kind, key, "core", 2), (item.Kind, item.Key, item.AppKey, item.VersionNumber));

        var target = await HeldMemberWorld.ShippedAsync();
        var t = target.New();
        var alone = new DefinitionPackage(DefinitionPackage.CurrentFormat, DateTime.UtcNow, [item with { Kind = partKind, Key = partKey }]);
        var problem = Assert.Single((await t.Definitions.ImportAsync(alone, User)).Errors!, e => (e.Pointer, e.Code) == ("/items/0/kind", "unknown-kind"));
        var refused = await new PEMS.Web.Services.DefinitionPackages(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(), t.Definitions, t.Db)
            .ImportAsync(new PEMS.Application.Migration.DefinitionPackageFile(null, null, new Dictionary<string, byte[]>(), alone.Items, null), User);
        Assert.False(refused.Ok);
        Assert.Contains(problem.In(persian: false), refused.Message.En, StringComparison.Ordinal);   // the reason stands in each language
        Assert.Contains(problem.In(persian: true), refused.Message.Fa, StringComparison.Ordinal);
        var whole = await reader.Definitions.ExportAsync((await reader.RowAsync(kind, key)).Id, null);
        var imported = await t.Definitions.ImportAsync(whole.Value!, User);
        Assert.True(imported.Success, imported.Errors?.FirstOrDefault()?.Message ?? imported.Code);
        var published = await target.New().Workbench.PublishAsync(reference, User);
        Assert.True(published.Success, published.Error);
        Same(await source.New().PublishedAsync(kind, key), await target.New().PublishedAsync(kind, key));

        Assert.Equal(1, Assert.Single((await packages.CollectAsync([new(reference, 1)])).Items).VersionNumber);
        Assert.False((await packages.CollectAsync([new(reference, 9)])).Ok);
        Assert.False((await packages.CollectAsync([new(reference, 1), new($"core:{kind}:{key}", 2)])).Ok);   // a package holds one version of a definition
    }
}
