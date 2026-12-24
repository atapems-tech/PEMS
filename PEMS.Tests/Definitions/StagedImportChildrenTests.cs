using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1111 (ERP finish B3): the stage tells what the commit would find about the saved child of a line (<see cref="StagedImportChildren"/>). The rules are the generic ones of a group with
/// <c>existing</c> and <c>uniqueRows</c>; the shipped organization file is the example. Pure: saved rows made here, no database.
/// </summary>
public sealed class StagedImportChildrenTests
{
    private static JsonObject Profile() => (JsonObject)ShippedDefinitions.Payload("action", "organization-import-stage")["parameters"]!;
    private static RecordType Child() => ModelRecords.Parse("organization", "assignment", ShippedDefinitions.Payload("model", "organization.assignment").ToJsonString());

    private static StagedImportClassifier.ClassifiedRow Line(int row, int? position, int employee, bool primary = true, string outcome = "New")
        => new("Organization", row, outcome, outcome, outcome, StagedImportClassifier.Levels.Valid, outcome is "New" or "Update", "K" + row, new Dictionary<string, object?>(), null, position, [], false, null,
            new Dictionary<string, IReadOnlyList<StagedImportClassifier.ChildRow>>
            {
                ["holder"] = [new(new Dictionary<string, object?> { ["employee"] = employee, ["is-primary"] = primary, ["given-type"] = null }, new Dictionary<string, string>())],
            });

    private static Dictionary<string, object?> Held(int id, int position, int employee, bool primary = true)
        => new() { ["id"] = id, ["position"] = position, ["employee"] = employee, ["is-primary"] = primary, ["is-active"] = true };

    private static StagedImportChildren.Result Compare(IReadOnlyList<StagedImportClassifier.ClassifiedRow> rows, params Dictionary<string, object?>[] held)
        => StagedImportChildren.Compare(Profile(), rows, new Dictionary<string, StagedImportChildren.Saved>
        {
            ["holder"] = new(Child(),
                held.GroupBy(h => (int)h["position"]!).ToDictionary(g => g.Key, g => (IReadOnlyList<IReadOnlyDictionary<string, object?>>)g.ToList<IReadOnlyDictionary<string, object?>>()),
                [held.Where(h => h["is-primary"] is true).ToList<IReadOnlyDictionary<string, object?>>()]),
        });

    [Fact]
    public void A_position_held_by_another_employee_is_an_error_of_its_line()
    {
        var error = Assert.Single(Compare([Line(2, 10, employee: 7), Line(3, 11, employee: 9)], Held(1, 10, employee: 8)).Errors);
        Assert.Equal((1, 2, "holder"), (error.StagedRowId, error.SourceRowNumber, error.Field));
        Assert.Contains("already occupied", error.En);
    }

    [Fact]
    public void A_second_primary_position_is_an_error_whether_the_first_is_saved_or_in_the_file()
    {
        Assert.Equal(1, Assert.Single(Compare([Line(2, null, employee: 7)], Held(1, 10, employee: 7)).Errors).StagedRowId);
        Assert.Equal(2, Assert.Single(Compare([Line(2, null, employee: 7), Line(3, null, employee: 7)]).Errors).StagedRowId);
        Assert.Empty(Compare([Line(2, null, employee: 7), Line(3, null, employee: 7, outcome: StagedImportClassifier.Outcomes.DuplicateInFile)]).Errors);   // a repeated line is not written
        Assert.Empty(Compare([Line(2, null, employee: 7, primary: false)], Held(1, 10, employee: 7)).Errors);   // a secondary one is free
        Assert.Empty(Compare([Line(2, 10, employee: 7)], Held(1, 10, employee: 7)).Errors);                      // its own row is not another one
    }

    [Fact]
    public void The_effect_on_the_child_is_new_changed_or_the_same()
    {
        var effects = Compare([Line(2, null, employee: 7), Line(3, 10, employee: 8, primary: false), Line(4, 11, employee: 9)], Held(1, 10, employee: 8), Held(2, 11, employee: 9)).Effects;
        Assert.Equal(StagedImportChildren.New, effects[(0, "holder")]);
        Assert.Equal(StagedImportChildren.Changed, effects[(1, "holder")]);
        Assert.Equal(StagedImportChildren.Same, effects[(2, "holder")]);
    }

    [Fact]
    public void An_unchanged_line_is_written_when_its_child_is_new_and_stays_unchanged_when_it_is_the_same()
    {
        var unchanged = StagedImportClassifier.Outcomes.NoChange;
        StagedImportClassifier.ClassifiedRow[] rows = [Line(2, 10, employee: 7, outcome: unchanged), Line(3, 11, employee: 9, outcome: unchanged)];
        var result = Compare(rows, Held(2, 11, employee: 9));

        var written = StagedImportChildren.Written(rows[0], 0, result, Profile());
        Assert.Equal((StagedImportClassifier.Outcomes.Update, true), (written.Outcome, written.Include));
        Assert.Same(rows[1], StagedImportChildren.Written(rows[1], 1, result, Profile()));
    }

    [Fact]
    public void Tally_is_one_group_with_existing_beside_a_commit_without_groups()
    {
        Assert.Equal("holder", StagedImportChildren.TallyOf(Profile()));
        Assert.Null(StagedImportChildren.Problem(Profile(), (JsonObject)Profile()["groups"]!["holder"]!));

        var noExisting = Profile();
        ((JsonObject)noExisting["groups"]!["holder"]!).Remove("existing");
        Assert.NotNull(StagedImportChildren.Problem(noExisting, (JsonObject)noExisting["groups"]!["holder"]!));

        var grouped = Profile();
        grouped["commit"]!["groupBy"] = "department";
        Assert.NotNull(StagedImportChildren.Problem(grouped, (JsonObject)grouped["groups"]!["holder"]!));
    }

    [Fact]
    public void The_review_page_counts_the_assignments()
    {
        var source = ShippedDefinitions.Payload("data-source", "staged-import-group-counts");
        Assert.Equal(["newRows", "changedRows", "sameRows"], source["parameters"]!["measures"]!.AsArray().Select(m => (string?)m!["name"]));
        var page = ShippedDefinitions.Payload("page", "organization-import-review").ToJsonString();
        foreach (var name in new[] { "newRows", "changedRows", "sameRows" }) Assert.Contains($"\"value\":\"{name}\"", page);
    }

    [Fact]
    public void Today_is_the_day_at_midnight()
    {
        Assert.Equal(DateTime.Today, StagedImportTemplates.Expand("{today}", _ => null));
        Assert.Empty(StagedImportTemplates.Names("{today}"));
        Assert.Equal("{today}", (string?)Profile()["groups"]!["holder"]!["onCreate"]!["start-date"]);
    }
}
