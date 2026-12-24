using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the maintenance plan list, the meter reading and the deactivation are the source and the actions of the SHIPPED model <c>work.pm-plan</c> (the table
/// MaintenancePlans); MaintenancePlanService and the operations MaintenancePlanPage.List and RecordMeterReading are deleted. Spec tests on the shipped definitions for what the old code did:
/// the columns the page binds, the overdue rule (the due date has passed, or the last meter reading reached the next meter due), the meter reading that moves the next meter due by the
/// meter interval and changes nothing on a plan without a meter trigger. Pure: no database.
/// </summary>
public sealed class PmPlanShippedTests
{
    private static RecordType Type() => ModelRecords.Parse("work", "pm-plan", ShippedDefinitions.Payload("model", "work.pm-plan"));

    private static JsonObject List() => (JsonObject)ShippedDefinitions.Payload("data-source", "maintenance-plan-list")["parameters"]!;

    private static JsonObject Step(string name)
        => ((JsonArray)ShippedDefinitions.Payload("action", "maintenance-plan-record-meter")["parameters"]!["steps"]!).OfType<JsonObject>().Single(s => (string?)s["as"] == name);

    [Fact]
    public void The_model_holds_the_columns_of_the_plans_table_and_its_parts_are_shipped()
    {
        var type = Type();
        foreach (var field in new[] { "plan-number", "title", "equipment", "strategy", "job-plan", "trigger-type", "interval-days", "meter-interval", "last-execution-meter-reading", "next-due-meter-reading", "next-due-date" })
            Assert.NotNull(type.Field(field));
        Assert.True(ShippedDefinitions.Exists("data-source", "maintenance-plan-list"));
        Assert.True(ShippedDefinitions.Exists("form", "maintenance-plan-record-meter"));
        Assert.True(ShippedDefinitions.Exists("action", "maintenance-plan-record-meter"));
        Assert.True(ShippedDefinitions.Exists("action", "maintenance-plan-deactivate"));
        Assert.True(ShippedDefinitions.Exists("model", "assets.equipment-criticality"));   // the criticality column of the list
    }

    [Fact]
    public void The_list_reads_the_active_plans_by_due_date_under_the_old_right_and_gives_the_names_the_page_binds()
    {
        var source = ShippedDefinitions.Payload("data-source", "maintenance-plan-list");
        var list = List();

        Assert.Equal("record", (string?)source["provider"]);
        Assert.Equal("MaintenancePlan.View", (string?)source["permission"]);
        Assert.Equal("work.pm-plan", (string?)list["recordType"]);
        // the strategy type is read under the right of the list: a reader of the plans needs no MaintenanceStrategy.View
        var strategy = list["lookups"]!.AsArray().OfType<JsonObject>().Single(l => (string?)l["name"] == "strategyType");
        Assert.Equal(("strategy", "strategy-type", "grid"), ((string?)strategy["field"], (string?)strategy["label"], (string?)strategy["labelAccess"]));
        Assert.Equal("maintenance.strategy", Type().Field("strategy")!.Target);
        Assert.True((bool)list["where"]!["is-active"]!);
        Assert.Equal("next-due-date", (string?)((JsonArray)list["sort"]!)[0]);   // the nearest due first, as the old list
        Assert.Null(list["limit"]);   // SCRUM-1384: every row, paged

        var names = new HashSet<string>(StringComparer.Ordinal) { "id", "title" };
        foreach (var a in (JsonObject)list["as"]!) names.Add(a.Key);
        foreach (var l in ((JsonArray)list["lookups"]!).OfType<JsonObject>())
        {
            names.Add((string)l["name"]!);
            foreach (var c in l["columns"] as JsonObject ?? []) names.Add(c.Key);
        }
        foreach (var key in new[] { "counts", "computed" })
            foreach (var c in ((JsonArray)list[key]!).OfType<JsonObject>()) names.Add((string)c["name"]!);

        var page = System.IO.File.ReadAllText(System.IO.Path.Combine(ShippedDefinitions.Folder, "screen", "core", "core.maintenance-plans.json"));   // the screen file itself (a sectioned screen is shipped as its page, sources and actions)
        var grid = JsonNode.Parse(page)!["payload"]!["pages"]!["maintenance-plans"]!["payload"]!["regions"]!["content"]!.AsArray().OfType<JsonObject>().Single(r => (string?)r["id"] == "plans")["inputs"]!;
        Assert.Equal("/d/maintenance-plan-list", (string?)grid["url"]);
        Assert.Contains((string)grid["idField"]!, names);
        foreach (var column in grid["columns"]!.AsArray().OfType<JsonObject>().Select(c => (string)c["key"]!).Where(k => !k.StartsWith('_')))
            Assert.Contains(column, names);
    }

    private static bool? Overdue(Dictionary<string, object?> row)
    {
        var rows = new List<Dictionary<string, object?>> { row };
        RecordReadColumns.FillComputed(rows, (JsonArray)List()["computed"]!.DeepClone(), new Dictionary<string, object?>(), [], new DateTime(2026, 12, 22, 12, 0, 0));
        return rows[0]["isOverdue"] as bool?;
    }

    [Fact]
    public void A_plan_is_overdue_when_its_due_date_has_passed_or_its_meter_reached_the_next_due()
    {
        Assert.True(Overdue(new() { ["next-due-date"] = "2026-12-21T00:00:00", ["next-due-meter-reading"] = null, ["last-execution-meter-reading"] = null }));
        Assert.False(Overdue(new() { ["next-due-date"] = "2027-01-05T00:00:00", ["next-due-meter-reading"] = null, ["last-execution-meter-reading"] = null }));
        Assert.True(Overdue(new() { ["next-due-date"] = null, ["next-due-meter-reading"] = 2000m, ["last-execution-meter-reading"] = 2000m }));
        Assert.False(Overdue(new() { ["next-due-date"] = null, ["next-due-meter-reading"] = 2000m, ["last-execution-meter-reading"] = 1500m }));
        Assert.False(Overdue(new() { ["next-due-date"] = null, ["next-due-meter-reading"] = null, ["last-execution-meter-reading"] = null }));
    }

    [Fact]
    public void The_meter_reading_is_two_valid_steps_under_the_edit_right_and_touches_only_a_plan_with_a_meter_trigger()
    {
        var action = ShippedDefinitions.Payload("action", "maintenance-plan-record-meter");
        Assert.Equal("MaintenancePlan.Edit", (string?)action["permission"]);

        var read = Step("plan");
        Assert.Equal("record.read", (string?)read["handler"]);
        Assert.Empty(new RecordReadAction(null!).ValidateParameters((JsonObject)read["parameters"]!));
        Assert.NotNull(read["parameters"]!["missing"]);   // a plan that is not there refuses, as the old operation did

        var write = Step("meter");
        Assert.Equal(RecordUpdateWhereAction.HandlerKey, (string?)write["handler"]);
        var parameters = (JsonObject)write["parameters"]!;
        Assert.Empty(new RecordUpdateWhereAction(null!).ValidateParameters(parameters));
        var where = (JsonObject)parameters["where"]!;
        Assert.Equal("param:planId", (string?)where["id"]);
        Assert.Equal(["Meter", "Both"], ((JsonArray)where["trigger-type"]!["in"]!).Select(v => (string)v!));
        Assert.False((bool)where["meter-interval"]!["null"]!);   // no meter interval: nothing changes and the action still succeeds (count 0)
    }

    [Fact]
    public void The_reading_becomes_the_last_reading_and_the_next_due_is_the_reading_plus_the_interval()
    {
        var set = (JsonObject)Step("meter")["parameters"]!["set"]!;
        var values = new Dictionary<string, string?> { ["planId"] = "5", ["currentReading"] = "1250.5" };
        var row = new Dictionary<string, object?> { ["trigger-type"] = "Meter", ["meter-interval"] = 2000m, ["last-execution-meter-reading"] = 1000m, ["next-due-meter-reading"] = 3000m };

        var (changes, problem) = RecordUpdateWhereAction.Changes(Type(), set, values, row, "planner");

        Assert.Null(problem);
        Assert.Equal(1250.5m, Convert.ToDecimal(changes!["last-execution-meter-reading"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(3250.5m, Convert.ToDecimal(changes["next-due-meter-reading"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(2, changes.Count);
    }

    [Fact]
    public void The_deactivation_is_the_models_delete_that_only_switches_the_plan_off_behind_the_edit_gate()
    {
        var action = ShippedDefinitions.Payload("action", "maintenance-plan-deactivate");
        Assert.Equal("record.delete", (string?)action["handler"]);
        Assert.Equal("MaintenancePlan.Edit", (string?)action["permission"]);
        Assert.Equal("work.pm-plan", (string?)action["parameters"]!["recordType"]);
        Assert.True((bool)action["parameters"]!["deactivate"]!);
        Assert.Equal("edit", (string?)action["parameters"]!["gate"]);
        Assert.Equal("MaintenancePlan.Edit", (string?)ShippedDefinitions.Payload("model", "work.pm-plan")["gates"]!["edit"]!["permission"]);
    }
}
