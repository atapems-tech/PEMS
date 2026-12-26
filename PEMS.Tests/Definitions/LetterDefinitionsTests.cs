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
        Assert.Equal(["rail-footer"], Ids(regions["side-footer"]));   // SCRUM-1249: the pinned rail footer (dashboard, reports, settings); SCRUM-1280: a region name is lower-case with hyphens
        Assert.Equal(["view-switch", "actions", "empty-trash"], Ids(regions["toolbar"]));   // SCRUM-1249: the flat and thread views became a segmented switch beside the actions
        Assert.Empty(Ids(regions["kpis"]));   // SCRUM-845: the folder counts live in the side panel (folders, workflow), as in the baseline
        Assert.Equal(["letters-filters"], Ids(regions["filters"]));
        Assert.Equal(["exports"], Ids(regions["footer"]));
        var list = regions["content"]!.AsArray().Select(x => x!.AsObject()).Single(x => (string?)x["id"] == "list");
        Assert.True((bool?)list.Opts()?["selectable"]);
        Assert.Contains(list.Opts()["bulkActions"]!.AsArray(), b => (string?)b!["key"] == "archive");   // SCRUM-845: the baseline bulk actions (read, star, archive ...) come first
        Assert.NotNull(list.Opts()?["texts"]?["empty"]);
        Assert.Contains("f.view=", (string?)list.Opts()?["url"]);

        var viewSwitch = regions["toolbar"]![0]!.AsObject();
        Assert.Equal("side-panel-nav", (string?)viewSwitch["component"]);
        var views = viewSwitch.Opts()["items"]!.AsArray().Select(x => (string?)x!["href"]).ToList();
        Assert.Equal(2, views.Count);
        Assert.Contains(views, x => x!.Contains("view=flat", StringComparison.Ordinal));
        Assert.Contains(views, x => x!.Contains("view=thread", StringComparison.Ordinal));
        var links = views.Concat(regions["toolbar"]![1]!.Opts()["blocks"]!.AsArray().Select(x => (string?)x!["href"])).ToList();
        Assert.DoesNotContain(links, x => x == "/p/letters?folder=Inbox");
    }

    [Fact]
    public void My_referrals_preserves_the_reference_column_contract()
    {
        var list = ReadPage("letter-my-referrals")["payload"]!["regions"]!["content"]![0]!.Opts().AsObject();
        var columns = list["columns"]!.AsArray().Select(x => (string)x!["key"]!).ToArray();
        Assert.Equal(["typeText", "number", "subject", "date", "statusText", "_actions"], columns);   // SCRUM-1426: the names of the model; the raw words stay in the rows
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
        // SCRUM-1249: a compact sender summary, the rarely used recipients (bcc, contact group, list) and the earlier messages fold away, the attachments join the recipients
        Assert.Equal(["sender", "recipients", "recipients-extra", "message", "thread-history", "details", "response", "approval"], payload["sections"]!.AsArray().Select(x => (string?)x!["key"]));
        Assert.Equal([("main", 8), ("aside", 4)], payload["layout"]!["regions"]!.AsArray().Select(x => ((string)x!["key"]!, (int)x["span"]!)));
        Assert.Equal(["summary", "card", "disclosure", "card", "disclosure", "card", "card", "card"], payload["sections"]!.AsArray().Select(x => (string?)x!["presentation"]));
        Assert.Equal(["main", "main", "main", "main", "main", "aside", "aside", "aside"], payload["sections"]!.AsArray().Select(x => (string?)x!["region"]));
        string?[] FieldsOf(string section) => payload["sections"]!.AsArray().Single(x => (string?)x!["key"] == section)!["fields"]!.AsArray().Select(x => (string?)x).ToArray();
        Assert.Contains("attachments", FieldsOf("recipients"));
        Assert.Contains("bccEmployeeIds", FieldsOf("recipients-extra"));
        Assert.Equal(["parentThread"], FieldsOf("thread-history"));

        var sectionFields = payload["sections"]!.AsArray().SelectMany(x => x!["fields"]!.AsArray()).Select(x => (string?)x).ToList();
        Assert.Contains("senderName", sectionFields);
        Assert.Contains("toEmployeeIds", sectionFields);
        Assert.Contains("subject", sectionFields);
        Assert.Contains("letterType", sectionFields);
        Assert.Contains("approvalRequired", sectionFields);
        Assert.Equal(sectionFields.Count, sectionFields.Distinct(StringComparer.Ordinal).Count());

        var preview = ReadDefinition("action", "letter-compose-preview")["payload"]!.AsObject();
        Assert.Equal(["letter-compose-check", "letter-compose-store"], preview["parameters"]!["steps"]!.AsArray().Select(s => (string?)s!["parameters"]!["action"]));   // checked, then saved as a draft
        Assert.Equal("/x/letter-pdf?id={store.l.id}", (string?)preview["redirect"]);

        var templateList = ReadPage("letter-templates")["payload"]!["regions"]!["content"]![1]!.Opts()["columns"]!.AsArray()
            .Select(x => x!.AsObject()).Single(x => (string?)x["key"] == "_actions");
        Assert.Contains(templateList["actions"]!.AsArray(), x => (string?)x!["url"] == "/f/letter-compose?templateId={id}");
    }

    [Fact]
    public void Details_restore_author_edit_and_registered_option_providers()
    {
        // SCRUM-1249: the letter actions are a toolbar grid in the header, beside the back button
        var actions = ReadPage("letter-details")["payload"]!["regions"]!["header"]!.AsArray()
            .Select(x => x!.AsObject()).Single(x => (string?)x["id"] == "actions").Opts()["columns"]!.AsArray()
            .Single(x => (string?)x!["key"] == "_actions")!["actions"]!.AsArray();
        var edit = actions.Single(x => (string?)x!["key"] == "edit")!;
        Assert.Equal("/f/letter-compose/{id}", (string?)edit["url"]);
        Assert.Equal("row.canEdit == true", (string?)edit["showWhen"]);
        var actionGrid = ReadPage("letter-details")["payload"]!["regions"]!["header"]!.AsArray()
            .Select(x => x!.AsObject()).Single(x => (string?)x["id"] == "actions");
        Assert.StartsWith("/d/letter-head-actions", (string?)actionGrid.Opts()?["url"]);
        Assert.Equal("correspondence.letter", (string?)ReadDefinition("data-source", "letter-head-actions")["payload"]?["parameters"]?["recordType"]);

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
            if ((string?)provider["provider"] is "entity-options" or "record-options" or "user-options") continue;   // SCRUM-1081, SCRUM-1082: the department list runs on entity-options (its value is the key, its label a field)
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
        Assert.Equal(["bklit-host", "h-sla", "sla-gauge", "sla"], Ids(regions["main"]));   // SCRUM-1249: the chart island and an on-time gauge above the SLA chart
        Assert.Equal("script-island", (string?)regions["main"]![0]!["component"]);
        Assert.Equal(["h-month", "months"], Ids(regions["middle"]));
        Assert.Equal(["h-disc", "disciplines"], Ids(regions["side"]));
        Assert.Equal(["h-sub", "subordinates"], Ids(regions["footer"]));

        var all = regions.SelectMany(x => x.Value!.AsArray()).Select(x => x!.AsObject()).ToList();
        Assert.DoesNotContain(all, x => (string?)x["component"] == "data-grid");
        var charts = all.Where(x => (string?)x["component"] == "def:entity-chart").ToList();
        Assert.Equal(4, charts.Count);
        Assert.All(charts, chart => Assert.NotNull(chart.Opts()?["emptyText"]?["fa"]));
        var gauge = Assert.Single(charts, chart => (string?)chart.Opts()?["kind"] == "gauge");
        Assert.Equal("onTimePercent", (string?)gauge.Opts()["valueField"]);
        Assert.NotNull(gauge.Opts()["centerLabel"]?["fa"]);   // a gauge has one value and no series: its label is the centre label
        Assert.All(charts.Where(chart => chart != gauge), chart => Assert.NotNull(chart.Opts()?["series"]?[0]?["name"]?["fa"]));

        // the names of the four parts are texts of the definition in both languages (a service made them from the culture before)
        var names = ReadDefinition("data-source", "letter-report-sla")["payload"]!["parameters"]!["stages"]!.AsArray().Single(s => s!["texts"] is not null)!["texts"]!["label"]!["texts"]!.AsObject();
        Assert.Equal(4, names.Count);
        Assert.All(names, n => { Assert.NotNull(n.Value!["fa"]); Assert.NotNull(n.Value!["en"]); });
    }

    private static string[] Ids(JsonNode? region) =>
        region!.AsArray().Select(x => (string?)x!["id"]).Where(x => x is not null).Cast<string>().ToArray();

    private static JsonObject ReadPage(string key)
        => ReadDefinition("page", key);

    private static JsonObject ReadDefinition(string kind, string key)
    {
        return PEMS.Tests.TestSupport.ShippedDefinitions.Load(kind, key);   // SCRUM-1313: its own file or its container
    }
}
