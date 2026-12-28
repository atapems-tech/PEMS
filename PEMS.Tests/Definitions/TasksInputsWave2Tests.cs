using Microsoft.Extensions.DependencyInjection;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, Tasks): the optional inputs the module Tasks needed: a save rule's <c>missing</c>, a create gate's <c>blank</c> branch, the step sources
/// <c>context:employeeId</c> and <c>context:userId</c>, a membership with a user word in its where, and the rows flow's <c>notify</c> / <c>resolve</c>. Without them everything runs as before.
/// </summary>
public sealed class TasksInputsWave2Tests
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>> None = new Dictionary<string, IReadOnlyDictionary<string, object?>>();
    private static readonly IReadOnlyDictionary<RecordRule, IReadOnlyDictionary<string, object?>> NoCounts = new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>();

    private static IReadOnlyList<DefinitionFieldError> Steps(JsonObject parameters)
        => new StepsAction(new ServiceCollection().BuildServiceProvider(), null!).ValidateParameters(parameters);

    [Fact]
    public void A_rule_with_missing_holds_for_a_lookup_value_whose_row_is_not_there()
    {
        var rules = RecordRules.Parse(JsonNode.Parse("""[ { "when": "true", "missing": true, "lookups": { "typeRow": "type" }, "message": { "fa": "نوع", "en": "Type" } } ]"""))!;
        var looked = new Dictionary<RecordRule, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>> { [rules[0]] = new Dictionary<string, IReadOnlyDictionary<string, object?>>() };
        // a value without a row refuses; no value and a found row do not
        Assert.Same(rules[0], RecordRules.Broken(rules, new Dictionary<string, object?> { ["type"] = 99 }, None, NoCounts, DateTime.Today, looked));
        Assert.Null(RecordRules.Broken(rules, new Dictionary<string, object?> { ["type"] = null }, None, NoCounts, DateTime.Today, looked));
        var found = new Dictionary<RecordRule, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>>
            { [rules[0]] = new Dictionary<string, IReadOnlyDictionary<string, object?>> { ["typeRow"] = new Dictionary<string, object?> { ["name"] = "Task" } } };
        Assert.Null(RecordRules.Broken(rules, new Dictionary<string, object?> { ["type"] = 4 }, None, NoCounts, DateTime.Today, found));
        // a rule without missing keeps today's meaning: a missing row does not apply it
        var plain = RecordRules.Parse(JsonNode.Parse("""[ { "when": "true", "lookups": { "typeRow": "type" }, "message": { "fa": "نوع", "en": "Type" } } ]"""))!;
        Assert.Null(RecordRules.Broken(plain, new Dictionary<string, object?> { ["type"] = 99 }, None, NoCounts, DateTime.Today, new Dictionary<RecordRule, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>> { [plain[0]] = new Dictionary<string, IReadOnlyDictionary<string, object?>>() }));
    }

    [Fact]
    public void A_step_value_may_be_the_employee_or_the_user_id_of_the_actor()
    {
        var steps = JsonNode.Parse("""
            { "steps": [ { "handler": "record.save", "parameters": { "recordType": "x.y", "map": { "a": "a" } }, "values": { "employeeId": "context:employeeId", "userId": "context:userId" } } ] }
            """)!.AsObject();
        Assert.DoesNotContain(Steps(steps), e => e.Pointer.Contains("/values/"));
        var wrong = JsonNode.Parse("""{ "steps": [ { "handler": "record.save", "parameters": { "recordType": "x.y" }, "values": { "a": "context:roles" } } ] }""")!.AsObject();
        Assert.Contains(Steps(wrong), e => e.Pointer.EndsWith("/values/a", StringComparison.Ordinal));
    }

    [Fact]
    public void A_membership_may_name_a_user_word_in_its_where_instead_of_a_user_field()
    {
        var type = ModelRecords.Parse("wq", "item", """{ "fields": [ { "slug": "work-space", "type": "number", "title": { "fa": "فضا", "en": "Space" } } ] }""");
        var errors = new List<DefinitionFieldError>();
        RecordRowAccess.ValidateWhere(JsonNode.Parse("""{ "exists": { "entity": "WorkSpace", "match": { "WorkSpaceId": "work-space" }, "where": { "OwnerDepartmentId": "$userDepartment" } } }"""), type, "/w", errors);
        Assert.Empty(errors);
        // neither a user field nor a user word: refused as before
        RecordRowAccess.ValidateWhere(JsonNode.Parse("""{ "exists": { "entity": "WorkSpace", "match": { "WorkSpaceId": "work-space" }, "where": { "IsActive": true } } }"""), type, "/w", errors);
        Assert.Contains(errors, e => e.Pointer.EndsWith("/user", StringComparison.Ordinal));
        var sql = RecordRowAccess.ExistsCondition(type, JsonNode.Parse("""{ "entity": "WorkSpace", "match": { "WorkSpaceId": "work-space" }, "where": { "OwnerDepartmentId": "$userDepartment" } }""")!.AsObject(), "ann", v => "@p", null);
        Assert.Equal("1 = 0", sql);   // not bound to the entity here: fails closed, never an error
    }

    [Fact]
    public void A_create_gate_may_let_a_post_without_the_scope_through_with_a_blank_branch()
    {
        var type = ModelRecords.Parse("wq", "item", """
            { "fields": [ { "slug": "work-space", "type": "number", "title": { "fa": "فضا", "en": "Space" } } ],
              "access": { "gates": { "create": { "permission": "Task.Create", "values": { "$or": [
                  { "exists": { "model": "wq.member", "match": { "work-space": "work-space" }, "employee": "employee" } }, { "blank": "work-space" } ] } } } } }
            """);
        var parameters = new List<object?>();
        string P(object? v) { parameters.Add(v); return "@p" + (parameters.Count - 1); }
        // no bound permission here: the gate stays closed whatever the branches say (the blank branch never opens a gate by itself)
        Assert.Equal("1 = 0", RecordGates.ValuesSql(type, "create", new Dictionary<string, object?>(), "ann", P));
    }

    [Fact]
    public void A_rule_count_may_read_an_entity_and_a_looked_up_value_and_the_assignee_rule_refuses_an_ineligible_assignee()
    {
        var type = ModelRecords.Parse("wq", "item", """{ "fields": [ { "slug": "assigned-to", "type": "number", "title": { "fa": "م", "en": "A" } } ] }""");
        const string json = """
            [ { "when": "values['assigned-to'] != null and (counts.active == 0 or (counts.member == 0 and counts.department == 0))", "field": "assigned-to", "message": { "fa": "م", "en": "M" },
                "counts": { "active": { "entity": "Employee", "match": { "EmployeeId": "assigned-to" }, "where": { "IsActive": true } },
                            "department": { "entity": "Employee", "match": { "EmployeeId": "assigned-to" }, "where": { "DepartmentId": "lookups.space.owner-department" } },
                            "member": { "recordType": "wq.member", "match": { "employee": "assigned-to" } } } } ]
            """;
        var errors = new List<DefinitionFieldError>();
        RecordRules.Validate(JsonNode.Parse(json), type, errors);
        Assert.Empty(errors);
        var rules = RecordRules.Parse(JsonNode.Parse(json))!;
        Assert.Equal("Employee", rules[0].Counts.Single(c => c.Name == "active").Entity);
        Assert.Null(rules[0].Counts.Single(c => c.Name == "member").Entity);
        IReadOnlyDictionary<RecordRule, IReadOnlyDictionary<string, object?>> Counts(double active, double member, double department)
            => new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>> { [rules[0]] = new Dictionary<string, object?> { ["active"] = active, ["member"] = member, ["department"] = department } };
        var values = new Dictionary<string, object?> { ["assigned-to"] = 7 };
        Assert.Same(rules[0], RecordRules.Broken(rules, values, None, Counts(1, 0, 0), DateTime.Today));    // active but neither a member nor in the department
        Assert.Same(rules[0], RecordRules.Broken(rules, values, None, Counts(0, 1, 1), DateTime.Today));    // not active
        Assert.Null(RecordRules.Broken(rules, values, None, Counts(1, 1, 0), DateTime.Today));              // a member
        Assert.Null(RecordRules.Broken(rules, values, None, Counts(1, 0, 1), DateTime.Today));              // in the owner department
        // a count names an entity or a record type, never both
        var both = new List<DefinitionFieldError>();
        RecordRules.Validate(JsonNode.Parse("""[ { "when": "counts.a == 0", "message": { "fa": "م", "en": "M" }, "counts": { "a": { "entity": "Employee", "recordType": "wq.member" } } } ]"""), type, both);
        Assert.NotEmpty(both);
    }

    [Fact]
    public void The_matrix_of_a_space_has_a_cell_for_every_ordered_pair_of_two_statuses_and_says_which_step_is_allowed()
    {
        var statuses = new[] { (1, "To do"), (2, "Doing"), (3, "Done") }.Select(s => ShippedRows.Row(("id", s.Item1), ("name", s.Item2))).ToList();
        var cells = new ShippedRows(new DateTime(2026, 5, 1), new()
        {
            ["tasks.status"] = statuses,
            ["tasks.transition"] = [ShippedRows.Row(("id", 11), ("from-status", 1), ("to-status", 2)), ShippedRows.Row(("id", 12), ("from-status", 2), ("to-status", 3))],
        }).Read("task-admin-transitions", ("id", "7"));

        Assert.Equal(["1>2", "1>3", "2>1", "2>3", "3>1", "3>2"], cells.Select(c => $"{c["from"]}>{c["to"]}"));
        Assert.Equal(["true", "false", "false", "true", "false", "false"], cells.Select(c => (string?)c["allowed"]));
        Assert.Equal(("To do", "Doing", "7"), ((string?)cells[0]["fromLabel"], (string?)cells[0]["toLabel"], (string?)cells[0]["id"]));
    }
}
