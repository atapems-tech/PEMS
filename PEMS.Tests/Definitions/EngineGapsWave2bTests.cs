using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, last part), the generic engine inputs G1 to G8 of guideline 15 (section "Wave 2b as built"). Pure parts; synthetic slugs only.
/// </summary>
public sealed class EngineGapsWave2bTests
{
    private static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

    // ---- G8, G5, G7: the record grid
    [Fact]
    public void A_grid_field_may_be_an_object_with_hidden_and_a_search_may_name_a_looked_up_property()
    {
        var grid = new RecordGridProvider(null!);
        var errors = grid.ValidateParameters(J("""{ "recordType": "desk.request", "fields": [ "title", "assignee", { "name": "helper", "hidden": true } ], "search": [ "title", "assignee.first-name" ], "searchParam": "q" }"""));
        Assert.DoesNotContain(errors, e => e.Pointer is "/fields" or "/search" or "/searchParam");
        Assert.Equal(["helper"], EntityJsonHidden("""[ "title", { "name": "helper", "hidden": true }, { "name": "shown" } ]"""));
        Assert.Contains("/search", grid.ValidateParameters(J("""{ "recordType": "desk.request", "fields": [ "title" ], "search": [ "other.first-name" ] }""")).Select(e => e.Pointer));
        Assert.Contains("/searchParam", grid.ValidateParameters(J("""{ "recordType": "desk.request", "fields": [ "title" ], "searchParam": "a b" }""")).Select(e => e.Pointer));
    }

    private static IReadOnlyList<string> EntityJsonHidden(string json)
        => ((JsonArray)JsonNode.Parse(json)!).OfType<JsonObject>().Where(o => o["hidden"] is JsonValue v && v.TryGetValue<bool>(out var b) && b).Select(o => (string)o["name"]!).ToList();

    [Fact]
    public void Rows_from_makes_one_row_per_named_column_and_can_skip_the_empty_ones()
    {
        var rows = new List<Dictionary<string, object?>> { new() { ["id"] = 1, ["a"] = "x", ["b"] = null, ["c"] = "z" } };
        var all = RecordRowsFrom.Apply(rows, J("""{ "columns": [ "a", "b", "c" ], "name": "column", "value": "value" }"""));
        Assert.Equal(["a", "b", "c"], all.Select(r => (string)r["column"]!));
        Assert.All(all, r => Assert.Equal(1, r["id"]));
        var skipped = RecordRowsFrom.Apply(rows, J("""{ "columns": [ "a", "b", "c" ], "skipEmpty": true }"""));
        Assert.Equal(["x", "z"], skipped.Select(r => (string)r["value"]!));
        var errors = new List<DefinitionFieldError>();
        RecordRowsFrom.Check(J("""{ "rowsFrom": { "columns": [ "a", "nope" ] } }"""), ["a"], errors);
        Assert.Single(errors);
        errors.Clear();
        RecordRowsFrom.Check(J("""{ "rowsFrom": { "columns": [ "a" ] } }"""), ["a"], errors);
        Assert.Empty(errors);
    }

    // ---- G6: an expression condition in a where
    [Fact]
    public void An_expression_condition_is_worked_out_in_sql_for_the_where_grammar()
    {
        var compiled = ExpressionCompiler.Compile("row['due-date'] != null && row['due-date'] < today() && row['is-active']", ["row"]);
        var (sql, isCondition) = compiled.ToSql(n => (n switch { "due-date" => "[due-date]", _ => "[is-active]" }, n == "is-active"), new DateTime(2026, 12, 19, 8, 0, 0));
        Assert.True(isCondition);
        Assert.Contains("([due-date] IS NOT NULL)", sql, StringComparison.Ordinal);
        Assert.Contains("([due-date] < CAST('2026-12-19' AS datetime2))", sql, StringComparison.Ordinal);
        Assert.EndsWith("([is-active] = 1))", sql, StringComparison.Ordinal);
        var ex = Assert.Throws<ExpressionException>(() => ExpressionCompiler.Compile("matches(row.a, 'x')", ["row"]).ToSql(_ => ("[a]", false), DateTime.Now));
        Assert.Equal("not-translatable", ex.Code);
        Assert.True(RecordFilter.IsWhere(J("""{ "$expr": "row['a'] > 3 || row['b'] == 'x'" }"""), requireEntry: true));
        Assert.False(RecordFilter.IsWhere(J("""{ "$expr": "matches(row.a, 'x')" }"""), requireEntry: true));
        Assert.Equal(["a", "b"], RecordWhere.FieldNames(J("""{ "$expr": "row['a'] > 3 || row['b'] == 'x'" }""")).Order());
    }

    // ---- G3: read access taken from the row a lookup points to
    [Fact]
    public void A_row_access_rule_may_take_its_rows_from_the_row_a_lookup_points_to()
    {
        var parent = ModelRecords.Parse("desk", "parent", """{ "fields": [ { "slug": "owner", "type": "text", "maxLength": 50, "title": { "en": "Owner", "fa": "مالک" } } ] }""")
            with { RowAccess = RecordRowAccess.Parse(JsonNode.Parse("""[ { "roles": [ "Staff" ], "where": { "owner": "$user" } } ]""")) };
        var child = ModelRecords.Parse("desk", "child", """{ "fields": [ { "slug": "parent", "type": "lookup", "target": "desk.parent", "title": { "en": "Parent", "fa": "والد" } } ] }""");
        var rules = RecordRowAccess.Parse(JsonNode.Parse("""[ { "roles": [ "Staff" ], "from": "parent" } ]"""));
        Assert.Equal("parent", Assert.Single(rules!).From);
        var bound = child with { RowAccess = rules, RowBound = new RowAccessBound(new HashSet<string>(), new Dictionary<string, AdoptedTable?>()) { Targets = new Dictionary<string, RecordType> { ["desk.parent"] = parent } } };
        var parameters = new List<object?>();
        var sql = RecordRowAccess.Condition(bound, ["Staff"], "ali", v => { parameters.Add(v); return "@p" + (parameters.Count - 1); });
        Assert.Contains("[parent] IN (SELECT", sql, StringComparison.Ordinal);
        Assert.Contains("[owner] = @p0", sql, StringComparison.Ordinal);
        Assert.Contains("1 = 0", RecordRowAccess.Condition(bound with { RowBound = null }, ["Staff"], "ali", _ => "@p"), StringComparison.Ordinal);   // the target is not bound: no row
        var errors = new List<DefinitionFieldError>();
        RecordRowAccess.Validate(JsonNode.Parse("""[ { "roles": [ "Staff" ], "from": "owner" } ]"""), parent, errors);
        Assert.Contains("/rowAccess/0/from", errors.Select(e => e.Pointer));
    }

    // ---- G2: a named row gate on a step of a fixed flow
    private const string GatedFlow = """
        { "slug": "request", "model": "request",
          "statuses": [ { "slug": "open", "title": { "en": "Open", "fa": "باز" }, "initial": true }, { "slug": "closed", "title": { "en": "Closed", "fa": "بسته" }, "final": true } ],
          "transitions": [ { "slug": "close", "title": { "en": "Close", "fa": "بستن" }, "from": [ "open" ], "to": "closed", "gate": "lead-only" } ] }
        """;

    [Fact]
    public void A_step_of_a_fixed_flow_may_name_a_gate_of_the_model()
    {
        Assert.Empty(SlugWorkflowShape.Validate(J(GatedFlow)));
        Assert.Equal("lead-only", ModelFlow.Parse("desk.request", GatedFlow)!.Transitions[0].Gate);
        Assert.Contains("/transitions/0/gate", SlugWorkflowShape.Validate(J(GatedFlow.Replace("lead-only", "Lead Only"))).Select(e => e.Pointer));
        var model = ModelRecords.Parse("desk", "request", """{ "fields": [ { "slug": "status", "type": "status", "title": { "en": "Status", "fa": "وضعیت" } } ] }""");
        Assert.Contains("/transitions/0/gate", SlugWorkflowShape.AgainstModel(J(GatedFlow), model).Select(e => e.Pointer));
    }

    // ---- G4: the matched row is named by a posted value
    [Fact]
    public void An_update_records_match_may_take_its_value_from_a_posted_value()
    {
        var json = """
            { "slug": "strategy", "model": "strategy",
              "statuses": [ { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true }, { "slug": "done", "title": { "en": "Done", "fa": "انجام" }, "final": true } ],
              "transitions": [ { "slug": "finish", "title": { "en": "Finish", "fa": "پایان" }, "from": [ "draft" ], "to": "done",
                "effects": [ { "kind": "update-records", "model": "plan.strategy", "match": { "id": "param:target" }, "set": { "note": "'x'" } } ] } ] }
            """;
        Assert.Empty(SlugWorkflowShape.Validate(J(json)));
        var type = ModelRecords.Parse("plan", "strategy", """{ "fields": [ { "slug": "note", "type": "text", "maxLength": 20, "title": { "en": "Note", "fa": "یادداشت" } } ] }""");
        var effect = ModelFlow.Parse("plan.strategy", json)!.Transitions[0].Effects.Single();
        var parameters = new List<object?>();
        var sql = ModelFlows.UpdateRecordsFilter(type, 7, new Dictionary<string, object?> { ["id"] = 7 }, type, effect, "planner", parameters, new Dictionary<string, string?> { ["target"] = "12" });
        Assert.Contains("= @p0", sql, StringComparison.Ordinal);
        Assert.Equal([12], parameters.Select(Convert.ToInt32));
        Assert.Contains("1 = 0", ModelFlows.UpdateRecordsFilter(type, 7, new Dictionary<string, object?> { ["id"] = 7 }, type, effect, "planner", new List<object?>(), new Dictionary<string, string?>()), StringComparison.Ordinal);
    }

    // ---- wave 2b: an update-records set value may be a posted value
    [Fact]
    public void An_update_records_set_value_may_be_a_posted_value()
    {
        var json = """
            { "slug": "strategy", "model": "strategy",
              "statuses": [ { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true }, { "slug": "done", "title": { "en": "Done", "fa": "انجام" }, "final": true } ],
              "transitions": [ { "slug": "finish", "title": { "en": "Finish", "fa": "پایان" }, "from": [ "draft" ], "to": "done",
                "effects": [ { "kind": "update-records", "model": "plan.strategy", "match": { "parent": "id" }, "set": { "note": "param:moveTo" } } ] } ] }
            """;
        Assert.Empty(SlugWorkflowShape.Validate(J(json)));
        Assert.NotEmpty(SlugWorkflowShape.Validate(J(json.Replace("param:moveTo", "param:"))));
        var type = ModelRecords.Parse("plan", "strategy", """{ "fields": [ { "slug": "note", "type": "text", "maxLength": 20, "title": { "en": "Note", "fa": "یادداشت" } } ] }""");
        var set = ((System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse("""{ "note": "param:moveTo" }""")!);
        var into = new Dictionary<string, object?>();
        Assert.Null(ModelFlows.Worked(set, new Dictionary<string, object?>(), type, into, "planner", [], null, new Dictionary<string, string?> { ["moveTo"] = "abc" }));
        Assert.Equal("abc", into["note"]);
        into.Clear();
        Assert.Null(ModelFlows.Worked(set, new Dictionary<string, object?>(), type, into, "planner", [], null, new Dictionary<string, string?> { ["moveTo"] = "" }));
        Assert.Null(into["note"]);
    }

    // ---- G1: vote participants from the record's values
    private const string EachFlow = """
        { "slug": "item", "model": "item",
          "statuses": [
            { "slug": "review", "title": { "en": "Review", "fa": "بازبینی" }, "initial": true,
              "vote": { "participants": { "each": "disciplines", "voters": { "entity": "Employee", "match": "DisciplineId", "active": "IsActive" },
                                          "title": { "entity": "Discipline", "label": "Name" }, "legacyRole": "Discipline:{value}" },
                        "strategy": "all", "approve": "lead", "reject": "lead", "empty": "approve", "choices": [ "approve", "comment", "reject" ] } },
            { "slug": "lead-review", "title": { "en": "Lead", "fa": "مسئول" } } ],
          "transitions": [
            { "slug": "lead", "title": { "en": "Lead", "fa": "مسئول" }, "from": [ "review" ], "to": "lead-review" } ] }
        """;

    [Fact]
    public void A_vote_may_open_one_voter_group_per_value_of_a_field_of_the_record()
    {
        Assert.Empty(SlugWorkflowShape.Validate(J(EachFlow)));
        var vote = ModelFlow.Parse("vdr.item", EachFlow)!.Status("review")!.Vote!;
        Assert.Equal(new FlowVoteEach("disciplines", "Employee", "DisciplineId", "IsActive", "Discipline", "Name", "Discipline:{value}"), vote.Each);
        Assert.True(vote.EmptyApproves);
        Assert.Equal(["approve", "comment", "reject"], vote.Choices);
        Assert.Contains("/statuses/0/vote/choices", SlugWorkflowShape.Validate(J(EachFlow.Replace("\"approve\", \"comment\", \"reject\"", "\"approve\", \"abstain\", \"reject\""))).Select(e => e.Pointer));
        Assert.Contains("/statuses/0/vote/empty", SlugWorkflowShape.Validate(J(EachFlow.Replace("\"empty\": \"approve\"", "\"empty\": \"skip\""))).Select(e => e.Pointer));
        Assert.Contains("/statuses/0/vote/participants/legacyRole", SlugWorkflowShape.Validate(J(EachFlow.Replace("Discipline:{value}", "Discipline"))).Select(e => e.Pointer));
        var model = ModelRecords.Parse("vdr", "item", """{ "fields": [ { "slug": "status", "type": "status", "title": { "en": "Status", "fa": "وضعیت" } } ] }""");
        Assert.Contains("/statuses/0/vote/participants/each", SlugWorkflowShape.AgainstModel(J(EachFlow), model).Select(e => e.Pointer));
    }

    [Fact]
    public void Only_a_member_of_the_voter_group_casts_its_line_and_a_carried_line_maps_to_its_group()
    {
        var slots = new List<VoteSlot> { new(1, "each:12", "Pending", null, null), new(2, "each:15", "Pending", null, null) };
        Assert.Equal(1, ModelFlowActors.Slot(slots, "ali", [], 5, false, "12")!.Id);
        Assert.Null(ModelFlowActors.Slot(slots, "ali", [], 5, false, "99"));
        Assert.Null(ModelFlowActors.Slot(slots, "ali", [], 5, false, null));
        Assert.Equal("12", EntityFlowCutover.EachValue("Discipline:{value}", "Discipline:12"));
        Assert.Null(EntityFlowCutover.EachValue("Discipline:{value}", "Reviewer"));
        var when = new DateTime(2026, 12, 1, 10, 0, 0);
        var carried = EntityFlowCutover.Votes([new OldLine("Discipline:12", null, "Pending", null, null), new OldLine("Lead", null, "Approved", "Approve", when)], "Discipline:{value}");
        Assert.Equal(new CarriedVote("each:12", "Pending", null), carried[0]);
        Assert.Equal(new CarriedVote("role:Lead", "Approve", when), carried[1]);
        // a comment is a response that does not reject: with the others approving, all have responded
        var vote = ModelFlow.Parse("vdr.item", EachFlow)!.Status("review")!.Vote!;
        Assert.Equal("lead", ModelFlowActors.Next(vote, [new VoteSlot(1, "each:12", "Comment", "ali", when), new VoteSlot(2, "each:15", "Approve", "reza", when)]));
        Assert.Null(ModelFlowActors.Next(vote, [new VoteSlot(1, "each:12", "Comment", "ali", when), new VoteSlot(2, "each:15", "Pending", null, null)]));
    }

    // ---- wave 2b, Vdr: rowsFrom "with" and file.export "dateSeparator"
    [Fact]
    public void Rows_from_may_carry_a_companion_value_per_column()
    {
        var rows = new List<Dictionary<string, object?>> { new() { ["id"] = 1, ["a"] = 10, ["b"] = 11, ["aName"] = "x.pdf", ["bName"] = "y.pdf" } };
        var made = RecordRowsFrom.Apply(rows, J("""{ "columns": [ "a", "b" ], "name": "column", "value": "value", "with": { "fileName": [ "aName", "bName" ] } }"""));
        Assert.Equal(["x.pdf", "y.pdf"], made.Select(r => (string)r["fileName"]!));
        Assert.Equal([10, 11], made.Select(r => (int)r["value"]!));
        var errors = new List<DefinitionFieldError>();
        RecordRowsFrom.Check(J("""{ "rowsFrom": { "columns": [ "a", "b" ], "with": { "fileName": [ "aName" ] } } }"""), ["a", "b"], errors);
        Assert.Contains("/rowsFrom/with", errors.Select(e => e.Pointer));
        errors.Clear();
        RecordRowsFrom.Check(J("""{ "rowsFrom": { "columns": [ "a", "b" ], "with": { "fileName": [ "aName", "bName" ] } } }"""), ["a", "b"], errors);
        Assert.Empty(errors);
    }

    [Fact]
    public void An_export_may_name_the_character_between_its_file_name_and_date()
    {
        var export = new FileExportAction(null!);
        var ok = export.ValidateParameters(J("""{ "dataSource": "x", "format": "xlsx", "dateSeparator": "_", "columns": [ { "field": "a", "header": { "en": "A", "fa": "آ" } } ] }"""));
        Assert.DoesNotContain(ok, e => e.Pointer == "/dateSeparator");
        foreach (var (stamp, valid) in new[] { ("yyyyMMdd_HHmm", true), ("d", false), ("yyyy/MM", false) })   // SCRUM-1385
            Assert.Equal(!valid, export.ValidateParameters(J($$"""{ "dataSource": "x", "format": "xlsx", "dateFormat": "{{stamp}}", "columns": [ { "field": "a", "header": { "en": "A", "fa": "آ" } } ] }""")).Any(e => e.Pointer == "/dateFormat"));
        Assert.Contains("/dateSeparator", export.ValidateParameters(J("""{ "dataSource": "x", "format": "xlsx", "dateSeparator": "+", "columns": [ { "field": "a", "header": { "en": "A", "fa": "آ" } } ] }""")).Select(e => e.Pointer));
    }
}
