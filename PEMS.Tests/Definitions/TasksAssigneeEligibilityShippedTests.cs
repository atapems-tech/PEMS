using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2d): the shipped Tasks definitions keep the old assignee rule: only active employees of the space's owner department or active members of the space, and (a task without a
/// space) any active employee. The three pickers list only them and the task's current assignee stays in its picker marked; the save rule refuses the rest on create, assign and bulk assign.
/// </summary>
public sealed class TasksAssigneeEligibilityShippedTests
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>> None = new Dictionary<string, IReadOnlyDictionary<string, object?>>();

    /// <summary>The two assignee rules (the other rules of the model need looked-up rows this test does not have).</summary>
    private static IReadOnlyList<RecordRule> Rules() => RecordRules.Parse(ShippedDefinitions.Payload("model", "tasks.item")["rules"])!.Where(r => r.Field == "assigned-to").ToList();

    private static IReadOnlyDictionary<RecordRule, IReadOnlyDictionary<string, object?>> Counts(RecordRule rule, double active, double member = 0, double department = 0)
        => new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>> { [rule] = new Dictionary<string, object?> { ["active"] = active, ["member"] = member, ["department"] = department } };

    /// <summary>The row each lookup of the rule finds: the space (its owner department is read by the department count).</summary>
    private static IReadOnlyDictionary<RecordRule, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>> Looked(RecordRule rule)
        => new Dictionary<RecordRule, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>>
        {
            [rule] = rule.Lookups.Keys.ToDictionary(n => n, n => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["owner-department"] = 4 }, StringComparer.Ordinal),
        };

    private static RecordRule? Broken(Dictionary<string, object?> values, double active, double member = 0, double department = 0)
    {
        var rules = Rules();
        return rules.Select(r => RecordRules.Broken([r], values, None, Counts(r, active, member, department), DateTime.Today, Looked(r), new Dictionary<string, object?>())).FirstOrDefault(r => r is not null);
    }

    [Fact]
    public void A_space_task_takes_an_active_member_or_department_employee_only()
    {
        var inSpace = new Dictionary<string, object?> { ["work-space"] = 3, ["assigned-to"] = 7 };
        Assert.NotNull(Broken(inSpace, active: 1));                       // active, neither a member nor in the department
        Assert.NotNull(Broken(inSpace, active: 0, member: 1));            // not active
        Assert.Null(Broken(inSpace, active: 1, member: 1));
        Assert.Null(Broken(inSpace, active: 1, department: 1));
    }

    [Fact]
    public void A_task_without_a_space_takes_an_active_employee_only()
    {
        var personal = new Dictionary<string, object?> { ["work-space"] = null, ["assigned-to"] = 7 };
        Assert.NotNull(Broken(personal, active: 0));
        Assert.Null(Broken(personal, active: 1));
        Assert.Null(Broken(new Dictionary<string, object?> { ["work-space"] = null, ["assigned-to"] = null }, active: 0));   // no assignee: nothing to check
    }

    [Fact]
    public void The_three_pickers_list_the_eligible_people_and_the_task_picker_keeps_the_current_one_marked()
    {
        foreach (var (key, kind) in new[] { ("tm-assignee-options-opts", "id"), ("tm-assignee-key-options-opts", "key"), ("tm-item-assignee-options-opts", "id") })
        {
            var parameters = (JsonObject)ShippedDefinitions.Payload("data-source", key)["parameters"]!;
            var errors = new List<DefinitionFieldError>();
            OptionInputs.CheckOnly(parameters, errors, n => n is "EmployeeId" or "DepartmentId");
            Assert.Empty(errors);
            var only = (JsonObject)parameters["only"]!;
            Assert.Equal(kind, only["when"]!.GetValue<string>());
            Assert.Equal(2, ((JsonArray)only["any"]!).Count);   // the members, and the owner department
        }
        var current = (JsonObject)ShippedDefinitions.Payload("data-source", "tm-item-assignee-options-opts")["parameters"]!["keepCurrent"]!;
        var keep = new List<DefinitionFieldError>();
        OptionInputs.CheckKeepCurrent((JsonObject)ShippedDefinitions.Payload("data-source", "tm-item-assignee-options-opts")["parameters"]!, keep);
        Assert.Empty(keep);
        Assert.NotNull(current["suffix"]);
    }
}
