using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: a limit below the one it must reach is refused where it is entered, with one rule for all models (core.in-order); else a level or a range nobody can reach is saved without a word.</summary>
public sealed class LimitsInOrderShippedTests
{
    [Theory]
    [InlineData("ai.confidence-setting", "medium", "high")]
    [InlineData("assets.inspection", "lower-limit", "upper-limit")]
    [InlineData("corp-strategy.limits", "matrix-average-from", "matrix-strong-from")]
    [InlineData("corp-strategy.settings", "near-threshold", "achieved-threshold")]
    [InlineData("erm.criteria", "medium-from", "high-from")]
    [InlineData("erm.limits", "audit-good-from", "audit-very-good-from")]
    [InlineData("km.limits", "years-first-under", "years-second-up-to")]
    [InlineData("maintenance.evaluation-limit", "low-value", "high-value")]
    [InlineData("reliability.condition-point", "alarm-low", "alarm-high")]
    [InlineData("permits.gas-limit", "min-value", "max-value")]
    [InlineData("reliability.settings", "criticality-b-from", "criticality-a-from")]
    [InlineData("reliability.settings", "weibull-early-below", "weibull-wear-above")]
    [InlineData("supply.settings", "grade-c-from", "grade-b-from")]
    [InlineData("supply.vendor-risk-settings", "medium-from", "high-from")]
    [InlineData("work.settings", "risk-high-from", "risk-critical-from")]
    public void A_limit_is_not_below_the_lower_one(string model, string low, string high)
    {
        Assert.Equal(high, Broken(model, new() { [low] = 3m, [high] = 2m }));
        Assert.Null(Broken(model, new() { [low] = 2m, [high] = 2m }));
        Assert.Null(Broken(model, new() { [low] = 2m, [high] = null }));   // an open range
    }

    [Theory]
    [InlineData("corp-strategy.limits")]
    [InlineData("erm.limits")]
    [InlineData("km.limits")]
    [InlineData("reliability.settings")]
    [InlineData("supply.settings")]
    [InlineData("work.settings")]
    public void The_delivered_limits_are_in_order(string model)
        => Assert.Null(Broken(model, RecordRules.Unsaved(Type(model))!.ToDictionary(v => v.Key, v => v.Value)));

    [Fact]
    public void The_refusal_names_the_lower_limit()
    {
        var broken = RecordRules.Broken(Type("work.settings").Rules!, new Dictionary<string, object?> { ["risk-medium-from"] = 12m, ["risk-high-from"] = 10m },
            new Dictionary<string, IReadOnlyDictionary<string, object?>>(), new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>(), DateTime.Today)!;
        Assert.Contains("12", RecordRules.MessageOf(broken).Texts["en"], StringComparison.Ordinal);
    }

    private static RecordModel Type(string key) => ModelRecords.Parse(key.Split('.')[0], key.Split('.')[1], ShippedDefinitions.Payload("model", key));

    private static string? Broken(string model, Dictionary<string, object?> row)
        => RecordRules.Broken(Type(model).Rules!, row, new Dictionary<string, IReadOnlyDictionary<string, object?>>(), new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>(), DateTime.Today)?.Field;
}
