using System.Text.Json.Nodes;

namespace PEMS.Tests.Definitions;

public sealed class LetterDefinitionsTests
{
    [Fact]
    public void Correspondence_reuses_the_mailbox_navigation_and_selectable_grid()
    {
        var root = ReadPage("letters");
        var payload = root["payload"]!.AsObject();
        var regions = payload["regions"]!.AsObject();

        Assert.Equal("mailbox-page", (string?)payload["layout"]);
        Assert.Contains(regions["side"]!.AsArray(), x => (string?)x!["component"] == "side-panel-nav");
        var list = regions["content"]!.AsArray().Select(x => x!.AsObject()).Single(x => (string?)x["id"] == "list");
        Assert.True((bool?)list["options"]?["selectable"]);
        Assert.Equal("archive", (string?)list["options"]?["bulkActions"]?[0]?["key"]);
        Assert.NotNull(list["options"]?["texts"]?["empty"]);
    }

    [Fact]
    public void Compose_recipients_use_the_existing_employee_remote_search()
    {
        var root = ReadDefinition("form", "letter-compose");
        var fields = root["payload"]!["fields"]!.AsArray().Select(x => x!.AsObject()).ToList();
        foreach (var name in new[] { "toEmployeeIds", "ccEmployeeIds", "bccEmployeeIds" })
        {
            var field = fields.Single(x => (string?)x["name"] == name);
            Assert.Equal("multiSelect", (string?)field["kind"]);
            Assert.Equal("Employee", (string?)field["searchSource"]);
            Assert.Null(field["optionsFrom"]);
        }
    }

    [Fact]
    public void Cartable_report_reuses_the_dashboard_kpis_and_chart_components()
    {
        var root = ReadPage("letter-cartable-report");
        var payload = root["payload"]!.AsObject();
        var args = payload["args"]!.AsObject();
        var regions = payload["regions"]!.AsObject();

        Assert.Equal("dashboard-page", (string?)payload["layout"]);
        Assert.Equal("entity-dashboard", (string?)payload["template"]);
        Assert.StartsWith("/d/letter-report", (string?)args["url"]);
        Assert.Equal("id", (string?)args["idField"]);
        Assert.Equal("1", (string?)args["rowId"]);

        var tiles = args["tiles"]!.AsArray().Select(x => x!.AsObject()).ToList();
        Assert.Equal(7, tiles.Count);
        Assert.Contains(tiles, x => (string?)x["key"] == "received");
        Assert.Contains(tiles, x => (string?)x["key"] == "completedReferrals");
        Assert.Contains(tiles, x => (string?)x["key"] == "avgReferralDays");

        Assert.Equal(["back", "letter-report-filters"], Ids(regions["header"]));
        Assert.Equal(["h-sla", "sla", "h-month", "months"], Ids(regions["main"]));
        Assert.Equal(["h-disc", "disciplines"], Ids(regions["side"]));
        Assert.Equal(["h-sub", "subordinates"], Ids(regions["footer"]));

        var all = regions.SelectMany(x => x.Value!.AsArray()).Select(x => x!.AsObject()).ToList();
        Assert.DoesNotContain(all, x => (string?)x["component"] == "data-grid");
        var charts = all.Where(x => (string?)x["component"] == "def:entity-chart").ToList();
        Assert.Equal(3, charts.Count);
        Assert.All(charts, chart => Assert.NotNull(chart["options"]?["emptyText"]));
    }

    private static string[] Ids(JsonNode? region) =>
        region!.AsArray().Select(x => (string?)x!["id"]).Where(x => x is not null).Cast<string>().ToArray();

    private static JsonObject ReadPage(string key)
        => ReadDefinition("page", key);

    private static JsonObject ReadDefinition(string kind, string key)
    {
        var relative = Path.Combine("PEMS.Persistence", "Definitions", "System", kind, "core", key + ".json");
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relative);
            if (File.Exists(candidate)) return JsonNode.Parse(File.ReadAllText(candidate))!.AsObject();
        }

        throw new FileNotFoundException(relative);
    }
}
