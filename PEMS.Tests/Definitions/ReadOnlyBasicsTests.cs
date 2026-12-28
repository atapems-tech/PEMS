using System.Text.Json.Nodes;
using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1456: the basics of a shipped definition stand in the editor with the reason and without a way to change them; everything else keeps its
/// own.</summary>
public sealed class ReadOnlyBasicsTests
{
    private const string User = "tester", Platform = "core.role", Erp = "supply.purchase-order", Other = "correspondence.letter";

    private static async Task<DefinitionService> PublishedAsync(string kind, string key)
    {
        var registry = new PemsComponentRegistry();
        var db = new DefinitionTestWorld().NewContext();
        var store = new DefinitionStore(db, new MemoryCache(new MemoryCacheOptions()));
        var service = new DefinitionService(db, ShippedKinds.Build(registry, new ComponentManifestCatalog(registry)), new DefinitionLimits(), store, null, null,
            ShippedPackageWorld.ModelChecks(store));
        var payload = JsonNode.Parse(ShippedDefinitions.ContainerText(kind, key))!["payload"]!.ToJsonString();
        var made = await service.CreateAsync(new CreateDefinition(kind, key, "core", """{"en":"Trial","fa":"آزمایش"}""", null, payload, "shipped"), User);
        Assert.True(made.Success);
        var id = made.Value!.Summary.Id;
        var valid = await service.ValidateAsync(id, (await service.GetDraftAsync(id)).Value!.Info.Revision, User);
        Assert.True(valid.Success, string.Join("; ", valid.Errors?.Select(e => $"{e.Pointer} {e.Message}") ?? []));
        Assert.True((await service.PublishAsync(id, valid.Value!.Info.Revision, User)).Success);
        return service;
    }

    private static string Stored(string kind, string key) => $"core:{kind}:{key}{ServedDefinitions.StoredMark}";

    private static async Task<(JsonObject Root, ReadOnlyPlaces Places)> ShownAsync(DefinitionService service, string reference)
    {
        var served = (await ServedDefinitions.FindAsync(service, reference))!;
        var shown = (await ServedDefinitions.CurrentAsync(service, served))!;
        return (shown.Root!, ReadOnlyPlaces.Of(served, shown));
    }

    [Theory]
    [InlineData("model", Platform, "/model/slug", "/access")]
    [InlineData("model", Erp, "/model/slug", "/storage/adopt/entity")]
    [InlineData("model", Other, "/model/slug", "/model/module")]
    [InlineData("flow", Erp, "/flow/slug", "/flow/model")]
    public async Task The_basics_are_shown_with_a_lock_and_the_reason_in_both_languages(string kind, string key, params string[] basics)
    {
        var service = await PublishedAsync(kind, key);
        var studio = new DefinitionStudio(service, new FieldTypeChangesOfNone());
        var (en, fa) = (await studio.ReadOnlyPartsAsync(Stored(kind, key), null, "en"), await studio.ReadOnlyPartsAsync(Stored(kind, key), null, "fa"));
        foreach (var basic in basics) Assert.Contains(en, c => c.Key == basic);
        Assert.All(en, c => Assert.True(c is { Icon: "bi-lock", Muted: true }
            && c.Subtitle.StartsWith("This part cannot be changed: ", StringComparison.Ordinal), c.ToString()));
        Assert.All(fa, c => Assert.StartsWith("این بخش تغییر نمی‌کند: ", c.Subtitle));
        Assert.Equal(key == Platform, en.Any(c => c.Key == "/access"));   // who sees a business record is the administrator's choice
        Assert.Equal(key == Platform ? 1 : 0, (await studio.ReadOnlyPartsAsync(Stored(kind, key), "/access", "en")).Count);
    }

    [Theory]
    [InlineData(Platform, true)]
    [InlineData(Erp, false)]
    [InlineData(Other, false)]
    public async Task A_read_only_part_has_no_edit_way_in_the_general_editor_and_every_other_part_has(string key, bool platform)
    {
        var service = await PublishedAsync("model", key);
        var (root, places) = await ShownAsync(service, Stored("model", key));
        Dictionary<string, Dictionary<string, object?>> Rows(string at)
            => DefinitionPayloadGridProvider.Rows(Stored("model", key), at, JsonPointer.Resolve(root, at), [], null, places)
            .Cast<Dictionary<string, object?>>().ToDictionary(r => (string)r["index"]!);
        void Locked(Dictionary<string, object?> row, bool locked)
        {
            Assert.Equal(locked, (string)row["readOnly"]! != "");
            Assert.Equal(locked, (string)row["editUrl"]! == "" && (string)row["jsonUrl"]! == "");
        }

        var head = Rows("/model");
        Locked(head["slug"], true);
        Locked(head["titleField"], false);
        var field = Rows("/fields/0");
        Locked(field["slug"], platform);
        Assert.All(field.Values.Where(r => (string)r["index"]! is not ("slug" or "type" or "target")), r => Assert.Equal("", (string)r["readOnly"]!));

        var slug = (string)root["fields"]![0]!["slug"]!;
        var form = (await new KindDesigner(service).SlugItemAsync("core:model:" + key, "fields", slug, null, "en")).Single();
        Assert.Equal(platform, form.FixedReason != "");
        Assert.Equal(platform ? form.Type : "", form.FixedType);
    }

    [Fact]
    public async Task A_draft_that_changes_a_basic_is_refused_when_it_is_saved_and_another_change_is_not()
    {
        var service = await PublishedAsync("model", Platform);
        var designer = new KindDesigner(service);
        var row = (await ((IDefinitionService)service).FindAsync("core", "model", Platform))!;
        var id = row.Id;
        var (root, _) = await ShownAsync(service, Stored("model", Platform));
        var draft = await service.CreateDraftAsync(id, null, row.Revision, User);
        foreach (var pointer in new[] { "/model/slug", "/access/everyone" })
        {
            var changed = (JsonObject)root.DeepClone();
            var (section, name) = (JsonPointer.Segments(pointer)[0], JsonPointer.Segments(pointer)[1]);
            changed[section]![name] = "changed";
            var refused = await service.SaveDraftAsync(id, changed.ToJsonString(), null, draft.Value!.Info.Revision, User);
            Assert.False(refused.Success);
            Assert.All(refused.Errors!, e => Assert.StartsWith("This part cannot be changed: ", e.Message));
            Assert.All(refused.Errors!, e => Assert.StartsWith("این بخش تغییر نمی‌کند: ", e.MessageFa));
        }

        // the form of a field of the product sends no type: the texts are saved, the type stays
        var slug = (string)root["fields"]![0]!["slug"]!;
        var (saved, error) = await designer.SaveModelFieldAsync("core:model:" + Platform, slug, slug, "Label", "برچسب", null, "256", null, null, null, null,
            null, null, null, null, null, null, User);
        Assert.True(saved, error);
    }

    private sealed class FieldTypeChangesOfNone : PEMS.Application.Interfaces.IFieldTypeChanges
    {
        public Task<List<PEMS.Application.Interfaces.FieldTypeChange>> TypeChangeAsync(string reference, string field, string type,
            string? maxLength, string? precision,
            string? scale, string? target) => Task.FromResult<List<PEMS.Application.Interfaces.FieldTypeChange>>([]);
    }

    // ---------------------------------------------------------------- choices and access of another model (synthetic)

    private const string Borrowing = """
        { "access": { "of": "shop.customer" },
          "fields": [ { "slug": "size", "type": "choice", "title": { "en": "Size", "fa": "اندازه" }, "choices": "shop.item.size" } ] }
        """;

    [Fact]
    public async Task Choices_named_by_another_field_are_kept_and_changed_only_there()
    {
        const string model = "core:model:shop.order";
        var world = await DefinitionStudioTests.NewAsync(("model", Borrowing));
        var form = (await world.Designer.SlugItemAsync(model, "fields", "size")).Single();
        Assert.Equal(("shop.item.size", "shop", "item", "size", ""), (form.ChoicesOf, form.ChoicesModule, form.ChoicesModel, form.ChoicesField, form.Choices));

        Task<(bool Success, string? Error)> SaveAsync(string? choices)
            => world.Designer.SaveModelFieldAsync(model, "size", "size", "Format", "قالب", "choice", null, null, null, null, null, null, null, null, null,
                null, null, User, choices);
        Assert.True((await SaveAsync(null)).Success);
        Assert.True((await SaveAsync("")).Success);
        Assert.False((await SaveAsync("Small | کوچک | small")).Success);
        var refused = await world.Designer.SaveModelChoiceAsync(model, "size", null, null, "Small", "کوچک", User);
        Assert.Contains("shop.item.size", refused.Error);
        var field = (await world.DraftAsync("model"))["fields"]![0]!;
        Assert.Equal(("Format", "shop.item.size"), ((string?)field["title"]!["en"], (string?)field["choices"]));
    }

    [Fact]
    public async Task A_borrowed_access_names_its_model_and_an_own_one_names_none()
    {
        var world = await DefinitionStudioTests.NewAsync(("model", Borrowing));
        var source = Assert.Single(await world.Studio.AccessSourceAsync("core:model:shop.order", "en"));
        Assert.Equal(("shop.customer", "shop"), (source.Key, source.Module));
        var own = await DefinitionStudioTests.NewAsync(("model", """{ "fields": [] }"""));
        Assert.Empty(await own.Studio.AccessSourceAsync("core:model:shop.order", "en"));
    }

    [Fact]
    public async Task The_fields_every_record_has_are_the_system_columns_of_the_engine()
    {
        var world = await DefinitionStudioTests.NewAsync();
        var (en, fa) = (await world.Studio.BasicFieldsAsync("en"), await world.Studio.BasicFieldsAsync("fa"));
        Assert.Equal(Slug.SystemColumns, en.Select(c => c.Key));
        Assert.All(en.Zip(fa), pair => Assert.True(pair.First.Title != pair.Second.Title && pair.First.Subtitle != pair.Second.Subtitle, pair.First.Title));
        Assert.All(en, c => Assert.False(c.Title.StartsWith(c.Key, StringComparison.Ordinal), c.Title));   // each has a name of its own
    }
}
