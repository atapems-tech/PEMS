using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1111 (ERP finish B3): the employee pages and writes are the shipped model organization.employee (with sources on the position, the assignment and the team member), in place of the tests of
/// the deleted Employee operations. No database.
/// </summary>
public sealed class OrganizationEmployeeShippedTests
{
    private static readonly string[] Both = ["SystemAdmin", "EngineeringManager"];
    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key);
    private static JsonObject Action(string key) => ShippedDefinitions.Payload("action", key);
    private static List<JsonObject> Steps(string key) => Action(key)["parameters"]!["steps"]!.AsArray().Select(s => (JsonObject)s!).ToList();
    private static JsonObject Step(string key, string name) => Steps(key).Single(s => (string?)s["as"] == name);
    private static IEnumerable<string?> Texts(JsonNode? list) => list!.AsArray().Select(r => (string?)r);

    [Theory]
    [InlineData("employees-grid")]
    [InlineData("employees-grid-base")]
    [InlineData("employee-profile")]
    [InlineData("employee-profile-base")]
    [InlineData("employee-primary-position")]
    [InlineData("employee-manager-positions")]
    [InlineData("employee-team-history")]
    [InlineData("employee-team-history-base")]
    [InlineData("employee-account")]
    [InlineData("employee-vacant-positions")]
    public void Every_employee_read_is_of_the_two_organization_roles(string key) => Assert.Equal(Both, Texts(Source(key)["roles"]));

    [Theory]
    [InlineData("employee-create")]
    [InlineData("employee-edit")]
    [InlineData("employee-position")]
    [InlineData("employee-toggle-active")]
    [InlineData("employee-export")]
    public void Every_employee_action_is_of_the_two_organization_roles_and_its_parameters_are_valid(string key)
    {
        var handlers = ShippedKinds.ActionHandlers().ToDictionary(h => h.Key);
        var services = new ServiceCollection();
        foreach (var handler in handlers.Values) services.AddSingleton(handler);
        handlers["action.steps"] = new StepsAction(services.BuildServiceProvider(), null!);
        Assert.Equal(Both, Texts(Action(key)["roles"]));
        Assert.Empty(handlers[(string)Action(key)["handler"]!].ValidateParameters((JsonObject)Action(key)["parameters"]!));
        if ((string?)Action(key)["handler"] == "action.steps")
            Assert.All(Steps(key), s => Assert.Empty(handlers[(string)s["handler"]!].ValidateParameters((JsonObject)s["parameters"]!)));
    }

    [Fact]
    public void The_personal_fields_are_read_and_written_by_the_two_roles_only()
    {
        var fields = ShippedDefinitions.Payload("model", "organization.employee")["fields"]!.AsArray().ToDictionary(f => (string)f!["slug"]!, f => f!);
        foreach (var slug in new[] { "job-title", "email", "phone", "personnel-type", "vendor", "hire-date", "location", "shift", "home-address" })
        {
            Assert.Equal(Both, Texts(fields[slug]["read"]));
            Assert.Equal(Both, Texts(fields[slug]["write"]));
        }
    }

    [Theory]
    [InlineData("employee-create", "post", "organization.position")]
    [InlineData("employee-position", "person", "organization.employee")]
    public void Only_a_system_administrator_gives_a_position(string action, string step, string model)
    {
        Assert.Equal("administrators", (string?)Step(action, step)["parameters"]!["gate"]);
        Assert.Equal(model, (string?)Step(action, step)["parameters"]!["recordType"]);
        Assert.Equal(new[] { "SystemAdmin" }, Texts(ShippedDefinitions.Payload("model", model)["gates"]!["administrators"]!["roles"]));
        // the gate is asked before anything is saved
        Assert.Equal(0, Steps(action).FindIndex(s => (string?)s["as"] == step));
    }

    [Theory]
    [InlineData("employee-create")]
    [InlineData("employee-position")]
    public void A_position_is_given_as_the_primary_one_and_only_when_it_is_active_and_free(string action)
    {
        var placed = Step(action, "assignment");
        Assert.Equal("literal:true", (string?)placed["values"]!["primary"]);
        Assert.Equal("literal:Primary", (string?)placed["values"]!["type"]);
        Assert.Equal(new[] { "values.positionActive == 'false'", "values.personActive == 'false'" }, placed["parameters"]!["deny"]!.AsArray().Select(d => (string?)d!["when"]));
        OnePerActive("organization.assignment", "position");
        Assert.Contains("!isEmpty(values.positionId)", (string?)placed["when"]);
    }

    /// <summary>A rule of the model says it, so every way to write the row asks it.</summary>
    internal static void OnePerActive(string model, params string[] fields)
    {
        var rule = ShippedDefinitions.Payload("model", model)["unique"]!.AsArray().Single()!;
        Assert.Equal(fields, rule["fields"]!.AsArray().Select(f => (string?)f));
        Assert.True((bool)rule["where"]!["is-active"]!);
        Assert.NotNull(rule["message"]!["fa"]);
    }

    [Theory]
    [InlineData("employee-create", "person", "kind")]
    [InlineData("employee-edit", null, "personnelType")]
    public void The_personnel_type_the_vendor_and_the_code_are_checked_on_create_and_edit(string action, string? step, string name)
    {
        var parameters = step is null ? Action(action)["parameters"]! : Step(action, step)["parameters"]!;
        var rules = parameters["deny"]!.AsArray().Select(d => (string)d!["when"]!).ToList();
        Assert.Equal(4, rules.Count);
        Assert.Contains(rules, r => r.Contains($"values.{name} == 'Contractor'") && r.Contains("'External'") && r.Contains("'Temporary'"));
        Assert.Contains(rules, r => r.Contains($"values.{name} != 'Internal' and isEmpty(values.vendorId)"));
        Assert.Contains(rules, r => r.Contains("!isEmpty(values.vendorId)"));
        var unique = ShippedDefinitions.Payload("model", "organization.employee")["unique"]![0]!;   // a rule of the model: every write asks it
        Assert.Equal(new[] { "personnel-code" }, Texts(unique["fields"]));
        Assert.True((bool)unique["ignoreEmpty"]!);
        var fields = ShippedDefinitions.Payload("model", "organization.employee")["fields"]!.AsArray().ToDictionary(f => (string)f!["slug"]!, f => f!);
        foreach (var slug in new[] { "department", "discipline" }) Assert.True((bool)fields[slug]["mustExist"]!["where"]!["is-active"]!);
    }

    [Fact]
    public void The_account_is_the_last_step_and_only_when_it_is_asked_for()
    {
        var last = Steps("employee-create")[^1];
        Assert.Equal(AccountCreateAction.HandlerKey, (string?)last["handler"]);
        Assert.Equal("values.createUser == 'true'", (string?)last["when"]);
        Assert.Equal("step:person.id", (string?)last["values"]!["employeeId"]);
    }

    [Fact]
    public void The_one_time_password_is_only_in_the_page_that_shows_it()
    {
        var action = new AccountCreateAction(null!);
        var secret = (JsonObject)Steps("employee-create")[^1]["parameters"]!["secret"]!;

        var page = AccountCreateAction.Secret(secret, "one-time");

        Assert.Equal("one-time", Assert.Single(page.Items).Value);
        Assert.Equal("/p/employees", page.BackUrl);
        Assert.Equal(new[] { "id" }, ((IStepResultKeys)action).ReturnedKeys(null));   // a later step or the redirect never sees it
        Assert.Equal(Both, action.AllowedRoles);
    }

    [Theory]
    [InlineData("""{}""", "/secret")]
    [InlineData("""{ "secret": { "title": { "en": "T", "fa": "T" }, "label": { "en": "L", "fa": "L" }, "note": { "en": "N", "fa": "N" }, "backLabel": { "en": "B" } } }""", "/secret/backLabel")]
    [InlineData("""{ "secret": { "title": { "en": "T", "fa": "T" }, "label": { "en": "L", "fa": "L" }, "note": { "en": "N", "fa": "N" }, "backLabel": { "en": "B", "fa": "B" }, "backUrl": "https://x" } }""", "/secret/backUrl")]
    public void An_account_step_that_is_not_set_up_is_refused_at_load(string parameters, string field)
        => Assert.Contains(new AccountCreateAction(null!).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!), e => e.Pointer == field);

    [Fact]
    public void An_account_is_read_for_one_named_person_never_listed()
    {
        var accounts = new AccountsProvider();
        Assert.Equal(Both, accounts.AllowedRoles);
        Assert.NotEmpty(accounts.ValidateParameters([]));
        Assert.NotEmpty(accounts.ValidateParameters(new JsonObject { ["employeeId"] = "5" }));
        Assert.Empty(accounts.ValidateParameters((JsonObject)Source("employee-account")["parameters"]!));
    }
}
