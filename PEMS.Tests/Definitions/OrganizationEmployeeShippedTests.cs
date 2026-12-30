using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1111: who reads and changes an employee, who gives a position, and how a new account and its one-time password are shown. No database.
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
    public void Every_employee_action_is_of_the_two_organization_roles(string key) => Assert.Equal(Both, Texts(Action(key)["roles"]));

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
        Assert.Equal(model, (string?)Step(action, step)["parameters"]!["model"]);
        Assert.Equal(new[] { "SystemAdmin" }, Texts(ShippedDefinitions.Payload("model", model)["gates"]!["administrators"]!["roles"]));
        // the gate is asked before anything is saved
        Assert.Equal(0, Steps(action).FindIndex(s => (string?)s["as"] == step));
    }

    [Fact]
    public void An_employee_belongs_to_an_active_department_and_discipline()
    {
        var fields = ShippedDefinitions.Payload("model", "organization.employee")["fields"]!.AsArray().ToDictionary(f => (string)f!["slug"]!, f => f!);
        foreach (var slug in new[] { "department", "discipline" }) Assert.True((bool)fields[slug]["mustExist"]!["where"]!["is-active"]!);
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
