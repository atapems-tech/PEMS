using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Navigation;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2e, Tasks): the sidebar items, the open-count badge and the My work tile of the tasks module are definitions; no platform C# names the module for them.
/// </summary>
public sealed class TasksPlatformLeftoversShippedTests
{
    [Fact]
    public void A_source_badge_is_any_plain_slug_and_nothing_else()
    {
        Assert.NotNull(NavigationBadges.Find("source:task-open-count"));
        Assert.Equal("task-open-count", NavigationBadges.SourceSlug("source:task-open-count"));
        Assert.Null(NavigationBadges.Find("source:"));
        Assert.Null(NavigationBadges.Find("source:Bad Slug"));
        Assert.Null(NavigationBadges.Find("source:a;drop"));
        Assert.Null(NavigationBadges.Find("tasks.open"));   // the module's own key is gone from the closed list
        Assert.Equal(("danger", "a"), (NavigationBadges.Find("source:a:danger")!.Tone, NavigationBadges.SourceSlug("source:a:danger")));
    }

    [Fact]
    public void The_two_task_links_stand_under_the_project_controls_and_every_badge_names_a_shipped_source()
    {
        Assert.Equal(("sec.projctrl", "/p/task-actions"), (ShippedMenu.All.Single(i => i.Key == "proj.tasks").ParentKey, ShippedMenu.All.Single(i => i.Key == "proj.tasks").ExternalPath));
        Assert.Equal(("sec.projctrl", "/p/task-manager"), (ShippedMenu.All.Single(i => i.Key == "proj.taskmanager").ParentKey, ShippedMenu.All.Single(i => i.Key == "proj.taskmanager").ExternalPath));
        var badges = ShippedMenu.All.Select(i => i.BadgeKey).OfType<string>().ToList();
        Assert.Contains("source:task-open-count", badges);
        Assert.All(badges, b => Assert.NotNull(NavigationBadges.Find(b)));
        Assert.All(badges.Select(NavigationBadges.SourceSlug).OfType<string>(), slug => Assert.True(ShippedDefinitions.Exists("data-source", slug), slug));
    }

    [Fact]
    public void The_my_work_action_items_tile_reads_the_open_count_source_not_the_summary_operation()
    {
        var text = ShippedDefinitions.Text("page", "my-work");
        var tile = JsonNode.Parse(text)!["payload"]!.ToJsonString();
        Assert.Contains("/d/task-open-count", tile);
        Assert.DoesNotContain("openActionItems", tile);
    }

    [Fact]
    public void The_work_item_counter_is_not_registered_in_the_numbering_defaults()
    {
        var source = File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "..", "..", "Servises", "NumberingService.cs"));
        Assert.DoesNotContain("\"WorkItem\"", source);
    }
}
