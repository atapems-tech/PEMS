using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1111 (ERP finish B3): the team pages, the team chart and the team and position writes are the shipped models organization.team, organization.position, organization.assignment and
/// organization.maintenance-group; in place of the tests of the deleted Team operations. The scope is the old rule: SystemAdmin and EngineeringManager work across disciplines, everybody else
/// only in the discipline of the own employee. No database.
/// </summary>
public sealed class OrganizationTeamShippedTests
{
    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key);
    private static JsonObject Action(string key) => ShippedDefinitions.Payload("action", key);
    private static List<JsonObject> Steps(string key) => Action(key)["parameters"]!["steps"]!.AsArray().Select(s => (JsonObject)s!).ToList();
    private static string Handler(JsonObject step) => step["handler"]!.GetValue<string>();
    private static bool Writes(JsonObject step) => Handler(step) is "record.create" or "record.update" or "record.update-where" or "record.save";

    [Theory]
    [InlineData("team-create", "Team.Create")]
    [InlineData("team-sub-create", "Team.Create")]
    [InlineData("team-node-move", "Team.Edit")]
    [InlineData("team-node-deactivate", "Team.Edit")]
    [InlineData("team-position-create", "Team.Edit")]
    [InlineData("team-position-update", "Team.Edit")]
    [InlineData("team-position-move", "Team.Edit")]
    [InlineData("team-position-deactivate", "Team.Edit")]
    [InlineData("team-position-assign", "Team.Edit")]
    [InlineData("team-position-vacate", "Team.Edit")]
    [InlineData("team-position-move-employee", "Team.Edit")]
    public void A_team_write_keeps_its_permission_and_asks_the_scope_gate_no_later_than_its_first_write(string key, string permission)
    {
        Assert.Equal(permission, Action(key)["permission"]!.GetValue<string>());
        Assert.Equal("action.steps", Action(key)["handler"]!.GetValue<string>());
        var steps = Steps(key);
        var firstWrite = steps.FindIndex(Writes);
        var firstGate = steps.FindIndex(s => (string?)s["parameters"]!["gate"] == "scope");
        Assert.InRange(firstGate, 0, firstWrite);
        var handlers = ShippedKinds.ActionHandlers().ToDictionary(h => h.Key);
        Assert.All(steps, s => Assert.Empty(handlers[Handler(s)].ValidateParameters((JsonObject)s["parameters"]!)));
    }

    [Theory]
    [InlineData("team-create", "organization.maintenance-group:field:maintenanceGroupId")]
    [InlineData("team-node-move", "organization.team:field:teamId,organization.team:field:newParentTeamId,organization.maintenance-group:field:newMaintenanceGroupId")]
    [InlineData("team-position-move", "organization.position:field:positionId,organization.team:field:newTeamId")]
    [InlineData("team-position-move-employee", "organization.position:field:fromPositionId,organization.position:field:toPositionId")]
    public void Every_row_a_write_names_is_read_through_the_scope_gate(string key, string expected)
        => Assert.Equal(expected.Split(','), Steps(key).Where(s => Handler(s) == "record.read" && (string?)s["parameters"]!["gate"] == "scope")
            .Select(s => $"{s["parameters"]!["recordType"]}:{s["values"]!["id"]}"));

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
        foreach (var source in ShippedDefinitions.All("data-source").Where(d => d.Key.StartsWith("team-chart-", StringComparison.Ordinal) || d.Key.StartsWith("team-sub-", StringComparison.Ordinal) || d.Key is "teams-grid" or "team-list-base" or "team-profile" or "team-organization-tree" or "team-vacant-positions"))
            Assert.Equal("Team.View", (string?)Source(source.Key)["permission"]);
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

    [Fact]
    public void A_first_position_is_the_primary_one_and_an_occupied_or_inactive_one_is_refused()
    {
        var steps = Steps("team-position-assign");
        Assert.Equal("number(values.primaries) == 0 ? 'Primary' : 'Secondary'", (string?)steps.Single(s => (string?)s["as"] == "kind")["parameters"]!["values"]!["type"]);
        Assert.Equal(new[] { "values.positionActive == 'false'", "values.personActive == 'false'" },
            steps.Single(s => Handler(s) == "record.create")["parameters"]!["deny"]!.AsArray().Select(d => (string?)d!["when"]));
        OrganizationEmployeeShippedTests.OnePerActive("organization.assignment", "position");
        // moving a person ends the old assignment before the new one is written, in one transaction
        var move = Steps("team-position-move-employee");
        Assert.True(move.FindIndex(s => Handler(s) == "record.update-where") < move.FindIndex(s => Handler(s) == "record.create"));
        Assert.Null(Action("team-position-move-employee")["parameters"]!["transaction"]);
    }

    [Fact]
    public void A_team_moves_into_the_group_of_its_new_parent_and_never_below_itself()
    {
        var to = Steps("team-node-move").Single(s => Handler(s) == "values.compute")["parameters"]!;
        Assert.Equal("!isEmpty(values.parentGroup) ? values.parentGroup : !isEmpty(values.newMaintenanceGroupId) ? values.newMaintenanceGroupId : values.currentGroup", (string?)to["values"]!["group"]);
        Assert.Single(to["refuse"]!.AsArray());
        var parent = ShippedDefinitions.Payload("model", "organization.team")["fields"]!.AsArray().Single(f => (string?)f!["slug"] == "parent-team")!;
        Assert.True((bool)parent["tree"]!);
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
    public void The_default_rows_of_the_team_module_are_a_permission_set_of_the_module()
    {
        var rows = ShippedDefinitions.Payload("permission-set", "organization-defaults")["matrix"]!.AsArray().Select(r => (JsonObject)r!).ToList();
        Assert.All(rows, r => Assert.Equal("Team", (string?)r["module"]));
        foreach (var role in new[] { "MaintenanceEngineer", "EngineeringSupervisor", "EngineeringManager" })
        {
            var row = rows.Single(r => (string?)r["role"] == role);
            Assert.True((bool)row["create"]! && (bool)row["edit"]!);
        }
        foreach (var role in new[] { "DisciplineEngineer", "Viewer" })   // they read the members of a team in the work order
            Assert.False(rows.Single(r => (string?)r["role"] == role).ContainsKey("edit"));
        Assert.Equal(5, rows.Count);
    }
}
