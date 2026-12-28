using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350: the strategy list and the five tables of the strategy page are sources over the models maintenance.strategy, maintenance.strategy-assignment, maintenance.strategy-history and
/// work.pm-plan (the operations StrategyPage.List, Head, Versions, Assignments, Plans and History and their service are deleted). What the operations answered, on the shipped sources.
/// </summary>
public sealed class StrategyPagesShippedTests
{
    private const string View = "MaintenanceStrategy.View";

    private static JsonObject Payload(string key) => ShippedDefinitions.Payload("data-source", key);
    private static JsonObject Parameters(string key) => (JsonObject)Payload(key)["parameters"]!;
    private static RecordType Type(string slug) => ModelRecords.Parse("maintenance", slug, ShippedDefinitions.Payload("model", "maintenance." + slug));

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Objects(p.Value)).Prepend(o),
        JsonArray a => a.SelectMany(Objects),
        _ => [],
    };

    /// <summary>The columns or fields the page shows from a source.</summary>
    private static List<string> Shown(string page, string part) => Objects(ShippedDefinitions.Payload("page", page)).Where(o => (string?)o["id"] == part && o["inputs"] is JsonObject)
        .SelectMany(o => (o["inputs"]!["columns"] ?? o["inputs"]!["fields"]) as JsonArray ?? []).Select(c => (string)c!["key"]!).Where(k => k != "_actions").ToList();

    private static HashSet<string> Given(JsonObject p)
    {
        IEnumerable<string> Names(string key) => (p[key] as JsonArray ?? []).Select(o => (string)o!["name"]!);
        return ((JsonArray)p["fields"]!).OfType<JsonValue>().Select(f => (string)f!).Concat(Names("lookups")).Concat(Names("counts")).Concat(Names("computed")).Concat((p["as"] as JsonObject ?? []).Select(a => a.Key))
            .ToHashSet(StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("strategy-list", "strategy-list", "list")]
    [InlineData("strategy-head", "strategy-details", "head")]
    [InlineData("strategy-versions", "strategy-details", "versions")]
    [InlineData("strategy-assignments", "strategy-details", "assignments")]
    [InlineData("strategy-plans", "strategy-details", "plans")]
    [InlineData("strategy-history", "strategy-details", "history")]
    [InlineData("strategy-tag-assignments", "strategy-tag", "strategy-tag-assignments")]
    [InlineData("strategy-tag-plans", "strategy-tag", "strategy-tag-plans")]
    [InlineData("strategy-tag-work-orders", "strategy-tag", "strategy-tag-work-orders")]
    public void A_table_of_the_strategy_pages_is_a_valid_record_source_that_gives_every_shown_column_under_the_old_permission(string source, string page, string part)
    {
        Assert.Equal(("record", View), ((string?)Payload(source)["provider"], (string?)Payload(source)["permission"]));
        var p = Parameters(source);
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(p));
        var shown = Shown(page, part);
        Assert.NotEmpty(shown);
        var given = Given(p);
        Assert.Empty(shown.Where(c => !given.Contains(c)));
        // a lookup reads through a lookup field of the model (a number is no way to another row)
        var type = ((string)p["recordType"]!).Split('.') is var k ? ModelRecords.Parse(k[0], k[1], ShippedDefinitions.Payload("model", (string)p["recordType"]!)) : null;
        Assert.All((p["lookups"] as JsonArray ?? []).Where(l => l!["field"] is not null), l => Assert.Equal("lookup", type!.Field((string)l!["field"]!)?.Type));
        Assert.All(p["lookups"] as JsonArray ?? [], l => Assert.Equal("grid", (string?)l!["labelAccess"]));   // the names show to every reader of the page, as before
    }

    [Fact]
    public void The_buttons_of_the_page_ask_the_row_gates_the_operations_worked_out()
    {
        var strategy = (JsonObject)ShippedDefinitions.Payload("model", "maintenance.strategy")["gates"]!;
        string Gate(JsonObject gates, string name) => $"{(string?)gates[name]!["permission"]} {gates[name]!["where"]!.ToJsonString()}";
        const string Live = """{"is-active":true,"status":{"in":["Draft","InReview","Approved","Active"]}}""";
        Assert.Equal("MaintenanceStrategy.Edit " + Live, Gate(strategy, "edit"));
        Assert.Equal("""MaintenanceStrategy.Edit {"status":"Draft"}""", Gate(strategy, "submit"));
        Assert.Equal("""MaintenanceStrategy.Approve {"status":"InReview"}""", Gate(strategy, "review"));
        Assert.Equal("""MaintenanceStrategy.Approve {"status":"Approved"}""", Gate(strategy, "activate"));
        Assert.Equal("MaintenanceStrategy.Approve " + Live, Gate(strategy, "retire"));
        Assert.Equal("""MaintenanceStrategy.Approve {"status":{"in":["Approved","Active"]}}""", Gate(strategy, "assign"));

        var assignment = (JsonObject)ShippedDefinitions.Payload("model", "maintenance.strategy-assignment")["gates"]!;
        Assert.Equal("""MaintenanceStrategy.Edit {"override-status":"None","strategy.status":{"in":["Approved","Active"]}}""", Gate(assignment, "requestOverride"));
        Assert.Equal("""MaintenanceStrategy.Approve {"override-status":"Pending"}""", Gate(assignment, "decideOverride"));

        // each button of the two tables has its gate column
        foreach (var (source, part, gates) in new[] { ("strategy-head", "actions", strategy), ("strategy-assignments", "assignments", assignment) })
        {
            var asked = Parameters(source)["computed"]!.AsArray().Where(c => c!["gate"] is not null).ToDictionary(c => (string)c!["name"]!, c => (string)c!["gate"]!);
            Assert.All(asked.Values, g => Assert.NotNull(gates[g]));
            var conditions = Objects(ShippedDefinitions.Payload("page", "strategy-details")).Where(o => (string?)o["id"] == part).SelectMany(Objects).Select(o => (string?)o["showWhen"]).OfType<string>().ToList();
            Assert.NotEmpty(conditions);
            Assert.All(conditions, c => Assert.Contains(asked.Keys, name => c == $"row.{name} == true"));
        }
    }

    [Fact]
    public void Versions_plans_and_history_are_those_of_the_whole_family_of_the_strategy()
    {
        const string Family = """{"model":"maintenance.strategy","match":{"family-id":"family-id"},"where":{"id":"param:id"}}""";
        Assert.Equal(Family, Parameters("strategy-versions")["where"]!["exists"]!.ToJsonString());
        Assert.Equal(Family, Parameters("strategy-plans")["where"]!["strategy.exists"]!.ToJsonString());
        Assert.Equal(Family, Parameters("strategy-history")["where"]!["strategy.exists"]!.ToJsonString());
        Assert.Equal("-timestamp", (string?)Parameters("strategy-history")["sort"]![0]);
        Assert.True((bool)Parameters("strategy-plans")["allRows"]!);   // who may see the strategy sees which plans use it, without the right to the plans
        Assert.Equal("""{"strategy":"param:id","is-active":true}""", Parameters("strategy-assignments")["where"]!.ToJsonString());
        Assert.True((bool)Parameters("strategy-assignments")["counts"]![0]!["everyRow"]!);
        Assert.Equal("""{"is-active":true,"status":{"ne":"Superseded"}}""", Parameters("strategy-list")["where"]!.ToJsonString());
    }

    /// <summary>The tag page: the active assignments of the tag, its plans by due date, and its open work orders with the newest first, whoever may see the strategies.</summary>
    [Fact]
    public void The_tag_page_reads_the_assignments_plans_and_open_work_orders_of_the_tag()
    {
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"equipment":"param:equipmentId","is-active":true}"""), Parameters("strategy-tag-assignments")["where"]!));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"equipment":"param:equipmentId","is-active":true}"""), Parameters("strategy-tag-plans")["where"]!));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"equipment":"param:equipmentId","is-active":true,"status":{"in":["Open","Assigned","InProgress","OnHold","Completed"]}}"""), Parameters("strategy-tag-work-orders")["where"]!));
        Assert.Equal(("next-due-date", "-created-at"), ((string?)Parameters("strategy-tag-plans")["sort"]![0], (string?)Parameters("strategy-tag-work-orders")["sort"]![0]));
        Assert.All(new[] { "strategy-tag-plans", "strategy-tag-work-orders" }, s => Assert.True((bool)Parameters(s)["allRows"]!));
    }

    /// <summary>The computed columns of a shipped source over one row as the grid read gives it.</summary>
    private static Dictionary<string, object?> Row(string source, string culture, Dictionary<string, object?> row)
    {
        var expressions = new JsonArray(ShippedSettings.Filled(Payload(source))["parameters"]!["computed"]!.AsArray().Where(c => c!["gate"] is null).Select(c => c!.DeepClone()).ToArray());
        RecordReadColumns.FillComputed([row], expressions, new Dictionary<string, object?>(), [], new DateTime(2026, 12, 23, 10, 0, 0), culture);
        return row;
    }

    private static Dictionary<string, object?> Strategy(Action<Dictionary<string, object?>>? change = null)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["title"] = null, ["status"] = "Active", ["strategy-type"] = "CBM", ["modeShown"] = "Leakage", ["modeName"] = "Leakage", ["failure-mode-code"] = "LEAK", ["is-hidden-failure"] = true,
            ["consequence-category"] = "Safety", ["task-type"] = null, ["frequency"] = "Monthly", ["default-interval-days"] = 30, ["source"] = "OEM", ["cbm-parameter"] = "Vibration", ["threshold-unit"] = "mm/s",
            ["alarm-threshold"] = 4.5m, ["trip-threshold"] = 7m, ["approved-by"] = "sara", ["approved-at"] = "2026-11-02T08:30:00", ["review-date"] = "2026-12-01T00:00:00",
        };
        change?.Invoke(row);
        return row;
    }

    [Fact]
    public void The_head_shows_the_texts_the_operation_composed()
    {
        var en = Row("strategy-head", "en", Strategy());
        Assert.Equal(("Strategy", "Active", "Condition-based (on-condition)", "Leakage"), ((string?)en["titleText"], (string?)en["statusText"], (string?)en["strategyType"], (string?)en["failureMode"]));
        Assert.Equal("Safety / Hidden failure", en["consequence"]);
        Assert.Equal("Monthly (30 d)", en["frequencyShown"]);
        Assert.Equal(("Vibration mm/s", "4.5 / 7", "sara 2026-11-02", "OEM recommendation"), ((string?)en["cbm"], (string?)en["thresholds"], (string?)en["approved"], (string?)en["sourceText"]));

        var fa = Row("strategy-head", "fa", Strategy(r => { r["title"] = "پمپ"; r["strategy-type"] = "Preventive"; r["is-hidden-failure"] = false; r["default-interval-days"] = null; r["modeShown"] = ""; r["approved-by"] = null; }));
        Assert.Equal(("پمپ", "فعال", "ایمنی", "ماهانه", "Leakage"), ((string?)fa["titleText"], (string?)fa["statusText"], (string?)fa["consequence"], (string?)fa["frequencyShown"], (string?)fa["failureMode"]));
        Assert.Null(fa["cbm"]);
        Assert.Null(fa["thresholds"]);
        Assert.Null(fa["approved"]);
    }

    [Fact]
    public void The_list_names_a_failure_mode_that_is_not_in_the_catalogue_and_marks_an_overdue_review()
    {
        Assert.Equal(("Leakage", (bool?)true), ((string?)Row("strategy-list", "en", Strategy())["failureMode"], (bool?)Row("strategy-list", "en", Strategy())["reviewOverdue"]));
        var legacy = Row("strategy-list", "en", Strategy(r => { r["modeShown"] = null; r["modeName"] = null; r["status"] = "Draft"; }));
        Assert.StartsWith("LEAK (Legacy value", (string?)legacy["failureMode"]);
        Assert.Equal(false, legacy["reviewOverdue"]);
        Assert.Equal("Missing failure mode", Row("strategy-list", "en", Strategy(r => { r["modeShown"] = null; r["modeName"] = null; r["failure-mode-code"] = null; r["review-date"] = null; }))["failureMode"]);

        // the coded columns keep their code (sorted and filtered by it) and the page shows the text
        var columns = Objects(ShippedDefinitions.Payload("page", "strategy-list")).Where(o => o["width"] is not null).ToDictionary(o => (string)o["key"]!);
        foreach (var coded in new[] { "strategyType", "consequence", "frequency", "status" }) Assert.Equal("badge", (string?)columns[coded]["type"]);
        Assert.Equal("maintenance.strategy.strategy-type", (string?)columns["strategyType"]["labels"]);   // the titles of the field itself
        Assert.Equal("maintenance.strategy.status", (string?)columns["status"]["labels"]);
    }

    [Theory]
    [InlineData("None", null, "")]
    [InlineData("Pending", 14, "Pending approval 14 d")]
    [InlineData("Rejected", null, "Rejected")]
    public void An_override_shows_its_state_and_interval(string status, int? days, string text)
        => Assert.Equal(text, Row("strategy-assignments", "en", new(StringComparer.Ordinal) { ["override-status"] = status, ["override-interval-days"] = days })["override"]);

    [Theory]
    [InlineData(5, 5, false)]
    [InlineData(5, 6, true)]
    [InlineData(5, null, false)]
    public void A_plan_is_out_of_sync_when_its_assignment_is_on_another_version(int strategy, int? assigned, bool outOfSync)
    {
        var row = Row("strategy-plans", "en", new(StringComparer.Ordinal) { ["strategy"] = strategy, ["currentStrategy"] = assigned, ["planVersion"] = "2" });
        Assert.Equal(("v2", (bool?)outOfSync), ((string?)row["version"], (bool?)row["outOfSync"]));
    }

    /// <summary>The steps of the page that need no approval flow: each under the permission its operation had.</summary>
    [Theory]
    [InlineData("strategy-retire", "MaintenanceStrategy.Approve")]
    [InlineData("strategy-unassign", "MaintenanceStrategy.Approve")]
    [InlineData("strategy-override-request", "MaintenanceStrategy.Edit")]
    [InlineData("strategy-override-approve", "MaintenanceStrategy.Approve")]
    [InlineData("strategy-override-reject", "MaintenanceStrategy.Approve")]
    public void A_step_of_the_page_keeps_its_permission_and_ends_with_a_line_of_the_history(string action, string permission)
    {
        var payload = ShippedDefinitions.Payload("action", action);
        Assert.Equal(("action.steps", permission), ((string?)payload["handler"], (string?)payload["permission"]));
        var last = payload["parameters"]!["steps"]!.AsArray().Last()!;
        Assert.Equal(("record.create", "maintenance.strategy-history"), ((string?)last["handler"], (string?)last["parameters"]!["recordType"]));
        var type = Type("strategy-history");
        Assert.All(((JsonObject)last["parameters"]!["map"]!).Select(m => (string)m.Value!), f => Assert.NotNull(type.Field(f)));
        Assert.Equal(new[] { "$user", "$now", "$employee" }, new[] { "actor-name", "timestamp", "actor-employee" }.Select(f => (string?)type.Field(f)!.Default));
        foreach (var where in payload["parameters"]!["steps"]!.AsArray().Where(x => (string?)x!["handler"] == "record.update-where"))
            Assert.Empty(new RecordUpdateWhereAction(null!).ValidateParameters((JsonObject)where!["parameters"]!));
    }

    /// <summary>The form and the approval steps: the permission of the operation they replace on the action, a gate on every write of the strategy, and the content rules on each write that can change the content.</summary>
    [Theory]
    [InlineData("strategy-create", "MaintenanceStrategy.Create", "create:content")]
    [InlineData("strategy-save", "MaintenanceStrategy.Edit", "edit:content newVersion:content")]
    [InlineData("strategy-submit", "MaintenanceStrategy.Edit", "submit:content")]
    [InlineData("strategy-review-approve", "MaintenanceStrategy.Approve", "review:")]
    [InlineData("strategy-review-reject", "MaintenanceStrategy.Approve", "review:")]
    [InlineData("strategy-activate", "MaintenanceStrategy.Approve", "activate: :")]
    public void A_write_of_the_strategy_asks_its_gate_and_its_rules(string action, string permission, string writes)
    {
        var payload = ShippedDefinitions.Payload("action", action);
        Assert.Equal(("action.steps", permission), ((string?)payload["handler"], (string?)payload["permission"]));
        var steps = payload["parameters"]!["steps"]!.AsArray().Select(s => (JsonObject)s!).ToList();
        var gates = (JsonObject)ShippedDefinitions.Payload("model", "maintenance.strategy")["gates"]!;
        var own = steps.Where(s => (string?)s["handler"] is "record.create" or "record.update" && (string?)s["parameters"]!["recordType"] == "maintenance.strategy").Select(s => (JsonObject)s["parameters"]!).ToList();
        Assert.Equal(writes, string.Join(" ", own.Select(p => $"{(string?)p["gate"]}:{(string?)p["rules"]}")));
        Assert.All(own.Where(p => p["gate"] is not null), p => Assert.Equal(permission, (string?)gates[(string)p["gate"]!]!["permission"]));
        Assert.All(own.Where(p => p["gate"] is null), p => Assert.Equal(permission, (string?)p["permission"]));
        Assert.All(steps.Where(s => (string?)s["handler"] is "record.read" or "workflow.start"), s => Assert.Equal(permission, (string?)s["parameters"]!["permission"]));
        var type = Type("strategy");
        Assert.All(own.SelectMany(p => (JsonObject)p["map"]!).Select(m => (string)m.Value!), f => Assert.NotNull(type.Field(f)));
    }

    [Fact]
    public void The_edit_form_loads_the_stored_values_with_the_row_version_under_the_edit_right()
    {
        var source = ShippedDefinitions.Payload("data-source", "strategy-form-row");
        Assert.Equal(("record", "MaintenanceStrategy.Edit"), ((string?)source["provider"], (string?)source["permission"]));
        Assert.Equal("rowVersion", (string?)source["parameters"]!["versionAs"]);
        Assert.Equal("RowVersion", (string?)ShippedDefinitions.Payload("model", "maintenance.strategy")["adopt"]!["system"]!["row-version"]);
        Assert.Equal("rowVersion", (string?)ShippedDefinitions.Payload("action", "strategy-save")["parameters"]!["steps"]!.AsArray().Single(s => (string?)s!["as"] == "u")!["parameters"]!["version"]);
    }

    [Fact]
    public void The_history_is_an_append_only_model_behind_the_view_right()
    {
        var model = ShippedDefinitions.Payload("model", "maintenance.strategy-history");
        Assert.Equal(("MaintenanceStrategyHistories", "MaintenanceStrategyHistoryId"), ((string?)model["adopt"]!["table"]!["name"], (string?)model["adopt"]!["table"]!["key"]));
        Assert.Equal(new[] { "read", "create" }, model["everyone"]!.AsArray().Select(e => (string)e!));   // the steps of an action add a line; no line changes or goes
        Assert.Subset(ModelDerivedOff.Of(model.AsObject()).ToHashSet(), new HashSet<string> { "create", "edit", "delete" });
        var type = Type("strategy-history");
        Assert.False(type.RowAccessDefaultAll);
        Assert.Equal(new[] { View }, type.RowAccess!.Where(r => r.Permission is not null).Select(r => r.Permission!));
        var module = ShippedDefinitions.ContainerPayload("module", "maintenance");
        Assert.Contains("maintenance.strategy-history", (module["contents"]?["models"] ?? module["models"])!.AsArray().Select(m => (string?)m));
    }
}
