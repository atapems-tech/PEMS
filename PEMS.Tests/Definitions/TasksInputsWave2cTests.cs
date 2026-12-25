using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2c, Tasks): the generic engine inputs E1 to E5 of guideline 15 (section "Wave 2c, Tasks"). Pure parts; synthetic slugs only.
/// </summary>
public sealed class TasksInputsWave2cTests
{
    private static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void ByParam_picks_the_condition_the_parameter_names_and_drops_the_field_when_the_parameter_is_blank()
    {
        var where = J("""{ "state": { "byParam": "bucket", "map": { "todo": "open", "done": { "in": [ "closed", "void" ] } }, "other": { "null": false } }, "who": { "byParam": "who", "map": { "me": "$userEmployee" } } }""");
        Assert.True(RecordWhere.ByParamShape(where["state"]!.AsObject()));
        string? Param(string n) => n == "bucket" ? "done" : null;
        var expanded = RecordWhere.ExpandByParam(where, Param)!;
        Assert.Equal("""{"in":["closed","void"]}""", expanded["state"]!.ToJsonString());
        Assert.False(expanded.ContainsKey("who"));
        Assert.Equal("open", RecordWhere.ExpandByParam(where, n => n == "bucket" ? "todo" : null)!["state"]!.ToString());
        Assert.Equal("""{"null":false}""", RecordWhere.ExpandByParam(where, n => n == "bucket" ? "x" : null)!["state"]!.ToJsonString());
        Assert.Equal("""{"eq":"x"}""", RecordWhere.ExpandByParam(J("""{ "state": { "byParam": "bucket" } }"""), _ => "x")!["state"]!.ToJsonString());
        var plain = J("""{ "a": 1 }""");
        Assert.Same(plain, RecordWhere.ExpandByParam(plain, _ => null));
    }

    [Fact]
    public void ByParam_needs_a_name_known_keys_and_stays_out_of_or_groups()
    {
        Assert.False(RecordWhere.ByParamShape(J("""{ "byParam": "a b" }""")));
        Assert.False(RecordWhere.ByParamShape(J("""{ "byParam": "x", "wrong": 1 }""")));
        Assert.False(RecordWhere.ByParamShape(J("""{ "byParam": "x", "map": {} }""")));
        Assert.True(RecordWhere.ByParamShape(J("""{ "byParam": "x", "map": { "a": 1 }, "missing": "z" }""")));
    }

    [Fact]
    public void InactiveParam_and_versionAs_are_named_columns_of_the_grid()
    {
        var grid = new RecordGridProvider(null!);
        var ok = grid.ValidateParameters(J("""{ "recordType": "desk.request", "fields": [ "title" ], "inactiveParam": "includeArchived", "versionAs": "rowVersion" }"""));
        Assert.DoesNotContain(ok, e => e.Pointer is "/inactiveParam" or "/versionAs");
        var bad = grid.ValidateParameters(J("""{ "recordType": "desk.request", "fields": [ "title" ], "inactiveParam": "a b", "versionAs": "x y" }""")).Select(e => e.Pointer).ToList();
        Assert.Contains("/inactiveParam", bad);
        Assert.Contains("/versionAs", bad);
    }

    [Fact]
    public void A_count_may_match_an_own_field_and_list_the_values_of_the_children()
    {
        var errors = new List<DefinitionFieldError>();
        RecordReadColumns.Check(J("""{ "counts": [ { "name": "targets", "recordType": "desk.step", "parent": "fromState", "on": "state", "measure": "list", "field": "toState", "everyRow": true } ] }"""), ["title", "state"], errors);
        Assert.Empty(errors);
        errors.Clear();
        RecordReadColumns.Check(J("""{ "counts": [ { "name": "targets", "recordType": "desk.step", "parent": "fromState", "on": "missing", "measure": "list", "field": "toState" } ] }"""), ["title", "state"], errors);
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void Flow_options_give_the_status_id_of_a_rows_step_and_the_step_name_of_a_fixed_one()
    {
        var rows = ModelFlowOptions_Option("s3-s7", "Done");
        Assert.Equal("7", rows!.Value);
        Assert.Equal("Done", rows.Label.Resolve(new System.Globalization.CultureInfo("en")));
        Assert.Equal("to-closed", ModelFlowOptions_Option("to-closed", "Closed")!.Value);
        Assert.Null(ModelTransitionOptionsProvider.Option(new Dictionary<string, object?>()));
    }

    private static FieldOption? ModelFlowOptions_Option(string step, string target)
        => ModelTransitionOptionsProvider.Option(new Dictionary<string, object?> { ["actionType"] = step, ["target"] = target });
}
