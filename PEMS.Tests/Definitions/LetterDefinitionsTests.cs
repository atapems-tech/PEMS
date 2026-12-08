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
        Assert.Equal(["actions"], Ids(regions["toolbar"]));
        Assert.Empty(Ids(regions["kpis"]));   // SCRUM-845: the folder counts live in the side panel (folders, workflow), as in the baseline
        Assert.Equal(["letters-filters"], Ids(regions["filters"]));
        Assert.Equal(["exports"], Ids(regions["footer"]));
        var list = regions["content"]!.AsArray().Select(x => x!.AsObject()).Single(x => (string?)x["id"] == "list");
        Assert.True((bool?)list["options"]?["selectable"]);
        Assert.Contains(list["options"]!["bulkActions"]!.AsArray(), b => (string?)b!["key"] == "archive");   // SCRUM-845: the baseline bulk actions (read, star, archive ...) come first
        Assert.NotNull(list["options"]?["texts"]?["empty"]);
        Assert.Contains("f.view=", (string?)list["options"]?["url"]);

        var links = regions["toolbar"]![0]!["options"]!["blocks"]!.AsArray().Select(x => (string?)x!["href"]).ToList();
        Assert.Contains(links, x => x!.Contains("view=flat", StringComparison.Ordinal));
        Assert.Contains(links, x => x!.Contains("view=thread", StringComparison.Ordinal));
        Assert.DoesNotContain(links, x => x == "/p/letters?folder=Inbox");
    }

    [Fact]
    public void My_referrals_preserves_the_reference_column_contract()
    {
        var list = ReadPage("letter-my-referrals")["payload"]!["regions"]!["content"]![0]!["options"]!.AsObject();
        var columns = list["columns"]!.AsArray().Select(x => (string)x!["key"]!).ToArray();
        Assert.Equal(["type", "number", "subject", "date", "status", "_actions"], columns);
        Assert.NotNull(list["texts"]?["empty"]);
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
            Assert.Equal("letter-compose-employees-opts", (string?)field["optionsFrom"]);   // SCRUM-845: the chosen recipients show their names again (remote search plus their labels)
        }
    }

    [Fact]
    public void Compose_uses_reusable_sections_and_a_sticky_action_bar()
    {
        var payload = ReadDefinition("form", "letter-compose")["payload"]!.AsObject();
        Assert.True((bool?)payload["stickyActions"]);
        Assert.Equal("/p/letters?folder=Drafts", (string?)payload["cancelUrl"]);
        Assert.NotNull(payload["cancelLabel"]?["en"]);
        Assert.Equal(["draft", "preview"], payload["submitActions"]!.AsArray().Select(x => (string?)x!["key"]));
        Assert.Equal(["sender", "recipients", "message", "attachments", "details", "response", "approval"], payload["sections"]!.AsArray().Select(x => (string?)x!["key"]));
        Assert.Equal([("main", 8), ("aside", 4)], payload["layout"]!["regions"]!.AsArray().Select(x => ((string)x!["key"]!, (int)x["span"]!)));
        Assert.All(payload["sections"]!.AsArray(), section => Assert.Equal("card", (string?)section!["presentation"]));
        Assert.Equal(["main", "main", "main", "main", "aside", "aside", "aside"], payload["sections"]!.AsArray().Select(x => (string?)x!["region"]));

        var sectionFields = payload["sections"]!.AsArray().SelectMany(x => x!["fields"]!.AsArray()).Select(x => (string?)x).ToList();
        Assert.Contains("senderName", sectionFields);
        Assert.Contains("toEmployeeIds", sectionFields);
        Assert.Contains("subject", sectionFields);
        Assert.Contains("letterType", sectionFields);
        Assert.Contains("approvalRequired", sectionFields);
        Assert.Equal(sectionFields.Count, sectionFields.Distinct(StringComparer.Ordinal).Count());

        var preview = ReadDefinition("action", "letter-compose-preview")["payload"]!.AsObject();
        Assert.Equal("Save", (string?)preview["parameters"]?["action"]);
        Assert.Equal("/x/letter-pdf?id={result}", (string?)preview["redirect"]);

        var templateList = ReadPage("letter-templates")["payload"]!["regions"]!["content"]![1]!["options"]!["columns"]!.AsArray()
            .Select(x => x!.AsObject()).Single(x => (string?)x["key"] == "_actions");
        Assert.Contains(templateList["actions"]!.AsArray(), x => (string?)x!["url"] == "/f/letter-compose?templateId={id}");
    }

    [Fact]
    public void Details_restore_author_edit_and_registered_option_providers()
    {
        var actions = ReadPage("letter-details")["payload"]!["regions"]!["content"]!.AsArray()
            .Select(x => x!.AsObject()).Single(x => (string?)x["id"] == "actions")["options"]!["columns"]![1]!["actions"]!.AsArray();
        var edit = actions.Single(x => (string?)x!["key"] == "edit")!;
        Assert.Equal("/f/letter-compose/{id}", (string?)edit["url"]);
        Assert.Equal("row.canEdit == true", (string?)edit["showWhen"]);
        var actionGrid = ReadPage("letter-details")["payload"]!["regions"]!["content"]!.AsArray()
            .Select(x => x!.AsObject()).Single(x => (string?)x["id"] == "actions");
        Assert.StartsWith("/d/letter-head-actions", (string?)actionGrid["options"]?["url"]);
        Assert.Equal("Actions", (string?)ReadDefinition("data-source", "letter-head-actions")["payload"]?["parameters"]?["action"]);

        foreach (var (form, field, source) in new[]
        {
            ("letter-add-recipient", "departmentId", "letter-departments-opts"),
            ("letter-refer", "referredToDepartmentId", "letter-departments-opts"),
            ("letter-attach-tag", "tagId", "letter-tag-options-opts"),
            ("letter-reassign-approver", "newApproverUserId", "letter-approvers-opts")
        })
        {
            var definition = ReadDefinition("form", form);
            var optionSource = (string?)definition["payload"]!["fields"]!.AsArray().Single(x => (string?)x!["name"] == field)!["optionsFrom"];
            Assert.Equal(source, optionSource);
            var provider = ReadDefinition("data-source", source)["payload"]!.AsObject();
            Assert.Equal("provider", (string?)provider["kind"]);
            if ((string?)provider["provider"] == "entity-options") continue;   // SCRUM-1081: the department list runs on entity-options (its value is the key, its label a field)
            Assert.Equal("operation-options", (string?)provider["provider"]);
            Assert.Equal("value", (string?)provider["parameters"]?["value"]);
            Assert.Equal("label", (string?)provider["parameters"]?["label"]);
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
        Assert.Equal(11, tiles.Count);   // SCRUM-845: the baseline report tiles (response required, response days, overdue, on time) are back
        Assert.Contains(tiles, x => (string?)x["key"] == "received");
        Assert.Contains(tiles, x => (string?)x["key"] == "completedReferrals");
        Assert.Contains(tiles, x => (string?)x["key"] == "avgReferralDays");

        Assert.Equal(["back", "letter-report-filters"], Ids(regions["header"]));
        Assert.Equal(["h-sla", "sla"], Ids(regions["main"]));
        Assert.Equal(["h-month", "months"], Ids(regions["middle"]));
        Assert.Equal(["h-disc", "disciplines"], Ids(regions["side"]));
        Assert.Equal(["h-sub", "subordinates"], Ids(regions["footer"]));

        var all = regions.SelectMany(x => x.Value!.AsArray()).Select(x => x!.AsObject()).ToList();
        Assert.DoesNotContain(all, x => (string?)x["component"] == "data-grid");
        var charts = all.Where(x => (string?)x["component"] == "def:entity-chart").ToList();
        Assert.Equal(3, charts.Count);
        Assert.All(charts, chart => Assert.NotNull(chart["options"]?["emptyText"]));
        Assert.All(charts, chart => Assert.NotNull(chart["options"]?["series"]?[0]?["name"]?["fa"]));

        var slaSource = ReadDefinition("data-source", "letter-report-sla");
        Assert.Equal("context:culture", (string?)slaSource["payload"]?["parameters"]?["args"]?["culture"]);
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
