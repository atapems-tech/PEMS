using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the buyer's queue, its details and the decisions (accept an engineering requisition, add a demand to a Draft or a new requisition, dismiss or return) are the model
/// supply.demand; the page operations and the read and decision methods of the pre-procurement service are gone. Spec tests on the shipped definitions and on the generic input they add:
/// <c>workflow.execute</c> names the instance by its record (<c>objectType</c> + <c>recordId</c>) and leaves a record without a running instance alone (<c>idle: skip</c>).
/// </summary>
public sealed class PreProcurementDefinitionTests
{
    private const string Demand = "supply.demand", Requisition = "supply.material-requisition", Item = "supply.mr-item";

    private static JsonObject File(string kind, string key)
        => (JsonObject)JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, kind, "core", key + ".json")))!["payload"]!;

    private static JsonObject Section(string section, string name) => (JsonObject)File("model", Demand)[section]![name]!["payload"]!;

    private static List<JsonObject> Steps(string action) => ((JsonArray)Section("actions", action)["parameters"]!["steps"]!).OfType<JsonObject>().ToList();

    private static RecordType Type(string key) => ModelRecords.Parse("core", key[(key.IndexOf('.') + 1)..], ShippedDefinitions.Payload("model", key));

    private static string[] Refusals(JsonObject step) => ((JsonArray?)step["parameters"]!["refuse"] ?? []).Select(r => (string)r!["when"]!).ToArray();

    // ---------------------------------------------------------------- the model

    [Fact]
    public void The_demand_model_reads_every_column_the_queue_shows_and_the_decisions_write()
    {
        var type = Type(Demand);
        foreach (var field in new[] { "source-type", "source-requisition", "requisition", "material-item", "uom-id", "warehouse-id", "work-order", "description", "quantity", "status", "raised-at",
                     "raised-by-user", "decision-reason", "decided-at", "decided-by-employee", "decided-by-user" })
            Assert.NotNull(type.Field(field));
        var columns = (JsonObject)File("model", Demand)["storage"]!["adopt"]!["columns"]!;
        foreach (var (_, column) in columns) Assert.NotNull(typeof(PEMS.Domain.Entities.ProcurementDemand).GetProperty((string)column!));
        Assert.Equal("PreProcurement.Edit", (string)File("model", Demand)["access"]!["gates"]!["decide"]!["permission"]!);
    }

    [Fact]
    public void The_queue_and_the_details_are_record_grids_with_the_columns_of_the_old_rows()
    {
        var queue = Section("sources", "pre-procurement-queue");
        Assert.Equal(("record", "PreProcurement.View", Demand), ((string)queue["provider"]!, (string)queue["permission"]!, (string)queue["parameters"]!["recordType"]!));
        Assert.Null(queue["parameters"]!["limit"]);   // SCRUM-1384: every row, paged
        // SCRUM-1385: Open before all the decided ones, each part the newest first; the user sorts by the number a column shows
        var type = Type(Demand);
        ModelAdoptions.Set(type.Key, new AdoptedTable("[dbo].[ProcurementDemands]", File("model", Demand)["storage"]!["adopt"]!["columns"]!.AsObject().ToDictionary(c => c.Key, c => $"[{c.Value}]")));
        var first = Assert.Single(RecordOrderBy.Sql(type, queue["parameters"]!["orderBy"]!.ToJsonString(), new HashSet<string>()));
        Assert.StartsWith("(CASE WHEN", first); Assert.Contains("Open", first); Assert.EndsWith(" DESC", first);
        Assert.Equal("-raised-at", (string)queue["parameters"]!["sort"]![0]!);
        Assert.Contains("requisitionNumber", RecordWholeList.Added(((JsonObject)queue["parameters"]!).ToDictionary(p => p.Key, p => p.Value?.ToJsonString())));
        var shown = (JsonObject p) => ((JsonArray)p["fields"]!).Where(f => f is JsonValue).Select(f => (string)f!)
            .Select(f => p["as"]!.AsObject().FirstOrDefault(a => (string)a.Value! == f).Key ?? f)
            .Concat(p["as"]!.AsObject().Select(a => a.Key)).Concat(((JsonArray)p["lookups"]!).Select(l => (string)l!["name"]!)).Concat(((JsonArray)p["computed"]!).Select(c => (string)c!["name"]!)).ToHashSet();
        var queueColumns = shown((JsonObject)queue["parameters"]!);
        foreach (var column in new[] { "procurementDemandId", "source", "sourceNumber", "item", "quantity", "unit", "warehouse", "status", "raisedAt", "raisedBy", "requisition" })
            Assert.Contains(column, queueColumns);

        var detail = Section("sources", "pre-procurement-detail");
        Assert.Equal("param:id", (string)detail["parameters"]!["where"]!["id"]!);
        var detailColumns = shown((JsonObject)detail["parameters"]!);
        foreach (var column in new[] { "procurementDemandId", "source", "sourceNumber", "sourceHref", "item", "quantity", "unit", "warehouse", "status", "raisedAt", "raisedBy", "requisition",
                     "materialRequisitionId", "inCatalogue", "decisionReason", "decidedAt", "decidedBy", "isMaterialRequisition", "isOpen", "canConvert", "canAccept", "canDismiss" })
            Assert.Contains(column, detailColumns);
        var flags = ((JsonArray)detail["parameters"]!["computed"]!).ToDictionary(c => (string)c!["name"]!, c => (string)c!["expression"]!);
        Assert.All(new[] { "canConvert", "canAccept", "canDismiss" }, f => Assert.StartsWith("hasPermission('PreProcurement.Edit') && row.status == 'Open'", flags[f]));

        // the page reads the model's sources and calls no operation
        var screen = System.IO.File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "screen", "core", "core.pre-procurement.json"));
        Assert.DoesNotContain("operation", screen, StringComparison.Ordinal);
        Assert.Contains("/d/pre-procurement-queue", screen, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- the decisions

    [Theory]
    [InlineData("pre-procurement-accept")]
    [InlineData("pre-procurement-dismiss")]
    [InlineData("pre-procurement-convert-existing")]
    [InlineData("pre-procurement-convert-new")]
    public void A_decision_is_steps_of_registered_handlers_behind_the_edit_right(string action)
    {
        var payload = Section("actions", action);
        Assert.Equal(("action.steps", "PreProcurement.Edit"), ((string)payload["handler"]!, (string)payload["permission"]!));
        Assert.DoesNotContain("operation.invoke", payload.ToJsonString(), StringComparison.Ordinal);
        var handlers = ShippedKinds.ActionHandlers().ToDictionary(h => h.Key, StringComparer.Ordinal);
        var steps = Steps(action);
        foreach (var step in steps) Assert.Empty(handlers[(string)step["handler"]!].ValidateParameters(step["parameters"] as JsonObject));

        // the demand is read, checked (still open), written through the gate "decide", and its review in the buyer's queue is closed last
        Assert.Equal(("record.read", Demand), ((string)steps[0]["handler"]!, (string)steps[0]["parameters"]!["recordType"]!));
        Assert.Equal("values.compute", (string)steps[1]["handler"]!);
        Assert.Contains("values.status != 'Open'", Refusals(steps[1]));
        var decision = steps.Single(s => (string?)s["as"] == "decision");
        Assert.Equal(("record.update", Demand, "decide"), ((string)decision["handler"]!, (string)decision["parameters"]!["recordType"]!, (string)decision["parameters"]!["gate"]!));
        Assert.Equal(("step:c.now", "context:employeeId", "step:c.user"), ((string)decision["values"]!["decidedAt"]!, (string)decision["values"]!["decidedByEmployee"]!, (string)decision["values"]!["decidedByUser"]!));
        var review = steps[^1];
        Assert.Equal(("workflow.execute", "ProcurementDemand", "skip", "field:id"),
            ((string)review["handler"]!, (string)review["parameters"]!["objectType"]!, (string)review["parameters"]!["idle"]!, (string)review["values"]!["recordId"]!));
        Assert.True(steps.IndexOf(decision) < steps.IndexOf(review));
    }

    [Fact]
    public void Accept_takes_only_an_engineering_requisition_and_the_others_only_a_material_demand()
    {
        Assert.Contains("values.source != 'MaterialRequisition'", Refusals(Steps("pre-procurement-accept")[1]));
        Assert.Contains("values.source == 'MaterialRequisition'", Refusals(Steps("pre-procurement-convert-existing")[1]));
        Assert.Contains("values.source == 'MaterialRequisition'", Refusals(Steps("pre-procurement-convert-new")[1]));
        Assert.Equal("literal:Accepted", (string)Steps("pre-procurement-accept").Single(s => (string?)s["as"] == "decision")["values"]!["status"]!);
        Assert.Equal("literal:Complete", (string)Steps("pre-procurement-accept")[^1]["values"]!["actionType"]!);
    }

    [Fact]
    public void Adding_to_a_requisition_writes_one_line_of_the_demand_and_links_both_ways()
    {
        var existing = Steps("pre-procurement-convert-existing");
        var mr = existing.Single(s => (string?)s["as"] == "mr");
        Assert.Equal(("record.read", "existingMrId", true), ((string)mr["handler"]!, (string)mr["parameters"]!["match"]!["id"]!, (bool)mr["parameters"]!["where"]!["is-active"]!));
        Assert.Contains("values.state != 'draft'", Refusals(existing.Single(s => (string?)s["as"] == "draft")));
        var line = existing.Single(s => (string?)s["as"] == "line");
        Assert.Equal(("record.create", Item, "add"), ((string)line["handler"]!, (string)line["parameters"]!["recordType"]!, (string)line["parameters"]!["gate"]!));   // the edit right of the requisition
        Assert.Equal("edit", (string)File("model", Item)["access"]!["gates"]!["add"]!["anyOf"]![0]!["gate"]!);
        var item = Type(Item);
        Assert.All(line["parameters"]!["map"]!.AsObject(), m => Assert.NotNull(item.Field((string)m.Value!)));
        Assert.Equal(("field:existingMrId", "step:d.description", "step:part.MaterialCode", "step:unit.Name", "field:id"),
            ((string)line["values"]!["requisition"]!, (string)line["values"]!["description"]!, (string)line["values"]!["partNumber"]!, (string)line["values"]!["unit"]!, (string)line["values"]!["demand"]!));
        Assert.Equal(("literal:Converted", "field:existingMrId"), ((string)existing.Single(s => (string?)s["as"] == "decision")["values"]!["status"]!, (string)existing.Single(s => (string?)s["as"] == "decision")["values"]!["requisition"]!));

        // a new requisition is written by its model (number, project and discipline checks, first status) behind its create right; its line needs no edit right of it
        var fresh = Steps("pre-procurement-convert-new");
        var created = fresh.Single(s => (string?)s["as"] == "mr");
        Assert.Equal(("record.create", Requisition, "create"), ((string)created["handler"]!, (string)created["parameters"]!["recordType"]!, (string)created["parameters"]!["gate"]!));
        Assert.Equal("MaterialRequisition.Create", (string)File("model", Requisition)["access"]!["gates"]!["create"]!["permission"]!);
        Assert.Null(fresh.Single(s => (string?)s["as"] == "line")["parameters"]!["gate"]);
        Assert.Equal("step:mr.id", (string)fresh.Single(s => (string?)s["as"] == "line")["values"]!["requisition"]!);
        Assert.True(fresh.FindIndex(s => (string?)s["as"] == "mr") < fresh.FindIndex(s => (string?)s["as"] == "decision"));   // one transaction: a refused requisition leaves the demand open
    }

    [Fact]
    public void Dismiss_needs_a_reason_and_sends_an_engineering_requisition_back_to_approved()
    {
        var steps = Steps("pre-procurement-dismiss");
        Assert.Equal("isEmpty(trim(values.reason))", Refusals(steps[1])[0]);
        Assert.Equal(("literal:Dismissed", "step:c.reason"), ((string)steps[2]["values"]!["status"]!, (string)steps[2]["values"]!["decisionReason"]!));
        var back = steps.Single(s => (string?)s["as"] == "back");
        Assert.Equal(("workflow.transition", Requisition, "literal:return"), ((string)back["handler"]!, (string)back["parameters"]!["recordType"]!, (string)back["values"]!["transition"]!));
        var when = (string)back["when"]!;
        Assert.True(StepsAction.Runs(when, new Dictionary<string, string?>(), new Dictionary<string, string?> { ["c.returned"] = "7", ["mr.state"] = "issued" }));
        Assert.False(StepsAction.Runs(when, new Dictionary<string, string?>(), new Dictionary<string, string?> { ["c.returned"] = "7", ["mr.state"] = "closed" }));
        Assert.False(StepsAction.Runs(when, new Dictionary<string, string?>(), new Dictionary<string, string?> { ["c.returned"] = "", ["mr.state"] = "issued" }));
        Assert.Equal(("literal:Cancel", "step:c.reason"), ((string)steps[^1]["values"]!["actionType"]!, (string)steps[^1]["values"]!["comment"]!));

        // the move back exists only for this: the buyer's right, and never while a demand of the requisition is open or accepted
        var move = ((JsonArray)File("flow", Requisition)["transitions"]!).OfType<JsonObject>().Single(t => (string)t["slug"]! == "return");
        Assert.Equal(("issued", "approved", "return"), ((string)move["from"]![0]!, (string)move["to"]!, (string)move["gate"]!));
        Assert.Equal("PreProcurement.Edit", (string)File("model", Requisition)["access"]!["gates"]!["return"]!["permission"]!);
        var guard = (JsonObject)move["guards"]![0]!;
        Assert.Equal("counts.live > 0", (string)guard["when"]!);
        Assert.Equal(Demand, (string)guard["counts"]!["live"]!["recordType"]!);
    }

    // ---------------------------------------------------------------- the generic input

    [Fact]
    public void Workflow_execute_may_name_the_instance_by_its_record_and_skip_an_idle_one()
    {
        var action = new WorkflowExecuteAction(null!);
        Assert.Empty(action.ValidateParameters(new JsonObject { ["objectTypes"] = new JsonArray("A", "B") }));
        Assert.Empty(action.ValidateParameters(new JsonObject { ["objectTypes"] = new JsonArray("A", "B"), ["objectType"] = "B", ["idle"] = "skip" }));
        Assert.Equal(["/objectType"], action.ValidateParameters(new JsonObject { ["objectTypes"] = new JsonArray("A"), ["objectType"] = "C" }).Select(e => e.Pointer).ToArray());
        Assert.Equal(["/idle"], action.ValidateParameters(new JsonObject { ["objectTypes"] = new JsonArray("A"), ["idle"] = "refuse" }).Select(e => e.Pointer).ToArray());
        Assert.NotEmpty(action.ValidateParameters(new JsonObject { ["objectType"] = "A" }));   // objectTypes stays required
    }
}
