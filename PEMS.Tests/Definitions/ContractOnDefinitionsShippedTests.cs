using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, contract): light spec tests in place of the deleted contract workflow service and approval authority rule service. The models parse, the flow carries
/// the steps the service had, the approve step asks the rule table (the <c>authority</c> of a transition, tested here over rows without a database), and the pages write through the
/// models. No database.
/// </summary>
public sealed class ContractOnDefinitionsShippedTests
{
    private static RecordType Type(string slug)
        => ModelRecords.Parse("supply", slug, ShippedDefinitions.Payload("model", "supply." + slug).ToJsonString());

    private static Dictionary<string, JsonObject> Transitions()
        => ShippedDefinitions.Load("workflow", "supply.contract")["payload"]!["transitions"]!.AsArray().ToDictionary(t => t!["slug"]!.GetValue<string>(), t => t!.AsObject());

    /// <summary>The container as the package ships it, its pages, forms, sources and actions by their keys.</summary>
    private static JsonObject Container(string kind, string key)
        => ShippedDefinitions.Members(kind, key);

    /// <summary>The JSON text with its quotes as written (the default writer escapes the single quote of an expression).</summary>
    private static string Plain(JsonNode node)
        => node.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static FlowAuthority Authority() => ModelFlowAuthority.Parse(Transitions()["approve"]["authority"])!;

    private static IReadOnlyDictionary<string, object?> Row(params (string Key, object? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value);

    [Theory]
    [InlineData("contract")]
    [InlineData("contract-review")]
    [InlineData("contract-revision")]
    [InlineData("contract-ntp")]
    [InlineData("contract-approval-rule")]
    public void The_models_parse_with_their_table(string slug)
        => Assert.NotEmpty(Type(slug).Fields);

    [Fact]
    public void The_contract_services_their_pages_and_their_rows_are_gone()
    {
        var web = typeof(RecordType).Assembly;
        var application = typeof(PEMS.Application.Interfaces.INumberingService).Assembly;

        foreach (var name in new[] { "ContractWorkflowService", "ContractApprovalAuthorityRuleService", "ContractService", "ContractPages", "ContractRow", "ContractHeadRow", "ContractCreateStep" })
            Assert.Null(web.GetType("PEMS.Web.Functions.Supply." + name));
        foreach (var name in new[] { "Interfaces.IContractWorkflowService", "Interfaces.IContractApprovalAuthorityRuleService", "Interfaces.IContractService", "DTOs.ContractDto", "DTOs.ContractCreateResult" })
            Assert.Null(application.GetType("PEMS.Application." + name));
        var operations = OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly);
        foreach (var (model, action) in new[] { ("ContractPage", "List"), ("ContractPage", "Head"), ("ContractPage", "Create"), ("ContractPage", "AddDocument"), ("Contract", "Approve"), ("ContractApprovalRule", "Save") })
            Assert.Null(operations.Get(model, action));
    }

    [Fact]
    public void The_flow_has_the_steps_of_the_service_from_the_statuses_it_allowed()
    {
        var transitions = Transitions();

        Assert.Equal(new[] { "submit", "discipline-reject", "approve", "reject", "sign", "mark-effective", "complete", "terminate", "kickoff-signed", "kickoff-effective" }, transitions.Keys.ToArray());
        string[] From(string slug) => transitions[slug]["from"]!.AsArray().Select(f => f!.GetValue<string>()).ToArray();
        string To(string slug) => transitions[slug]["to"]!.GetValue<string>();
        Assert.Equal(new[] { "draft", "rejected" }, From("submit"));
        Assert.Equal("under-review", To("submit"));
        Assert.Equal("rejected", To("discipline-reject"));
        Assert.Equal("draft", To("reject"));
        Assert.Equal(new[] { "approved" }, From("sign"));
        Assert.Equal(new[] { "signed" }, From("mark-effective"));
        Assert.Equal(new[] { "effective" }, From("complete"));
        // a termination leaves every status that is not final, the old "Active" rows too
        Assert.Equal(new[] { "draft", "under-review", "approved", "signed", "effective", "rejected", "active" }, From("terminate"));
        // the steps that approve ask the approve permission, the others the edit permission, as the operations did
        foreach (var slug in new[] { "approve", "reject", "sign", "mark-effective", "complete", "terminate" }) Assert.Equal("approve", transitions[slug]["gate"]!.GetValue<string>());
        foreach (var slug in new[] { "submit", "discipline-reject", "kickoff-signed", "kickoff-effective" }) Assert.Equal("edit", transitions[slug]["gate"]!.GetValue<string>());
    }

    [Fact]
    public void The_final_approval_waits_for_every_required_review_and_completion_for_the_inspection_plans()
    {
        var transitions = Transitions();

        var pending = transitions["approve"]["guards"]![0]!["counts"]!["pending"]!;
        Assert.Equal("supply.contract-review", pending["recordType"]!.GetValue<string>());
        Assert.Equal("Pending", pending["where"]!["decision"]!.GetValue<string>());
        Assert.True(pending["where"]!["is-required"]!.GetValue<bool>());
        Assert.Equal(2, transitions["complete"]["guards"]!.AsArray().Count);
        Assert.All(transitions["complete"]["guards"]!.AsArray(), g => Assert.Contains("requires-inspection", g!["when"]!.GetValue<string>()));
        // signing freezes the value in force when none is set; a reject and a new submit put every review back to Pending
        Assert.Contains("coalesce(record['current-value'], record['contract-value'])", Plain(transitions["sign"]["effects"]!));
        Assert.Contains("'Pending'", Plain(transitions["reject"]["effects"]!));
        Assert.Contains("'Pending'", Plain(transitions["submit"]["effects"]!));
    }

    [Fact]
    public void Authority_no_rule_row_leaves_the_approval_open_as_the_service_did()
    {
        var decision = ModelFlowAuthority.Decide(Authority(), [], Row(("contract-value", 100m)), ["ContractManager"]);

        Assert.False(decision.Refused);
    }

    [Fact]
    public void Authority_the_first_rule_in_order_whose_range_and_class_fit_names_the_role_and_nobody_else_approves()
    {
        var authority = Authority();
        IReadOnlyList<IReadOnlyDictionary<string, object?>> rules =
        [
            Row(("min-value", 0m), ("max-value", 1000m), ("criticality-class", null), ("approver-role", "ContractManager")),
            Row(("min-value", 500m), ("max-value", null), ("criticality-class", "A"), ("approver-role", "ProjectManager")),
            Row(("min-value", 1000.01m), ("max-value", null), ("criticality-class", null), ("approver-role", "SystemAdmin")),
        ];

        // inside the first range: its role, whatever comes after
        var small = ModelFlowAuthority.Decide(authority, rules, Row(("contract-value", 800m), ("current-value", null), ("criticality-class", "A")), ["ContractManager"]);
        Assert.False(small.Refused);
        Assert.Equal("ContractManager", small.Role);
        // the value in force (a changed value) is the one asked, and an administrator is not exempt
        var changed = ModelFlowAuthority.Decide(authority, rules, Row(("contract-value", 800m), ("current-value", 5000m), ("criticality-class", "A")), ["SystemAdmin"]);
        Assert.True(changed.Refused);
        Assert.Equal("ProjectManager", changed.Role);
        Assert.False(changed.NoMatch);
        // another class skips the rule of class A
        var other = ModelFlowAuthority.Decide(authority, rules, Row(("contract-value", 5000m), ("current-value", null), ("criticality-class", "B")), ["SystemAdmin"]);
        Assert.False(other.Refused);
        Assert.Equal("SystemAdmin", other.Role);
    }

    [Fact]
    public void Authority_rules_but_none_that_fits_blocks_the_approval()
    {
        IReadOnlyList<IReadOnlyDictionary<string, object?>> rules = [Row(("min-value", 1000m), ("max-value", 2000m), ("criticality-class", null), ("approver-role", "ContractManager"))];

        var decision = ModelFlowAuthority.Decide(Authority(), rules, Row(("contract-value", 10m), ("current-value", null), ("criticality-class", null)), ["ContractManager", "SystemAdmin"]);

        Assert.True(decision.Refused);
        Assert.True(decision.NoMatch);
    }

    /// <summary>SCRUM-1384: rule rows after the limit are not asked, and the refusal says so.</summary>
    [Fact]
    public void Authority_names_the_limit_when_there_are_more_rules_than_it_asks()
    {
        var authority = Authority() with { NoMatch = new JsonObject { ["en"] = "No rule fits." } };

        Assert.Equal("No rule fits.", ModelFlowAuthority.NoMatch(authority, ModelFlowAuthority.MaxRules).Texts["en"]);
        Assert.Contains("first 500", ModelFlowAuthority.NoMatch(authority, ModelFlowAuthority.MaxRules + 1).Texts["en"]);
    }

    private const string Approval = "supply.contract-finalization";

    /// <summary>
    /// SCRUM-1399: sending a contract for review starts its approval with the six people of the old service (baseline 1cb3670a, ContractWorkflowService.SubmitForReviewAsync); the review and the
    /// final decision are taken in that run, so its tasks are in My Work and the final step keeps its two roles.
    /// </summary>
    [Fact]
    public void Sending_a_contract_for_review_starts_its_approval_and_every_decision_is_taken_in_it()
    {
        var actions = Container("model", "supply.contract")["actions"]!.AsObject();
        List<JsonObject> Beside(string key) => actions[key]!["payload"]!["parameters"]!["steps"]!.AsArray().OfType<JsonObject>().Where(s => (string?)s["parameters"]?["flow"] == Approval).ToList();
        static string Of(JsonObject step) => (string)step["handler"]! + ":" + ((string?)step["values"]!["transition"] ?? (string?)step["parameters"]!["transition"]);

        var submit = Beside("contract-submit-for-review");
        Assert.Equal(["workflow.cancel:cancel", "workflow.start:"], submit.Select(Of));   // a run a rejection left open ends first
        var people = ((string)submit[1]["values"]!["participants"]!)["literal:".Length..].Split(',');
        Assert.Equal(["EngineeringManager", "QAManager", "Legal", "Finance", "ContractManager", "HSE"], people);

        var review = Assert.Single(Beside("contract-record-discipline-review"));
        Assert.Equal(("step:vote.act", "step:vote.role"), ((string)review["values"]!["transition"]!, (string)review["values"]![ModelFlowActors.VoteAs]!));
        Assert.Equal("workflow.transition:literal:approve-final-approval", Of(Assert.Single(Beside("contract-approve"))));
        Assert.Equal(["workflow.transition:literal:reject-final-approval,reject-discipline-review", "workflow.cancel:cancel"], Beside("contract-reject").Select(Of));

        // a rejected discipline rejects the contract when the votes are in, not before
        var last = actions["contract-record-discipline-review"]!["payload"]!["parameters"]!["steps"]!.AsArray()[^1]!;
        Assert.Equal(("literal:discipline-reject", "steps.approval.status == 'rejected'"), ((string)last["values"]!["transition"]!, (string)last["when"]!));

        var flow = ModelFlow.Parse(Approval, ShippedFlows.Head(Approval).PayloadJson)!;
        var vote = flow.Initial!.Vote!;
        Assert.Equal((true, true, "all"), (vote.Given, vote.PerRole, vote.Strategy));
        Assert.All(flow.Transitions.Where(t => t.From.Contains("final-approval") && !t.ByRoute), t => Assert.Equal(["ContractManager", "EngineeringManager"], t.Roles));
        // My Work shows the run, not the contract's own steps beside it
        var contract = ModelFlow.Parse("supply.contract", ShippedFlows.Head("supply.contract").PayloadJson)!;
        Assert.All(contract.Transitions, t => Assert.False(t.Inbox, t.Slug));

        // no path past the run: the contract's own step waits until the run stands where the decision left it, so each action moves the run first
        FlowBeside Waits(string slug) => contract.Transitions.Single(t => t.Slug == slug).Beside!;
        foreach (var (slug, place, passes) in new (string, string?, bool)[]
                 {
                     ("submit", null, true), ("submit", "discipline-review", false), ("submit", "cancelled", true), ("discipline-reject", "discipline-review", false), ("discipline-reject", "rejected", true),
                     ("approve", null, false), ("approve", "discipline-review", false), ("approve", "final-approval", false), ("approve", "rejected", false), ("approve", "completed", true),
                     ("reject", null, true), ("reject", "final-approval", false), ("reject", "rejected", true), ("reject", "cancelled", true),
                 })
            Assert.True(Waits(slug).Flow == Approval && Waits(slug).Holds(flow, place) == passes, $"{slug} at {place}");
        foreach (var (key, own) in new[] { ("contract-submit-for-review", "submit"), ("contract-approve", "approve"), ("contract-reject", "reject"), ("contract-record-discipline-review", "discipline-reject") })
        {
            var steps = actions[key]!["payload"]!["parameters"]!["steps"]!.AsArray().OfType<JsonObject>().ToList();
            var move = steps.FindIndex(s => (string?)s["values"]?["transition"] == "literal:" + own);
            Assert.InRange(steps.FindIndex(s => (string?)s["parameters"]?["flow"] == Approval), 0, move - 1);
        }
    }

    [Fact]
    public void The_contract_actions_are_steps_over_the_models_and_the_approvals_ask_the_access_decision_first()
    {
        var actions = Container("model", "supply.contract")["actions"]!.AsObject();

        Assert.Equal(11, actions.Count);   // the steps of the life cycle and the create; the notice to proceed and the revision stand in the models of the records they make
        foreach (var (key, action) in actions)
        {
            Assert.Equal("action.steps", action!["payload"]!["handler"]!.GetValue<string>());
            Assert.DoesNotContain("operation.invoke", action.ToJsonString());
            Assert.True(ShippedDefinitions.Exists("action", key), key);
            Assert.True(ShippedDefinitions.Exists("form", key), key);
        }
        JsonArray Steps(string key) => actions[key]!["payload"]!["parameters"]!["steps"]!.AsArray();
        // the final approval and the approval of a value change: the access decision (scope, policy, separation of duties) before any write, and only an explicit allow passes
        Assert.Equal("access.check", Steps("contract-approve")[0]!["handler"]!.GetValue<string>());
        Assert.Equal("strict", Steps("contract-approve")[0]!["parameters"]!["mode"]!.GetValue<string>());
        Assert.Equal(new[] { "record.read", "access.check", "record.update", "record.update" }, Steps("contract-approve-revision").Select(s => s!["handler"]!.GetValue<string>()).ToArray());
        // the editor events a later separation of duties reads
        Assert.Contains(Steps("contract-submit-for-review"), s => s!["handler"]!.GetValue<string>() == "access.record");
        Assert.Contains(ShippedDefinitions.Payload("action", "contract-request-revision")["parameters"]!["steps"]!.AsArray(), s => s!["handler"]!.GetValue<string>() == "access.record");
        // six review rows, one per discipline, kept when they exist; a rejected review moves the contract
        Assert.Equal(6, Steps("contract-submit-for-review").Count(s => s!["handler"]!.GetValue<string>() == "record.save"));
        Assert.Equal("steps.approval.status == 'rejected'", Steps("contract-record-discipline-review")[4]!["when"]!.GetValue<string>());
    }

    [Fact]
    public void The_pages_keep_no_action_of_the_deleted_operations()
    {
        foreach (var screen in new[] { "contract-details", "contract-approval-authority" })
        {
            var text = ShippedDefinitions.Load("page", screen).ToJsonString();
            Assert.DoesNotContain("\"model\":\"Contract\"", text);
            Assert.DoesNotContain("\"model\":\"ContractApprovalRule\"", text);
        }
        foreach (var key in new[] { "contract-approval-authority-create", "contract-approval-authority-edit" })
            Assert.Equal("supply.contract-approval-rule", ShippedDefinitions.Load("action", key)["payload"]!["parameters"]!["recordType"]!.GetValue<string>());
    }

    [Fact]
    public void The_approval_rule_model_keeps_the_checks_of_the_service_and_only_an_administrator_reaches_its_rows()
    {
        var payload = Container("model", "supply.contract-approval-rule");
        var rules = payload["rules"]!["validation"]!.AsArray();

        Assert.Equal(3, rules.Count);   // the role is known, the range is in order, no second active rule with the same range and class
        Assert.Equal("ApplicationRole", rules[0]!["counts"]!["role"]!["entity"]!.GetValue<string>());
        Assert.Equal("SystemAdmin", payload["access"]!["rowAccess"]!["rules"]![0]!["roles"]![0]!.GetValue<string>());
        // a new row has no row access yet, so the model's own write right (held by the administrator only) guards the create
        var everyone = payload["access"]!["everyone"]!.AsArray().Select(v => v!.GetValue<string>());
        Assert.DoesNotContain("create", everyone);
        Assert.DoesNotContain("edit", everyone);
    }

    [Fact]
    public void A_contract_is_created_on_the_model_after_the_access_decision_and_leaves_its_creator_event()
    {
        var model = Container("model", "supply.contract");
        var steps = model["actions"]!["contract-create"]!["payload"]!["parameters"]!["steps"]!.AsArray();

        Assert.Equal(new[] { "access.check", "record.create", "access.record" }, steps.Select(s => s!["handler"]!.GetValue<string>()).ToArray());
        Assert.Equal("strict", steps[0]!["parameters"]!["mode"]!.GetValue<string>());   // only an explicit allow creates, and a user who cannot be identified creates nothing
        Assert.Equal("create", steps[1]!["parameters"]!["gate"]!.GetValue<string>());
        Assert.Equal("Contracts.Create", model["access"]!["gates"]!["create"]!["permission"]!.GetValue<string>());
        Assert.Equal("step:c.id", steps[2]!["values"]!["resourceId"]!.GetValue<string>());
        Assert.Equal("Create", steps[2]!["parameters"]!["action"]!.GetValue<string>());
        // the number: the admin scheme of contracts with the project of the row, a typed one where the scheme allows it; then required and unique
        var number = Type("contract").Field("contract-no")!;
        Assert.Equal(new NumberScheme("Contract", "project", null), number.Scheme);
        Assert.True(number.Required);
        Assert.Equal("contract-no", model["rules"]!["unique"]![0]!["fields"]![0]!.GetValue<string>());
        // a negative value and an end before the start are refused, as the service refused them
        var validation = model["rules"]!["validation"]!.AsArray();
        Assert.Equal(new[] { "contract-value", "end-date" }, validation.Select(v => v!["field"]!.GetValue<string>()).ToArray());
        Assert.Contains(RecordWrites.Scheme, RecordWrites.CreateSteps(Type("contract"), hasFlow: true));
        Assert.True(RecordWrites.CreateSteps(Type("contract"), true).ToList().IndexOf(RecordWrites.Scheme) < RecordWrites.CreateSteps(Type("contract"), true).ToList().IndexOf(RecordWrites.Required));
    }

    [Fact]
    public void The_contract_pages_read_the_tables_through_the_grids_and_call_no_operation()
    {
        Assert.DoesNotContain("\"provider\":\"operation\"", ShippedDefinitions.Members("model", "supply.contract").ToJsonString());
        Assert.DoesNotContain("\"provider\":\"operation\"", Container("screen", "core.contract-details").ToJsonString());
        var details = Container("screen", "core.contract-details");
        var head = details["sources"]!["contract-head"]!["payload"]!["parameters"]!;
        Assert.Equal("supply.contract", head["recordType"]!.GetValue<string>());
        // the flags the page shows its commands by, the purchase order count and the tender the contract came from
        Assert.Equal(new[] { "canSubmit", "canDecide", "canSign", "canMarkEffective", "canComplete", "canTerminate", "canExecute" }, head["computed"]!.AsArray().Select(c => c!["name"]!.GetValue<string>()).Skip(1).ToArray());
        Assert.Equal("core.purchase-order", head["counts"]![0]!["recordType"]!.GetValue<string>());
        Assert.All(head["counts"]!.AsArray().Skip(1), t => Assert.Equal(("core.tender", "contract"), (t!["recordType"]!.GetValue<string>(), t["parent"]!.GetValue<string>())));
        // a contract document: the contract is read, the document row is written, the editor event is kept
        var add = ShippedDefinitions.Payload("action", "contract-add-document")["parameters"]!["steps"]!.AsArray();
        Assert.Equal(new[] { "record.read", "record.create", "access.record" }, add.Select(s => s!["handler"]!.GetValue<string>()).ToArray());
        Assert.Equal("Contract", add[1]!["parameters"]!["defaults"]!["document-kind"]!.GetValue<string>());
        // the reviews and the revisions are lists of their models
        Assert.Equal("supply.contract-review", ShippedDefinitions.Payload("data-source", "contract-reviews")["parameters"]!["recordType"]!.GetValue<string>());
        Assert.Equal("-revision-no", ShippedDefinitions.Payload("data-source", "contract-revisions")["parameters"]!["sort"]![0]!.GetValue<string>());
    }

    private sealed class Numbers(bool scheme) : PEMS.Application.Interfaces.INumberingService
    {
        public List<(string Type, string? Typed, int? Project, int? Discipline)> Asked { get; } = [];
        public Task<string> ResolveNumberAsync(string documentType, string? enteredNumber, int? projectId = null, int? disciplineId = null)
        {
            Asked.Add((documentType, enteredNumber, projectId, disciplineId));
            return Task.FromResult(scheme ? "ORD-0007" : enteredNumber?.Trim() ?? "");
        }
    }

    private const string Orders = """
        { "model": { "module": "shop", "slug": "order" },
          "fields": [ { "slug": "order-no", "type": "text", "required": true, "numberingScheme": { "type": "Order", "project": "project" } },
                      { "slug": "project", "type": "lookup", "target": "entity:Project" } ] }
        """;

    [Theory]
    [InlineData(false, " A-1 ", "A-1")]     // no active scheme: the typed number, trimmed
    [InlineData(false, null, null)]         // and none typed: empty, so required refuses it
    [InlineData(true, null, "ORD-0007")]    // a scheme gives the number
    public async Task NumberingScheme_sets_the_field_from_the_scheme_of_the_named_type_with_the_project_of_the_row(bool scheme, string? typed, string? expected)
    {
        var type = ModelRecords.Parse("shop", "order", Orders);
        var numbers = new Numbers(scheme);
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<PEMS.Application.Interfaces.INumberingService>(services, numbers);
        var row = new Dictionary<string, object?> { ["order-no"] = typed, ["project"] = 4 };

        Assert.Null(await RecordNumberScheme.ApplyAsync(Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services), type, row, (_, _) => Task.FromResult(false)));

        Assert.Equal(expected, row["order-no"]);
        Assert.Equal(("Order", typed, (int?)4, (int?)null), numbers.Asked.Single());
    }

    [Fact]
    public void NumberingScheme_is_checked_and_a_model_without_it_keeps_its_create_steps()
    {
        Assert.Equal(new NumberScheme("Order", "project", "discipline"), RecordNumberScheme.Parse(JsonNode.Parse("""{ "type": "Order", "project": "project", "discipline": "discipline" }""")));
        Assert.Null(RecordNumberScheme.Parse(JsonNode.Parse("""{ "type": "" }""")));
        Assert.Null(RecordNumberScheme.Parse(JsonNode.Parse("""{ "type": "Order", "other": 1 }""")));

        var fields = JsonNode.Parse("""[ { "slug": "order-no", "type": "text", "numberingScheme": { "type": "Order", "project": "title" } }, { "slug": "title", "type": "text" } ]""")!.AsArray();
        var errors = new List<PEMS.Application.Definitions.DefinitionFieldError>();
        RecordNumberScheme.Validate(fields[0]!.AsObject(), "text", "/fields/0", fields, errors);
        Assert.Single(errors);   // the project is not a lookup field

        Assert.DoesNotContain(RecordWrites.Scheme, RecordWrites.CreateSteps(Type("contract-ntp"), hasFlow: false));
    }

    [Fact]
    public void The_role_rows_of_the_contract_module_are_the_matrix_of_its_permission_set()
    {
        var rows = ((JsonArray)ShippedDefinitions.Payload("permission-set", "contracts-governance")["matrix"]!).OfType<JsonObject>().ToList();

        Assert.Equal(new[] { "ContractManager", "EngineeringManager", "QAManager", "Legal", "Finance", "HSE" }, rows.Select(r => r["role"]!.GetValue<string>()));
        Assert.All(rows, r => Assert.Equal("Contracts", r["module"]!.GetValue<string>()));
        Assert.Equal(new[] { "ContractManager", "EngineeringManager" }, rows.Where(r => r["approve"]?.GetValue<bool>() == true).Select(r => r["role"]!.GetValue<string>()));
        Assert.Equal(new[] { "ContractManager" }, rows.Where(r => r["create"]?.GetValue<bool>() == true).Select(r => r["role"]!.GetValue<string>()));
    }
}
