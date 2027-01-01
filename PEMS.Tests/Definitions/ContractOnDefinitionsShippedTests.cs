using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250, SCRUM-1399: a contract from its number to its approval: who takes each step, the approval rules (over rows, without a database), the run beside
/// the contract, and the number scheme of a model.
/// </summary>
public sealed class ContractOnDefinitionsShippedTests
{
    private static RecordModel Type(string slug)
        => ModelRecords.Parse("supply", slug, ShippedDefinitions.Payload("model", "supply." + slug).ToJsonString());

    private static Dictionary<string, JsonObject> Transitions()
        => ShippedDefinitions.Load("flow", "supply.contract")["payload"]!["transitions"]!.AsArray().ToDictionary(t => t!["slug"]!.GetValue<string>(), t => t!.AsObject());

    /// <summary>The container as the package ships it, its pages, forms, sources and actions by their keys.</summary>
    private static JsonObject Container(string kind, string key)
        => ShippedDefinitions.Members(kind, key);

    /// <summary>The JSON text with its quotes as written (the default writer escapes the single quote of an expression).</summary>
    private static string Plain(JsonNode node)
        => node.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static FlowAuthority Authority() => ModelFlowAuthority.Parse(Transitions()["approve"]["authority"])!;

    private static IReadOnlyDictionary<string, object?> Row(params (string Key, object? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value);

    /// <summary>The steps that approve ask the approve right, the others the edit right; which statuses a step leaves stands in the snapshot.</summary>
    [Theory]
    [InlineData("approve", "approve,reject,sign,mark-effective,complete,terminate")]
    [InlineData("edit", "submit,discipline-reject,kickoff-signed,kickoff-effective")]
    public void Every_step_of_a_contract_asks_the_approve_or_the_edit_right(string gate, string steps)
        => Assert.Equal(steps.Split(',').Order(StringComparer.Ordinal), Transitions().Where(t => (string?)t.Value["gate"] == gate).Select(t => t.Key).Order(StringComparer.Ordinal));

    [Fact]
    public void The_final_approval_waits_for_every_required_review_and_completion_for_the_inspection_plans()
    {
        var transitions = Transitions();

        var pending = transitions["approve"]["guards"]![0]!["counts"]!["pending"]!;
        Assert.Equal("supply.contract-review", pending["model"]!.GetValue<string>());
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
    public void Authority_no_rule_row_leaves_the_approval_open()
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
    /// SCRUM-1399: sending a contract for review starts its approval with one person of each of the six disciplines; the review and the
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
        // the roles stand in a settings row an administrator edits; these are its defaults, one role for each discipline
        Assert.Equal("step:roles.all", (string)submit[1]["values"]!["participants"]!);
        var people = Container("model", "supply.contract-reviewers")["fields"]!.AsArray().Select(f => (string)f!["default"]!);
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
    public void The_approvals_ask_the_access_decision_before_any_write_and_every_edit_leaves_its_event()
    {
        var actions = Container("model", "supply.contract")["actions"]!.AsObject();
        JsonArray Steps(string key) => actions[key]!["payload"]!["parameters"]!["steps"]!.AsArray();
        // the final approval and the approval of a value change: the access decision (scope, policy, separation of duties) before any write, and only an explicit allow passes
        Assert.Equal("access.check", Steps("contract-approve")[0]!["handler"]!.GetValue<string>());
        Assert.Equal("strict", Steps("contract-approve")[0]!["parameters"]!["mode"]!.GetValue<string>());
        Assert.Equal(new[] { "record.read", "access.check", "record.read", "values.compute", "record.update", "record.update" }, Steps("contract-approve-revision").Select(s => s!["handler"]!.GetValue<string>()).ToArray());
        // the editor events a later separation of duties reads
        Assert.Contains(Steps("contract-submit-for-review"), s => s!["handler"]!.GetValue<string>() == "access.record");
        Assert.Contains(ShippedDefinitions.Payload("action", "contract-request-revision")["parameters"]!["steps"]!.AsArray(), s => s!["handler"]!.GetValue<string>() == "access.record");
    }

    [Fact]
    public void Only_an_administrator_reads_and_writes_the_approval_rules()
    {
        var payload = Container("model", "supply.contract-approval-rule");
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
        Assert.Contains(RecordWrites.Scheme, RecordWrites.CreateSteps(Type("contract"), hasFlow: true));
        Assert.True(RecordWrites.CreateSteps(Type("contract"), true).ToList().IndexOf(RecordWrites.Scheme) < RecordWrites.CreateSteps(Type("contract"), true).ToList().IndexOf(RecordWrites.Required));
    }

    [Theory]
    [InlineData(-1, "2026-01-01", "2026-12-31", "contract-value")]
    [InlineData(0, "2026-02-01", "2026-01-31", "end-date")]
    [InlineData(100, "2026-01-01", "2026-01-01", null)]
    [InlineData(null, null, null, null)]
    public void A_negative_value_and_an_end_before_the_start_are_refused(int? value, string? start, string? end, string? refused)
    {
        static DateTime? Day(string? text) => text is null ? null : DateTime.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        var row = new Dictionary<string, object?> { ["contract-value"] = (decimal?)value, ["start-date"] = Day(start), ["end-date"] = Day(end) };
        Assert.Equal(refused, RecordRules.Broken(Type("contract").Rules!, row, new Dictionary<string, IReadOnlyDictionary<string, object?>>(), new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>(), DateTime.Today)?.Field);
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
                      { "slug": "project", "type": "lookup", "target": "core.project" } ] }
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
    public void The_roles_of_the_contract_module_have_the_grants_of_its_permission_set()
    {
        var grants = ((JsonArray)ShippedDefinitions.Payload("permission-set", "contracts-governance")["grants"]!).OfType<JsonObject>()
            .ToDictionary(g => (string)g["permission"]!, g => ((JsonArray)g["roles"]!).Select(r => (string)r!).Order(StringComparer.Ordinal).ToArray());

        Assert.Equal(["ContractManager", "EngineeringManager", "Finance", "HSE", "Legal", "QAManager"], grants["Contracts.View"]);
        Assert.Equal(["ContractManager", "EngineeringManager"], grants["Contracts.Approve"]);
        Assert.Equal(["ContractManager"], grants["Contracts.Create"]);
    }
}
