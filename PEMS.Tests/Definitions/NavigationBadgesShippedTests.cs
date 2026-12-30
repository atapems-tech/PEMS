using PEMS.Tests.TestSupport;
using PEMS.Web.Navigation;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the badge of a menu entry is the number a data source gives: which keys are one, and that every shipped badge has its source.
/// </summary>
public sealed class NavigationBadgesShippedTests
{
    [Fact]
    public void A_source_badge_is_any_plain_slug_and_nothing_else()
    {
        Assert.NotNull(NavigationBadges.Find("source:task-open-count"));
        Assert.Equal("task-open-count", NavigationBadges.SourceSlug("source:task-open-count"));
        Assert.Null(NavigationBadges.Find("source:"));
        Assert.Null(NavigationBadges.Find("source:Bad Slug"));
        Assert.Null(NavigationBadges.Find("source:a;drop"));
        Assert.Equal(("danger", "a"), (NavigationBadges.Find("source:a:danger")!.Tone, NavigationBadges.SourceSlug("source:a:danger")));
    }

    [Fact]
    public void Every_badge_of_the_menu_names_a_shipped_source()
    {
        var badges = ShippedMenu.All.Select(i => i.BadgeKey).OfType<string>().ToList();
        Assert.NotEmpty(badges);
        Assert.All(badges, b => Assert.NotNull(NavigationBadges.Find(b)));
        Assert.All(badges.Select(NavigationBadges.SourceSlug).OfType<string>(), slug => Assert.True(ShippedDefinitions.Exists("data-source", slug), slug));
    }
}
