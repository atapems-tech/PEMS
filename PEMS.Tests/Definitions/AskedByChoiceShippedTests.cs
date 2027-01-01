using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: a shipped form offers what may be answered in place of asking for a word or a key to be typed. No database.</summary>
public sealed class AskedByChoiceShippedTests
{
    /// <summary>A form as it ships, or the one a model gives by its lines.</summary>
    private static JsonNode Payload(string form) => ShippedDefinitions.Exists("form", form) ? ShippedDefinitions.Payload("form", form)
        : JsonNode.Parse(new DerivedModelStore(ShippedFiles.Store).GetPublishedAsync("form", form).GetAwaiter().GetResult()!.PayloadJson)!;

    private static JsonNode Line(string form, string field)
        => Payload(form)["fields"]!.AsArray().Single(f => (string?)f!["name"] == field)!;

    [Theory]
    [InlineData("supply-plan-package", "owner", "erm-user-options")]
    [InlineData("indicators.value", "entered-by", "erm-user-options")]
    [InlineData("procurement-package-communication-status", "actionStatus", "supply.procurement-communication.action-status.options")]
    [InlineData("procurement-package-advance", "newStage", "supply.procurement-package.stage")]
    [InlineData("pc-admin-add-approver", "stepKey", "pc-admin-pool-step-choices")]
    [InlineData("pc-admin-add-commodity-responsible", "responsibilityKey", "pc-admin-commodity-responsibility-choices")]
    [InlineData("pc-admin-save-responsibility", "departmentIds", "pc-admin-scope-departments")]
    [InlineData("pc-admin-save-responsibility", "teamIds", "pc-admin-scope-teams")]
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
    [InlineData("tender-submit-bid", "vendorId", "tenderId")]
    [InlineData("tender-send-invitations", "vendorIds", "tenderId")]
    [InlineData("mrs-import-commit", "rows", "id")]
    [InlineData("mrs-import-reject", "rows", "id")]
    [InlineData("efla-reject", "rows", "id")]
    [InlineData("equipment-import-reject", "rows", "id")]
    [InlineData("production-recipe", "productionProductId", "id")]
    public void A_list_of_one_record_is_told_which_record(string form, string field, string named)
        => Assert.Equal(named, (string?)Line(form, field)["optionsArgs"]?[named]);

    [Theory]
    [InlineData("help-article", "relatedArticleIds")]
    [InlineData("help-standard", "relatedArticleIds")]
    [InlineData("cartable-settings", "hiddenColumns")]
    public void Several_answers_are_chosen_and_not_written_with_commas(string form, string field)
        => Assert.Equal("multiSelect", (string?)Line(form, field)["kind"]);

    [Theory]
    [InlineData("work-order-workflow-action", "actionType")]
    [InlineData("work-order-complete", "actionType")]
    [InlineData("work-request-workflow-action", "actionType")]
    [InlineData("tm-start-sprint", "key")]
    [InlineData("tm-bulk-status", "key")]
    [InlineData("tm-all-bulk-archive", "spaceKey")]
    public void What_the_button_gives_is_not_asked_again(string form, string field) => Assert.True((bool?)Line(form, field)["hidden"]);

    [Theory]
    [InlineData("tm-all-bulk-status")]
    [InlineData("tm-all-bulk-assign")]
    [InlineData("tm-all-bulk-sprint")]
    public void The_space_of_the_selected_tasks_is_chosen_where_no_filter_gave_it(string form)
    {
        var space = Line(form, "spaceKey");
        Assert.Equal("select", (string?)space["kind"]);
        Assert.True((bool?)space["reload"]);   // what may be chosen next belongs to the space
    }

    [Theory]
    [InlineData("services.pantry-checklist", "1404-01", "1404-13")]
    [InlineData("services.quota-delivery", "2030-12", "1404/1")]
    [InlineData("services.staff-evaluation", "1404-10", "Farvardin")]
    [InlineData("erm-kri-value", "2025-Q1", "2025-Q5")]
    [InlineData("erm-kri-value", "2025", "January")]
    public void A_period_is_written_in_the_shape_its_lists_are_ordered_by(string form, string fits, string other)
    {
        var asked = new Regex("^(?:" + (string)Line(form, "period")["pattern"]! + ")$");
        Assert.Matches(asked, fits);
        Assert.DoesNotMatch(asked, other);
    }

    [Theory]
    [InlineData("erm-report-line-create")]
    [InlineData("erm-report-line-update")]
    public void The_same_register_code_stands_once_in_each_report(string action)
        => Assert.Equal(["report", "code"], ShippedDefinitions.Payload("action", action)["parameters"]!["unique"]![0]!["fields"]!.AsArray().Select(f => (string?)f));

    [Fact]
    public void A_score_added_by_hand_takes_the_weight_of_its_criterion()
    {
        var steps = ShippedDefinitions.Payload("action", "services.staff-evaluation-line.create")["parameters"]!["steps"]!.AsArray();
        Assert.Equal(["record.read", "record.create"], steps.Select(s => (string?)s!["handler"]));
        Assert.Equal("step:criterion.max-score", (string?)steps[1]!["values"]!["max-score"]);
        Assert.Contains("max-score", steps[1]!["parameters"]!["map"]!.ToJsonString());
    }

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
