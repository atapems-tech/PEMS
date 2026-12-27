using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): light spec tests of the three engine parts the team members needed (a gate that asks a role, a path of three parts, a read step that asks a gate) and of the
/// shipped models organization.team-member, organization.team, organization.maintenance-group and organization.employee that replace TeamService, its interface and four Team operations.
/// No database.
/// </summary>
public sealed class OrganizationTeamMemberShippedTests
{
    private const string Line = """
        { "fields": [ { "slug": "order", "type": "lookup", "target": "shop.order", "title": { "fa": "سفارش", "en": "Order" } } ],
          "gates": { "bosses": { "roles": ["Boss", "Owner"] },
                     "own":    { "where": { "order.shop.branch": "$userDisciplines" } },
                     "scope":  { "anyOf": ["bosses", "own"], "message": { "fa": "مجاز نیستید", "en": "Not allowed" } } } }
        """;

    private const string Order = """{ "fields": [ { "slug": "shop", "type": "lookup", "target": "shop.shop", "title": { "fa": "فروشگاه", "en": "Shop" } } ] }""";

    private const string Shop = """{ "fields": [ { "slug": "branch", "type": "number", "title": { "fa": "شعبه", "en": "Branch" } } ] }""";

    private static RowAccessBound Bound(IReadOnlyCollection<string> roles, params (string Key, RecordType Type)[] targets)
        => new(new HashSet<string>(StringComparer.Ordinal), new Dictionary<string, AdoptedTable?>()) { Roles = roles, Targets = targets.ToDictionary(t => t.Key, t => t.Type, StringComparer.Ordinal) };

    private static RecordType LineType(bool secondStep, params string[] roles)
    {
        var shop = ModelRecords.Parse("shop", "shop", Shop);
        var order = ModelRecords.Parse("shop", "order", Order);
        if (secondStep) order = order with { RowBound = Bound([], ("shop.shop", shop)) };
        return ModelRecords.Parse("shop", "line", Line) with { RowBound = Bound(roles, ("shop.order", order)) };
    }

    private static string Sql(RecordType type, string gate, string? user = "sara") => RecordGates.Sql(type, gate, user, _ => "@p");

    private static JsonArray Steps(string action) => ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]!.AsArray();

    private static string[] Handlers(string action) => Steps(action).Select(s => s!["handler"]!.GetValue<string>()).ToArray();

    private static RecordType Shipped(string model) => ModelRecords.Parse("organization", model, ShippedDefinitions.Payload("model", "organization." + model).ToJsonString());

    [Fact]
    public void A_gate_that_asks_a_role_lets_the_rows_through_only_for_a_user_in_one_of_them()
    {
        Assert.Equal("1 = 1", Sql(LineType(true, "Clerk", "Owner"), "bosses"));
        Assert.Equal("1 = 0", Sql(LineType(true, "Clerk"), "bosses"));
        Assert.Equal("1 = 0", Sql(LineType(true), "bosses"));
        Assert.Equal("1 = 0", Sql(ModelRecords.Parse("shop", "line", Line), "bosses"));   // not bound to a reader: nobody

        var errors = new List<DefinitionFieldError>();
        var type = ModelRecords.Parse("shop", "line", Line);
        RecordGates.Validate(JsonNode.Parse(Line)!["gates"], null, type, errors);
        Assert.Empty(errors);
        RecordGates.Validate(JsonNode.Parse("""{ "bosses": { "roles": [] }, "other": { "roles": "Boss" } }"""), null, type, errors);
        Assert.Equal(2, errors.Count(e => e.Pointer.EndsWith("/roles")));
    }

    [Fact]
    public void A_path_of_three_parts_asks_the_model_of_the_second_step_and_lets_no_row_through_without_it()
    {
        var sql = Sql(LineType(true), "own");

        Assert.Equal(3, sql.Split("IN (SELECT").Length - 1);   // the order of the line, the shop of the order, the branch of the user's employee
        Assert.Contains("e.[DisciplineId]", sql);
        Assert.DoesNotContain("1 = 0", sql);
        Assert.Contains("1 = 0", Sql(LineType(false), "own"));              // the second step is not bound: fail closed
        Assert.Contains("1 = 0", Sql(LineType(true), "own", user: null));   // nobody signed in

        var errors = new List<DefinitionFieldError>();
        var type = ModelRecords.Parse("shop", "line", Line);
        RecordRowAccess.ValidateWhere(JsonNode.Parse("""{ "order.shop.branch": 4 }"""), type, "/w", errors);
        Assert.Empty(errors);
        RecordRowAccess.ValidateWhere(JsonNode.Parse("""{ "order.shop.branch.more.again": 4 }"""), type, "/w", errors);
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void The_scope_of_roles_or_own_rows_is_one_gate_of_two()
    {
        var boss = Sql(LineType(true, "Boss"), "scope");
        var clerk = Sql(LineType(true, "Clerk"), "scope");

        Assert.StartsWith("(1 = 1 OR ", boss);
        Assert.StartsWith("(1 = 0 OR ", clerk);
        Assert.Contains("e.[DisciplineId]", clerk);
    }

    [Fact]
    public void The_read_step_takes_the_name_of_a_gate()
    {
        var read = new RecordReadAction(null!);

        Assert.Empty(read.ValidateParameters(JsonNode.Parse("""{ "recordType": "shop.line", "gate": "scope" }""")!.AsObject()));
        Assert.Contains(read.ValidateParameters(JsonNode.Parse("""{ "recordType": "shop.line", "gate": 5 }""")!.AsObject()), e => e.Pointer == "/gate");
    }

    [Fact]
    public void The_team_carries_the_discipline_scope_as_a_gate_of_the_two_roles_or_the_own_discipline()
    {
        var gates = ShippedDefinitions.Payload("model", "organization.team")["gates"]!;

        Assert.Equal(new[] { "SystemAdmin", "EngineeringManager" }, gates["all-disciplines"]!["roles"]!.AsArray().Select(r => r!.GetValue<string>()));
        Assert.Equal("$userDisciplines", gates["own-discipline"]!["where"]!["maintenance-group.discipline"]!.GetValue<string>());
        Assert.Equal(new[] { "all-disciplines", "own-discipline" }, gates["scope"]!["anyOf"]!.AsArray().Select(r => r!.GetValue<string>()));
        Assert.Equal("You may not do this.", gates["scope"]!["message"]!["en"]!.GetValue<string>());

        var group = Shipped("maintenance-group");
        var team = Shipped("team");
        foreach (var type in new[] { group, team }) Assert.Empty(ModelAdoptions.Register(type, new EntityCatalog(), new Microsoft.EntityFrameworkCore.ModelBuilder().FinalizeModel()));   // the columns of the tables, as the start resolves them
        Assert.StartsWith("(1 = 1 OR ", Sql(team with { RowBound = Bound(["EngineeringManager"], ("organization.maintenance-group", group)) }, "scope"));
        var other = Sql(team with { RowBound = Bound(["MaintenanceEngineer"], ("organization.maintenance-group", group)) }, "scope");
        Assert.StartsWith("(1 = 0 OR ", other);
        Assert.Contains("e.[DisciplineId]", other);
        Assert.StartsWith("(1 = 0 OR ", Sql(team with { RowBound = Bound([], ("organization.maintenance-group", group)) }, "scope", user: null));   // no role and nobody signed in: no row
    }

    [Fact]
    public void A_member_is_read_and_written_inside_the_discipline_of_its_team()
    {
        var member = ShippedDefinitions.Payload("model", "organization.team-member");
        var rules = member["rowAccess"]!["rules"]!.AsArray();

        Assert.Equal("none", member["rowAccess"]!["default"]!.GetValue<string>());
        Assert.Equal(new[] { "SystemAdmin", "EngineeringManager" }, rules[0]!["roles"]!.AsArray().Select(r => r!.GetValue<string>()));
        Assert.Null(rules[0]!["where"]);
        foreach (var rule in rules.Skip(1)) Assert.Equal("$userDisciplines", rule!["where"]!["team.maintenance-group.discipline"]!.GetValue<string>());
        Assert.Equal(new[] { "Team.View", "Team.Edit" }, rules.Skip(1).Select(r => r!["permission"]!.GetValue<string>()));

        // a person is read for a check inside the same scope: the two roles every employee, a holder of Team.Edit the employees of his own discipline
        var people = ShippedDefinitions.Payload("model", "organization.employee")["rowAccess"]!["rules"]!.AsArray();
        Assert.Equal("$userDisciplines", people[1]!["where"]!["discipline"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("team-member-add")]
    [InlineData("team-member-move")]
    [InlineData("team-member-remove")]
    public void A_member_write_is_steps_under_the_edit_permission_and_reads_every_team_it_names_through_the_scope_gate(string action)
    {
        var payload = ShippedDefinitions.Payload("action", action);

        Assert.Equal("action.steps", payload["handler"]!.GetValue<string>());
        Assert.Equal("Team.Edit", payload["permission"]!.GetValue<string>());
        Assert.False(payload["parameters"]!["transaction"]!.GetValue<bool>());   // as before: a leave that was saved stays when the join after it is refused
        var steps = Steps(action);
        var teams = steps.Where(s => s!["handler"]!.GetValue<string>() == "record.read" && s["parameters"]!["recordType"]!.GetValue<string>() == "organization.team").ToList();
        Assert.NotEmpty(teams);
        Assert.All(teams, s => Assert.Equal("scope", s!["parameters"]!["gate"]!.GetValue<string>()));
        var firstWrite = Array.FindIndex(Handlers(action), h => h is "record.save" or "record.update-where");
        Assert.All(teams, s => Assert.True(steps.IndexOf(s) < firstWrite));   // the scope decides before any write
        var reader = new RecordReadAction(null!);
        foreach (var read in steps.Where(s => s!["handler"]!.GetValue<string>() == "record.read")) Assert.Empty(reader.ValidateParameters(read!["parameters"]!.AsObject()));
        var updater = new RecordUpdateWhereAction(null!);
        foreach (var update in steps.Where(s => s!["handler"]!.GetValue<string>() == "record.update-where")) Assert.Empty(updater.ValidateParameters(update!["parameters"]!.AsObject()));
    }

    [Fact]
    public void A_member_is_one_row_per_team_and_person_refused_while_active_and_joined_again_otherwise()
    {
        Assert.Equal(new[] { "record.read", "record.read", "record.save", "record.update-where" }, Handlers("team-member-add"));
        var save = Steps("team-member-add")[2]!["parameters"]!;
        Assert.Equal(new[] { "team", "employee" }, save["key"]!.AsArray().Select(k => k!.GetValue<string>()));
        Assert.Equal("update", save["onExisting"]!.GetValue<string>());
        Assert.Equal(new[] { "values.teamActive == 'false'", "values.personActive == 'false'" }, save["deny"]!.AsArray().Select(d => d!["when"]!.GetValue<string>()));
        OrganizationEmployeeShippedTests.OnePerActive("organization.team-member", "team", "employee");
        Assert.All(save["deny"]!.AsArray(), d => Assert.NotNull(d!["message"]!["fa"]));
        var joined = Steps("team-member-add")[3]!["parameters"]!["set"]!;
        Assert.Equal("now()", joined["joined-date"]!.GetValue<string>());
        Assert.Equal("null", joined["left-date"]!.GetValue<string>());

        // leaving ends the row: switched off with the left date, never deleted
        var left = Steps("team-member-remove").Single(s => s!["handler"]!.GetValue<string>() == "record.update-where")!["parameters"]!;
        Assert.Equal("false", left["set"]!["is-active"]!.GetValue<string>());
        Assert.Equal("now()", left["set"]!["left-date"]!.GetValue<string>());

        // a move is a leave of the old team, then the join of the new one
        Assert.Equal(new[] { "record.read", "record.read", "record.read", "record.update-where", "record.measure", "record.save", "record.update-where" }, Handlers("team-member-move"));
        Assert.Equal("param:fromTeamId", Steps("team-member-move")[3]!["parameters"]!["where"]!["team"]!.GetValue<string>());
        Assert.Equal("field:toTeamId", Steps("team-member-move")[5]!["values"]!["teamId"]!.GetValue<string>());
    }

    [Fact]
    public void The_team_page_reads_and_writes_its_members_through_no_operation()
    {
        var source = ShippedDefinitions.Payload("data-source", "team-members");
        Assert.Equal("record", source["provider"]!.GetValue<string>());
        Assert.Equal("Team.View", source["permission"]!.GetValue<string>());
        Assert.Equal("organization.team-member", source["parameters"]!["recordType"]!.GetValue<string>());
        Assert.Equal("param:teamId", source["parameters"]!["where"]!["team"]!.GetValue<string>());
        Assert.True(source["parameters"]!["where"]!["is-active"]!.GetValue<bool>());

        var page = ShippedDefinitions.Text("page", "team-details");
        foreach (var gone in new[] { "\"AddMember\"", "\"MoveMember\"", "\"RemoveMember\"", "\"action\": \"Members\"" }) Assert.DoesNotContain(gone, page);
        Assert.Contains("/d/team-members?f.teamId=", page);
        Assert.Contains("{raw.employee}", page);
    }
}
