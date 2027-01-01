using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1023: a module switched off per installation is hidden by its key prefix; the other modules stay on. SCRUM-1030: the switch is the module definition (enabled), read from the store, not a setting.</summary>
public sealed class ModuleSwitchTests
{
    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("supply", 1)]
    [InlineData(" Supply , erm;supply ", 2)]
    [InlineData("admin, supply", 1)]   // SCRUM-1254: the system module is never switched off
    public void The_setting_is_a_list_of_module_keys(string? setting, int count)
        => Assert.Equal(count, new ModuleSwitch(setting).Disabled.Count);

    [Theory]
    [InlineData("supply", true)]
    [InlineData("supply-menu", true)]
    [InlineData("SUPPLY-routes", true)]
    [InlineData("supplyx-list", false)]
    [InlineData("services-menu", false)]
    [InlineData("", false)]
    [InlineData("supply.vendor", true)]          // SCRUM-1254: a model m.x
    [InlineData("supply.vendor.board", true)]    // a screen of a model m.x.s
    [InlineData("supply.home", true)]            // a module screen m.s
    [InlineData("supply.vendor._detail", true)]  // SCRUM-1258: a derived page of a model
    [InlineData("supplyx.vendor", false)]
    [InlineData("services.vendor", false)]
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
    [InlineData("/supply", true)]                   // SCRUM-1254: the slug addresses of a module (SCRUM-1258)
    [InlineData("/supply/vendor", true)]
    [InlineData("/supply/vendor/new", true)]
    [InlineData("/supply/vendor/7/edit?tab=2", true)]
    [InlineData("/supply/home", true)]
    [InlineData("/api/v1/supply/vendor/7", true)]
    [InlineData("/p/supply.vendor", true)]
    [InlineData("/services/vendor", false)]
    [InlineData("/api/v1/services/vendor", false)]
    [InlineData("/supplyx/vendor", false)]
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

    [Fact]
    public void A_module_is_off_only_when_its_definition_says_enabled_false()
    {
        var defs = new[]
        {
            new PublishedDefinition("module", "supply", "core", 1, """{ "enabled": false }""", "h"),
            new PublishedDefinition("module", "KM", "core", 1, """{ "enabled": false }""", "h"),
            new PublishedDefinition("module", "services", "core", 1, """{ "enabled": true }""", "h"),
            new PublishedDefinition("module", "erm", "core", 1, "{}", "h"),
        };
        Assert.Equal(new[] { "supply", "km" }, ModuleSwitch.DisabledOf(defs));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    [InlineData("1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_module_that_ships_off_stays_on_where_its_earlier_feature_switch_is_true(string? value, bool on)   // SCRUM-1066: enabledFrom
    {
        var defs = new[] { new PublishedDefinition("module", "supply", "core", 1, """{ "enabled": false, "enabledFrom": "Features:Supply:Enabled" }""", "h") };
        Assert.Equal(on, ModuleSwitch.DisabledOf(defs, name => name == "Features:Supply:Enabled" ? value : null).Count == 0);
        Assert.Equal(new[] { "supply" }, ModuleSwitch.DisabledOf(defs));   // no settings to read: the definition decides
    }

    [Fact]
    public void Only_a_feature_switch_is_ever_read()
    {
        var asked = new List<string>();
        var defs = new[] { new PublishedDefinition("module", "supply", "core", 1, """{ "enabled": false, "enabledFrom": "Other:Setting" }""", "h") };
        Assert.Equal(new[] { "supply" }, ModuleSwitch.DisabledOf(defs, name => { asked.Add(name); return "true"; }));
        Assert.Empty(asked);
    }

    [Fact]
    public async Task The_switch_is_read_from_the_module_definitions_and_a_module_definition_is_never_hidden()
    {
        var inner = new ModuleStore(new() { ["supply"] = false, ["services"] = true }, "supply-menu", "services-menu");
        var modules = new ModuleSwitch();
        var store = new ModuleSwitchDefinitionStore(inner, modules);

        Assert.Null(await store.GetPublishedAsync("menu", "supply-menu"));
        Assert.NotNull(await store.GetPublishedAsync("menu", "services-menu"));
        Assert.Equal(new[] { "supply" }, modules.Disabled);
        Assert.NotNull(await store.GetPublishedAsync("module", "supply"));   // so an administrator can switch it on again
        Assert.Equal(2, (await store.ListPublishedAsync("module")).Count);

        inner.Modules["supply"] = true;   // an administrator published enabled: true
        Assert.Null(await store.GetPublishedAsync("menu", "supply-menu"));   // the read list is still fresh
        modules.Changed();
        Assert.NotNull(await store.GetPublishedAsync("menu", "supply-menu"));
        Assert.False(modules.Any);
        Assert.Equal(3, inner.ModuleReads);   // the first use, the list of module definitions itself, and after the change
    }

    [Theory]
    [InlineData("""{ "enabled": true }""", true)]
    [InlineData("""{ "enabled": false }""", true)]
    [InlineData("""{}""", false)]
    [InlineData("""{ "enabled": "no" }""", false)]
    [InlineData("""{ "enabled": true, "color": "red" }""", false)]
    [InlineData("""{ "enabled": true, "order": 2, "license": "km" }""", true)]   // SCRUM-1252: a module of the redesign
    [InlineData("""{ "enabled": true, "order": -1 }""", false)]
    [InlineData("""{ "enabled": false, "enabledFrom": "Features:Supply:Enabled" }""", true)]
    [InlineData("""{ "enabled": false, "enabledFrom": "Other:Setting" }""", false)]
    [InlineData("""{ "enabled": false, "enabledFrom": true }""", false)]
    public void A_module_definition_has_only_enabled(string payload, bool valid)
        => Assert.Equal(valid, new ModuleDefinitionKind().Validate(payload, new DefinitionLimits()).Count == 0);

    [Fact]
    public async Task A_fixed_list_never_reads_the_store()
    {
        var inner = new ModuleStore(new() { ["services"] = false }, "services-menu");
        var store = new ModuleSwitchDefinitionStore(inner, new ModuleSwitch("supply"));
        Assert.NotNull(await store.GetPublishedAsync("menu", "services-menu"));
        Assert.Equal(0, inner.ModuleReads);
    }

    // SCRUM-1417: the module that holds or lists a definition decides, not how its key starts
    [Fact]
    public async Task A_definition_is_hidden_with_the_module_it_belongs_to()
    {
        PublishedDefinition Make(string kind, string key, string? module, string payload = "{}") => new(kind, key, "core", 1, payload, "h") { Module = module };
        var modules = new ModuleSwitch();
        var store = new ModuleSwitchDefinitionStore(new HeldStore(
            Make("module", "letters", null, """{ "enabled": false }"""), Make("module", "core", null, """{ "enabled": true }"""),
            Make("page", "inbox", "letters"), Make("screen", "core.outbox", "letters"), Make("model", "core.letter", "letters"),
            Make("page", "letters-help", "core"), Make("model", "letters.stamp", "core"), Make("page", "letters-old", null)), modules);

        Assert.Equal(["letters-help"], (await store.ListPublishedAsync("page")).Select(d => d.Key));
        Assert.Null(await store.GetPublishedAsync("page", "inbox"));
        Assert.NotNull(await store.GetPublishedAsync("model", "letters.stamp"));
        foreach (var hidden in new[] { "/p/inbox", "/fa/p/inbox?tab=1", "/core/outbox", "/core/letter/7/edit", "/api/v1/core/letter/7", "/d/core.letter.list", "/p/letters-old" })
            Assert.True(modules.IsDisabledPath(hidden), hidden);
        foreach (var open in new[] { "/p/letters-help", "/letters/stamp", "/letters/stamp/7", "/d/letters.stamp.list", "/core/other", "/Letters/Index" })
            Assert.False(modules.IsDisabledPath(open), open);
    }

    private sealed class HeldStore(params PublishedDefinition[] held) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(held.FirstOrDefault(d => d.Kind == kind && d.Key == key));

        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(held.Where(d => d.Kind == kind).ToList());
    }

    private sealed class ModuleStore(Dictionary<string, bool> modules, params string[] keys) : IDefinitionStore
    {
        public Dictionary<string, bool> Modules { get; } = modules;
        public int ModuleReads;
        private static PublishedDefinition Make(string kind, string key, string payload = "{}") => new(kind, key, "core", 1, payload, "h");

        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<PublishedDefinition?>(kind == ModuleSwitch.Kind
                ? (Modules.TryGetValue(key, out var on) ? Make(kind, key, on ? """{ "enabled": true }""" : """{ "enabled": false }""") : null)
                : keys.Contains(key) ? Make(kind, key) : null);

        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
        {
            if (kind != ModuleSwitch.Kind) return Task.FromResult<IReadOnlyList<PublishedDefinition>>(keys.Select(k => Make(kind, k)).ToList());
            ModuleReads++;
            return Task.FromResult<IReadOnlyList<PublishedDefinition>>(Modules.Select(m => Make(kind, m.Key, m.Value ? """{ "enabled": true }""" : """{ "enabled": false }""")).ToList());
        }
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
