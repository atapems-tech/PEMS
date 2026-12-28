using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The access and the choices a model takes from another by naming it; tools/unify/test_borrowed_parts.py asks the tool the same.</summary>
public class BorrowedModelPartsTests
{
    private const string Order = """
        { "fields": [ { "slug": "priority", "type": "choice", "title": { "fa": "اولویت", "en": "Priority" }, "choices": [ { "slug": "low", "title": { "fa": "کم", "en": "Low" } } ] } ],
          "everyone": [ "read" ], "rowAccess": { "default": "none", "rules": [ { "permission": "Shop.View" } ] } }
        """;

    private const string Line = """
        { "fields": [ { "slug": "urgency", "type": "choice", "title": { "fa": "فوریت", "en": "Urgency" }, "choices": "shop.order.priority" } ], "accessOf": "shop.order" }
        """;

    private static JsonObject O(string json) => JsonNode.Parse(json)!.AsObject();

    private static Func<string, JsonObject?> Models(string order = Order) => key => key == "shop.order" ? O(order) : null;

    private static BorrowedPartsStore Store(string line, string order = Order) => new(new Held(
        new PublishedDefinition("model", "shop.order", "core", 1, order, "h1"), new PublishedDefinition("model", "shop.line", "core", 1, line, "h2")));

    [Fact]
    public void Access_and_choices_come_from_the_named_model()
    {
        var whole = BorrowedModelParts.Whole(O(Line), Models());
        var type = ModelRecords.Parse("shop", "line", whole);
        Assert.Equal("Shop.View", Assert.Single(type.RowAccess!).Permission);
        Assert.Null(type.ReadPermission);
        Assert.Equal("low", Assert.Single(type.Field("urgency")!.Choices!).Value);
        Assert.Empty(new ModelDefinitionKind().Validate(whole.ToJsonString(), new DefinitionLimits()));
        Assert.Empty(new ModelDefinitionKind().Validate(Line, new DefinitionLimits()));
    }

    [Fact]
    public void What_the_model_says_itself_comes_first()
    {
        var whole = BorrowedModelParts.Whole(O("""{ "fields": [], "accessOf": "shop.order", "everyone": [ "read", "edit" ] }"""), Models());
        Assert.Equal(2, whole["everyone"]!.AsArray().Count);
        Assert.NotNull(whole["rowAccess"]);
    }

    [Theory]
    [InlineData("""{ "fields": [], "accessOf": "shop.gone", "everyone": [ "read", "edit" ] }""", Order)]
    [InlineData("""{ "fields": [], "accessOf": "shop.order", "everyone": [ "read", "edit" ] }""", """{ "fields": [], "accessOf": "shop.other", "everyone": [ "read" ] }""")]
    public void Access_of_a_model_that_does_not_say_it_is_no_access(string line, string order)
    {
        var whole = BorrowedModelParts.Whole(O(line), Models(order));
        var type = ModelRecords.Parse("shop", "line", whole);
        Assert.Empty(type.RowAccess!);
        Assert.False(type.RowAccessDefaultAll);
        Assert.Empty(type.Everyone);
        Assert.Equal("shop.line.read", type.ReadPermission);
    }

    [Theory]
    [InlineData("""{ "fields": [], "accessOf": "shop.gone" }""", "/accessOf")]
    [InlineData("""{ "fields": [], "accessOf": "shop.line" }""", "/accessOf")]
    [InlineData("""{ "fields": [ { "slug": "a", "choices": "shop.order.gone" } ] }""", "/fields/0/choices")]
    [InlineData("""{ "fields": [ { "slug": "a", "choices": "other.order.priority" } ] }""", "/fields/0/choices")]
    public void A_name_that_leads_nowhere_is_refused_at_its_place(string line, string at)
        => Assert.Equal(at, Assert.Single(BorrowedModelParts.Problems("shop.line", O(line), Models())).Pointer);

    [Fact]
    public async Task The_store_gives_the_whole_model_and_a_hash_that_follows_the_other_one()
    {
        var (one, changed) = (await Store(Line).GetPublishedAsync("model", "shop.line"), await Store(Line, Order.Replace("Shop.View", "Shop.Other")).ListPublishedAsync("model"));
        Assert.Contains("Shop.View", one!.PayloadJson);
        Assert.Equal(Line, one.StoredJson);
        Assert.Equal("h2:h1", one.ContentHash);
        Assert.Contains("Shop.Other", changed.Single(d => d.Key == "shop.line").PayloadJson);
        Assert.Null((await Store(Line).GetPublishedAsync("model", "shop.order"))!.StoredJson);
    }

    [Fact]
    public async Task A_status_field_gives_the_statuses_of_its_flow()
    {
        const string order = """
            { "fields": [ { "slug": "state", "type": "status" } ], "adopt": { "columns": { "state": { "values": { "open": "Open" } } } } }
            """;
        const string flow = """
            { "statuses": [ { "slug": "open", "title": { "fa": "باز", "en": "Open" } }, { "slug": "closed", "title": { "fa": "بسته", "en": "Closed" } } ] }
            """;
        const string line = """
            { "fields": [ { "slug": "to-state", "type": "text", "title": { "fa": "به", "en": "To" }, "choices": "shop.order.state" },
                { "slug": "kind", "type": "text", "title": { "fa": "نوع", "en": "Kind" }, "choices": "used" } ] }
            """;
        var store = new BorrowedPartsStore(new Held(new PublishedDefinition("model", "shop.order", "core", 1, order, "h1"),
            new PublishedDefinition("model", "shop.line", "core", 1, line, "h2"),
            new PublishedDefinition(SlugKinds.Workflow, "shop.order", "core", 1, flow, "h3")));
        var whole = (await store.GetPublishedAsync("model", "shop.line"))!;
        Assert.Equal("h2:h1h3", whole.ContentHash);
        var type = ModelRecords.Parse("shop", "line", O(whole.PayloadJson));
        Assert.Equal(["Open", "closed"], type.Field("to-state")!.Choices!.Select(c => c.Value));
        Assert.Null(type.Field("kind")!.Choices);
        Assert.Empty(new ModelDefinitionKind().Validate(whole.PayloadJson, new DefinitionLimits()));
        var kind = ModelInfo.From(whole)!.Field("kind")!;
        Assert.Equal(("text", "shop.line.kind.options"), ((string?)ModelDefaults.FormField(kind, "shop.line")!["kind"],
            (string?)ModelDefaults.FormField(kind, "shop.line")!["optionsFrom"]));
    }

    [Fact]
    public async Task A_change_that_breaks_the_models_that_take_the_part_is_refused()
    {
        var check = new BorrowedPartsCheck(Store(Line), EntityCatalog.Default());
        Assert.Empty(await check.CheckAsync("core", "shop.order", Order));
        var error = Assert.Single(await check.CheckAsync("core", "shop.order", """{ "fields": [] }"""));
        Assert.Contains("shop.line", error.Message);
    }

    private sealed class Held(params PublishedDefinition[] definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));

        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }
}
