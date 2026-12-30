using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1111: the scope of the shipped team and position writes (two roles work across disciplines, everybody else only in the own one), the rules of a move and of a first position, and the
/// engine parts of the team chart. No database.
/// </summary>
public sealed class OrganizationTeamShippedTests
{
    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key);
    private static List<JsonObject> Steps(string key) => ShippedDefinitions.Payload("action", key)["parameters"]!["steps"]!.AsArray().Select(s => (JsonObject)s!).ToList();
    private static string Handler(JsonObject step) => step["handler"]!.GetValue<string>();
    private static bool Writes(JsonObject step) => Handler(step) is "record.create" or "record.update" or "record.update-where" or "record.save";

    // the values.compute step of the action, run with the values it is given
    private static Task<ActionOutcome> ComputedAsync(string key, params (string Name, string? Value)[] values)
        => new ValuesComputeStep().ExecuteAsync(new ActionInvocation(values.ToDictionary(v => v.Name, v => v.Value), "en", [], "tester", (JsonObject)Steps(key).Single(s => Handler(s) == "values.compute")["parameters"]!), default);

    [Theory]
    [InlineData("team-create")]
    [InlineData("team-sub-create")]
    [InlineData("team-node-move")]
    [InlineData("team-node-deactivate")]
    [InlineData("team-position-create")]
    [InlineData("team-position-update")]
    [InlineData("team-position-move")]
    [InlineData("team-position-deactivate")]
    [InlineData("team-position-assign")]
    [InlineData("team-position-vacate")]
    [InlineData("team-position-move-employee")]
    public void A_team_write_asks_the_scope_gate_no_later_than_its_first_write(string key)
    {
        var steps = Steps(key);
        Assert.InRange(steps.FindIndex(s => (string?)s["parameters"]!["gate"] == "scope"), 0, steps.FindIndex(Writes));
    }

    [Theory]
    [InlineData("team-create", "organization.maintenance-group:field:maintenanceGroupId")]
    [InlineData("team-node-move", "organization.team:field:teamId,organization.team:field:newParentTeamId,organization.maintenance-group:field:newMaintenanceGroupId")]
    [InlineData("team-position-move", "organization.position:field:positionId,organization.team:field:newTeamId")]
    [InlineData("team-position-move-employee", "organization.position:field:fromPositionId,organization.position:field:toPositionId")]
    public void Every_row_a_write_names_is_read_through_the_scope_gate(string key, string expected)
        => Assert.Equal(expected.Split(','), Steps(key).Where(s => Handler(s) == "record.read" && (string?)s["parameters"]!["gate"] == "scope")
            .Select(s => $"{s["parameters"]!["model"]}:{s["values"]!["id"]}"));

    [Theory]
    [InlineData("maintenance-group", "discipline")]
    [InlineData("team", "maintenance-group.discipline")]
    [InlineData("position", "team.maintenance-group.discipline")]
    public void The_scope_gate_is_two_roles_or_the_own_discipline(string model, string path)
    {
        var gates = ShippedDefinitions.Payload("model", "organization." + model)["gates"]!;
        Assert.Equal(new[] { "SystemAdmin", "EngineeringManager" }, gates["all-disciplines"]!["roles"]!.AsArray().Select(r => (string?)r));
        Assert.Equal("$userDisciplines", (string?)gates["own-discipline"]!["where"]![path]);
        Assert.Equal(new[] { "all-disciplines", "own-discipline" }, gates["scope"]!["anyOf"]!.AsArray().Select(r => (string?)r));
        Assert.Null(gates["scope"]!["message"]);   // the engine says "You may not do this."
    }

    [Fact]
    public void The_team_page_reads_only_teams_in_scope_the_list_and_the_chart_read_every_team()
    {
        foreach (var key in new[] { "team-profile", "team-sub-nodes-base", "team-positions-base" }) Assert.Equal("scope", (string?)Source(key)["parameters"]!["gate"]);
        foreach (var key in new[] { "team-list-base", "team-chart-groups", "team-chart-teams", "team-chart-positions", "team-vacant-position-rows" }) Assert.Null(Source(key)["parameters"]!["gate"]);
        // the history has the scope of the assignment rows
        foreach (var rule in ShippedDefinitions.Payload("model", "organization.assignment")["rowAccess"]!["rules"]!.AsArray().Skip(1))
            Assert.Equal("$userDisciplines", (string?)rule!["where"]!["position.team.maintenance-group.discipline"]);
    }

    [Fact]
    public void The_rows_of_the_organization_are_read_by_no_derived_address()
    {
        foreach (var model in ShippedDefinitions.All("model").Where(d => d.Key.StartsWith("organization.", StringComparison.Ordinal)))
        {
            var access = ShippedDefinitions.Payload("model", model.Key);
            if (access["everyone"] is not JsonArray everyone || !everyone.Any(v => (string?)v == "read")) continue;
            Assert.Contains("read", ModelDerivedOff.Of(access.AsObject()));
        }
    }

    [Theory]
    [InlineData("0", "Primary")]
    [InlineData("1", "Secondary")]
    public async Task The_first_position_of_a_person_is_the_primary_one(string primaries, string type)
        => Assert.Equal(type, (await ComputedAsync("team-position-assign", ("primaries", primaries))).Returned!["type"]);

    [Theory]
    [InlineData("4", "", "3", "4")]      // the group of the new parent
    [InlineData("", "5", "3", "5")]      // the group that was chosen
    [InlineData("", "", "3", "3")]       // neither: its own
    public async Task A_team_moves_into_the_group_of_its_new_parent_or_the_chosen_one(string parentGroup, string chosen, string own, string expected)
        => Assert.Equal(expected, (await ComputedAsync("team-node-move", ("newParentTeamId", parentGroup.Length > 0 ? "9" : ""), ("parentGroup", parentGroup), ("newMaintenanceGroupId", chosen), ("currentGroup", own))).Returned!["group"]);

    [Fact]
    public async Task A_team_is_not_moved_to_a_group_other_than_the_one_of_its_new_parent_nor_below_itself()
    {
        Assert.False((await ComputedAsync("team-node-move", ("newParentTeamId", "9"), ("parentGroup", "4"), ("newMaintenanceGroupId", "5"), ("currentGroup", "3"))).Ok);

        var parent = ShippedDefinitions.Payload("model", "organization.team")["fields"]!.AsArray().Single(f => (string?)f!["slug"] == "parent-team")!;
        Assert.True((bool)parent["tree"]!);   // the save itself refuses a loop
    }

    // ---------- the engine parts (neutral rows)

    private static JsonObject Row(string json) => (JsonObject)JsonNode.Parse(json)!;

    [Fact]
    public void Rows_of_several_sources_become_one_tree()
    {
        var parameters = Row("""{ "source": "a", "id": "id", "parent": "up", "lists": { "shops": { "source": "b", "on": "area", "id": "id", "lists": { "staff": { "source": "c", "on": "shop" } } } } }""");
        Assert.Empty(new RowsTreeProvider().ValidateParameters(parameters));
        var rows = new Dictionary<string, IReadOnlyList<JsonObject>>
        {
            [""] = [Row("""{ "id": 1, "up": null }"""), Row("""{ "id": 2, "up": 1 }"""), Row("""{ "id": 3, "up": 99 }""")],
            ["/shops"] = [Row("""{ "id": 7, "area": 2 }""")],
            ["/shops/staff"] = [Row("""{ "name": "Ann", "shop": 7 }"""), Row("""{ "name": "Bob", "shop": 8 }""")],
        };

        var tree = RowsTreeProvider.Build(parameters, at => rows[at]);

        Assert.Equal(new[] { 1, 3 }, tree.Select(r => (int)r!["id"]!));   // a row whose parent is not among the rows is a root
        var second = Assert.Single(tree[0]!["children"]!.AsArray())!;
        Assert.Equal("Ann", (string?)Assert.Single(Assert.Single(second["shops"]!.AsArray())!["staff"]!.AsArray())!["name"]);
    }

    [Fact]
    public void Rows_become_choices_an_empty_part_of_the_label_drops_itself_and_a_row_without_a_value_is_no_choice()
    {
        object[] rows = [new Dictionary<string, object?> { ["id"] = 4, ["shop"] = "North", ["title"] = "Clerk" }, new Dictionary<string, object?> { ["id"] = null, ["shop"] = "South", ["title"] = "Clerk" }];
        var option = Assert.Single(RowsOptionsProvider.Options(rows, "id", "{shop} - {title}"));
        Assert.Equal(("4", "North - Clerk"), (option.Value, option.Label.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en"))));
        Assert.NotEmpty(new RowsOptionsProvider().ValidateParameters(Row("""{ "source": "a", "value": "id" }""")));
    }

    [Fact]
    public void A_part_with_roles_is_for_those_roles_only()
    {
        var part = Row("""{ "roles": ["Boss"] }""");
        Assert.True(DefinitionRoles.Allow(part, ["boss"]));
        Assert.False(DefinitionRoles.Allow(part, ["Clerk"]));
        Assert.False(DefinitionRoles.Allow(part, []));
        Assert.False(DefinitionRoles.Allow(Row("""{ "roles": "Boss" }"""), ["Boss"]));   // not a list: nobody
        Assert.True(DefinitionRoles.Allow([], []));
    }

    [Theory]
    [InlineData("""{ "name": "branch", "via": "unit", "field": "branch", "label": "Name" }""", true)]
    [InlineData("""{ "name": "branch", "via": "other", "field": "branch", "label": "Name" }""", false)]
    [InlineData("""{ "name": "branch", "via": "unit", "field": "branch", "label": "Name", "visibleAs": "seen" }""", false)]
    public void A_label_two_steps_away_names_a_read_lookup_and_a_field_of_its_target(string lookup, bool valid)
    {
        var errors = new List<DefinitionFieldError>();
        RecordLookups.Check(new JsonObject { ["lookups"] = new JsonArray(Row(lookup)) }, ["unit"], "fields", errors);
        Assert.Equal(valid, errors.Count == 0);
    }

    [Fact]
    public void A_new_installation_gives_the_team_rights_to_five_roles()
    {
        var rights = ShippedDefinitions.Rights("organization-defaults");
        foreach (var role in new[] { "MaintenanceEngineer", "EngineeringSupervisor", "EngineeringManager" })
            Assert.Equal(["Team.Create", "Team.Edit", "Team.View"], rights[role].Order());
        foreach (var role in new[] { "DisciplineEngineer", "Viewer" })   // they read the members of a team in the work order
            Assert.Equal(["Team.View"], rights[role]);
        Assert.Equal(5, rights.Count);
    }
}
