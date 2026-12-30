using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: a shipped form offers what may be answered in place of asking for a word or a key to be typed. No database.</summary>
public sealed class AskedByChoiceShippedTests
{
    private static JsonNode Line(string form, string field)
        => ShippedDefinitions.Payload("form", form)["fields"]!.AsArray().Single(f => (string?)f!["name"] == field)!;

    [Theory]
    [InlineData("supply-plan-package", "owner", "erm-user-options")]
    [InlineData("indicators.value.form", "entered-by", "erm-user-options")]
    [InlineData("procurement-package-communication-status", "actionStatus", "supply.procurement-communication.action-status.options")]
    [InlineData("procurement-package-advance", "newStage", "supply.procurement-package.stage")]
    [InlineData("pc-admin-add-approver", "stepKey", "pc-admin-pool-step-choices")]
    [InlineData("pc-admin-add-commodity-responsible", "responsibilityKey", "pc-admin-commodity-responsibility-choices")]
    [InlineData("dcc-register-incoming", "category", "correspondence.letter.category.options")]
    [InlineData("mrs-import-commit", "status", "warehouse.import-row.match-status")]
    [InlineData("mrs-import-reject", "status", "warehouse.import-row.match-status")]
    public void A_field_with_a_list_is_chosen_from_it(string form, string field, string list)
    {
        var line = Line(form, field);
        Assert.Contains((string?)line["kind"], new[] { "select", "multiSelect" });
        Assert.Equal(list, (string?)line["optionsFrom"] ?? (string?)line["options"]?["of"]);
    }

    [Theory]
    [InlineData("work-order-workflow-action", "actionType")]
    [InlineData("work-order-complete", "actionType")]
    [InlineData("work-request-workflow-action", "actionType")]
    public void What_the_button_gives_is_not_asked_again(string form, string field) => Assert.True((bool?)Line(form, field)["hidden"]);

    [Theory]
    [InlineData("erm-report-line-create")]
    [InlineData("erm-report-line-update")]
    public void The_same_register_code_stands_once_in_each_report(string action)
        => Assert.Equal(["report", "code"], ShippedDefinitions.Payload("action", action)["parameters"]!["unique"]![0]!["fields"]!.AsArray().Select(f => (string?)f));

    [Fact]
    public void The_disposition_of_a_receipt_asks_no_numbers_of_its_lines()
        => Assert.DoesNotContain(ShippedDefinitions.Payload("form", "irn-disposition-lines")["fields"]!.AsArray(), f => (string?)f!["name"] == "lines");

    [Theory]
    [InlineData("reliability-cm-profile-assign", "evaluationProfileId", "evaluation-profile")]
    [InlineData("team-node-move", "newParentTeamId", "parent-team")]
    public void A_form_that_may_empty_a_value_opens_with_the_stored_one(string form, string field, string stored)
    {
        var source = (string?)ShippedDefinitions.Payload("form", form)["load"]!["source"];
        Assert.Equal(stored, (string?)ShippedDefinitions.Payload("data-source", source!)["parameters"]!["as"]![field]);
    }
}
