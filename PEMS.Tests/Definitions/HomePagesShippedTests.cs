using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1087: the start page, the dashboard settings, the quick setup, My Work, the notifications and the profile are definitions; no operation of them is left in C#.</summary>
public sealed class HomePagesShippedTests
{
    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key);
    private static JsonObject Parameters(string key) => Source(key)["parameters"]!.AsObject();

    [Theory]
    [InlineData("home")]
    [InlineData("dashboard-settings")]
    [InlineData("quick-setup")]
    [InlineData("my-work")]
    [InlineData("notifications")]
    public void The_screen_runs_no_operation(string screen)
    {
        var text = File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "screen", "core", $"core.{screen}.json"));

        Assert.DoesNotContain("\"operation\"", text);
        Assert.DoesNotContain("\"operation-options\"", text);
        Assert.DoesNotContain("\"operation.invoke\"", text);
    }

    /// <summary>The profile stands in the model of the users, beside pages that do run operations: its own parts are read.</summary>
    [Theory]
    [InlineData("page", "my-profile")]
    [InlineData("form", "my-profile-photo")]
    [InlineData("data-source", "my-profile")]
    [InlineData("action", "profile-signature-save")]
    public void The_profile_runs_no_operation(string kind, string key)
    {
        var text = ShippedDefinitions.Text(kind, key);

        Assert.DoesNotContain("\"operation\"", text);
        Assert.DoesNotContain("\"operation-options\"", text);
        Assert.DoesNotContain("\"operation.invoke\"", text);
    }

    [Theory]
    [InlineData("home-kpis")]
    [InlineData("home-attention")]
    [InlineData("home-status-names")]
    [InlineData("home-widget-values")]
    [InlineData("setup-state")]
    [InlineData("quick-setup-grid")]
    [InlineData("my-work-summary")]
    [InlineData("dashboard-widgets")]
    public void The_figures_pass_the_check_of_their_provider_and_read_shipped_sources(string key)
    {
        Assert.Empty(new FiguresProvider(null!).ValidateParameters(Parameters(key).DeepClone().AsObject()));
        foreach (var source in (Parameters(key)["figures"] as JsonObject ?? []).Select(f => f.Value!["source"]?.GetValue<string>()).OfType<string>().Distinct())
            Assert.True(ShippedDefinitions.Exists("data-source", source), source);
    }

    [Theory]
    [InlineData("home-documents")]
    [InlineData("home-revisions")]
    [InlineData("home-requisitions")]
    [InlineData("home-contracts")]
    [InlineData("home-work-orders")]
    [InlineData("home-transmittals")]
    [InlineData("home-reviews")]
    [InlineData("home-referrals")]
    [InlineData("home-disciplines")]
    [InlineData("home-documents-by-state")]
    [InlineData("setup-documents")]
    public void The_counts_of_the_start_page_are_open_counts_of_a_fixed_condition(string key)
    {
        Assert.Empty(new RecordAggregateProvider(null!).ValidateParameters(Parameters(key).DeepClone().AsObject()));
        Assert.True(OpenCounts.On(Parameters(key).ToDictionary(p => p.Key, p => p.Value is JsonValue v && v.TryGetValue<string>(out var text) ? text : p.Value?.ToJsonString())));
    }

    [Fact]
    public void The_disciplines_of_the_start_page_keep_their_names_for_everybody()   // SCRUM-1386: the label comes with the count, no right to the disciplines is asked
    {
        var item = ModelRecords.Parse("documents", "item", ShippedDefinitions.Payload("model", "documents.item"));
        var discipline = ModelRecords.Parse("organization", "discipline", ShippedDefinitions.Payload("model", "organization.discipline"));
        Assert.True(ModelLabelWith.Covers(RecordFields.Of(item, "discipline"), discipline, ["name"]));
    }

    private static Dictionary<string, object?> Setup(Dictionary<string, object?> counts, bool ai)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, figure) in Parameters("setup-state")["figures"]!.AsObject())
            values[name] = figure!["expr"]?.GetValue<string>() is { } expr
                ? ExpressionCompiler.Compile(expr, FiguresProvider.Roots).Evaluate(FiguresProvider.Context(values, new Dictionary<string, object?>(), new Dictionary<string, object?>(), new Dictionary<string, object?> { ["ai"] = ai }, []))
                : counts.GetValueOrDefault(name) ?? 0;
        return values;
    }

    private static List<Dictionary<string, object?>> Steps(Dictionary<string, object?> state, params string[] roles)
        => FiguresProvider.Rows(Parameters("quick-setup-grid")["rows"]!.AsArray(), state,
            FiguresProvider.Context(state, new Dictionary<string, object?>(), new Dictionary<string, object?> { ["roles"] = roles.ToList() }, new Dictionary<string, object?>(), []), "en");

    private static readonly string[] Everything = ["projects", "departments", "disciplines", "employees", "groups", "teams", "equipment", "categories", "units", "items", "grants", "documents"];

    [Fact]
    public void An_empty_system_has_the_steps_that_need_others_blocked_and_says_what_is_missing()
    {
        var steps = Steps(Setup([], ai: false)).ToDictionary(r => (string)r["key"]!);

        Assert.Equal(10, steps.Count);
        Assert.Equal("Not started", steps["Organization"]["status"]);
        Assert.Equal("Blocked", steps["Employees"]["status"]);
        Assert.Equal("Organization (Department); Disciplines", steps["Employees"]["missing"]);
        Assert.Equal("Blocked", steps["MaterialMaster"]["status"]);
        Assert.Equal("/p/inventory-master-data", steps["MaterialMaster"]["url"]);
        Assert.Equal("/p/maintenance-master-data", steps["Teams"]["url"]);
        Assert.Equal("Not started", steps["AIConfiguration"]["status"]);
        Assert.Equal("0 of 9 areas ready (0%)", steps["progress"]["status"]);
    }

    [Fact]
    public void A_full_system_is_complete_and_only_an_administrator_gets_the_links_of_the_administrator()
    {
        var state = Setup(Everything.ToDictionary(k => k, _ => (object?)2), ai: true);

        var reader = Steps(state, "QAManager").ToDictionary(r => (string)r["key"]!);
        Assert.Equal("Complete", reader["progress"]["status"]);
        Assert.All(reader.Where(r => r.Key != "progress"), r => Assert.Equal("Ready", r.Value["status"]));
        Assert.Equal("", reader["Permissions"]["url"]);
        Assert.Equal("Requires SystemAdmin", reader["Permissions"]["actionLabel"]);
        Assert.Equal("/p/permission-matrix", Steps(state, "SystemAdmin").Single(r => (string)r["key"]! == "Permissions")["url"]);
    }

    [Fact]
    public void The_dashboard_layout_belongs_to_its_user_and_a_reset_deletes_only_their_rows()
    {
        var access = ShippedDefinitions.ContainerPayload("model", "workspace.dashboard-widget")["access"]!;
        Assert.Equal("none", access["rowAccess"]!["default"]!.GetValue<string>());
        Assert.Equal("$userId", access["rowAccess"]!["rules"]![0]!["where"]!["owner"]!.GetValue<string>());

        var reset = ShippedDefinitions.Payload("action", "dashboard-reset")["parameters"]!.AsObject();
        Assert.True(reset[RecordUpdateWhereAction.Delete]!.GetValue<bool>());
        Assert.Equal("$userId", reset["where"]!["owner"]!.GetValue<string>());
        Assert.Empty(new RecordUpdateWhereAction(null!).ValidateParameters(reset.DeepClone().AsObject()));
    }

    [Fact]
    public void A_step_changes_or_deletes_the_rows_it_finds_never_both()
    {
        var both = JsonNode.Parse("""{ "recordType": "shop.price", "where": { "owner": 1 }, "set": { "amount": "1" }, "delete": true }""")!.AsObject();
        Assert.Contains(new RecordUpdateWhereAction(null!).ValidateParameters(both), e => e.Pointer == "/set");
        both.Remove("delete"); both.Remove("set");
        Assert.Contains(new RecordUpdateWhereAction(null!).ValidateParameters(both), e => e.Pointer == "/set" && e.Code == "required");
    }

    [Fact]
    public void The_widgets_start_with_the_first_four_shown_in_their_order()
    {
        var rows = FiguresProvider.Rows(Parameters("dashboard-widgets")["rows"]!.AsArray(), new Dictionary<string, object?>(),
            FiguresProvider.Context(new Dictionary<string, object?>(), new Dictionary<string, object?>(), new Dictionary<string, object?>(), new Dictionary<string, object?>(), []), "en");

        Assert.Equal(["PendingDocuments", "MyReferrals", "OverdueLetters", "RecentDocuments"], rows.Where(r => r["starts"] is true).Select(r => (string)r["widgetKey"]!));
        Assert.Equal(8, rows.Count);
    }

    [Fact]
    public void The_bell_reads_the_rows_of_the_inbox_as_JSON_with_the_address_that_opens_each()
    {
        var parameters = Parameters("notification-dropdown");
        Assert.Empty(new RowsJsonProvider().ValidateParameters(parameters.DeepClone().AsObject()));

        var row = Assert.Single(RowsJsonProvider.WithTexts([new Dictionary<string, object?> { ["notificationId"] = 12, ["title"] = "a" }], parameters["texts"] as JsonObject));
        Assert.Equal("/x/notification-open?id=12", row["openUrl"]);
    }

    [Theory]
    [InlineData("/p/x", "/p/x")]
    [InlineData("//evil.example", null)]
    [InlineData("https://evil.example/x", null)]
    [InlineData("/\\evil.example", null)]
    [InlineData("", null)]
    public void A_link_leads_only_to_a_path_of_this_site(string path, string? expected) => Assert.Equal(expected, LinkToProvider.Local(path));

    [Theory]
    [InlineData("notification-open")]
    [InlineData("document-open")]
    public void A_link_names_a_registered_target(string key)
    {
        ILinkTarget[] targets = [new NotificationLinkTarget(), new PEMS.Web.Helpers.DocumentLinkTarget()];

        Assert.Empty(new LinkToProvider(targets).ValidateParameters(Parameters(key).DeepClone().AsObject()));
        Assert.Contains(new LinkToProvider([]).ValidateParameters(Parameters(key).DeepClone().AsObject()), e => e.Pointer == "/target" && e.Code == "unknown-target");
    }

    [Fact]
    public void The_profile_shows_the_texts_of_the_own_employee_record_and_nothing_else()
    {
        var texts = Parameters("my-profile")["employee"]!.AsObject();
        Assert.Empty(new UserRowProvider(null!).ValidateParameters(Parameters("my-profile").DeepClone().AsObject()));

        var row = UserRowProvider.OfEmployee(texts, new PEMS.Domain.Entities.Employee { FirstName = "A", LastName = "B", Position = "Engineer" });
        Assert.Equal(("A B", "Engineer", ""), ((string)row["fullName"]!, (string)row["position"]!, (string)row["photoUrl"]!));
        Assert.All(UserRowProvider.OfEmployee(texts, null).Values, v => Assert.Equal("", v));
        Assert.Contains(new UserRowProvider(null!).ValidateParameters(JsonNode.Parse("""{ "employee": { "home": "{HomeAddress}" } }""")!.AsObject()), e => e.Code == "unknown-field");
    }
}
