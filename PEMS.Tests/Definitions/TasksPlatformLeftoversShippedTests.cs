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
        Assert.NotNull(NavigationBadges.Find(NavigationBadges.WorkOrdersOpen));
    }

    [Fact]
    public void The_tasks_module_menu_holds_the_two_sidebar_items_and_the_badge_names_a_shipped_source()
    {
        var menu = ShippedDefinitions.Payload("menu", "tasks-menu");
        var items = menu["items"]!.AsArray().Select(i => i!.AsObject()).ToDictionary(i => i["key"]!.GetValue<string>());
        Assert.Equal("section", items["tasks"]["kind"]!.GetValue<string>());
        Assert.Equal("task-actions", items["proj.tasks"]["page"]!.GetValue<string>());
        Assert.Equal("Perm:Task.View", items["proj.tasks"]["rule"]!.GetValue<string>());
        Assert.Equal("task-manager", items["proj.taskmanager"]["page"]!.GetValue<string>());
        Assert.All(items.Where(i => i.Key != "tasks").Select(i => i.Value), i => Assert.Equal("sec.projctrl", i["parent"]!.GetValue<string>()));
        var badge = items["proj.tasks"]["badge"]!.GetValue<string>();
        Assert.True(ShippedDefinitions.Exists("data-source", NavigationBadges.SourceSlug(badge)!));
        Assert.DoesNotContain("proj.tasks", RegisteredDefinitions.Get("menu", NavigationMenuDefaults.DefinitionKey)!.PayloadJson);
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
