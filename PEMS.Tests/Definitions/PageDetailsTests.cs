using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1241: a list page holds its details page as a block; <c>{key}-details</c> is served from it unless a page of that key is stored.</summary>
public class PageDetailsTests
{
    private const string List = """{"layout":"list-page","template":"entity-list","args":{"id":"things"},"details":{"title":{"en":"Thing","fa":"مورد"},"payload":{"layout":"detail-page","route":"things-details","regions":{}}}}""";

    private static RoutedDefinitionStore Routed(params PublishedDefinition[] all)
        => new(new DefinitionOwnership(), new Dictionary<DefinitionOwner, IDefinitionStore> { [DefinitionOwner.Database] = new Store(all) });

    [Fact]
    public async Task A_details_page_that_is_not_stored_is_served_from_its_list_page()
    {
        var store = Routed(new PublishedDefinition("page", "things", "core", 3, List, "h1", "{}"));
        var details = await store.GetPublishedAsync("page", "things-details");
        Assert.NotNull(details);
        Assert.Equal("things-details", details!.Key);
        Assert.Contains("\"detail-page\"", details.PayloadJson);
        Assert.Contains("\"Thing\"", details.TitleJson);
        Assert.NotEqual("h1", details.ContentHash);   // its own render plan
        Assert.Contains(await store.ListPublishedAsync("page"), d => d.Key == "things-details");   // the route rule and the menus see it
    }

    [Fact]
    public async Task A_stored_details_page_wins_over_the_block()
    {
        var stored = new PublishedDefinition("page", "things-details", "core", 1, """{"layout":"detail-page","regions":{}}""", "h2");
        var store = Routed(new PublishedDefinition("page", "things", "core", 3, List, "h1"), stored);
        Assert.Same(stored, await store.GetPublishedAsync("page", "things-details"));
        Assert.Single(await store.ListPublishedAsync("page"), d => d.Key == "things-details");
    }

    [Fact]
    public async Task Without_a_block_or_a_list_page_there_is_no_details_page()
    {
        var store = Routed(new PublishedDefinition("page", "things", "core", 1, """{"layout":"list-page","regions":{}}""", "h1"));
        Assert.Null(await store.GetPublishedAsync("page", "things-details"));
        Assert.Null(await store.GetPublishedAsync("page", "others-details"));
        Assert.Null(await store.GetPublishedAsync("form", "things-details"));
        Assert.False(PageDetails.TryListKey("-details", out _));
    }

    private sealed class Store(params PublishedDefinition[] all) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(all.FirstOrDefault(d => d.Kind == kind && d.Key == key));

        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(all.Where(d => d.Kind == kind).ToList());
    }
}
