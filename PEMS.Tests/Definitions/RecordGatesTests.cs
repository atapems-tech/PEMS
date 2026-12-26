using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, batch B; P19, P22): the named row gates of a model. A gate is a permission, a fixed where, one of several named conditions and one of several other gates (also
/// a gate of the row a lookup points to); the action, the rank, the flow and the grid column ask the same SQL. The cases are the write rights of a work item: member, lead, involved,
/// owner, none; a model without gates is unchanged.
/// </summary>
public sealed class RecordGatesTests
{
    private const string Item = """
        { "fields": [
            { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "assigned-to", "type": "number", "title": { "fa": "مسئول", "en": "Assignee" } },
            { "slug": "reporter", "type": "number", "title": { "fa": "گزارشگر", "en": "Reporter" } },
            { "slug": "assigned-by-user", "type": "number", "title": { "fa": "کاربر", "en": "User" } },
            { "slug": "work-space", "type": "lookup", "target": "wq.space", "title": { "fa": "فضا", "en": "Space" } } ],
          "gates": {
            "edit":    { "permission": "Task.Edit", "where": { "is-active": true }, "any": ["involved", "lead"], "message": { "fa": "مجاز نیستید", "en": "Not authorized" } },
            "assign":  { "permission": "Task.Edit", "any": ["owner", "lead"] },
            "comment": { "permission": "Task.Edit" },
            "either":  { "anyOf": ["assign", { "on": "work-space", "gate": "manage" }] },
            "create":  { "permission": "Task.Create", "values": { "exists": { "model": "wq.member", "match": { "work-space": "work-space" }, "employee": "employee" } } } },
          "conditions": {
            "involved": { "$or": [ { "assigned-to": "$userEmployee" }, { "reporter": "$userEmployee" }, { "assigned-by-user": "$userId" } ] },
            "owner":    { "$or": [ { "reporter": "$userEmployee" }, { "assigned-by-user": "$userId" } ] },
            "lead":     { "exists": { "model": "wq.member", "match": { "work-space": "work-space" }, "employee": "employee", "where": { "role": "Lead" }, "activeEmployee": true } },
            "sameUnit": { "work-space.owner-department": "$userDepartment" } } }
        """;

    private const string Space = """
        { "fields": [
            { "slug": "key", "type": "text", "title": { "fa": "کلید", "en": "Key" } },
            { "slug": "owner-department", "type": "number", "title": { "fa": "واحد", "en": "Department" } } ],
          "gates": { "manage": { "permission": "Space.Manage", "where": { "is-active": true } } } }
        """;

    private static RecordType Bound(params string[] permissions)
    {
        var held = new HashSet<string>(permissions, StringComparer.Ordinal);
        var space = ModelRecords.Parse("wq", "space", Space) with { RowBound = new RowAccessBound(held, new Dictionary<string, AdoptedTable?>()) };
        return ModelRecords.Parse("wq", "item", Item) with
        {
            RowBound = new RowAccessBound(held, new Dictionary<string, AdoptedTable?>()) { Targets = new Dictionary<string, RecordType> { ["wq.space"] = space } },
        };
    }

    private static (string Sql, List<object?> Parameters) Sql(RecordType type, string gate, string? user = "sara")
    {
        var parameters = new List<object?>();
        return (RecordGates.Sql(type, gate, user, v => { parameters.Add(v); return "@p" + (parameters.Count - 1); }), parameters);
    }

    [Fact]
    public void A_gate_is_its_where_and_one_of_its_conditions()
    {
        var (sql, parameters) = Sql(Bound("Task.Edit"), "edit");
        Assert.StartsWith("(([is-active] = @p0)) AND (", sql);
        // involved: three branches, joined by OR; lead: a membership with the role and an active employee
        Assert.Contains("[assigned-to] IN (SELECT u.[EmployeeId] FROM [AspNetUsers] u WHERE u.[UserName] = @p", sql);
        Assert.Contains("[reporter] IN (SELECT u.[EmployeeId]", sql);
        Assert.Contains("[assigned-by-user] IN (SELECT u.[Id]", sql);
        Assert.Contains(" OR ", sql);
        Assert.Contains("EXISTS (SELECT 1 FROM [wq].[member] a_m WHERE ", sql);
        Assert.Contains("a_ae.[IsActive] = 1", sql);
        Assert.Contains("Lead", parameters);
        Assert.Equal(true, parameters[0]);
    }

    [Fact]
    public void A_permission_the_user_does_not_hold_an_unknown_gate_and_no_user_let_no_row_through()
    {
        Assert.Equal("1 = 0", Sql(Bound(), "edit").Sql);
        Assert.Equal("1 = 0", Sql(Bound("Task.Edit"), "nothing").Sql);
        Assert.Equal("1 = 0", Sql(ModelRecords.Parse("wq", "item", Item), "edit").Sql);   // not bound to a user: fail closed
        Assert.DoesNotContain("@p", Sql(Bound("Task.Edit"), "assign", user: null).Sql.Replace("1 = 0", ""));
        // a gate of the permission alone lets every row through for its holder
        Assert.Equal("1 = 1", Sql(Bound("Task.Edit"), "comment").Sql);
        // a create gate is never a row gate
        Assert.Equal("1 = 0", Sql(Bound("Task.Create"), "create").Sql);
    }

    [Fact]
    public void A_gate_may_be_one_of_other_gates_also_of_the_row_a_lookup_points_to()
    {
        var (sql, _) = Sql(Bound("Task.Edit", "Space.Manage"), "either");
        Assert.Contains(" OR [work-space] IN (SELECT [id] FROM [wq].[space] WHERE (([is-active] = @p", sql);
        // without the target's permission that side lets nothing through, the other still does
        var (narrow, _) = Sql(Bound("Task.Edit"), "either");
        Assert.EndsWith(" OR [work-space] IN (SELECT [id] FROM [wq].[space] WHERE 1 = 0))", narrow);
    }

    [Fact]
    public void A_path_reads_the_field_of_the_looked_up_row()
    {
        var parameters = new List<object?>();
        var type = Bound();
        var sql = RecordRowAccess.WhereCondition(type, type.Gates!.Conditions["sameUnit"], "sara", v => { parameters.Add(v); return "@p" + (parameters.Count - 1); });
        Assert.Contains("[work-space] IN (SELECT [id] FROM [wq].[space] WHERE (([owner-department] IN (SELECT", sql);
        // an unbound target lets no row through
        Assert.Equal("((1 = 0))", RecordRowAccess.WhereCondition(ModelRecords.Parse("wq", "item", Item), type.Gates.Conditions["sameUnit"], "sara", v => "@p"));
    }

    [Fact]
    public void A_create_gate_matches_its_membership_on_the_posted_values()
    {
        var parameters = new List<object?>();
        string Param(object? v) { parameters.Add(v); return "@p" + (parameters.Count - 1); }
        var sql = RecordGates.ValuesSql(Bound("Task.Create"), "create", new Dictionary<string, object?> { ["work-space"] = 7 }, "sara", Param);
        Assert.StartsWith("EXISTS (SELECT 1 FROM [wq].[member] a_m WHERE ", sql);
        Assert.Contains("a_m.[work-space] = @p", sql);
        Assert.DoesNotContain("[wq].[item]", sql);   // no row yet: the posted value, not a column of the record
        Assert.Contains(7, parameters);
        Assert.Equal("1 = 0", RecordGates.ValuesSql(Bound("Task.Create"), "create", new Dictionary<string, object?>(), "sara", Param));   // no posted scope
        Assert.Equal("1 = 0", RecordGates.ValuesSql(Bound(), "create", new Dictionary<string, object?> { ["work-space"] = 7 }, "sara", Param));   // no permission
        Assert.Equal("1 = 0", RecordGates.ValuesSql(Bound("Task.Edit"), "edit", new Dictionary<string, object?> { ["work-space"] = 7 }, "sara", Param));   // a row gate is no create gate
    }

    [Fact]
    public void A_create_gate_may_ask_a_gate_of_the_row_the_posted_lookup_points_to()
    {
        var parameters = new List<object?>();
        string Param(object? v) { parameters.Add(v); return "@p" + (parameters.Count - 1); }
        var type = Bound("Task.Edit", "Space.Manage");
        var sql = RecordGates.ValuesSql(type, "either", new Dictionary<string, object?> { ["work-space"] = 7 }, "sara", Param);
        Assert.Contains("@p0 IN (SELECT [id] FROM [wq].[space] WHERE ", sql);   // the posted space passes the gate "manage" of the space
        Assert.Contains(7, parameters);
        Assert.Equal("(1 = 0 OR 1 = 0)", RecordGates.ValuesSql(type, "either", new Dictionary<string, object?>(), "sara", Param));   // nothing posted: nothing passes
    }

    [Fact]
    public void The_refusal_is_the_gates_message_else_the_engines()
    {
        var type = Bound();
        Assert.Equal("Not authorized", RecordGates.MessageOf(type, "edit").Texts["en"]);
        Assert.Equal(RefusalTexts.NotPermitted, RecordGates.MessageOf(type, "assign"));
    }

    [Fact]
    public void The_bind_reads_the_permissions_and_the_lookups_of_the_gates()
    {
        var type = ModelRecords.Parse("wq", "item", Item);
        Assert.Equal(new[] { "Task.Create", "Task.Edit" }, RecordGates.Permissions(type).OfType<string>().Distinct().OrderBy(p => p, StringComparer.Ordinal));
        Assert.Equal(new[] { "work-space" }, RecordGates.Lookups(type));
        Assert.Null(ModelRecords.Parse("wq", "space", """{ "fields": [ { "slug": "key", "type": "text", "title": { "fa": "ک", "en": "K" } } ] }""").Gates);
    }

    [Fact]
    public void The_definition_check_accepts_the_gates_and_names_each_wrong_part()
    {
        var root = JsonNode.Parse(Item)!.AsObject();
        var type = ModelRecords.Parse("wq", "item", Item);
        var ok = new List<DefinitionFieldError>();
        RecordGates.Validate(root["gates"], root["conditions"], type, ok);
        Assert.Empty(ok);

        static List<string> Check(RecordType type, string gates, string? conditions = null)
        {
            var errors = new List<DefinitionFieldError>();
            RecordGates.Validate(JsonNode.Parse(gates), conditions is null ? null : JsonNode.Parse(conditions), type, errors);
            return errors.Select(e => e.Pointer).ToList();
        }
        Assert.Equal(["/gates/edit/any"], Check(type, """{ "edit": { "any": ["missing"] } }"""));
        Assert.Equal(["/gates/edit/permission"], Check(type, """{ "edit": { "permission": "not a permission" } }"""));
        Assert.Equal(["/gates/edit/colour"], Check(type, """{ "edit": { "permission": "Task.Edit", "colour": 1 } }"""));
        Assert.Equal(["/gates/edit/where/nothing"], Check(type, """{ "edit": { "where": { "nothing": 1 } } }"""));
        Assert.Equal(["/gates/edit/anyOf/0"], Check(type, """{ "edit": { "anyOf": ["edit"] } }"""));
        Assert.Empty(Check(type, """{ "add": { "permission": "Task.Edit", "anyOf": [ { "on": "work-space", "gate": "manage" } ] } }"""));   // wave 2d: a create gate asks a gate of the posted lookup's row
        Assert.Equal(["/gates/edit/anyOf/0"], Check(type, """{ "edit": { "anyOf": [ { "on": "title", "gate": "x" } ] } }"""));
        Assert.Equal(["/gates/make/values"], Check(type, """{ "make": { "values": { "title": "x" } } }"""));
        Assert.Equal(["/conditions/c/$or"], Check(type, """{ "edit": { "any": ["c"] } }""", """{ "c": { "$or": [ { "title": "a" } ] } }"""));
        Assert.Equal(["/conditions/c/work-space.owner"], Check(type, """{ "edit": { "any": ["c"] } }""", """{ "c": { "work-space.owner": { "like": "x" } } }"""));
        Assert.Equal(["/conditions"], Check(type, """null""", """{ "c": { "title": "a" } }"""));
    }

    [Fact]
    public void An_action_and_a_rank_name_a_gate_and_a_grid_column_asks_one()
    {
        var errors = new List<DefinitionFieldError>();
        RecordGates.CheckParameter(JsonNode.Parse("""{ "gate": "assign" }""")!.AsObject(), errors);
        Assert.Empty(errors);
        RecordGates.CheckParameter(JsonNode.Parse("""{ "gate": { "x": 1 } }""")!.AsObject(), errors);
        Assert.Equal("/gate", Assert.Single(errors).Pointer);
        Assert.Equal("rank", RecordRanks.Parse(JsonNode.Parse("""{ "scope": ["work-space"], "gate": "rank" }"""))!.GateName);
        Assert.Null(RecordRanks.Parse(JsonNode.Parse("""{ "scope": ["work-space"], "gate": { "exists": {} } }"""))!.GateName);
        var column = new List<DefinitionFieldError>();
        RecordReadColumns.Check(JsonNode.Parse("""{ "recordType": "wq.item", "fields": ["title"], "computed": [ { "name": "canEdit", "gate": "edit" } ] }""")!.AsObject(), ["title"], column);
        Assert.Empty(column);
    }
}
