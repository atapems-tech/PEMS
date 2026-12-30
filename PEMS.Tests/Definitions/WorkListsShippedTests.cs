using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350: who reads what in the lists and the choices of the work module: the labels, the models of other modules behind a form, the own work orders and the status histories.
/// </summary>
public sealed class WorkListsShippedTests
{
    private static JsonObject Payload(string key) => ShippedDefinitions.Payload("data-source", key);
    private static JsonObject Parameters(string key) => (JsonObject)Payload(key)["parameters"]!;

    [Theory]
    [InlineData("work-order-list")]
    [InlineData("work-order-mine")]
    [InlineData("work-request-list")]
    public void The_names_in_a_list_show_to_every_reader_of_the_list(string source)
        => Assert.All(Parameters(source)["lookups"]!.AsArray().Where(l => l!["label"] is not null), l => Assert.Equal("grid", (string?)l!["labelAccess"]));

    [Fact]
    public void My_work_orders_are_the_ones_of_the_users_own_employee()
        => Assert.Equal("$userEmployee", (string?)Parameters("work-order-mine")["where"]!["assigned-employee"]);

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
        var services = new ServiceCollection().AddSingleton<IDefinitionAccess>(new Holds(held)).AddSingleton(new RecordModelRegistry(new Store(
            new PublishedDefinition("model", "maintenance.failure-mode", "core", 1, ShippedDefinitions.Payload("model", "maintenance.failure-mode").ToJsonString(), "h")))).BuildServiceProvider();
        var asked = new Dictionary<string, string?> { ["model"] = "maintenance.failure-mode", ["permission"] = (string?)Parameters("work-request-failure-modes")["permission"] };
        static string? Condition(RecordModel type) => RecordRowAccess.Condition(type, ["Requester"], "ali", _ => "@p0");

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
            return;
        }
        Assert.Equal("MaintenanceStrategy.View", (string?)parameters["permission"]);
    }

    [Theory]
    [InlineData("maintenance-plan-list")]
    [InlineData("work-request-head")]
    public void The_criticality_class_is_shown_to_every_reader_of_the_list(string source)
    {
        var count = Parameters(source)["counts"]!.AsArray().Single(c => (string?)c!["name"] == "criticalityClass")!;
        Assert.True((bool)count["everyRow"]!);
    }

    [Fact]
    public void The_choices_of_the_request_form_need_the_right_to_create_a_request_and_its_user_may_read_them()
    {
        foreach (var key in new[] { "work-request-disciplines", "work-request-failure-modes" }) Assert.Equal("WorkRequest.Create", (string?)Payload(key)["permission"]);

        // read under the right of the form: the model itself does not name it, else its own pages would open too
        Assert.Equal("WorkRequest.Create", (string?)Parameters("work-request-failure-modes")["permission"]);

        // the discipline names are read through the lookup of the request: its label and nothing more
        var disciplines = Parameters("work-request-disciplines");
        var request = ShippedDefinitions.Payload("model", "work.work-request");
        var field = request["fields"]!.AsArray().Single(f => (string?)f!["slug"] == (string?)disciplines["field"])!;
        Assert.Equal(("organization.discipline", "work.work-request", "name"), ((string?)disciplines["model"], (string?)disciplines["fieldOf"], (string?)disciplines["label"]));
        Assert.Equal(("organization.discipline", "name", "model"), ((string?)field["target"], (string?)field["targetLabel"], (string?)field["labelWith"]));
        Assert.Contains("read", request["everyone"]!.AsArray().Select(e => (string?)e));
        Assert.Equal("none", (string?)request["rowAccess"]!["default"]);   // reading the model opens no row
    }

    /// <summary>The flow and the steps write the history, never a page: the derived create, edit and delete are off.</summary>
    [Theory]
    [InlineData("work.work-order-status", "WorkOrder.View")]
    [InlineData("work.work-request-status", "WorkRequest.View")]
    public void A_status_history_is_read_under_the_right_of_its_record_and_never_changed_by_a_page(string model, string permission)
    {
        var type = ShippedDefinitions.Payload("model", model);

        Assert.Equal("none", (string?)type["rowAccess"]!["default"]);
        Assert.Contains(type["rowAccess"]!["rules"]!.AsArray(), r => (string?)r!["permission"] == permission);
        Assert.True((bool)type["adopt"]!["write"]!);
        Assert.All(new[] { "create", "edit", "delete" }, a => Assert.Contains(a, ModelDerivedOff.Of(type.AsObject())));
    }
}
