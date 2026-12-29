using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1111 (ERP finish B3): the organization file is the staged import organization-import of the model organization.position, in place of the tests of the deleted import service: who uses it,
/// parents that are other lines, the holder of a line, what a blank cell means and what refuses a line. Pure: the shipped profile over lines made here, no database.
/// </summary>
public sealed class OrganizationImportShippedTests
{
    private const string Stage = "organization-import-stage";
    private static JsonObject Profile() => (JsonObject)ShippedDefinitions.Payload("action", Stage)["parameters"]!;
    private static RecordModel Type(string slug) => ModelRecords.Parse("organization", slug, ShippedDefinitions.Payload("model", "organization." + slug).ToJsonString());

    private static StagedImportClassifier.SourceRow Line(int row, string code, string? title = "A title", string? parent = null, string? department = null,
        string? holder = null, string? primary = null, string? type = null, string? from = null, string? to = null)
        => new("Organization", row, new Dictionary<string, string?>
        {
            ["position-code"] = code, ["title"] = title, ["parent-position"] = parent, ["department"] = department,
            ["holder-code"] = holder, ["holder-primary"] = primary, ["holder-type"] = type, ["holder-from"] = from, ["holder-to"] = to,
        });

    private static StagedImportClassifier.Data Data(IReadOnlyDictionary<string, StagedImportClassifier.ExistingTarget>? existing = null) => new(
        Lookups: new Dictionary<string, IReadOnlyList<StagedImportClassifier.LookupCandidate>>
        {
            ["department"] = [new(3, null, "Operations")],
            ["parent-position"] = [new(50, "CEO", null)],
            ["holder.employee"] = [new(7, "P-7", null), new(8, "P-8", null)],
        },
        Existing: existing, GroupTypes: new Dictionary<string, RecordModel> { ["holder"] = Type("assignment") });

    private static IReadOnlyList<StagedImportClassifier.ClassifiedRow> Classify(params StagedImportClassifier.SourceRow[] lines)
        => StagedImportClassifier.Classify(Type("position"), Profile(), lines, Data()).Rows;

    private static bool Refused(StagedImportClassifier.ClassifiedRow row) => row.Level == StagedImportClassifier.Levels.Error && !row.Include;

    [Fact]
    public void The_profile_is_valid_and_only_a_system_administrator_uses_it()
    {
        Assert.Empty(new StagedImportStageAction(null!, null!).ValidateParameters(Profile()));
        Assert.Equal(["SystemAdmin"], StagedImportRelations.Roles(Profile()));
        Assert.True(StagedImportRelations.RolesAllow(Profile(), ["SystemAdmin"]));
        Assert.False(StagedImportRelations.RolesAllow(Profile(), ["EngineeringManager", "PlanningEngineer"]));
        Assert.False(StagedImportRelations.RolesAllow(Profile(), []));
        foreach (var verb in new[] { "commit", "discard", "errors", "template" })
            Assert.True(ShippedDefinitions.Exists("action", "organization-import-" + verb));
        foreach (var source in new[] { "organization-import-batches", "organization-import-departments" })
            Assert.Equal(["SystemAdmin"], ShippedDefinitions.Payload("data-source", source)["roles"]!.AsArray().Select(r => (string?)r));
    }

    [Fact]
    public void The_whole_file_is_saved_or_nothing()
        => Assert.Equal("all-or-nothing", (string?)Profile()["commit"]!["mode"]);

    [Fact]
    public void A_parent_may_be_a_saved_position_or_another_line_and_its_holder_is_made_of_the_lines_cells()
    {
        var rows = Classify(Line(2, "ENG", parent: "MGR", holder: "P-8", primary: "no"), Line(3, "MGR", parent: "CEO", department: "Operations", holder: "P-7", from: "2026-01-01"), Line(4, "ROOT"));

        Assert.All(rows, r => Assert.True(r.Include, string.Join("; ", r.Messages.Select(m => m.Code))));
        Assert.Equal("MGR", rows[0].Creates!["parent-position"]);      // named by its code; the commit sets it after every line is written
        Assert.Equal(50, rows[1].Values["parent-position"]);
        Assert.Equal(3, rows[1].Values["department"]);
        Assert.Empty(StagedImportRelations.LineErrors(Profile(), rows, []));

        var second = Assert.Single(rows[0].Groups!["holder"]).Values;
        Assert.Equal((8, false, "Secondary"), ((int)second["employee"]!, (bool)second["is-primary"]!, (string)second["assignment-type"]!));
        var first = Assert.Single(rows[1].Groups!["holder"]).Values;
        Assert.Equal((7, true, "Primary"), ((int)first["employee"]!, (bool)first["is-primary"]!, (string)first["assignment-type"]!));   // a blank IsPrimary is the primary one
        Assert.Empty(rows[2].Groups?.GetValueOrDefault("holder") ?? []);   // a vacant position
    }

    [Fact]
    public void A_parent_nobody_has_and_a_chain_that_closes_are_errors()
    {
        Assert.Equal("parent-position", Assert.Single(StagedImportRelations.LineErrors(Profile(), Classify(Line(2, "A", parent: "NOBODY")), [])).Field);
        Assert.Equal(2, StagedImportRelations.LineErrors(Profile(), Classify(Line(2, "A", parent: "B"), Line(3, "B", parent: "A")), []).Count);
        Assert.Single(StagedImportRelations.LineErrors(Profile(), Classify(Line(2, "A", parent: "A")), []));
    }

    [Theory]
    [InlineData("NOBODY", null, null, null, null)]           // no such employee
    [InlineData("P-7", "maybe", null, null, null)]           // neither yes nor no
    [InlineData("P-7", "yes", "Acting", null, null)]         // an acting assignment is not supported
    [InlineData("P-7", "yes", "Secondary", null, null)]      // the type does not agree
    [InlineData("P-7", "yes", null, "2090-02-01", "2090-01-01")]
    [InlineData("P-7", "yes", null, "2020-01-01", "2020-02-01")]   // already ended
    public void A_holder_that_does_not_hold_refuses_its_line(string holder, string? primary, string? type, string? from, string? to)
        => Assert.True(Refused(Assert.Single(Classify(Line(2, "A", holder: holder, primary: primary, type: type, from: from, to: to)))));

    [Fact]
    public void A_line_without_title_or_with_an_unknown_department_is_an_error()
    {
        Assert.True(Refused(Assert.Single(Classify(Line(2, "A", title: null)))));
        Assert.True(Refused(Assert.Single(Classify(Line(2, "A", department: "Nowhere")))));
    }

    [Fact]
    public void A_repeated_code_with_the_same_data_is_left_out_and_with_other_data_it_is_an_error()
    {
        var repeated = Classify(Line(2, "MGR"), Line(3, "A", parent: "MGR", holder: "P-7"), Line(4, "a", parent: "mgr", holder: "P-7"), Line(5, "A", parent: "MGR"));
        Assert.DoesNotContain(repeated, Refused);
        Assert.Equal([true, true, false, false], repeated.Select(r => r.Include));   // the first line is written once, a repeat without a holder says nothing about it

        // SCRUM-1385: the line that is written takes the holder a later line of the same code names; a third line with another holder is an error
        var late = Classify(Line(2, "A"), Line(3, "A", holder: "P-7"), Line(4, "A", holder: "P-8"));
        Assert.Equal([false, false, true], late.Select(Refused));
        Assert.Equal(late[1].Groups!["holder"][0].Values["employee"], Assert.Single(late[0].Groups!["holder"]).Values["employee"]);

        foreach (var other in new[] { Line(3, "A", title: "Other"), Line(3, "A", department: "Operations"), Line(3, "A", parent: "CEO"), Line(3, "A", parent: "MGR"), Line(3, "A", holder: "P-8") })
            Assert.True(Refused(Classify(Line(2, "A", holder: "P-7"), other, Line(4, "MGR"))[1]));
        Assert.True(Refused(Classify(Line(2, "A", parent: "B1"), Line(3, "A", parent: "B2"), Line(4, "B1"), Line(5, "B2"))[1]));   // two parents that are both lines of the file
    }

    [Fact]
    public void A_saved_position_is_updated_a_blank_department_keeps_it_a_blank_parent_makes_it_a_root_and_an_inactive_one_is_refused()
    {
        var key = Assert.Single(Classify(Line(2, "A"))).IdentityKey;
        StagedImportClassifier.ClassifiedRow Again(bool active) => Assert.Single(StagedImportClassifier.Classify(Type("position"), Profile(), [Line(2, "A", title: "New title")],
            Data(new Dictionary<string, StagedImportClassifier.ExistingTarget>
            {
                [key] = new(9, new Dictionary<string, object?> { ["position-code"] = "A", ["title"] = "Old", ["department"] = 3, ["parent-position"] = 50, ["is-active"] = active }),
            })).Rows);

        var row = Again(active: true);
        Assert.True(row.Include);
        Assert.Equal(9, row.TargetRecordId);
        Assert.Equal("New title", row.Changes!["title"]);
        Assert.False(row.Changes.ContainsKey("department"));
        Assert.True(row.Changes.ContainsKey("parent-position") && row.Changes["parent-position"] is null);
        Assert.True(Refused(Again(active: false)));
    }

    [Fact]
    public void A_saved_holder_is_updated_only_when_it_is_the_same_employee()
    {
        var existing = (JsonObject)Profile()["groups"]!["holder"]!["existing"]!;
        var saved = new Dictionary<string, object?> { ["employee"] = 7, ["is-primary"] = true, ["start-date"] = new DateTime(2026, 1, 1, 8, 0, 0), ["end-date"] = new DateTime(2027, 1, 1) };

        Assert.Null(StagedImportRelations.ChildChanges(existing, saved, new Dictionary<string, object?> { ["employee"] = 8 }));   // occupied by another one
        var changes = StagedImportRelations.ChildChanges(existing, saved, new Dictionary<string, object?> { ["employee"] = 7, ["is-primary"] = true, ["start-date"] = null, ["end-date"] = null })!;
        Assert.Equal(["end-date"], changes.Keys);   // a blank start keeps the saved one, a blank end clears it
    }

    [Fact]
    public void The_review_page_offers_no_way_to_save_a_part_of_the_file()
    {
        var page = ShippedDefinitions.Payload("page", "organization-import-review").ToJsonString();
        foreach (var part in new[] { "-row-include", "-row-exclude", "-reject" }) Assert.DoesNotContain(part, page);
        foreach (var form in new[] { "organization-import", "organization-import-commit", "organization-import-discard" })
            Assert.True(ShippedDefinitions.Exists("action", (string)ShippedDefinitions.Payload("form", form)["actionKey"]!));
    }
}
