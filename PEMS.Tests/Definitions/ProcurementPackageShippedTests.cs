using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the procurement package: the stages and how a communication or an approval moves them, what the stage change and the closeout refuse,
/// the rights and the creator event. No database.
/// </summary>
public sealed class ProcurementPackageShippedTests
{
    private static JsonArray Steps(string action) => (JsonArray)ShippedSettings.Filled(ShippedDefinitions.Payload("action", action))["parameters"]!["steps"]!;

    [Theory]
    [InlineData("supply.procurement-package", "ProcurementPackage")]
    [InlineData("supply.procurement-communication", "ProcurementCommunication")]
    [InlineData("supply.procurement-communication-response", "ProcurementCommunicationResponse")]
    [InlineData("supply.procurement-approval", "ProcurementApproval")]
    public void The_records_of_a_model_are_in_the_table_customers_have(string model, string entity)
        => Assert.Equal(entity, (string?)ShippedDefinitions.Payload("model", model)["adopt"]!["entity"]);

    [Theory]
    [InlineData("MR", "Open", "current upcoming upcoming upcoming upcoming upcoming upcoming")]
    [InlineData("MRQ", "InProgress", "done done done current upcoming upcoming upcoming")]
    [InlineData("Closeout", "Open", "done done done done done done current")]
    [InlineData("MR", "Closed", "done done done done done done done")]
    [InlineData("Other", "Open", "upcoming upcoming upcoming upcoming upcoming upcoming upcoming")]
    [InlineData(null, "Open", "upcoming upcoming upcoming upcoming upcoming upcoming upcoming")]
    public void The_stages_before_the_one_of_the_package_are_done_and_a_closed_package_has_done_them_all(string? stage, string status, string states)
    {
        var rows = new ShippedRows(new DateTime(2026, 5, 1), new() { ["supply.procurement-package"] =
            [ShippedRows.Row(("id", 7), ("stage", stage), ("package-status", status))] }).Read("procurement-package-stages", ("id", "7"));

        Assert.Equal(["Material requisition (MR)", "Vendor inquiry", "Technical clarification", "Quotation request (MRQ)", "Vendor response", "Approval", "Closeout"], rows.Select(r => (string?)r["label"]));
        Assert.Equal(states.Split(' '), rows.Select(r => (string?)r["state"]));
    }

    [Fact]
    public void A_new_package_takes_its_number_from_its_scheme_and_records_its_maker_for_the_separation_of_duties()
    {
        var payload = ShippedDefinitions.Payload("model", "supply.procurement-package");
        var number = payload["fields"]!.AsArray().Single(f => (string?)f!["slug"] == "package-number")!;

        Assert.Equal("ProcurementPackage", number["numberingScheme"]!["type"]!.GetValue<string>());
        Assert.True(number["required"]!.GetValue<bool>());
        Assert.Equal("package-number", payload["unique"]![0]!["fields"]![0]!.GetValue<string>());
        // the Allow event of the creator, which the separation of duties of the approval reads
        var record = Steps("procurement-package-create")[1]!;
        Assert.Equal("access.record", record["handler"]!.GetValue<string>());
        Assert.Equal("Create", record["parameters"]!["action"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("MRQ", "Open", false)]
    [InlineData("Approval", "InProgress", false)]
    [InlineData("Unknown", "Open", true)]
    [InlineData("Closeout", "Open", true)]   // the closeout has its own action
    [InlineData("MRQ", "Closed", true)]
    [InlineData("MRQ", "Cancelled", true)]
    public void The_stage_change_refuses_an_unknown_stage_the_closeout_stage_and_a_closed_or_cancelled_package(string stage, string status, bool refused)
    {
        var update = Steps("procurement-package-advance")[0]!["parameters"]!;
        Assert.Equal("edit", (string?)update["gate"]);
        Assert.Equal(refused, Denied(update, stage, status));
    }

    /// <summary>Whether a deny condition of a write holds for a package of this status.</summary>
    private static bool Denied(JsonNode parameters, string? newStage, string status)
    {
        var context = new ExpressionContext(new Dictionary<string, object?>
        {
            ["values"] = new Dictionary<string, object?> { ["newStage"] = newStage }, ["row"] = new Dictionary<string, object?> { ["package-status"] = status },
        }, DateTime.Now);
        return parameters["deny"]!.AsArray().Any(d => ExpressionCompiler.Compile((string)d!["when"]!, ["values", "row"]).EvaluateCondition(context));
    }

    [Fact]
    public void The_closeout_asks_the_strict_access_decision_and_never_closes_a_package_twice()
    {
        var steps = Steps("procurement-package-closeout");
        Assert.Equal(("access.check", "strict"), ((string?)steps[0]!["handler"], (string?)steps[0]!["parameters"]!["mode"]));
        Assert.Equal(["Closed", "Cancelled"], new[] { "Open", "InProgress", "Closed", "Cancelled" }.Where(status => Denied(steps[1]!["parameters"]!, null, status)));
    }

    [Theory]
    [InlineData(true, 0, 0, "This package requires inspection but has no ITP - the closeout is blocked.")]
    [InlineData(true, 2, 1, "Not every ITP of this package is Closed - the closeout is blocked until every required inspection is complete.")]
    [InlineData(true, 2, 2, null)]
    [InlineData(false, 0, 0, null)]
    public void A_package_that_requires_inspection_is_closed_only_when_every_itp_is(bool inspection, int plans, int closed, string? refusal)
    {
        var rules = ModelRecords.Parse("supply", "procurement-package", ShippedDefinitions.Payload("model", "supply.procurement-package")).Rules!;
        var counts = rules.ToDictionary(r => r, _ => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["plans"] = plans, ["closed"] = closed });
        var broken = RecordRules.Broken(rules, new Dictionary<string, object?> { ["package-status"] = "Closed", ["requires-inspection"] = inspection }, new Dictionary<string, IReadOnlyDictionary<string, object?>>(), counts,
            DateTime.Now, stored: new Dictionary<string, object?> { ["package-status"] = "InProgress" });
        Assert.Equal(refusal, (string?)broken?.Message?["en"]);
    }

    [Theory]
    [InlineData("VendorInquiry", "MR", "VendorInquiry")]
    [InlineData("VendorInquiry", "MRQ", null)]
    [InlineData("TechnicalClarification", "MR", "TechnicalClarification")]
    [InlineData("EngineeringQuestion", "VendorInquiry", "TechnicalClarification")]
    [InlineData("TechnicalClarification", "Response", null)]
    [InlineData("Response", "MRQ", "Response")]
    [InlineData("Response", "Approval", null)]
    public void A_communication_moves_the_stage_forward_only(string type, string stage, string? moved)
    {
        var moves = Steps("procurement-package-add-communication").Where(s => (string?)s!["handler"] == "record.update" && Runs(s, "type", type, stage));
        Assert.Equal(moved is null ? [] : new[] { "literal:" + moved }, moves.Select(s => (string?)s!["values"]!["stage"]));
    }

    [Theory]
    [InlineData("Approved", "MR", true)]
    [InlineData("Approved", "Response", true)]
    [InlineData("Approved", "Closeout", false)]
    [InlineData("Rejected", "MR", false)]
    public void An_approval_asks_the_strict_access_decision_and_moves_the_stage_forward_only(string decision, string stage, bool moves)
    {
        var steps = Steps("procurement-package-approve");
        Assert.Equal(("access.check", "strict"), ((string?)steps[0]!["handler"], (string?)steps[0]!["parameters"]!["mode"]));
        Assert.Equal(moves, Runs(steps.Single(s => (string?)s!["handler"] == "record.update")!, "decision", decision, stage));
    }

    private static bool Runs(JsonNode step, string field, string posted, string stage)
        => StepsAction.Runs((string)step["when"]!, new Dictionary<string, string?> { [field] = posted }, new Dictionary<string, string?> { ["package.stage"] = stage });

    [Fact]
    public void Every_write_of_an_answer_asks_its_gate_and_a_clarification_of_a_tender_the_right_of_the_tender()
    {
        // the tender's steps read the tender first: its package is taken from the tender, not from the form
        foreach (var (action, gate, first) in new[] { ("procurement-package-respond", "edit", 0), ("tender-respond-clarification", "clarify", 1) })
            Assert.All(Steps(action).Skip(first + 1), s => Assert.Equal(gate, s!["parameters"]!["gate"]!.GetValue<string>()));
        Assert.Equal("step:tender.package", Steps("tender-raise-clarification")[1]!["values"]!["packageId"]!.GetValue<string>());
        Assert.Equal("Tender.Edit", ShippedDefinitions.Payload("action", "tender-raise-clarification")["permission"]!.GetValue<string>());
        Assert.Equal("Tender.Edit", ShippedDefinitions.Payload("model", "supply.procurement-communication")["gates"]!["clarify"]!["permission"]!.GetValue<string>());
    }
}
