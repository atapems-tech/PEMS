using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1302 (E1-A3 rest of SCRUM-1250, A12): a singleton settings model. Synthetic data only.</summary>
public sealed class ModelSingletonTests
{
    private const string Settings = """
        { "singleton": true, "fields": [ { "slug": "reorder", "type": "bool", "title": { "fa": "سفارش مجدد", "en": "Reorder" } } ] }
        """;

    private static Task<bool> Model(string key) => Task.FromResult(key == "stock.settings");
    private static Task<(bool, bool)> NoScreen(string key) => Task.FromResult((false, false));

    [Fact]
    public async Task The_address_opens_the_newest_active_row_or_the_create_form()
    {
        var segments = ModelAddresses.Segments("/stock/settings")!;
        Assert.Equal("/f/stock.settings/7", await ModelAddresses.RewriteAsync(segments, Model, NoScreen, null, _ => Task.FromResult<(bool, int?)>((true, 7))));
        Assert.Equal("/f/stock.settings", await ModelAddresses.RewriteAsync(segments, Model, NoScreen, null, _ => Task.FromResult<(bool, int?)>((true, null))));
        Assert.Equal("/p/stock.settings", await ModelAddresses.RewriteAsync(segments, Model, NoScreen, null, _ => Task.FromResult<(bool, int?)>((false, null))));
        Assert.Equal("/f/stock.settings/7", await ModelAddresses.RewriteAsync(ModelAddresses.Segments("/stock/settings/7/edit")!, Model, NoScreen, null, _ => Task.FromResult<(bool, int?)>((true, 3))));
    }

    [Fact]
    public void A_second_active_row_is_refused_by_a_synthesized_counts_rule()
    {
        var type = ModelRecords.Parse("stock", "settings", Settings);
        Assert.True(type.Singleton);
        var rule = Assert.Single(type.Rules!);
        var count = Assert.Single(rule.Counts);
        Assert.Equal("stock.settings", count.RecordType);
        Assert.True((bool)count.Where!["is-active"]!);
        var values = new Dictionary<string, object?> { ["reorder"] = true };
        var none = new Dictionary<string, IReadOnlyDictionary<string, object?>>();
        Assert.Same(rule, RecordRules.Broken(type.Rules!, values, none, new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>> { [rule] = new Dictionary<string, object?> { ["active"] = 1d } }, DateTime.Today));
        Assert.Null(RecordRules.Broken(type.Rules!, values, none, new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>> { [rule] = new Dictionary<string, object?> { ["active"] = 0d } }, DateTime.Today));
        Assert.Empty(new ModelDefinitionKind().Validate(Settings, new DefinitionLimits()));
    }

    [Fact]
    public void A_singleton_with_a_workflow_is_refused()
    {
        var withFlow = Settings.Replace("\"singleton\": true,", "\"singleton\": true, \"workflow\": \"approval\",", StringComparison.Ordinal);
        Assert.Contains(new ModelDefinitionKind().Validate(withFlow, new DefinitionLimits()), e => e.Pointer == "/singleton" && e.Code == "overlap");
    }
}
