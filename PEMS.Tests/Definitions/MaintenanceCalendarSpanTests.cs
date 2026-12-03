using System.Text.Json.Nodes;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-927 (row KC-06 of SCRUM-890): the baseline maintenance calendar had Day, Week and Month; the page passes the span of its link to the shared calendar.</summary>
public sealed class MaintenanceCalendarSpanTests
{
    private static JsonObject Page()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md"))) dir = dir.Parent;
        var file = Path.Combine(dir!.FullName, "PEMS.Persistence", "Definitions", "System", "page", "core", "maintenance-calendar.json");
        return JsonNode.Parse(File.ReadAllText(file))!.AsObject();
    }

    [Fact]
    public void The_calendar_takes_its_span_from_the_address_and_the_page_links_Day_Week_and_Month()
    {
        var content = Page()["payload"]!["regions"]!["content"]!.AsArray();
        var month = content.First(r => (string?)r!["id"] == "month")!["options"]!;
        Assert.Equal("{{params.span}}", (string?)month["span"]);   // empty or unknown: the month, as before
        var links = content.First(r => (string?)r!["id"] == "links")!["options"]!["blocks"]!.AsArray().Select(b => (string?)b!["href"]).ToList();
        Assert.Contains("/p/maintenance-calendar?span=day", links);
        Assert.Contains("/p/maintenance-calendar?span=week", links);
        Assert.Contains("/p/maintenance-calendar", links);
        Assert.Contains("/p/maintenance-calendar?view=timeline", links);   // the day-by-day timeline stays (an addition since the baseline, L-02)
    }
}
