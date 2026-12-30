using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: a gate that asks a role, a path of three parts and a read step that asks a gate, and the discipline scope of the shipped teams and their members. No database.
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

    private static RowAccessBound Bound(IReadOnlyCollection<string> roles, params (string Key, RecordModel Type)[] targets)
        => new(new HashSet<string>(StringComparer.Ordinal), new Dictionary<string, AdoptedTable?>()) { Roles = roles, Targets = targets.ToDictionary(t => t.Key, t => t.Type, StringComparer.Ordinal) };

    private static RecordModel LineType(bool secondStep, params string[] roles)
    {
        var shop = ModelRecords.Parse("shop", "shop", Shop);
        var order = ModelRecords.Parse("shop", "order", Order);
        if (secondStep) order = order with { RowBound = Bound([], ("shop.shop", shop)) };
        return ModelRecords.Parse("shop", "line", Line) with { RowBound = Bound(roles, ("shop.order", order)) };
    }

    private static string Sql(RecordModel type, string gate, string? user = "sara") => RecordGates.Sql(type, gate, user, _ => "@p");

    private static RecordModel Shipped(string model) => ModelRecords.Parse("organization", model, ShippedDefinitions.Payload("model", "organization." + model).ToJsonString());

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

        Assert.Empty(read.ValidateParameters(JsonNode.Parse("""{ "model": "shop.line", "gate": "scope" }""")!.AsObject()));
        Assert.Contains(read.ValidateParameters(JsonNode.Parse("""{ "model": "shop.line", "gate": 5 }""")!.AsObject()), e => e.Pointer == "/gate");
    }

    [Fact]
    public void The_scope_of_a_team_lets_two_roles_through_and_everybody_else_only_in_the_own_discipline()
    {
        var group = Shipped("maintenance-group");
        var team = Shipped("team");
        foreach (var type in new[] { group, team }) Assert.Empty(ModelAdoptions.Register(type, new Microsoft.EntityFrameworkCore.ModelBuilder().FinalizeModel()));   // the columns of the tables, as the start resolves them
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

    /// <summary>The steps run outside one transaction: a leave that was saved stays when the join after it is refused.</summary>
    [Theory]
    [InlineData("team-member-add")]
    [InlineData("team-member-move")]
    [InlineData("team-member-remove")]
    public void A_member_write_reads_every_team_it_names_through_the_scope_gate_before_it_writes(string action)
    {
        var parameters = ShippedDefinitions.Payload("action", action)["parameters"]!;
        var steps = parameters["steps"]!.AsArray().ToList();
        var teams = steps.Where(s => (string?)s!["handler"] == "record.read" && (string?)s["parameters"]!["model"] == "organization.team").ToList();
        var firstWrite = steps.FindIndex(s => (string?)s!["handler"] is "record.save" or "record.update-where");

        Assert.False((bool)parameters["transaction"]!);
        Assert.NotEmpty(teams);
        Assert.All(teams, s => Assert.Equal("scope", (string?)s!["parameters"]!["gate"]));
        Assert.All(teams, s => Assert.True(steps.IndexOf(s) < firstWrite));
    }
}
