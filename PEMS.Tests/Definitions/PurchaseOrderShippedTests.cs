using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350 (ERP round 1): the purchase order with its approval is the models core.purchase-order and core.po-line, the flow core.purchase-order and their actions; the purchase order
/// service, the approval service and the page operations are gone. Spec tests on the shipped definitions: the columns, the checks of the submit, the route by the authority rules, who may
/// approve or return, and that every step is accepted by the handler it names.
/// </summary>
public sealed class PurchaseOrderShippedTests
{
    private const string Order = "core.purchase-order", Line = "core.po-line";

    private static JsonObject File(string kind, string key)
        => (JsonObject)JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, kind, "core", key + ".json")))!["payload"]!;

    private static JsonObject Section(string section, string name) => (JsonObject)File("model", Order)[section]![name]!["payload"]!;
    private static List<JsonObject> Steps(string action) => ((JsonArray)Section("actions", action)["parameters"]!["steps"]!).OfType<JsonObject>().ToList();
    private static string[] Handlers(string action) => Steps(action).Select(s => (string)s["handler"]!).ToArray();
    private static JsonObject Step(string action, string name) => Steps(action).Single(s => (string?)s["as"] == name);
    private static string[] Refusals(JsonObject step) => ((JsonArray?)step["parameters"]!["refuse"] ?? []).Select(r => (string)r!["message"]!["en"]!).ToArray();
    private static JsonObject Transition(string slug) => ((JsonArray)File("flow", Order)["transitions"]!).OfType<JsonObject>().Single(t => (string)t["slug"]! == slug);

    private static readonly string[] Actions = ["po-create", "po-create-from-mr", "po-add-lines", "po-update-line", "po-remove-line", "po-submit", "po-route", "po-approve", "po-reject", "po-issue"];

    [Fact]
    public void The_models_sit_on_the_old_tables_column_by_column()
    {
        foreach (var (key, entity) in new[] { (Order, typeof(PEMS.Domain.Entities.PurchaseOrder)), (Line, typeof(PEMS.Domain.Entities.PurchaseOrderLine)) })
        {
            var adopt = (JsonObject)File("model", key)["storage"]!["adopt"]!;
            Assert.Equal(entity.Name, (string)adopt["entity"]!);
            Assert.NotNull(entity.GetProperty((string)adopt["table"]!["key"]!));
            var fields = ((JsonArray)File("model", key)["fields"]!).Select(f => (string)f!["slug"]!).ToHashSet();
            foreach (var (slug, column) in (JsonObject)adopt["columns"]!)
            {
                Assert.Contains(slug, fields);
                Assert.NotNull(entity.GetProperty(column is JsonObject mapped ? (string)mapped["column"]! : (string)column!));
            }
            foreach (var (_, column) in (JsonObject)adopt["system"]!) if (column is not null) Assert.NotNull(entity.GetProperty((string)column!));
        }
        // the status column keeps the words the table holds
        var states = (JsonObject)File("model", Order)["storage"]!["adopt"]!["columns"]!["state"]!["values"]!;
        Assert.Equal(["Draft", "Submitted", "Approved", "Issued", "Closed", "Cancelled"], states.Select(s => (string)s.Value!).ToArray());
        Assert.Equal(((JsonArray)File("flow", Order)["statuses"]!).Select(s => (string)s!["slug"]!).ToArray(), states.Select(s => s.Key).ToArray());
        // the number comes from the numbering scheme of the project; one number per project
        var number = ((JsonArray)File("model", Order)["fields"]!).OfType<JsonObject>().Single(f => (string)f["slug"]! == "po-number");
        Assert.Equal(("PurchaseOrder", "project-id"), ((string)number["numberingScheme"]!["type"]!, (string)number["numberingScheme"]!["project"]!));
        Assert.Equal(["project-id", "po-number"], ((JsonArray)File("model", Order)["rules"]!["unique"]![0]!["fields"]!).Select(f => (string)f!).ToArray());
        Assert.Equal(["order"], ((JsonArray)((JsonArray)File("model", Line)["fields"]!).OfType<JsonObject>().Single(f => (string)f["slug"]! == "line-no")["default"]!["next"]!["scope"]!).Select(f => (string)f!).ToArray());
    }

    [Fact]
    public void Every_action_is_a_list_of_steps_its_handlers_accept()
    {
        var handlers = ShippedKinds.ActionHandlers().GroupBy(h => h.Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var action in Actions)
        {
            var payload = Section("actions", action);
            Assert.Equal("action.steps", (string)payload["handler"]!);
            Assert.Empty(ShippedKinds.StepsHandler().ValidateParameters((JsonObject)payload["parameters"]!).Select(e => $"{action}{e.Pointer}: {e.Message}"));
            foreach (var step in Steps(action))
                Assert.Empty(handlers[(string)step["handler"]!].ValidateParameters(step["parameters"] as JsonObject).Select(e => $"{action}/{(string?)step["as"]}{e.Pointer}: {e.Message}"));
        }
        Assert.Equal(["PurchaseOrder.Create", "PurchaseOrder.Create", "PurchaseOrder.Edit", "PurchaseOrder.Edit", "PurchaseOrder.Edit", "PurchaseOrder.Edit", "PurchaseOrder.Edit", "PurchaseOrder.View",
            "PurchaseOrder.View", "PurchaseOrder.Approve"], Actions.Select(a => (string)Section("actions", a)["permission"]!).ToArray());
        // no page or model calls the deleted operations any more
        var called = Directory.EnumerateFiles(ShippedDefinitions.Folder, "*.json", SearchOption.AllDirectories)
            .SelectMany(file => System.Text.RegularExpressions.Regex.Matches(System.IO.File.ReadAllText(file), "\"model\":\\s*\"PurchaseOrder\",\\s*\"action\":\\s*\"(\\w+)\"").Select(m => m.Groups[1].Value))
            .Distinct().Order().ToArray();
        Assert.Empty(called);
    }

    [Fact]
    public void A_new_order_is_a_draft_with_its_creation_recorded_for_the_separation_of_duties()
    {
        Assert.Equal(["record.create", "access.record"], Handlers("po-create"));
        Assert.Equal("create", (string)Step("po-create", "po")["parameters"]!["gate"]!);
        Assert.Equal(("PurchaseOrder", "Create"), ((string)Step("po-create", "made")["parameters"]!["resource"]!, (string)Step("po-create", "made")["parameters"]!["action"]!));
        Assert.True((bool)((JsonArray)File("flow", Order)["statuses"]!).OfType<JsonObject>().Single(s => (string)s["slug"]! == "draft")["initial"]!);
        Assert.Equal("USD", (string)((JsonArray)File("model", Order)["fields"]!).OfType<JsonObject>().Single(f => (string)f["slug"]! == "currency")["default"]!);
    }

    [Fact]
    public void An_order_from_a_requisition_takes_each_free_item_as_a_line()
    {
        Assert.Equal(["record.read", "values.compute", "entity.read", "record.create", "record.read", "record.createFrom", "access.record"], Handlers("po-create-from-mr"));
        Assert.Equal(["record.read", "record.read", "values.compute", "record.read", "record.createFrom", "record.update"], Handlers("po-add-lines"));
        foreach (var action in new[] { "po-create-from-mr", "po-add-lines" })
        {
            // the requisition must be one that may feed an order: issued (or every item accepted from the queue), not ended, no open demand of its own
            var mr = (JsonObject)Step(action, "mr")["parameters"]!;
            Assert.True((bool)mr["optional"]!);
            Assert.Equal(["closed", "cancelled"], ((JsonArray)mr["where"]!["state"]!["notIn"]!).Select(s => (string)s!).ToArray());
            Assert.Equal("issued", (string)mr["where"]!["$or"]![0]!["state"]!);
            Assert.Equal("supply.demand", (string)mr["where"]!["notExists"]!["model"]!);
            var lines = (JsonObject)Step(action, "lines")["parameters"]!;
            Assert.Equal((Line, "order", "supply.mr-item"), ((string)lines["recordType"]!, (string)lines["parent"]!, (string)lines["source"]!["recordType"]!));
            Assert.Equal(Line, (string)lines["source"]!["where"]!["notExists"]!["model"]!);   // an item already on an order is not taken again
            Assert.Equal("Every item of this MR is already on a purchase order.", (string)lines["empty"]!["en"]!);
            Assert.Equal("left(source.description, 500)", (string)lines["values"]!["description"]!);
            Assert.Equal("source['material-item'] != null || source['catalogue-request'] != null", (string)lines["values"]!["is-stock-line"]!);
            Assert.Equal("source.demandWarehouse", (string)lines["values"]!["warehouse-id"]!);
            // the child fields the step writes exist
            var type = ModelRecords.Parse("core", "po-line", ShippedDefinitions.Payload("model", Line));
            foreach (var (field, _) in (JsonObject)lines["values"]!) Assert.NotNull(type.Field(field));
            foreach (var (_, field) in (JsonObject)lines["map"]!) Assert.NotNull(type.Field((string)field!));
        }
        Assert.Contains("This MR cannot feed a purchase order", Refusals(Step("po-create-from-mr", "c"))[0]);
        Assert.Equal(["Lines can be changed only while the PO is a draft (current status: {state}).", "This MR cannot feed a purchase order: it must be issued to procurement (and accepted in the procurement cartable) or raised from the cartable.",
            "The MR belongs to another project."], Refusals(Step("po-add-lines", "c")));
    }

    [Fact]
    public void A_line_changes_only_while_the_order_is_a_draft()
    {
        Assert.Equal(["record.read", "record.read", "values.compute", "entity.read", "record.update", "record.update"], Handlers("po-update-line"));
        Assert.Equal(["Lines can be changed only while the PO is a draft (current status: {state}).", "The quantity must be greater than zero.", "The unit price cannot be negative."], Refusals(Step("po-update-line", "c")));
        Assert.Equal("!isEmpty(values.warehouseId)", (string)Step("po-update-line", "place")["when"]!);   // an empty field keeps the warehouse
        Assert.Equal(["record.read", "record.read", "values.compute", "record.delete"], Handlers("po-remove-line"));
        Assert.Equal(["Lines can be changed only while the PO is a draft (current status: {state})."], Refusals(Step("po-remove-line", "c")));
    }

    [Fact]
    public void The_submit_checks_the_lines_totals_them_and_routes_by_the_lowest_fitting_authority_level()
    {
        Assert.Equal(["record.read", "record.measure", "values.compute", "record.update-where", "record.measure", "record.read", "workflow.transition", "workflow.start"], Handlers("po-submit"));
        Assert.Equal(["Lines can be changed only while the PO is a draft (current status: {state}).", "A purchase order needs at least one line.", "Enter the currency."], Refusals(Step("po-submit", "c")));
        // SCRUM-547: a stock line of a catalogue request takes its material, or the submit stops with the line named
        var link = (JsonObject)Step("po-submit", "link")["parameters"]!;
        Assert.Equal("po-stock-material", (string)link["find"]!["source"]!);
        Assert.Equal("found.id", (string)link["set"]!["material-item"]!);
        Assert.StartsWith("Line {= row['line-no']}: the part {= coalesce(row['part-number'], row.description)} has no material record", (string)link["refuse"]![0]!["message"]!["en"]!);
        Assert.True((bool)Section("sources", "po-stock-material")["parameters"]!["where"]!["is-stock-item"]!);
        // the total is the sum over the lines; the rule is the lowest active level of the currency whose range holds it
        Assert.Equal("row.quantity * row['unit-price']", (string)Step("po-submit", "sum")["parameters"]!["measures"]![0]!["expr"]!);
        var rule = (JsonObject)Step("po-submit", "rule")["parameters"]!;
        Assert.Equal(("core.po-authority-rule", "level", true), ((string)rule["recordType"]!, (string)rule["order"]!, (bool)rule["optional"]!));
        Assert.Equal("param:total", (string)rule["where"]!["min-amount"]!["lte"]!);
        Assert.Equal("param:total", (string)rule["where"]!["$or"]![1]!["max-amount"]!["gte"]!);
        // no rule: the order is submitted and waits (responsible not set); a rule: its role is the participant of the approval task
        var start = Step("po-submit", "task");
        Assert.Equal("steps.rule.found == 'true'", (string)start["when"]!);
        Assert.Equal(("supply-purchase-order-approval", "PurchaseOrder", "step:rule.approver-role"), ((string)start["parameters"]!["workflow"]!, (string)start["parameters"]!["objectType"]!, (string)start["values"]!["participants"]!));

        var submit = Transition("submit");
        Assert.Equal(("edit", "submitted"), ((string)submit["gate"]!, (string)submit["to"]!));
        Assert.Equal(["A purchase order needs at least one line.", "Enter the currency.", "The quantity must be greater than zero: line {counts.rows}.", "The unit price cannot be negative: line {counts.rows}.",
            "A stock line needs a delivery warehouse: line {counts.rows}.",
            "Only catalogued parts are allowed on purchase orders (setting Procurement__CatalogueOnlyLines): line {counts.rows}.",
            "A line that goes into stock must be a catalogued part; register the part or mark the line as direct use / service: line {counts.rows}.",
            "A line that is not catalogued needs a commodity group: line {counts.rows}.", "A line that is not catalogued needs a reason: line {counts.rows}."],
            ((JsonArray)submit["guards"]!).Select(g => (string)g!["message"]!["en"]!).ToArray());
        Assert.Equal("core.procurement-settings", (string)submit["guards"]![5]!["settings"]!);
        Assert.True((bool)File("model", "core.procurement-settings")["model"]!["singleton"]!);
        var stored = (JsonObject)((JsonArray)submit["effects"]!).OfType<JsonObject>().Single(e => (string)e["kind"]! == "update-records")["set"]!;
        Assert.Equal(["value", "authority-rule", "approver-role", "rejection-reason", "approved-at", "approved-by"], stored.Select(s => s.Key).ToArray());
    }

    [Fact]
    public void Only_the_routed_role_approves_and_never_the_one_who_created_or_submitted_the_order()
    {
        Assert.Equal(["record.read", "values.compute", "workflow.transition", "workflow.execute"], Handlers("po-approve"));
        var check = Step("po-approve", "c");
        Assert.Equal(4, Refusals(check).Length);
        Assert.Equal("The PO is not waiting for approval (current status: {state}).", Refusals(check)[0]);
        Assert.StartsWith("Responsible not set", Refusals(check)[1]);
        Assert.Equal("Only the approver role of this PO's authority level can decide it.", Refusals(check)[2]);
        Assert.Equal("The person who created or submitted the PO cannot approve it (segregation of duties).", Refusals(check)[3]);
        var whens = ((JsonArray)check["parameters"]!["refuse"]!).Select(r => (string)r!["when"]!).ToArray();
        Assert.Equal("!hasRole(values.role)", whens[2]);
        Assert.Contains("values.createdBy", whens[3]);
        Assert.Contains("values.submittedBy", whens[3]);
        Assert.Equal(("step:po.created-by", "step:po.submitted-by"), ((string)check["values"]!["createdBy"]!, (string)check["values"]!["submittedBy"]!));
        // the flow says the same to anyone who reaches the step another way
        Assert.Equal("!isEmpty(record['approver-role']) && hasRole(record['approver-role'])", (string)Transition("approve")["condition"]!);
        Assert.Equal(["approved-at", "approved-by"], ((JsonArray)Transition("approve")["effects"]!).Select(e => (string)e!["field"]!).ToArray());
        // the values.compute rule itself, run: the holder of the role who did not make the order may; the maker may not
        static ActionOutcome Run(JsonObject step, string user, string[] roles, Dictionary<string, string?> values)
            => new ValuesComputeStep().ExecuteAsync(new ActionInvocation(values, "en", roles, user, (JsonObject)step["parameters"]!), default).GetAwaiter().GetResult();
        var order = new Dictionary<string, string?> { ["state"] = "submitted", ["role"] = "ProcurementManager", ["createdBy"] = "buyer", ["submittedBy"] = "Buyer " };
        Assert.True(Run(check, "manager", ["ProcurementManager"], order).Ok);
        Assert.False(Run(check, "manager", ["Buyer"], order).Ok);
        Assert.False(Run(check, "BUYER", ["ProcurementManager"], order).Ok);
        Assert.False(Run(check, "manager", ["ProcurementManager"], new(order) { ["state"] = "draft" }).Ok);
        Assert.False(Run(check, "manager", ["ProcurementManager"], new(order) { ["role"] = null }).Ok);
    }

    [Fact]
    public void A_return_is_the_role_s_reject_or_the_buyer_s_take_back_of_an_order_without_a_valid_route()
    {
        Assert.Equal(["values.compute", "record.read", "record.read", "values.compute", "workflow.transition", "workflow.execute", "workflow.cancel"], Handlers("po-reject"));
        Assert.Equal(["A reason is required."], Refusals(Step("po-reject", "ask")));
        Assert.Equal("!isEmpty(values.role) && hasRole(values.role) ? 'reject' : 'take-back'", (string)Step("po-reject", "c")["parameters"]!["values"]!["transition"]!);
        Assert.Equal(("draft", "param:reason"), ((string)Transition("reject")["to"]!, (string)Transition("reject")["effects"]![0]!["value"]!));
        Assert.Equal(("draft", "edit"), ((string)Transition("take-back")["to"]!, (string)Transition("take-back")["gate"]!));
        Assert.Null(Transition("reject")["gate"]);
        // route again: only a submitted order without a route, or with one that no longer holds; the old task is ended and the rule is picked again
        Assert.Equal(["record.read", "record.read", "values.compute", "workflow.cancel", "record.read", "record.update", "workflow.start"], Handlers("po-route"));
        Assert.Equal(["The PO already has an approver.", "The PO already has an approver."], Refusals(Step("po-route", "c")));
        Assert.Equal(["authority-rule", "approver-role"], ((JsonObject)Step("po-route", "route")["parameters"]!["map"]!).Select(m => (string)m.Value!).ToArray());
    }

    [Fact]
    public void An_approved_order_is_issued_under_the_strict_access_decision()
    {
        Assert.Equal(["access.check", "record.read", "values.compute", "workflow.transition"], Handlers("po-issue"));
        var may = (JsonObject)Step("po-issue", "may")["parameters"]!;
        Assert.Equal(("PurchaseOrder", "Approve", "strict"), ((string)may["resource"]!, (string)may["action"]!, (string)may["mode"]!));
        var issue = Transition("issue");
        Assert.Equal(("approve", "issued"), ((string)issue["gate"]!, (string)issue["to"]!));
        Assert.Equal(["approved"], ((JsonArray)issue["from"]!).Select(f => (string)f!).ToArray());
        Assert.Equal(2, ((JsonArray)issue["guards"]!).Count);
    }

    [Fact]
    public void The_list_and_the_details_keep_the_columns_of_the_old_rows()
    {
        static HashSet<string> Shown(JsonObject p) => ((JsonArray)p["fields"]!).Where(f => f is JsonValue).Select(f => (string)f!)
            .Select(f => (p["as"] as JsonObject)?.FirstOrDefault(a => (string)a.Value! == f).Key ?? f)
            .Concat((p["as"] as JsonObject ?? []).Select(a => a.Key))
            .Concat((p["lookups"] as JsonArray ?? []).SelectMany(l => new[] { (string)l!["name"]! }.Concat((l["columns"] as JsonObject ?? []).Select(c => c.Key))))
            .Concat((p["counts"] as JsonArray ?? []).Select(c => (string)c!["name"]!)).Concat((p["computed"] as JsonArray ?? []).Select(c => (string)c!["name"]!)).ToHashSet();
        var list = Section("sources", "purchase-orders-grid");
        Assert.Equal(("record", "PurchaseOrder.View", Order), ((string)list["provider"]!, (string)list["permission"]!, (string)list["parameters"]!["recordType"]!));
        foreach (var column in new[] { "poId", "poNumber", "project", "vendor", "contract", "description", "value", "status", "vdrItems" }) Assert.Contains(column, Shown((JsonObject)list["parameters"]!));
        var detail = (JsonObject)Section("sources", "purchase-order-detail")["parameters"]!;
        Assert.Equal("param:id", (string)detail["where"]!["id"]!);
        foreach (var column in new[] { "poId", "poNumber", "project", "vendor", "contract", "description", "value", "status", "currency", "total", "requisition", "approverRole", "authorityLevel", "submittedAt", "submittedBy",
                     "approvedAt", "approvedBy", "rejectionReason", "createdBy", "routeInvalid", "responsibleNotSet", "materialRequisitionId", "canEditLines", "canAddFromMr", "canSubmit", "canRoute", "canApprove", "canReject",
                     "canIssue", "ownOrderNote", "returnedBecause" })
            Assert.Contains(column, Shown(detail));
        var lines = (JsonObject)Section("sources", "purchase-order-lines")["parameters"]!;
        Assert.Equal(("param:id", "line-no"), ((string)lines["where"]!["order"]!, (string)lines["sort"]![0]!));
        foreach (var column in new[] { "purchaseOrderLineId", "lineNo", "description", "partNumber", "inCatalogue", "quantity", "unit", "unitPrice", "lineAmount", "requiredDate", "isStockLine", "commodityGroup", "warehouse", "freeTextReason" })
            Assert.Contains(column, Shown(lines));
        // the pages read these sources and post these actions
        var page = System.IO.File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "screen", "core", "core.purchase-order-details.json"));
        foreach (var used in new[] { "/d/purchase-order-detail", "/d/purchase-order-lines", "/f/po-submit", "/f/po-approve", "/f/po-reject", "/f/po-route", "/f/po-issue", "/f/po-add-lines", "/f/po-update-line", "/f/po-remove-line" })
            Assert.Contains(used, page);
        Assert.Equal("record-options", (string)Section("sources", "po-requisitions")["provider"]!);
    }
}
