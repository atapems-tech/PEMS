using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1023: a module switched off per installation (Definitions:Modules:Disabled) is hidden by its key prefix; the other modules stay on.</summary>
public sealed class ModuleSwitchTests
{
    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("supply", 1)]
    [InlineData(" Supply , erm;supply ", 2)]
    public void The_setting_is_a_list_of_module_keys(string? setting, int count)
        => Assert.Equal(count, new ModuleSwitch(setting).Disabled.Count);

    [Theory]
    [InlineData("supply", true)]
    [InlineData("supply-menu", true)]
    [InlineData("SUPPLY-routes", true)]
    [InlineData("supplyx-list", false)]
    [InlineData("services-menu", false)]
    [InlineData("", false)]
    public void A_key_belongs_to_a_switched_off_module(string key, bool hidden)
        => Assert.Equal(hidden, new ModuleSwitch("supply").IsDisabled(key));

    [Theory]
    [InlineData("/p/supply-routes", true)]
    [InlineData("/fa/p/supply-dashboard?tab=1", true)]
    [InlineData("/d/supply-audit-grid?f.id=3", true)]
    [InlineData("/f/supply-guarantee-form/7", true)]
    [InlineData("/p/services-dashboard", false)]
    [InlineData("/Supply/Index", false)]
    [InlineData(null, false)]
    public void A_link_points_at_a_switched_off_module(string? path, bool hidden)
        => Assert.Equal(hidden, new ModuleSwitch("supply").IsDisabledPath(path));

    [Fact]
    public void Nothing_is_switched_off_without_the_setting()
    {
        var modules = new ModuleSwitch(null);
        Assert.False(modules.Any);
        Assert.False(modules.IsDisabled("supply-menu"));
        Assert.False(modules.IsDisabledPath("/p/supply-routes"));
    }

    [Fact]
    public async Task The_store_hides_the_definitions_of_a_switched_off_module()
    {
        var store = new ModuleSwitchDefinitionStore(new ListStore("supply-menu", "services-menu", "supply"), new ModuleSwitch("supply"));

        Assert.Null(await store.GetPublishedAsync("menu", "supply-menu"));
        Assert.NotNull(await store.GetPublishedAsync("menu", "services-menu"));
        Assert.Equal(new[] { "services-menu" }, (await store.ListPublishedAsync("menu")).Select(d => d.Key));
    }

    [Fact]
    public async Task The_store_passes_everything_through_when_no_module_is_switched_off()
    {
        var store = new ModuleSwitchDefinitionStore(new ListStore("supply-menu", "services-menu"), new ModuleSwitch(""));

        Assert.NotNull(await store.GetPublishedAsync("menu", "supply-menu"));
        Assert.Equal(2, (await store.ListPublishedAsync("menu")).Count);
    }

    private sealed class ListStore(params string[] keys) : IDefinitionStore
    {
        private static PublishedDefinition Make(string kind, string key) => new(kind, key, "core", 1, "{}", "h");

        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<PublishedDefinition?>(keys.Contains(key) ? Make(kind, key) : null);

        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(keys.Select(k => Make(kind, k)).ToList());
    }
}
