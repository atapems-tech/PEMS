using System.Text.Json.Nodes;
using PEMS.Persistence.Workflow;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Surface;

/// <summary>
/// SCRUM-1303 (redesign C1): the conversion parity facts compare an old record type or platform workflow with its converted model or model flow in one form, over small in-memory
/// definitions with synthetic slugs (desk.ticket). Equal facts give no difference; a lost fact is a difference at its pointer.
/// </summary>
public sealed class SurfaceFactsTests
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> NoLists = new Dictionary<string, IReadOnlyList<string>>();

    private static RecordType OldType(string json) => RecordTypeKind.Parse("desk-ticket", json);

    private static (RecordType Type, JsonObject Root) Model(string json)
    {
        var root = (JsonObject)JsonNode.Parse(json)!;
        return (ModelRecords.Parse("desk", "ticket", root), root);
    }

    private const string Legacy = """ "legacy": { "recordType": "desk-ticket", "columns": { "code": "code", "state": "state", "dueDate": "due-date" } } """;

    /// <summary>The facts a conversion keeps; the permission names (read, write) always change with the conversion and are compared by the roles section.</summary>
    private static JsonObject Kept(JsonObject facts)
    {
        var copy = (JsonObject)facts.DeepClone();
        copy.Remove("read");
        copy.Remove("write");
        copy.Remove("afterSave");
        return copy;
    }

    private static JsonObject OldFacts(string json, IReadOnlyDictionary<string, IReadOnlyList<string>>? lists = null)
    {
        var type = OldType(json);
        var (key, facts) = SurfaceFacts.Record(type, null, lists ?? NoLists, SurfaceFacts.AfterSave(type, null));
        Assert.Equal("desk-ticket", key);
        return facts;
    }

    private static JsonObject NewFacts(string json, JsonObject? save = null)
    {
        var (type, root) = Model(json);
        var (key, facts) = SurfaceFacts.Record(type, root, NoLists, SurfaceFacts.AfterSave(type, save));
        Assert.Equal("desk-ticket", key);   // keyed by legacy.recordType, so both land on one pointer
        return facts;
    }

    [Fact]
    public void A_lost_unique_rule_is_a_difference()
    {
        var old = OldFacts("""{ "fields": [ { "name": "code", "type": "text" } ], "unique": [ { "fields": [ "code" ] } ] }""");
        var kept = NewFacts("""{ "fields": [ { "slug": "code", "type": "text" } ], "unique": [ { "fields": [ "code" ] } ], """ + Legacy + "}");
        var lost = NewFacts("""{ "fields": [ { "slug": "code", "type": "text" } ], """ + Legacy + "}");

        Assert.Empty(SurfaceDiff.Compare(Kept(old), Kept(kept)));
        var differences = SurfaceDiff.Compare(Kept(old), Kept(lost));
        Assert.Contains(differences, d => d.Pointer.StartsWith("/unique", StringComparison.Ordinal) && d.New is null);
    }

    [Fact]
    public void Value_list_codes_and_inline_choices_with_the_same_codes_are_equal()
    {
        var lists = new Dictionary<string, IReadOnlyList<string>> { ["desk-ticket-state"] = ["OPEN", "IN_PROGRESS", "DONE"] };
        var old = OldFacts("""{ "fields": [ { "name": "state", "type": "choice", "list": "desk-ticket-state", "default": "OPEN" } ] }""", lists);
        var same = NewFacts("""
            { "fields": [ { "slug": "state", "type": "choice", "default": "open", "choices": [
                { "slug": "open", "title": { "en": "Open", "fa": "باز" } }, { "slug": "in-progress", "title": { "en": "In progress", "fa": "در جریان" } },
                { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" } } ] } ],
            """ + Legacy + "}");
        var fewer = NewFacts("""
            { "fields": [ { "slug": "state", "type": "choice", "default": "open", "choices": [
                { "slug": "open", "title": { "en": "Open", "fa": "باز" } }, { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" } } ] } ],
            """ + Legacy + "}");

        Assert.Equal(new[] { "done", "in-progress", "open" }, ((JsonArray)old["fields"]!["state"]!["choices"]!).Select(c => (string)c!));
        Assert.Empty(SurfaceDiff.Compare(Kept(old), Kept(same)));
        Assert.NotEmpty(SurfaceDiff.Compare(Kept(old), Kept(fewer)));   // a choice lost
    }

    [Fact]
    public void Record_type_defaults_equal_field_defaults()
    {
        var old = OldFacts("""{ "fields": [ { "name": "state", "type": "text" }, { "name": "dueDate", "type": "date" } ], "defaults": { "state": "new", "dueDate": "$now" } }""");
        var converted = NewFacts("""{ "fields": [ { "slug": "state", "type": "text", "default": "new" }, { "slug": "due-date", "type": "date", "default": "$now" } ], """ + Legacy + "}");
        var without = NewFacts("""{ "fields": [ { "slug": "state", "type": "text" }, { "slug": "due-date", "type": "date", "default": "$now" } ], """ + Legacy + "}");

        Assert.Equal("new", (string?)old["fields"]!["state"]!["default"]);
        Assert.NotNull(old["fields"]!["dueDate"]);   // a model field is read back by its old name
        Assert.Empty(SurfaceDiff.Compare(Kept(old), Kept(converted)));
        Assert.Contains(SurfaceDiff.Compare(Kept(old), Kept(without)), d => d.Pointer == "/fields/state/default" && d.New is null);
    }

    [Fact]
    public void listPage_equals_afterSave_list()
    {
        var old = OldFacts("""{ "fields": [ { "name": "code", "type": "text" } ], "listPage": "/p/desk-ticket-list" }""");
        var toList = NewFacts("""{ "fields": [ { "slug": "code", "type": "text" } ], """ + Legacy + "}", new JsonObject { ["redirect"] = "/desk/ticket" });
        var toRecord = NewFacts("""{ "fields": [ { "slug": "code", "type": "text" } ], """ + Legacy + "}", new JsonObject { ["redirect"] = "/desk/ticket/{id}" });

        Assert.Equal("list", (string?)old["afterSave"]);
        Assert.Equal("list", (string?)toList["afterSave"]);
        Assert.Equal("detail", (string?)toRecord["afterSave"]);
    }

    // ------------------------------------------------------------------ flows

    private static JsonObject Platform(string stages, string transitions)
    {
        var (workflow, problems) = ShippedWorkflow.Parse("""{ "module": "Desk", "context": "Ticket", "name": "Ticket approval", "stages": [ """ + stages + " ], \"transitions\": [ " + transitions + " ] }");
        Assert.True(workflow is not null, string.Join("; ", problems));
        var (key, facts) = SurfaceFacts.PlatformFlowFacts("desk-ticket-approval", workflow!);
        Assert.Equal("desk-ticket-approval", key);
        return facts;
    }

    private const string FlowLegacy = """
        "legacy": { "workflow": "desk-ticket-approval", "stages": { "approval": "approval", "manager-approval": "manager-approval", "head-approval": "head-approval" },
          "completed": "approved", "rejected": "rejected", "returned": "draft", "cancelled": "cancelled" }
        """;

    private static JsonObject Converted(string statuses, string transitions)
    {
        var json = """{ "model": "ticket", "slug": "ticket-approval", "statuses": [ """ + statuses + " ], \"transitions\": [ " + transitions + " ], " + FlowLegacy + "}";
        var flow = ModelFlow.Parse("desk.ticket", json);
        Assert.NotNull(flow);
        var (key, facts) = SurfaceFacts.ModelFlowFacts("desk.ticket", flow!, (JsonObject)JsonNode.Parse(json)!);
        Assert.Equal("desk-ticket-approval", key);   // keyed by legacy.workflow, as the old workflow
        return facts;
    }

    private const string Ends = """
        { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" }, "final": true },
        { "slug": "rejected", "title": { "en": "Rejected", "fa": "ردشده" }, "final": true },
        { "slug": "cancelled", "title": { "en": "Cancelled", "fa": "لغوشده" }, "final": true }
        """;

    private const string RoleStage = """{ "key": "approval", "name": "Approval", "nameFa": "تأیید", "order": 1, "responsibleRole": "Desk.Approver" }""";

    private const string Draft = """{ "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true }""";

    [Fact]
    public void forbidInitiator_on_a_platform_transition_equals_forbidInitiator_on_a_model_transition()
    {
        var old = Platform(RoleStage, """
            { "from": null, "to": "approval", "action": "Start" },
            { "from": "approval", "to": null, "action": "Approve", "forbidInitiator": true },
            { "from": "approval", "to": null, "action": "Reject" }
            """);
        string Flow(string forbid) => """
            { "slug": "submit", "title": { "en": "Submit", "fa": "ارسال" }, "from": [ "draft" ], "to": "approval" },
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "approval" ], "to": "approved", "roles": [ "Desk.Approver" ]
            """ + forbid + """
             },
            { "slug": "reject", "title": { "en": "Reject", "fa": "رد" }, "from": [ "approval" ], "to": "rejected", "roles": [ "Desk.Approver" ] }
            """;
        const string statuses = Draft + """, { "slug": "approval", "title": { "en": "Approval", "fa": "تأیید" } }, """ + Ends;

        Assert.Empty(SurfaceDiff.Compare(old, Converted(statuses, Flow(""", "forbidInitiator": true"""))));
        var lost = SurfaceDiff.Compare(old, Converted(statuses, Flow("")));
        Assert.Contains(lost, d => d.Pointer == "/transitions/approval > (completed)/forbidInitiator" && d.New is null);
    }

    private const string TaxiStages = """
        { "key": "manager-approval", "name": "Direct manager approval", "nameFa": "تأیید مدیر مستقیم", "order": 1, "businessStatus": "manager-approval",
          "responsible": { "kind": "requester-manager", "level": 1 } },
        { "key": "head-approval", "name": "Head approval", "nameFa": "تأیید رئیس", "order": 2, "responsibleRole": "Desk.Head", "businessStatus": "head-approval" }
        """;

    private const string TaxiTransitions = """
        { "from": null, "to": "manager-approval", "action": "Start" },
        { "from": "manager-approval", "to": "head-approval", "action": "Approve" },
        { "from": "manager-approval", "to": null, "action": "Reject" },
        { "from": "head-approval", "to": null, "action": "Approve" },
        { "from": "head-approval", "to": null, "action": "Reject" }
        """;

    private static string TaxiStatuses(string responsible) => """
        { "slug": "manager-approval", "title": { "en": "Manager approval", "fa": "تأیید مدیر" }, "initial": true, "responsible":
        """ + responsible + """
         },
        { "slug": "head-approval", "title": { "en": "Head approval", "fa": "تأیید رئیس" } },
        """ + Ends;

    private static string TaxiFlow(string approveRoles) => """
        { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "manager-approval" ], "to": "head-approval"
        """ + approveRoles + """
         },
        { "slug": "reject", "title": { "en": "Reject", "fa": "رد" }, "from": [ "manager-approval" ], "to": "rejected" },
        { "slug": "head-approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "head-approval" ], "to": "approved", "roles": [ "Desk.Head" ] },
        { "slug": "head-reject", "title": { "en": "Reject", "fa": "رد" }, "from": [ "head-approval" ], "to": "rejected", "roles": [ "Desk.Head" ] }
        """;

    private const string Manager = """{ "kind": "requester-manager", "level": 1, "skip": "approve" }""";

    [Fact]
    public void A_responsibility_stage_equals_a_responsible_status_with_candidates_only_no_bypass_and_the_initiator_refused()
    {
        var old = Platform(TaxiStages, TaxiTransitions);
        var converted = Converted(TaxiStatuses(Manager), TaxiFlow(""));

        Assert.Empty(SurfaceDiff.Compare(old, converted));
        var actors = (JsonObject)old["statuses"]!["manager-approval"]!["actors"]!;
        Assert.Equal("requester-manager-1", (string?)actors["responsible"]);
        Assert.True((bool)actors["candidatesOnly"]!);
        Assert.False((bool)actors["roleBypass"]!);
        Assert.True((bool)actors["employeeRequired"]!);
        Assert.True((bool)actors["initiatorRefused"]!);
        Assert.Equal("head-approval", (string?)actors["onSkipped"]);
        Assert.Equal("refuse", (string?)actors["onFailed"]);
        Assert.NotNull(old["transitions"]!["(start) > manager-approval"]);   // the old Start is the create into the initial status
    }

    [Fact]
    public void A_responsible_status_that_also_names_roles_or_has_no_skip_is_a_difference()
    {
        var old = Platform(TaxiStages, TaxiTransitions);

        var withRoles = SurfaceDiff.Compare(old, Converted(TaxiStatuses(Manager), TaxiFlow(""", "roles": [ "Desk.Head" ]""")));
        Assert.Contains(withRoles, d => d.Pointer == "/statuses/manager-approval/actors/roleBypass");

        var noSkip = SurfaceDiff.Compare(old, Converted(TaxiStatuses("""{ "kind": "requester-manager", "level": 1 }"""), TaxiFlow("")));
        Assert.Contains(noSkip, d => d.Pointer == "/statuses/manager-approval/actors/onSkipped" && d.New is null);
    }

    [Fact]
    public void A_role_stage_equals_transitions_with_those_roles_and_the_old_permission_equals_requirePermission()
    {
        var old = Platform(RoleStage, """
            { "from": null, "to": "approval", "action": "Start" },
            { "from": "approval", "to": null, "action": "Approve", "permission": "Desk.Approve" }
            """);
        string Flow(string requirePermission, string roles) => """
            { "slug": "submit", "title": { "en": "Submit", "fa": "ارسال" }, "from": [ "draft" ], "to": "approval" },
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "approval" ], "to": "approved", "roles": [
            """ + roles + " ]" + requirePermission + " }";
        const string statuses = Draft + """, { "slug": "approval", "title": { "en": "Approval", "fa": "تأیید" } }, """ + Ends;

        Assert.Equal(new[] { "Desk.Approver" }, ((JsonArray)old["statuses"]!["approval"]!["actors"]!["roles"]!).Select(r => (string)r!));
        Assert.Empty(SurfaceDiff.Compare(old, Converted(statuses, Flow(""", "requirePermission": true""", "\"Desk.Approver\""))));
        Assert.Contains(SurfaceDiff.Compare(old, Converted(statuses, Flow("", "\"Desk.Approver\""))),
            d => d.Pointer == "/transitions/approval > (completed)/permission" && d.New is null);
        Assert.Contains(SurfaceDiff.Compare(old, Converted(statuses, Flow(""", "requirePermission": true""", "\"Desk.Viewer\""))),
            d => d.Pointer.StartsWith("/statuses/approval/actors/roles", StringComparison.Ordinal));
    }

    [Fact]
    public void timeoutHours_equals_slaHours_and_escalationRole_is_kept()
    {
        var old = Platform("""{ "key": "approval", "name": "Approval", "order": 1, "responsibleRole": "Desk.Approver", "timeoutHours": 48, "escalationRole": "Desk.Lead" }""",
            """{ "from": null, "to": "approval", "action": "Start" }, { "from": "approval", "to": null, "action": "Approve" }""");
        string Statuses(string sla) => Draft + """, { "slug": "approval", "title": { "en": "Approval", "fa": "تأیید" } """ + sla + " }, " + Ends;
        const string transitions = """
            { "slug": "submit", "title": { "en": "Submit", "fa": "ارسال" }, "from": [ "draft" ], "to": "approval" },
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "approval" ], "to": "approved", "roles": [ "Desk.Approver" ] }
            """;

        var sla = (JsonObject)old["statuses"]!["approval"]!["sla"]!;
        Assert.Equal(48, (int)sla["hours"]!);
        Assert.Equal("Desk.Lead", (string?)sla["escalationRole"]);
        Assert.False((bool)sla["escalates"]!);
        Assert.Empty(SurfaceDiff.Compare(old, Converted(Statuses(""", "slaHours": 48, "escalationRole": "Desk.Lead" """), transitions)));
        Assert.Contains(SurfaceDiff.Compare(old, Converted(Statuses(""", "slaHours": 48 """), transitions)),
            d => d.Pointer == "/statuses/approval/sla/escalationRole" && d.New is null);
    }

    [Fact]
    public void The_facts_are_the_same_each_time_they_are_read()
    {
        const string type = """{ "fields": [ { "name": "code", "type": "text", "unique": true }, { "name": "state", "type": "text" } ], "defaults": { "state": "new" }, "unique": [ { "fields": [ "code", "state" ] } ] }""";
        Assert.Equal(OldFacts(type).ToJsonString(), OldFacts(type).ToJsonString());
        Assert.Equal(Platform(TaxiStages, TaxiTransitions).ToJsonString(), Platform(TaxiStages, TaxiTransitions).ToJsonString());
        Assert.Equal(Converted(TaxiStatuses(Manager), TaxiFlow("")).ToJsonString(), Converted(TaxiStatuses(Manager), TaxiFlow("")).ToJsonString());
    }
}
