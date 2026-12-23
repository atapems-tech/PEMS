using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1350 (ERP round 1): person.read, a step of action.steps that says where another person stands in the organization, as the root user says it of the signed-in user (FlowUser):
//   { "handler": "person.read", "as": "p", "when": "coalesce(values.personId, '') != ''", "values": { "employee": "field:personId" } }
// Returned for step:{as}.{name}: "employee" (the id), "discipline" (its id) and "domain" (the organization domain of the own department, else of the nearest parent that has one). A value that
// names no employee returns the three empty, so the rule that follows decides ("the person must belong to ..."). It takes no parameters and refuses nothing.
public sealed class PersonReadStep(IServiceScopeFactory scopes) : IActionHandler, IStepResultKeys
{
    public const string HandlerKey = "person.read", Employee = "employee", Discipline = "discipline", Domain = "domain";
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:person.read");

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => [Employee, Discipline, Domain];

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
        => (parameters ?? []).Where(p => !Properties.Contains(p.Key)).Select(p => new DefinitionFieldError("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of person.read.")).ToList();

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var returned = new Dictionary<string, string?>(StringComparer.Ordinal) { [Employee] = null, [Discipline] = null, [Domain] = null };
        if (int.TryParse(invocation.Values.GetValueOrDefault(Employee), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            using var scope = ActionScope.Open(scopes);
            var person = await FlowUser.OfAsync(scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), null, [], ct, id, domain: true);
            if (person.Discipline is { } discipline)
                (returned[Employee], returned[Discipline], returned[Domain]) = (id.ToString(CultureInfo.InvariantCulture), discipline.ToString(CultureInfo.InvariantCulture), person.Domain);
        }
        return ActionOutcome.Done(null, null, returned);
    }
}
