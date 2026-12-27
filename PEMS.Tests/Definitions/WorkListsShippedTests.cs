using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350: the work order list, my work orders, the counters, the work request list and the discipline and failure mode choices of the request form are sources over the models
/// (the operations WorkOrderPage.List, Mine, Counts and WorkRequestPage.List, DisciplineChoices, FailureModeChoices are deleted), and so are the two status histories. What the operations answered, on the shipped sources.
/// </summary>
public sealed class WorkListsShippedTests
{
    private static JsonObject Payload(string key) => ShippedDefinitions.Payload("data-source", key);
    private static JsonObject Parameters(string key) => (JsonObject)Payload(key)["parameters"]!;

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Objects(p.Value)).Prepend(o),
        JsonArray a => a.SelectMany(Objects),
        _ => [],
    };

    private static List<string> Columns(string page) => Objects(ShippedDefinitions.Payload("page", page)).Where(o => (string?)o["id"] is "list" or "requests")
        .SelectMany(o => (o["inputs"]?["columns"] as JsonArray ?? []).Select(c => (string)c!["key"]!)).Where(k => k != "_actions").ToList();

    [Theory]
    [InlineData("work-order-list", "work-orders", "WorkOrder.View")]
    [InlineData("work-order-mine", "work-orders-mine", "WorkOrder.View")]
    [InlineData("work-request-list", "work-requests", "WorkRequest.View")]
    public void A_list_is_a_valid_record_source_that_gives_every_column_of_its_page_under_the_old_permission(string source, string page, string permission)
    {
        Assert.Equal(("record", permission), ((string?)Payload(source)["provider"], (string?)Payload(source)["permission"]));
        var p = Parameters(source);
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(p));
        var given = p["fields"]!.AsArray().OfType<JsonValue>().Select(f => (string)f!).Concat(p["lookups"]!.AsArray().Select(l => (string)l!["name"]!)).Concat(((JsonObject)p["as"]!).Select(a => a.Key)).ToHashSet(StringComparer.Ordinal);
        var columns = Columns(page);
        Assert.NotEmpty(columns);
        Assert.Empty(columns.Where(c => !given.Contains(c)));
        Assert.All(p["lookups"]!.AsArray().Where(l => l!["label"] is not null), l => Assert.Equal("grid", (string?)l!["labelAccess"]));   // the names show to every reader of the list, as before
        Assert.Null(p["limit"]);   // every row, paged
        Assert.True((bool)p["where"]!["is-active"]!);
        Assert.Equal("param:status?", (string?)p["where"]!["status"]);
    }

    [Fact]
    public void My_work_orders_are_the_list_of_the_users_employee()
    {
        var all = (JsonObject)Parameters("work-order-list").DeepClone();
        var mine = (JsonObject)Parameters("work-order-mine").DeepClone();
        Assert.Equal("$userEmployee", (string?)mine["where"]!["assigned-employee"]);
        ((JsonObject)mine["where"]!).Remove("assigned-employee");
        Assert.True(JsonNode.DeepEquals(all, mine));
        Assert.Equal("param:equipmentId?", (string?)all["where"]!["equipment"]);
        Assert.Equal("-created-at", (string?)all["sort"]![0]);
    }

    [Fact]
    public void The_counters_count_the_active_work_orders_by_the_old_statuses()
    {
        var p = Parameters("work-order-counts");
        Assert.Equal(("record-aggregate", "WorkOrder.View"), ((string?)Payload("work-order-counts")["provider"], (string?)Payload("work-order-counts")["permission"]));
        Assert.Empty(new RecordAggregateProvider(null!).ValidateParameters(p));
        Assert.True((bool)p["where"]!["is-active"]!);
        string Where(string name) => p["measures"]!.AsArray().Single(m => (string?)m!["name"] == name)!["where"]!.ToJsonString();
        Assert.Equal("""{"status":"Open"}""", Where("open"));
        Assert.Equal("""{"status":{"in":["InProgress","Assigned"]}}""", Where("inProgress"));
        Assert.Equal("""{"status":{"in":["Completed","Closed"]}}""", Where("completed"));
        Assert.Equal("""{"priority":"Critical","status":{"notIn":["Completed","Closed"]}}""", Where("criticalOpen"));
    }

    private sealed class Store(params PublishedDefinition[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default) => Task.FromResult(items.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PublishedDefinition>>(items.Where(d => d.Kind == kind).ToList());
    }

    /// <summary>A user whose roles hold exactly these permissions; a definition without a permission is open.</summary>
    private sealed class Holds(params string[] permissions) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(permission is null || permissions.Contains(permission));
    }

    [Theory]
    [InlineData("WorkRequest.Create", true)]
    [InlineData("WorkRequest.View", false)]
    public async Task The_named_permission_opens_the_options_and_the_model_stays_closed_to_its_holder(string held, bool may)
    {
        var services = new ServiceCollection().AddSingleton<IDefinitionAccess>(new Holds(held)).AddSingleton(new RecordTypeRegistry(new Store(
            new PublishedDefinition("model", "maintenance.failure-mode", "core", 1, ShippedDefinitions.Payload("model", "maintenance.failure-mode").ToJsonString(), "h")))).BuildServiceProvider();
        var asked = new Dictionary<string, string?> { ["recordType"] = "maintenance.failure-mode", ["permission"] = (string?)Parameters("work-request-failure-modes")["permission"] };
        static string? Condition(RecordType type) => RecordRowAccess.Condition(type, ["Requester"], "ali", _ => "@p0");

        var (type, open) = await RecordAccess.ReadGateAsync(services, asked, ["Requester"], default);
        Assert.Equal(may, open);
        if (may) Assert.Null(Condition(type!));   // every row the where keeps

        // the same user through the model's own read: the row access keeps every row back
        asked.Remove("permission");
        var (own, _) = await RecordAccess.ReadGateAsync(services, asked, ["Requester"], default);
        Assert.Contains("1 = 0", Condition(own!), StringComparison.Ordinal);
    }

    /// <summary>A form or a list of one module reads the rows of another module's model under its own right; a row rule that named that right would open the model's own pages to its holders.</summary>
    [Theory]
    [InlineData("maintenance.failure-mode", "MaintenanceMasterData.View")]
    [InlineData("maintenance.failure-cause", "MaintenanceMasterData.View")]
    [InlineData("maintenance.failure-effect", "MaintenanceMasterData.View")]
    [InlineData("maintenance.failure-consequence", "MaintenanceMasterData.View")]
    [InlineData("maintenance.strategy-type", "MaintenanceStrategy.View")]
    [InlineData("maintenance.strategy", "MaintenanceStrategy.View")]
    [InlineData("maintenance.strategy-assignment", "MaintenanceStrategy.View")]
    [InlineData("maintenance.strategy-history", "MaintenanceStrategy.View")]
    [InlineData("reliability.condition-reading", "Reliability.View")]
    [InlineData("work.maintenance-history")]   // administrators; the import screen reads its batch under its own rights
    [InlineData("work.pm-plan", "MaintenancePlan.View")]
    [InlineData("assets.equipment-criticality", "EquipmentCriticality.View")]
    public void A_model_gives_its_rows_to_the_holders_of_one_right(string model, params string[] permissions)
        => Assert.Equal(permissions, ShippedDefinitions.Payload("model", model)["rowAccess"]!["rules"]!.AsArray().Select(r => (string?)r!["permission"]).OfType<string>());

    [Theory]
    [InlineData("strategy-form-modes")]
    [InlineData("strategy-form-causes")]
    [InlineData("strategy-form-modes-opts")]
    [InlineData("strategy-form-causes-opts")]
    public void The_strategy_form_reads_the_failure_codes_under_its_own_right(string source)
    {
        var parameters = Parameters(source);
        Assert.Equal("MaintenanceStrategy.View", (string?)Payload(source)["permission"]);
        if ((string?)Payload(source)["provider"] == "record")
        {
            Assert.True((bool?)parameters["allRows"] ?? (string?)parameters["permission"] == "MaintenanceStrategy.View");
            Assert.Empty(new RecordGridProvider(null!).ValidateParameters(parameters));
            return;
        }
        Assert.Equal("MaintenanceStrategy.View", (string?)parameters["permission"]);
        Assert.Empty(new RecordOptionsProvider(null!).ValidateParameters(parameters));
    }

    [Theory]
    [InlineData("maintenance-plan-list")]
    [InlineData("work-request-head")]
    public void The_criticality_class_is_shown_to_every_reader_of_the_list(string source)
    {
        var count = Parameters(source)["counts"]!.AsArray().Single(c => (string?)c!["name"] == "criticalityClass")!;
        Assert.True((bool)count["everyRow"]!);
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(Parameters(source)));
    }

    [Fact]
    public void The_choices_of_the_request_form_need_the_right_to_create_a_request_and_its_user_may_read_them()
    {
        foreach (var key in new[] { "work-request-disciplines", "work-request-failure-modes" }) Assert.Equal("WorkRequest.Create", (string?)Payload(key)["permission"]);

        Assert.Empty(new RecordOptionsProvider(null!).ValidateParameters(Parameters("work-request-failure-modes")));
        Assert.Equal("{code} - {name}", (string?)Parameters("work-request-failure-modes")["label"]);
        // read under the right of the form: the model itself does not name it, else its own pages would open too
        Assert.Equal("WorkRequest.Create", (string?)Parameters("work-request-failure-modes")["permission"]);

        // the discipline names are read through the lookup of the request: its label and nothing more
        var disciplines = Parameters("work-request-disciplines");
        var request = ShippedDefinitions.Payload("model", "work.work-request");
        var field = request["fields"]!.AsArray().Single(f => (string?)f!["slug"] == (string?)disciplines["field"])!;
        Assert.Equal(("organization.discipline", "work.work-request", "name"), ((string?)disciplines["recordType"], (string?)disciplines["model"], (string?)disciplines["label"]));
        Assert.Equal(("organization.discipline", "name", "model"), ((string?)field["target"], (string?)field["targetLabel"], (string?)field["labelWith"]));
        Assert.Contains("read", request["everyone"]!.AsArray().Select(e => (string?)e));
        Assert.Equal("none", (string?)request["rowAccess"]!["default"]);   // reading the model opens no row
    }

    [Theory]
    [InlineData("work-order-status-history", "work.work-order-status", "work-order", "WorkOrder.View", "when,fromStatus,toStatus,reason,by")]
    [InlineData("work-request-status-history", "work.work-request-status", "work-request", "WorkRequest.View", "fromStatus,toStatus,changedBy,changedDate,reason")]
    public void A_status_history_reads_the_changes_of_one_record_newest_first(string source, string model, string parent, string permission, string columns)
    {
        var p = Parameters(source);
        Assert.Equal((model, permission), ((string?)p["recordType"], (string?)Payload(source)["permission"]));
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(p));
        Assert.Equal("param:id", (string?)p["where"]![parent]);
        Assert.Equal("-changed-date", (string?)p["sort"]![0]);
        var given = p["fields"]!.AsArray().OfType<JsonValue>().Select(f => (string)f!).Concat(p["lookups"]!.AsArray().Select(l => (string)l!["name"]!)).Concat(((JsonObject)p["as"]!).Select(a => a.Key))
            .Concat((p["computed"] as JsonArray ?? []).Select(c => (string)c!["name"]!)).ToHashSet(StringComparer.Ordinal);
        Assert.All(columns.Split(','), c => Assert.Contains(c, given));

        var type = ShippedDefinitions.Payload("model", model);
        Assert.Equal("none", (string?)type["rowAccess"]!["default"]);
        Assert.Contains(type["rowAccess"]!["rules"]!.AsArray(), r => (string?)r!["permission"] == permission);
        // the flow and the steps write the history, never a page: the derived create, edit and delete are off
        Assert.True((bool)type["adopt"]!["write"]!);
        Assert.All(new[] { "create", "edit", "delete" }, a => Assert.Contains(a, type["derivedOff"]!.AsArray().Select(d => (string?)d)));
    }
}
