using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): light spec tests over the shipped definitions in place of the deleted tender code (the reads, the list, the award, the life cycle, the contract from the
/// winning bid with its creation scope and creator events, and their named queries and functions): the six models parse, the actions are steps the engine accepts, the rules the service kept are in the definitions, and
/// the pages read through sources of the models. No database.
/// </summary>
public sealed class TenderShippedTests
{
    private static readonly string[] Actions =
    [
        "tender-create", "tender-invite-vendor", "tender-open-for-bidding", "tender-close-bidding", "tender-submit-bid", "tender-record-evaluation", "tender-request-negotiation",
        "tender-approve-negotiation", "tender-select-winner", "tender-create-contract", "tender-send-invitations"
    ];

    private static readonly string[] Sources = ["tender-list", "tender-head", "tender-bids", "tender-invitation-log", "tender-clarifications"];

    private static RecordType Type(string slug) => ModelRecords.Parse("core", slug, ShippedDefinitions.Payload("model", "core." + slug).ToJsonString());

    private static JsonArray Steps(string action) => ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]!.AsArray();

    private static string[] Handlers(string action) => Steps(action).Select(s => s!["handler"]!.GetValue<string>()).ToArray();

    private static JsonNode Named(string action, string name) => Steps(action).Single(s => s!["as"]?.GetValue<string>() == name)!;

    private static string[] Refusals(JsonNode step) => step["parameters"]!["refuse"]!.AsArray().Select(r => r!["when"]!.GetValue<string>()).ToArray();

    [Theory]
    [InlineData("tender", "Tender")]
    [InlineData("tender-invited-vendor", "TenderInvitedVendor")]
    [InlineData("bid", "Bid")]
    [InlineData("bid-evaluation", "BidEvaluation")]
    [InlineData("bid-negotiation", "BidNegotiation")]
    [InlineData("tender-invitation-dispatch", "TenderInvitationDispatch")]
    public void The_models_parse_and_adopt_their_table(string slug, string entity)
    {
        var type = Type(slug);
        Assert.NotEmpty(type.Fields);
        Assert.Equal(entity, type.Adopt!.Entity);
    }

    [Fact]
    public void The_tender_code_is_gone_and_no_function_stays()
    {
        var web = typeof(EngineRegistrations).Assembly;
        foreach (var name in new[] { "TenderReads", "TenderLifecycle", "TenderStep", "TenderCreateContractFunction", "TenderInvitations", "TenderApprovals", "TenderSendInvitationsFunction", "TenderInvitationTemplate", "TenderInvitationQueueResult" })
            Assert.Null(web.GetType("PEMS.Web.Functions.Supply." + name));
        var persistence = typeof(PEMS.Persistence.Context.PEMSDbContext).Assembly;
        foreach (var name in new[] { "ContractCreationScope", "ContractCreatorEvents", "ContractCreationLocks" })
            Assert.Null(persistence.GetType("PEMS.Persistence.Services." + name));
        Assert.DoesNotContain(ShippedKinds.ModuleQueries(), q => q.Name.StartsWith("supply.tender", StringComparison.Ordinal));
        Assert.DoesNotContain(ShippedKinds.ModuleFunctions(), f => f.Name.StartsWith("supply.tender", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_action_is_steps_the_engine_accepts_and_none_calls_a_function()
    {
        var steps = ShippedKinds.StepsHandler();
        foreach (var key in Actions)
        {
            var payload = ShippedDefinitions.Payload("action", key);
            Assert.Equal("action.steps", payload["handler"]!.GetValue<string>());
            Assert.Empty(steps.ValidateParameters(payload["parameters"]!.AsObject()));
            Assert.DoesNotContain("function.call", payload.ToJsonString());
        }
        Assert.Equal("Tender.Create", ShippedDefinitions.Payload("action", "tender-create")["permission"]!.GetValue<string>());
        Assert.All(new[] { "tender-approve-negotiation", "tender-select-winner", "tender-create-contract" }, k => Assert.Equal("Tender.Approve", ShippedDefinitions.Payload("action", k)["permission"]!.GetValue<string>()));
    }

    [Fact]
    public void Every_source_is_a_record_grid_the_engine_accepts()
    {
        var record = ShippedKinds.GridProviders().Single(p => p.Key == "record");
        foreach (var key in Sources)
        {
            var payload = ShippedDefinitions.Payload("data-source", key);
            Assert.Equal("record", payload["provider"]!.GetValue<string>());
            Assert.Equal("Tender.View", payload["permission"]!.GetValue<string>());
            Assert.Empty(record.ValidateParameters(payload["parameters"]!.AsObject()));
        }
    }

    [Fact]
    public void The_pages_call_no_tender_query_and_no_function()
    {
        Assert.DoesNotContain("supply.", File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "screen", "core", "core.tenders.json")));
        var details = File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "screen", "core", "core.tender-details.json"));
        Assert.DoesNotContain("\"query\"", details);
        Assert.DoesNotContain("\"function\"", details);
    }

    [Fact]
    public void A_tender_and_a_bid_take_their_numbers_from_the_kept_yearly_counters_and_start_as_draft_and_submitted()
    {
        JsonObject Field(string model, string slug) => ShippedDefinitions.Payload("model", model)["fields"]!.AsArray().Single(f => f!["slug"]!.GetValue<string>() == slug)!.AsObject();

        Assert.Equal("TND-{yyyy}-{counter:Tender:{yyyy}:4}", Field("core.tender", "tender-number")["numbering"]!.GetValue<string>());
        Assert.Equal("BID-{yyyy}-{counter:Bid:{yyyy}:4}", Field("core.bid", "bid-number")["numbering"]!.GetValue<string>());
        Assert.Equal("Draft", Field("core.tender", "tender-status")["default"]!.GetValue<string>());
        Assert.True(Field("core.tender", "requires-vendor-qualification")["default"]!.GetValue<bool>());
        Assert.Equal("Submitted", Field("core.bid", "bid-status")["default"]!.GetValue<string>());
        Assert.Equal("USD", Field("core.bid", "currency")["default"]!.GetValue<string>());
        Assert.Equal("Proposed", Field("core.bid-negotiation", "negotiation-status")["default"]!.GetValue<string>());
    }

    [Fact]
    public void An_invitation_is_refused_after_bidding_opens_for_an_unknown_or_invited_vendor_and_for_an_unqualified_one_when_the_tender_requires_it()
    {
        Assert.Equal(new[] { "record.read", "record.measure", "values.compute", "record.create" }, Handlers("tender-invite-vendor"));
        var refuse = Refusals(Named("tender-invite-vendor", "v"));
        Assert.Equal(new[]
        {
            "values.status != 'Draft' and values.status != 'Issued'", "values.vendor == '0'", "values.invited != '0'", "values.requires == 'true' and values.qualified == '0'"
        }, refuse);
        // qualified now: the status, and an expiry date that is empty or not passed; the answer is frozen on the invitation
        var qualified = Named("tender-invite-vendor", "m")["parameters"]!["measures"]!.AsArray().Single(m => m!["name"]!.GetValue<string>() == "qualified")!["where"]!;
        Assert.Equal("Qualified", qualified["qualification-status"]!.GetValue<string>());
        Assert.Equal("$now", qualified["$or"]![1]!["qualification-expiry-date"]!["gte"]!.GetValue<string>());
        Assert.Equal("values.qualified != '0'", Named("tender-invite-vendor", "v")["parameters"]!["values"]!["confirmed"]!.GetValue<string>());
        Assert.Equal("qualification-confirmed", Named("tender-invite-vendor", "invitation")["parameters"]!["map"]!["confirmed"]!.GetValue<string>());
    }

    [Fact]
    public void Opening_needs_a_draft_tender_with_an_invited_vendor_and_closing_an_open_one_with_a_bid()
    {
        Assert.Equal("row['tender-status'] != 'Draft'", Steps("tender-open-for-bidding")[1]!["parameters"]!["deny"]![0]!["when"]!.GetValue<string>());
        Assert.Equal("literal:Open", Steps("tender-open-for-bidding")[1]!["values"]!["status"]!.GetValue<string>());
        Assert.Equal("row['tender-status'] != 'Open'", Steps("tender-close-bidding")[1]!["parameters"]!["deny"]![0]!["when"]!.GetValue<string>());
        Assert.Equal("literal:Closed", Steps("tender-close-bidding")[1]!["values"]!["status"]!.GetValue<string>());

        var rules = Type("tender").Rules!;
        Assert.Equal(2, rules.Count);
        Assert.All(rules, r => Assert.Equal("update", r.On));
        Assert.Contains("counts.invited == 0", rules[0].When);
        Assert.Equal("core.tender-invited-vendor", rules[0].Counts.Single().RecordType);
        Assert.Contains("counts.bids == 0", rules[1].When);
        Assert.Equal("core.bid", rules[1].Counts.Single().RecordType);
    }

    [Fact]
    public void A_bid_needs_an_open_tender_an_invited_and_confirmed_vendor_and_no_earlier_bid_of_that_vendor()
    {
        Assert.Equal(new[] { "record.read", "record.measure", "values.compute", "record.create" }, Handlers("tender-submit-bid"));
        Assert.Equal(new[] { "values.status != 'Open'", "values.invited == '0'", "values.requires == 'true' and values.confirmed == '0'", "values.bids != '0'" }, Refusals(Named("tender-submit-bid", "v")));
        Assert.Equal("original-value", Named("tender-submit-bid", "bid")["parameters"]!["map"]!["originalValue"]!.GetValue<string>());
        Assert.Equal(new[] { "tender", "vendor" }, ShippedDefinitions.Payload("model", "core.bid")["unique"]![0]!["fields"]!.AsArray().Select(f => f!.GetValue<string>()).ToArray());
    }

    [Fact]
    public void An_evaluation_is_added_and_moves_the_bid_and_a_negotiation_keeps_the_value_before_it()
    {
        Assert.Equal(new[] { "record.read", "values.compute", "record.create", "record.update" }, Handlers("tender-record-evaluation"));
        Assert.Equal(3, Refusals(Named("tender-record-evaluation", "v")).Length);
        Assert.Equal("values.evaluationType == 'Technical' ? 'UnderTechnicalEvaluation' : 'UnderCommercialEvaluation'", Named("tender-record-evaluation", "v")["parameters"]!["values"]!["next"]!.GetValue<string>());
        Assert.Equal("context:employeeId", Named("tender-record-evaluation", "evaluation")["values"]!["evaluator"]!.GetValue<string>());

        Assert.Equal(new[] { "record.read", "record.measure", "values.compute", "record.create", "record.update" }, Handlers("tender-request-negotiation"));
        var worked = Named("tender-request-negotiation", "v")["parameters"]!["values"]!;
        Assert.Equal("number(values.rounds) + 1", worked["round"]!.GetValue<string>());
        Assert.Equal("isEmpty(values.negotiated) ? values.original : values.negotiated", worked["previous"]!.GetValue<string>());
        // the original value of a bid is written once: no step after the submit maps it
        foreach (var action in Actions.Where(a => a != "tender-submit-bid"))
            Assert.DoesNotContain("\"original-value\"", Steps(action).ToJsonString());
    }

    [Fact]
    public void The_one_who_made_the_tender_may_not_approve_it_and_an_administrator_who_does_leaves_an_event()
    {
        foreach (var action in new[] { "tender-approve-negotiation", "tender-select-winner", "tender-create-contract" })
        {
            var sod = Named(action, "sod");
            Assert.Equal("step:tender.created-by", sod["values"]!["maker"]!.GetValue<string>());
            var refuse = Refusals(sod);
            Assert.Equal("!isEmpty(values.maker) and isEmpty(user.name)", refuse[0]);
            Assert.EndsWith("and !hasRole('SystemAdmin')", refuse[1]);
            Assert.EndsWith("and hasRole('SystemAdmin')", sod["parameters"]!["values"]!["exempt"]!.GetValue<string>());
            var record = Steps(action).First(s => s!["handler"]!.GetValue<string>() == "access.record")!;   // the exemption event (the contract action writes the creator event too, last)
            Assert.Equal("steps.sod.exempt == 'true'", record["when"]!.GetValue<string>());
            Assert.Equal("Approve", record["parameters"]!["action"]!.GetValue<string>());
        }
        // the negotiation and the tender are read from the bid, never from the form
        var approve = Steps("tender-approve-negotiation");
        Assert.Equal("literal:Proposed", approve[0]!["values"]!["waiting"]!.GetValue<string>());
        Assert.Equal("step:bid.tender", approve[2]!["values"]!["tenderKey"]!.GetValue<string>());
        Assert.Equal("step:negotiation.negotiated-value", approve[^1]!["values"]!["negotiated"]!.GetValue<string>());
    }

    [Fact]
    public void The_winner_needs_the_access_decision_a_closed_tender_both_evaluations_passed_and_none_failed_then_the_others_lose()
    {
        Assert.Equal(new[]
        {
            "access.check", "record.read", "values.compute", "access.record", "values.compute", "record.read", "record.measure", "values.compute", "record.update-where", "record.update", "record.update"
        }, Handlers("tender-select-winner"));
        Assert.Equal("strict", Steps("tender-select-winner")[0]!["parameters"]!["mode"]!.GetValue<string>());
        Assert.Equal(new[] { "values.status != 'Closed'" }, Refusals(Named("tender-select-winner", "open")));
        Assert.Equal("tender", Named("tender-select-winner", "bid")["parameters"]!["match"]!.AsObject().Last().Key);

        var measures = Named("tender-select-winner", "m")["parameters"]!["measures"]!.AsArray();
        Assert.Equal(5, measures.Count);
        Assert.All(measures.Take(4), m => Assert.True(m!["where"]!["is-active"]!.GetValue<bool>()));   // an evaluation switched off does not count
        Assert.Equal(new[]
        {
            "values.technicalFailed != '0'", "values.technicalPassed == '0'", "values.commercialFailed != '0'", "values.commercialPassed == '0'", "values.requires == 'true' and values.confirmed == '0'"
        }, Refusals(Named("tender-select-winner", "v")));

        var lost = Named("tender-select-winner", "lost");
        Assert.Equal("'Lost'", lost["parameters"]!["set"]!["bid-status"]!.GetValue<string>());
        var steps = Steps("tender-select-winner");
        Assert.Equal("literal:Won", steps[^2]!["values"]!["next"]!.GetValue<string>());
        Assert.Equal("step:v.final", steps[^2]!["values"]!["final"]!.GetValue<string>());
        Assert.Equal("literal:Awarded", steps[^1]!["values"]!["status"]!.GetValue<string>());
        Assert.Equal("approve", steps[^1]!["parameters"]!["gate"]!.GetValue<string>());
    }

    [Fact]
    public void The_contract_of_the_winning_bid_needs_an_awarded_tender_without_a_contract_and_is_made_on_the_contract_model()
    {
        Assert.Equal(new[]
        {
            "access.check", "record.read", "values.compute", "access.record", "values.compute", "record.read", "record.read", "record.create", "record.update", "access.record"
        }, Handlers("tender-create-contract"));
        Assert.Equal("strict", Steps("tender-create-contract")[0]!["parameters"]!["mode"]!.GetValue<string>());
        Assert.Equal(new[] { "values.status != 'Awarded' or isEmpty(values.bid)", "!isEmpty(values.contract)" }, Refusals(Named("tender-create-contract", "ready")));
        Assert.Equal("step:tender.awarded-bid", Named("tender-create-contract", "bid")["values"]!["bidKey"]!.GetValue<string>());

        // the contract takes the project and the inspection need of the package and the vendor and the final value of the winning bid; the right to create is the contract model's own gate
        var contract = Named("tender-create-contract", "c");
        Assert.Equal("supply.contract", contract["parameters"]!["recordType"]!.GetValue<string>());
        Assert.Equal("create", contract["parameters"]!["gate"]!.GetValue<string>());
        Assert.Equal("step:package.project", contract["values"]!["projectId"]!.GetValue<string>());
        Assert.Equal("step:bid.vendor", contract["values"]!["vendorId"]!.GetValue<string>());
        Assert.Equal("step:bid.final-value", contract["values"]!["value"]!.GetValue<string>());
        Assert.Equal("step:package.requires-inspection", contract["values"]!["requiresInspection"]!.GetValue<string>());
        Assert.Equal("step:package.criticality-class", contract["values"]!["criticalityClass"]!.GetValue<string>());
        Assert.Equal("Contracts.Create", ShippedDefinitions.Payload("model", "supply.contract")["gates"]!["create"]!["permission"]!.GetValue<string>());
        // the number is the contract model's: required, unique, from the admin scheme of the package's project
        var number = ShippedDefinitions.Payload("model", "supply.contract")["fields"]!.AsArray().Single(f => f!["slug"]!.GetValue<string>() == "contract-no")!;
        Assert.True(number["required"]!.GetValue<bool>());
        Assert.Equal("Contract", number["numberingScheme"]!["type"]!.GetValue<string>());
        Assert.Equal("contract-no", ShippedDefinitions.Payload("model", "supply.contract")["unique"]![0]!["fields"]![0]!.GetValue<string>());

        // the tender keeps its contract, and the creator event is the one the contract approval's separation of duties reads
        var steps = Steps("tender-create-contract");
        Assert.Equal("step:c.id", steps[^2]!["values"]!["contract"]!.GetValue<string>());
        Assert.Equal("approve", steps[^2]!["parameters"]!["gate"]!.GetValue<string>());
        Assert.Equal("Contracts", steps[^1]!["parameters"]!["resource"]!.GetValue<string>());
        Assert.Equal("Create", steps[^1]!["parameters"]!["action"]!.GetValue<string>());
        Assert.Equal("step:c.id", steps[^1]!["values"]!["resourceId"]!.GetValue<string>());
        Assert.Equal("/p/contract-details?id={c.id}", ShippedDefinitions.Payload("action", "tender-create-contract")["redirect"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_computed_value_and_a_refusal_may_read_the_user()
    {
        var step = new ValuesComputeStep();
        var parameters = (JsonObject)JsonNode.Parse("""
            { "refuse": [ { "when": "lower(values.maker) == lower(text(user.name)) and !hasRole('Chief')", "message": { "fa": "نه", "en": "no" } } ],
              "values": { "exempt": "lower(values.maker) == lower(text(user.name)) and hasRole('Chief')" } }
            """)!;
        Assert.Empty(step.ValidateParameters(parameters));
        ActionInvocation As(string user, params string[] roles) => new ActionInvocation(new Dictionary<string, string?> { ["maker"] = "Alice" }, "en", roles, user) { Parameters = parameters };

        Assert.False((await step.ExecuteAsync(As("alice", "Buyer"), default)).Ok);
        var chief = await step.ExecuteAsync(As("alice", "Chief"), default);
        Assert.True(chief.Ok);
        Assert.Equal("true", chief.Returned!["exempt"]);
        var other = await step.ExecuteAsync(As("bob", "Buyer"), default);
        Assert.True(other.Ok);
        Assert.Equal("false", other.Returned!["exempt"]);
    }
}
