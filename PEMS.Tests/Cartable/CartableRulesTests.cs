using PEMS.Application.Common;
using PEMS.Application.DTOs;

namespace PEMS.Tests.Cartable;

/// <summary>قواعد خالص کارتابل: پوشه‌ها، درخت برچسب، تفویض، مسیریابی خودکار، تنظیمات و فیلتر تاریخچه‌ی گردش.</summary>
public class CartableRulesTests
{
    // ------------------------------------------------------------------ folders
    [Theory]
    [InlineData("INBOX", "inbox")]
    [InlineData(" trash ", "trash")]
    [InlineData("all", "all")]
    [InlineData("nonsense", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Folders_NormalizeAcceptsOnlyKnownKeys(string? input, string? expected) => Assert.Equal(expected, LetterFolders.Normalize(input));

    [Fact]
    public void TagTree_DescendantsAndVisibility()
    {
        var nodes = new[] { new TagTreeRules.Node(1, null, null, true), new TagTreeRules.Node(2, 1, null, true), new TagTreeRules.Node(3, 2, null, true), new TagTreeRules.Node(4, null, null, true) };
        Assert.Equal(new[] { 1, 2, 3 }, TagTreeRules.DescendantsAndSelf(1, nodes).OrderBy(x => x));
        Assert.True(TagTreeRules.IsVisibleTo(null, 5));
        Assert.True(TagTreeRules.IsVisibleTo(5, 5));
        Assert.False(TagTreeRules.IsVisibleTo(5, 6));
        Assert.False(TagTreeRules.IsVisibleTo(5, null));
    }

    // ------------------------------------------------------------------ routing
    private static readonly LetterRoutingFacts Facts = new("Incoming", "Urgent", "Request", 5, 2, "ACME Petrochemical Co.", "Pump P-101 datasheet revision");

    [Fact]
    public void Routing_RuleWithoutConditionsNeverMatches()
        => Assert.False(LetterRoutingRuleEvaluator.Matches(new LetterRoutingCondition(null, null, null, null, null, null, null), Facts));

    [Fact]
    public void Routing_AllFilledConditionsMustHold_CaseInsensitive()
    {
        Assert.True(LetterRoutingRuleEvaluator.Matches(new LetterRoutingCondition("incoming", "URGENT", null, 5, null, "acme", "datasheet"), Facts));
        Assert.False(LetterRoutingRuleEvaluator.Matches(new LetterRoutingCondition("Incoming", "Low", null, null, null, null, null), Facts));
        Assert.False(LetterRoutingRuleEvaluator.Matches(new LetterRoutingCondition(null, null, null, 6, null, null, null), Facts));
        Assert.False(LetterRoutingRuleEvaluator.Matches(new LetterRoutingCondition(null, null, null, null, null, "other co", null), Facts));
        Assert.True(LetterRoutingRuleEvaluator.Matches(new LetterRoutingCondition(null, null, null, null, 2, null, null), Facts));
    }

    // ------------------------------------------------------------------ workflow history
    private static List<LetterTimelineEventDto> Events() => new()
    {
        new() { EventDate = new DateTime(2026, 1, 1), EventType = "Created", ActorEmployeeId = 1 },
        new() { EventDate = new DateTime(2026, 1, 2), EventType = "Referred" },               // اقدام‌کننده نامعلوم
        new() { EventDate = new DateTime(2026, 1, 3), EventType = "Read", ActorEmployeeId = 2 },
        new() { EventDate = new DateTime(2026, 1, 4), EventType = "Completed", ActorEmployeeId = 3 }
    };

    [Fact]
    public void History_AllKeepsEverythingAndSortsBothWays()
    {
        var none = new HashSet<int>();
        Assert.Equal(new[] { "Created", "Referred", "Read", "Completed" }, LetterHistoryFilter.Apply(Events(), "all", false, 1, none, none).Select(e => e.EventType));
        Assert.Equal(new[] { "Completed", "Read", "Referred", "Created" }, LetterHistoryFilter.Apply(Events(), "all", true, 1, none, none).Select(e => e.EventType));
    }

    [Fact]
    public void History_RoleFiltersUseOrgChartSetsAndDropUnknownActors()
    {
        var managers = new HashSet<int> { 2 }; var subs = new HashSet<int> { 3 };
        Assert.Equal(new[] { "Created" }, LetterHistoryFilter.Apply(Events(), "me", false, 1, managers, subs).Select(e => e.EventType));
        Assert.Equal(new[] { "Read" }, LetterHistoryFilter.Apply(Events(), "manager", false, 1, managers, subs).Select(e => e.EventType));
        Assert.Equal(new[] { "Completed" }, LetterHistoryFilter.Apply(Events(), "subordinates", false, 1, managers, subs).Select(e => e.EventType));
        Assert.Empty(LetterHistoryFilter.Apply(Events(), "me", false, null, managers, subs));
        Assert.Equal("all", LetterHistoryFilter.NormalizeRole("bogus"));
    }
}
