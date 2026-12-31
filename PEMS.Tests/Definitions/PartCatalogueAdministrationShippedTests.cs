using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: the administration and the report of the part catalogue offer what works and say it in words. No database.</summary>
public sealed class PartCatalogueAdministrationShippedTests
{
    private const string Admin = "PartCatalogue.Admin";

    private static string Text(string kind, string key) => ShippedDefinitions.Payload(kind, key).ToJsonString();

    [Fact]
    public void The_fixed_steps_have_no_form_that_changes_nothing()
    {
        Assert.False(ShippedDefinitions.Exists("form", "pc-admin-update-step"));
        Assert.False(ShippedDefinitions.Exists("action", "pc-admin-update-step"));
        Assert.DoesNotContain("conditionKey", Text("component", "pc-admin-steps"));
    }

    [Theory]
    [InlineData("pc-admin-steps", "/f/pc-admin-add-approver", "row.approverSource == 'AssignedPool'")]
    [InlineData("pc-admin-responsibilities", "/f/pc-admin-add-commodity-responsible", "row.kind == 'CommodityPosition'")]
    public void A_person_is_added_only_where_the_step_or_the_responsibility_takes_one(string list, string address, string when)
    {
        var columns = ShippedDefinitions.Payload("component", list)["instances"]![0]!["inputs"]!["columns"]!.AsArray();
        var button = Assert.Single(columns.SelectMany(c => c!["actions"] as JsonArray ?? []), a => ((string)a!["url"]!).StartsWith(address, StringComparison.Ordinal));
        Assert.Equal(when, (string?)button!["showWhen"]);
    }

    [Fact]
    public void A_section_is_added_and_edited_by_the_administrator_and_an_edit_confirms_its_routing()
    {
        Assert.Contains("\"/f/pc-admin-section\"", Text("page", "pc-admin"));
        Assert.Equal(Admin, (string?)ShippedDefinitions.Payload("action", "pc-admin-section-create")["permission"]);
        var edit = ShippedDefinitions.Payload("action", "pc-admin-section-edit");
        var step = Assert.Single(edit["parameters"]!["steps"]!.AsArray())!;
        Assert.Equal((Admin, "literal:false", "routing-needs-confirmation"),
            ((string?)edit["permission"], (string?)step["values"]!["confirm"], (string?)step["parameters"]!["map"]!["confirm"]));
    }

    [Fact]
    public void The_right_and_the_role_of_a_responsibility_are_chosen()
    {
        var fields = ShippedDefinitions.Payload("form", "pc-admin-save-responsibility")["fields"]!.AsArray();
        foreach (var name in new[] { "requiredAction", "roleName" })
            Assert.Equal("select", (string?)Assert.Single(fields, f => (string?)f!["name"] == name)!["kind"]);
    }

    [Fact]
    public void The_report_counts_every_open_request_and_says_states_steps_and_ages_in_words()
    {
        Assert.EndsWith("'OrgResolution']", ShippedDefinitions.Payload("data-source", "pc-report-scope")["parameters"]!["stages"]!.AsArray().Select(s => (string?)s!["compute"]?["isOpen"]).Single(e => e is not null));
        foreach (var source in new[] { "pc-report-by-status", "pc-report-by-step", "pc-report-open-age" })
            Assert.DoesNotContain("labelFa", Text("data-source", source));
    }
}
