using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): light spec tests over the shipped definitions in place of the deleted procurement package code (ProcurementPackageLifecycle, ProcurementPackageReads and their
/// named queries and functions): the four models parse, the actions are steps the engine accepts, the rules the service kept are in the definitions, and the pages read through sources of
/// the models. No database.
/// </summary>
public sealed class ProcurementPackageShippedTests
{
    private static readonly string[] Actions =
    [
        "procurement-package-create", "procurement-package-advance", "procurement-package-closeout", "procurement-package-link-mr", "procurement-package-add-communication",
        "procurement-package-respond", "procurement-package-communication-status", "procurement-package-approve", "tender-raise-clarification", "tender-respond-clarification"
    ];

    private static readonly string[] Sources =
    [
        "procurement-packages-grid", "procurement-package-detail", "procurement-package-stages", "procurement-package-mrs", "procurement-package-quotations", "procurement-package-tenders",
        "procurement-package-communications", "procurement-package-approvals"
    ];

    private static RecordType Type(string slug) => ModelRecords.Parse("supply", slug, ShippedDefinitions.Payload("model", "supply." + slug).ToJsonString());

    private static JsonArray Steps(string action) => ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]!.AsArray();

    [Theory]
    [InlineData("procurement-package", "ProcurementPackage")]
    [InlineData("procurement-communication", "ProcurementCommunication")]
    [InlineData("procurement-communication-response", "ProcurementCommunicationResponse")]
    [InlineData("procurement-approval", "ProcurementApproval")]
    public void The_models_parse_and_adopt_their_table(string slug, string entity)
    {
        var type = Type(slug);
        Assert.NotEmpty(type.Fields);
        Assert.Equal(entity, type.Adopt!.Entity);
    }

    [Fact]
    public void The_package_code_is_gone()
    {
        var web = typeof(EngineRegistrations).Assembly;
        Assert.Null(web.GetType("PEMS.Web.Functions.Supply.ProcurementPackageLifecycle"));
        Assert.Null(web.GetType("PEMS.Web.Functions.Supply.ProcurementPackageReads"));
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
    }

    [Fact]
    public void Every_source_is_one_the_engine_accepts_and_none_is_a_named_query()
    {
        var providers = ShippedKinds.GridProviders().ToDictionary(p => p.Key);
        foreach (var key in Sources)
        {
            var payload = ShippedDefinitions.Payload("data-source", key);
            var provider = payload["provider"]!.GetValue<string>();
            Assert.NotEqual("computed", provider);
            Assert.Empty(providers[provider].ValidateParameters(payload["parameters"]!.AsObject()));
        }
        Assert.Equal("record-options", ShippedDefinitions.Payload("data-source", "procurement-package-unlinked-mrs")["provider"]!.GetValue<string>());
    }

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

        Assert.Equal(["MR", "VendorInquiry", "TechnicalClarification", "MRQ", "Response", "Approval", "Closeout"], rows.Select(r => (string?)r["label"]));
        Assert.Equal(states.Split(' '), rows.Select(r => (string?)r["state"]));
    }

    [Fact]
    public void The_new_package_takes_its_number_from_the_scheme_of_its_document_type_and_starts_open_at_the_first_stage()
    {
        var payload = ShippedDefinitions.Payload("model", "supply.procurement-package");
        var fields = payload["fields"]!.AsArray().ToDictionary(f => f!["slug"]!.GetValue<string>(), f => f!.AsObject());

        Assert.Equal("ProcurementPackage", fields["package-number"]["numberingScheme"]!["type"]!.GetValue<string>());
        Assert.True(fields["package-number"]["required"]!.GetValue<bool>());
        Assert.Equal("MR", fields["stage"]["default"]!.GetValue<string>());
        Assert.Equal("Open", fields["package-status"]["default"]!.GetValue<string>());
        Assert.Equal("package-number", payload["unique"]![0]!["fields"]![0]!.GetValue<string>());
        // the Allow event of the creator, which the separation of duties of the approval reads
        var record = Steps("procurement-package-create")[1]!;
        Assert.Equal("access.record", record["handler"]!.GetValue<string>());
        Assert.Equal("Create", record["parameters"]!["action"]!.GetValue<string>());
    }

    [Fact]
    public void The_stage_change_refuses_an_unknown_stage_the_closeout_stage_and_a_closed_or_cancelled_package()
    {
        var update = Steps("procurement-package-advance")[0]!;
        var deny = update["parameters"]!["deny"]!.AsArray().Select(d => d!["when"]!.GetValue<string>()).ToArray();

        Assert.Equal(4, deny.Length);
        Assert.Equal("not (values.newStage in ['MR', 'VendorInquiry', 'TechnicalClarification', 'MRQ', 'Response', 'Approval', 'Closeout'])", deny[0]);
        Assert.Equal("values.newStage == 'Closeout'", deny[1]);
        Assert.Equal("row['package-status'] == 'Closed'", deny[2]);
        Assert.Equal("row['package-status'] == 'Cancelled'", deny[3]);
        Assert.Equal("literal:InProgress", update["values"]!["status"]!.GetValue<string>());
        Assert.Equal("edit", update["parameters"]!["gate"]!.GetValue<string>());
    }

    [Fact]
    public void The_closeout_asks_the_strict_access_decision_and_the_inspection_gate_is_a_rule_of_the_model()
    {
        var steps = Steps("procurement-package-closeout");
        Assert.Equal("access.check", steps[0]!["handler"]!.GetValue<string>());
        Assert.Equal("strict", steps[0]!["parameters"]!["mode"]!.GetValue<string>());
        Assert.Equal("literal:Closed", steps[1]!["values"]!["status"]!.GetValue<string>());
        Assert.Equal("literal:Closeout", steps[1]!["values"]!["stage"]!.GetValue<string>());
        Assert.Equal(2, steps[1]!["parameters"]!["deny"]!.AsArray().Count);   // a closed or cancelled package is not closed again

        var rules = Type("procurement-package").Rules!;
        Assert.Equal(2, rules.Count);
        Assert.All(rules, r => Assert.Equal("update", r.On));
        Assert.All(rules, r => Assert.All(r.Counts, c => Assert.Equal("quality.itp", c.RecordType)));
        Assert.Contains("counts.plans == 0", rules[0].When);
        Assert.Contains("counts.plans > counts.closed", rules[1].When);
        Assert.Equal("closed", rules[1].Counts.Single(c => c.Name == "closed").Where!["status"]!.GetValue<string>());
    }

    [Fact]
    public void A_communication_moves_the_stage_forward_only_and_an_approval_moves_it_to_approval()
    {
        var steps = Steps("procurement-package-add-communication");
        Assert.Equal(new[] { "record.read", "record.create", "record.update", "record.update", "record.update" }, steps.Select(s => s!["handler"]!.GetValue<string>()).ToArray());
        Assert.Equal("values.type == 'VendorInquiry' and (steps.package.stage == 'MR')", steps[2]!["when"]!.GetValue<string>());
        Assert.StartsWith("(values.type == 'TechnicalClarification' or values.type == 'EngineeringQuestion') and (steps.package.stage == 'MR' or steps.package.stage == 'VendorInquiry')", steps[3]!["when"]!.GetValue<string>());
        Assert.EndsWith("steps.package.stage == 'MRQ')", steps[4]!["when"]!.GetValue<string>());

        var approve = Steps("procurement-package-approve");
        Assert.Equal(new[] { "access.check", "record.read", "record.create", "record.update" }, approve.Select(s => s!["handler"]!.GetValue<string>()).ToArray());
        Assert.Equal("values.decision == 'Approved' and steps.package.stage in ['MR', 'VendorInquiry', 'TechnicalClarification', 'MRQ', 'Response']", approve[3]!["when"]!.GetValue<string>());
        Assert.Equal("literal:Approval", approve[3]!["values"]!["stage"]!.GetValue<string>());
    }

    [Fact]
    public void A_response_adds_a_history_row_and_keeps_the_latest_answer_on_the_communication()
    {
        // the tender's steps read the tender first: its package is taken from the tender, not from the form
        foreach (var (action, gate, first) in new[] { ("procurement-package-respond", "edit", 0), ("tender-respond-clarification", "clarify", 1) })
        {
            var steps = Steps(action).Skip(first).ToArray();
            Assert.Equal(new[] { "record.read", "record.create", "record.update" }, steps.Select(s => s!["handler"]!.GetValue<string>()).ToArray());
            Assert.Equal("supply.procurement-communication-response", steps[1]!["parameters"]!["recordType"]!.GetValue<string>());
            Assert.Equal("literal:Answered", steps[2]!["values"]!["actionStatus"]!.GetValue<string>());
            Assert.Equal("step:response.responded-by-name", steps[2]!["values"]!["respondedBy"]!.GetValue<string>());
            Assert.All(steps.Skip(1), s => Assert.Equal(gate, s!["parameters"]!["gate"]!.GetValue<string>()));
        }
        // the tender's clarification carries its tender and is written under the tender's own edit right
        var raise = Steps("tender-raise-clarification");
        Assert.Equal("supply.tender", raise[0]!["parameters"]!["recordType"]!.GetValue<string>());
        Assert.Equal("step:tender.package", raise[1]!["values"]!["packageId"]!.GetValue<string>());
        Assert.Equal("tender", raise[2]!["parameters"]!["map"]!["tenderId"]!.GetValue<string>());
        Assert.Equal("Tender.Edit", ShippedDefinitions.Payload("action", "tender-raise-clarification")["permission"]!.GetValue<string>());
        Assert.Equal("Tender.Edit", ShippedDefinitions.Payload("model", "supply.procurement-communication")["gates"]!["clarify"]!["permission"]!.GetValue<string>());
    }

    [Fact]
    public void The_pages_call_no_package_function_or_query()
    {
        foreach (var page in new[] { "procurement-packages", "procurement-package-details" })
            Assert.DoesNotContain("supply.procurement-package", ShippedDefinitions.Text("page", page));
    }
}
