using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the tender from the invitation to the contract of the winning bid: what each step refuses, who may approve, the numbers and the creator events.
/// The refusals of the shipped actions are run with values made here. No database.
/// </summary>
public sealed class TenderShippedTests
{
    private static readonly string[] Actions =
    [
        "tender-create", "tender-invite-vendor", "tender-open-for-bidding", "tender-close-bidding", "tender-submit-bid", "tender-record-evaluation", "tender-request-negotiation",
        "tender-approve-negotiation", "tender-select-winner", "tender-create-contract", "tender-send-invitations"
    ];

    private static JsonArray Steps(string action) => ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]!.AsArray();

    private static JsonNode Named(string action, string name) => Steps(action).Single(s => s!["as"]?.GetValue<string>() == name)!;

    /// <summary>What a values.compute step of a shipped action answers to these values.</summary>
    private static ActionOutcome Run(string action, string step, Dictionary<string, string?> values, string user = "buyer", params string[] roles)
        => new ValuesComputeStep().ExecuteAsync(new ActionInvocation(values, "en", roles, user, (JsonObject)Named(action, step)["parameters"]!), default).GetAwaiter().GetResult();

    private static string? Refusal(string action, string step, string values) => Run(action, step, Values(values)).FormError?.Texts["en"];

    private static Dictionary<string, string?> Values(string text)
        => text.Split(';').Select(v => v.Split('=')).ToDictionary(v => v[0], v => v[1].Length == 0 ? null : v[1]);

    [Fact]
    public void Making_a_tender_and_deciding_it_ask_their_rights()
    {
        Assert.Equal("Tender.Create", ShippedDefinitions.Payload("action", "tender-create")["permission"]!.GetValue<string>());
        Assert.All(new[] { "tender-approve-negotiation", "tender-select-winner", "tender-create-contract" }, k => Assert.Equal("Tender.Approve", ShippedDefinitions.Payload("action", k)["permission"]!.GetValue<string>()));
    }

    [Theory]
    [InlineData("tender-list")]
    [InlineData("tender-head")]
    [InlineData("tender-bids")]
    [InlineData("tender-invitation-log")]
    [InlineData("tender-clarifications")]
    public void Each_source_asks_the_view_right(string source) => Assert.Equal("Tender.View", ShippedDefinitions.Payload("data-source", source)["permission"]!.GetValue<string>());

    [Theory]
    [InlineData("supply.tender", "Tender")]
    [InlineData("supply.tender-invited-vendor", "TenderInvitedVendor")]
    [InlineData("supply.bid", "Bid")]
    [InlineData("supply.bid-evaluation", "BidEvaluation")]
    [InlineData("supply.bid-negotiation", "BidNegotiation")]
    [InlineData("supply.tender-invitation-dispatch", "TenderInvitationDispatch")]
    public void The_records_of_a_model_are_in_the_table_customers_have(string model, string entity)
        => Assert.Equal(entity, (string?)ShippedDefinitions.Payload("model", model)["adopt"]!["entity"]);

    [Theory]
    [InlineData("supply.tender", "tender-number", "TND-{yyyy}-{counter:Tender:{yyyy}:4}")]
    [InlineData("supply.bid", "bid-number", "BID-{yyyy}-{counter:Bid:{yyyy}:4}")]
    public void The_number_comes_from_a_yearly_counter(string model, string field, string numbering)
        => Assert.Equal(numbering, ShippedDefinitions.Payload("model", model)["fields"]!.AsArray().Single(f => f!["slug"]!.GetValue<string>() == field)!["numbering"]!.GetValue<string>());

    [Theory]
    [InlineData("status=Draft;vendor=1;requires=true;qualified=1", null)]
    [InlineData("status=Issued;vendor=1;requires=false;qualified=0", null)]
    [InlineData("status=Open;vendor=1;requires=false;qualified=1", "Vendor invitations are allowed only before bidding opens.")]
    [InlineData("status=Draft;vendor=0;requires=false;qualified=0", "Vendor not found.")]
    [InlineData("status=Draft;vendor=1;requires=true;qualified=0", "This tender requires a currently qualified vendor.")]
    public void An_invitation_is_refused_after_bidding_opens_for_an_unknown_vendor_and_for_an_unqualified_one_when_the_tender_requires_it(string values, string? refusal)
        => Assert.Equal(refusal, Refusal("tender-invite-vendor", "v", values));

    [Fact]
    public void The_invitation_keeps_whether_the_vendor_was_qualified_that_day()
    {
        Assert.Equal("false", Run("tender-invite-vendor", "v", Values("status=Draft;vendor=1;requires=false;qualified=0")).Returned!["confirmed"]);
        Assert.Equal("true", Run("tender-invite-vendor", "v", Values("status=Draft;vendor=1;requires=false;qualified=1")).Returned!["confirmed"]);
        Assert.Equal("qualification-confirmed", Named("tender-invite-vendor", "invitation")["parameters"]!["map"]!["confirmed"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("Issued", "Open", 0, 0, "At least one vendor is invited before the tender is opened.")]
    [InlineData("Issued", "Open", 1, 0, null)]
    [InlineData("Open", "Closed", 1, 0, "At least one bid is submitted before bidding is closed.")]
    [InlineData("Open", "Closed", 1, 1, null)]
    public void Opening_needs_an_invited_vendor_and_closing_a_bid(string from, string to, int invited, int bids, string? refusal)
    {
        var rules = ModelRecords.Parse("supply", "tender", ShippedDefinitions.Payload("model", "supply.tender")).Rules!;
        var counts = rules.ToDictionary(r => r, _ => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["invited"] = invited, ["bids"] = bids });
        var broken = RecordRules.Broken(rules, new Dictionary<string, object?> { ["tender-status"] = to }, new Dictionary<string, IReadOnlyDictionary<string, object?>>(), counts, DateTime.Now, stored: new Dictionary<string, object?> { ["tender-status"] = from });
        Assert.Equal(refusal, (string?)broken?.Message?["en"]);
    }

    [Theory]
    [InlineData("tender-open-for-bidding", "Draft")]
    [InlineData("tender-close-bidding", "Open")]
    public void Only_a_draft_tender_is_opened_and_only_an_open_one_is_closed(string action, string status)
    {
        var deny = ExpressionCompiler.Compile(Steps(action)[1]!["parameters"]!["deny"]![0]!["when"]!.GetValue<string>(), ["row"]);
        Assert.Equal([status], new[] { "Draft", "Issued", "Open", "Closed", "Awarded", "Cancelled" }.Where(s => !deny.EvaluateCondition(
            new ExpressionContext(new Dictionary<string, object?> { ["row"] = new Dictionary<string, object?> { ["tender-status"] = s } }, DateTime.Now))));
    }

    [Theory]
    [InlineData("status=Open;invited=1;requires=true;confirmed=1", null)]
    [InlineData("status=Open;invited=1;requires=false;confirmed=0", null)]
    [InlineData("status=Closed;invited=1;requires=false;confirmed=1", "A bid is submitted only while the tender is Open.")]
    [InlineData("status=Open;invited=0;requires=false;confirmed=0", "This vendor is not invited to this tender.")]
    [InlineData("status=Open;invited=1;requires=true;confirmed=0", "The vendor was not confirmed as qualified when invited and cannot submit a bid.")]
    public void A_bid_needs_an_open_tender_and_an_invited_and_confirmed_vendor(string values, string? refusal)
        => Assert.Equal(refusal, Refusal("tender-submit-bid", "v", values));

    [Fact]
    public void A_vendor_has_one_bid_in_a_tender()
        => Assert.Equal(new[] { "tender", "vendor" }, ShippedDefinitions.Payload("model", "supply.bid")["unique"]![0]!["fields"]!.AsArray().Select(f => f!.GetValue<string>()).ToArray());

    [Theory]
    [InlineData("evaluationType=Technical;decision=Passed;status=Submitted", null, "UnderTechnicalEvaluation")]
    [InlineData("evaluationType=Commercial;decision=Pending;status=UnderTechnicalEvaluation", null, "UnderCommercialEvaluation")]
    [InlineData("evaluationType=Legal;decision=Passed;status=Submitted", "The evaluation is Technical or Commercial.", null)]
    [InlineData("evaluationType=Technical;decision=Maybe;status=Submitted", "The decision is Pending, Passed or Failed.", null)]
    [InlineData("evaluationType=Technical;decision=Passed;status=Won", "This bid cannot be evaluated in its present status.", null)]
    public void An_evaluation_moves_the_bid_to_the_evaluation_it_is_in(string values, string? refusal, string? next)
    {
        var outcome = Run("tender-record-evaluation", "v", Values(values));
        Assert.Equal((refusal, next), (outcome.FormError?.Texts["en"], outcome.Ok ? outcome.Returned!["next"] : null));
    }

    [Fact]
    public void A_negotiation_keeps_the_value_before_it_and_the_original_value_is_written_once()
    {
        Assert.Equal("100", Run("tender-request-negotiation", "v", Values("negotiated=;original=100;rounds=0")).Returned!["previous"]);
        var second = Run("tender-request-negotiation", "v", Values("negotiated=90;original=100;rounds=1")).Returned!;
        Assert.Equal(("90", "2"), (second["previous"], second["round"]));
        Assert.Contains("\"original-value\"", Steps("tender-submit-bid").ToJsonString());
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
            var maker = Values("maker=Alice");
            Assert.False(Run(action, "sod", maker, "alice", "Buyer").Ok);
            Assert.False(Run(action, "sod", maker, "").Ok);
            Assert.Equal("false", Run(action, "sod", maker, "bob", "Buyer").Returned!["exempt"]);
            Assert.Equal("true", Run(action, "sod", maker, "alice", "SystemAdmin").Returned!["exempt"]);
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

    [Theory]
    [InlineData("technicalFailed=0;technicalPassed=1;commercialFailed=0;commercialPassed=1;requires=true;confirmed=1", null)]
    [InlineData("technicalFailed=1;technicalPassed=1;commercialFailed=0;commercialPassed=1;requires=false;confirmed=0", "This bid has a failed technical evaluation and cannot be the winner.")]
    [InlineData("technicalFailed=0;technicalPassed=0;commercialFailed=0;commercialPassed=1;requires=false;confirmed=0", "This bid has no passed technical evaluation yet and cannot be the winner.")]
    [InlineData("technicalFailed=0;technicalPassed=1;commercialFailed=1;commercialPassed=1;requires=false;confirmed=0", "This bid has a failed commercial evaluation and cannot be the winner.")]
    [InlineData("technicalFailed=0;technicalPassed=1;commercialFailed=0;commercialPassed=0;requires=false;confirmed=0", "This bid has no passed commercial evaluation yet and cannot be the winner.")]
    [InlineData("technicalFailed=0;technicalPassed=1;commercialFailed=0;commercialPassed=1;requires=true;confirmed=0", "The vendor of this bid is not confirmed as qualified and this tender requires qualification.")]
    public void The_winner_has_both_evaluations_passed_and_none_failed(string values, string? refusal)
        => Assert.Equal(refusal, Refusal("tender-select-winner", "v", values + ";original=100;negotiated="));

    [Fact]
    public void The_winner_needs_the_strict_access_decision_and_a_closed_tender_and_keeps_the_negotiated_value()
    {
        var may = Steps("tender-select-winner")[0]!;
        Assert.Equal(("access.check", "strict"), (may["handler"]!.GetValue<string>(), may["parameters"]!["mode"]!.GetValue<string>()));
        Assert.Null(Refusal("tender-select-winner", "open", "status=Closed"));
        Assert.Equal("The winner is selected only after bidding is closed.", Refusal("tender-select-winner", "open", "status=Open"));
        Assert.All(Named("tender-select-winner", "m")["parameters"]!["measures"]!.AsArray().Take(4), m => Assert.True(m!["where"]!["is-active"]!.GetValue<bool>()));   // an evaluation switched off does not count
        const string passed = "technicalFailed=0;technicalPassed=1;commercialFailed=0;commercialPassed=1;requires=false;confirmed=0;original=100;";
        Assert.Equal("100", Run("tender-select-winner", "v", Values(passed + "negotiated=")).Returned!["final"]);
        Assert.Equal("90", Run("tender-select-winner", "v", Values(passed + "negotiated=90")).Returned!["final"]);
        var steps = Steps("tender-select-winner");
        Assert.Equal("step:v.final", steps[^2]!["values"]!["final"]!.GetValue<string>());
        Assert.Equal("approve", steps[^1]!["parameters"]!["gate"]!.GetValue<string>());
    }

    [Fact]
    public void The_contract_of_the_winning_bid_needs_an_awarded_tender_without_a_contract_and_is_made_on_the_contract_model()
    {
        var may = Steps("tender-create-contract")[0]!;
        Assert.Equal(("access.check", "strict"), (may["handler"]!.GetValue<string>(), may["parameters"]!["mode"]!.GetValue<string>()));
        Assert.Null(Refusal("tender-create-contract", "ready", "status=Awarded;bid=7;contract="));
        Assert.All(new[] { "status=Closed;bid=7;contract=", "status=Awarded;bid=;contract=" },
            v => Assert.Equal("The tender must be awarded to a winner before its contract is created.", Refusal("tender-create-contract", "ready", v)));
        Assert.Equal("A contract was already created for this tender.", Refusal("tender-create-contract", "ready", "status=Awarded;bid=7;contract=3"));
        Assert.Equal("step:tender.awarded-bid", Named("tender-create-contract", "bid")["values"]!["bidKey"]!.GetValue<string>());

        // the contract takes the value of the winning bid; the right to create is the contract model's own gate
        var contract = Named("tender-create-contract", "c");
        Assert.Equal("create", contract["parameters"]!["gate"]!.GetValue<string>());
        Assert.Equal("step:bid.final-value", contract["values"]!["value"]!.GetValue<string>());
        Assert.Equal("Contracts.Create", ShippedDefinitions.Payload("model", "supply.contract")["gates"]!["create"]!["permission"]!.GetValue<string>());
        // the number is the contract model's: required, unique, from the admin scheme of the package's project
        var number = ShippedDefinitions.Payload("model", "supply.contract")["fields"]!.AsArray().Single(f => f!["slug"]!.GetValue<string>() == "contract-no")!;
        Assert.True(number["required"]!.GetValue<bool>());
        Assert.Equal("Contract", number["numberingScheme"]!["type"]!.GetValue<string>());
        Assert.Equal("contract-no", ShippedDefinitions.Payload("model", "supply.contract")["unique"]![0]!["fields"]![0]!.GetValue<string>());

        // the creator event is the one the contract approval's separation of duties reads
        var steps = Steps("tender-create-contract");
        Assert.Equal("approve", steps[^2]!["parameters"]!["gate"]!.GetValue<string>());
        Assert.Equal("Contracts", steps[^1]!["parameters"]!["resource"]!.GetValue<string>());
        Assert.Equal("Create", steps[^1]!["parameters"]!["action"]!.GetValue<string>());
        Assert.Equal("step:c.id", steps[^1]!["values"]!["resourceId"]!.GetValue<string>());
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
