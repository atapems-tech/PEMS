using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A1 of SCRUM-1250, "parent exists and is active"): a model lookup with <c>"requireActive": true</c> needs a row that exists and is active when its value is set or changed;
/// an empty value is required's, and a value left as it is keeps a parent deactivated later. Models keep their steps (opt-in only). Synthetic data only.
/// </summary>
public sealed class ModelLookupIntegrityTests
{
    private const string Line = """
        { "fields": [
            { "slug": "note", "type": "text", "maxLength": 200, "title": { "fa": "یادداشت", "en": "Note" } },
            { "slug": "group", "type": "lookup", "target": "desk.group", "requireActive": true, "title": { "fa": "گروه", "en": "Group" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ModelDefinitionKind().Validate(payload, new DefinitionLimits());

    private static RecordField Group() => ModelRecords.Parse("desk", "line", Line).Field("group")!;

    private static Dictionary<string, object?> Row(bool active) => new(StringComparer.Ordinal) { ["id"] = 7, ["is-active"] = active };

    [Fact]
    public void RequireActive_is_a_bool_on_a_lookup_to_a_model()
    {
        Assert.Empty(Check(Line));
        Assert.True(Group().RequireActive);
        Assert.Contains(Check(Line.Replace("\"requireActive\": true", "\"requireActive\": \"yes\"", StringComparison.Ordinal)), e => e.Pointer == "/fields/1/requireActive" && e.Code == "wrong-type");
        Assert.Contains(Check(Line.Replace("\"maxLength\": 200,", "\"maxLength\": 200, \"requireActive\": true,", StringComparison.Ordinal)), e => e.Pointer == "/fields/0/requireActive" && e.Code == "wrong-type");
    }

    [Fact]
    public void A_new_value_pointing_to_a_missing_row_breaks_it()
    {
        var why = RecordWrites.LookupProblem(Group(), 7, null, null)!;
        Assert.Equal("The row chosen for 'Group' does not exist.", why.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
        Assert.Contains("گروه", why.Resolve(System.Globalization.CultureInfo.GetCultureInfo("fa")));   // the title of the field in the reader's language
    }

    [Fact]
    public void A_refused_line_of_an_import_names_the_field_by_its_title()
    {
        var refused = PEMS.Application.Definitions.ActionOutcome.Refused("group", "Not known.");
        var type = ModelRecords.Parse("desk", "line", Line);
        Assert.Equal("گروه: Not known.", StagedImportRuns.Reason(refused, type).Resolve(System.Globalization.CultureInfo.GetCultureInfo("fa")));
        Assert.StartsWith("group: ", StagedImportRuns.Reason(refused).Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));   // of another action, by its name
    }

    [Fact]
    public void An_inactive_parent_is_refused_for_a_new_value()
    {
        Assert.NotNull(RecordWrites.LookupProblem(Group(), 7, 3, Row(active: false)));
        Assert.Null(RecordWrites.LookupProblem(Group(), 7, 3, Row(active: true)));
    }

    [Fact]
    public void An_unchanged_value_to_a_parent_deactivated_later_is_kept()
    {
        Assert.Null(RecordWrites.LookupProblem(Group(), 7, 7, Row(active: false)));
        Assert.Null(RecordWrites.LookupProblem(Group(), "7", 7, null));
    }

    [Fact]
    public void Empty_is_left_to_required()
    {
        Assert.Null(RecordWrites.LookupProblem(Group(), null, 7, null));
        Assert.Null(RecordWrites.LookupProblem(Group(), "", null, null));
    }

    [Fact]
    public void The_check_runs_after_the_gate_on_create_and_after_required_on_update()
    {
        var type = ModelRecords.Parse("desk", "line", Line);
        Assert.Equal(["defaults", "initial-status", "compute", "required", "gate", "lookups-exist", "rules", "unique", "insert", "rollups"], RecordWrites.CreateSteps(type, hasFlow: false));
        Assert.Equal(["status-guard", "required-changed-only", "lookups-exist", "compute", "rules", "unique", "update", "rollups"], RecordWrites.UpdateSteps(type));
        // without requireActive the steps stay as they were
        Assert.DoesNotContain("lookups-exist", RecordWrites.CreateSteps(ModelRecords.Parse("desk", "line", Line.Replace(", \"requireActive\": true", "", StringComparison.Ordinal)), hasFlow: false));
    }
}
