using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (E5): the <c>user</c> root every flow expression reads, built in one place: <c>user.name</c>, <c>user.roles</c>, and <c>user.employee</c> (the user's employee id, null for none) and
/// <c>user.discipline</c> (that employee's discipline id, null for none), read as the operation context reads them (Users.EmployeeId, then Employees.DisciplineId). The two ids are read only when
/// an expression names them (<see cref="Needs(string)"/>), so a flow that does not use them reads nothing more. Conditions, the inbox, the owner list of a responsible status, the values of an
/// effect and the deny rules of the record and workflow handlers take their user from here.
/// </summary>
public sealed record FlowUser(string? Name, IReadOnlyCollection<string> Roles)
{
    /// <summary>The user's employee id; null when the user has none or it was not read (no expression names it).</summary>
    public int? Employee { get; init; }

    /// <summary>The discipline id of the user's employee; null when there is none or it was not read.</summary>
    public int? Discipline { get; init; }

    /// <summary>The <c>user</c> root of an expression context.</summary>
    public Dictionary<string, object?> Root() => new(StringComparer.Ordinal)
    {
        ["name"] = Name, ["roles"] = Roles.ToList(), ["employee"] = Employee, ["discipline"] = Discipline,
    };

    /// <summary>The user with name and roles only (no expression names the employee or the discipline).</summary>
    public static FlowUser Of(string? name, IReadOnlyCollection<string> roles) => new(name, roles);

    /// <summary>Whether an expression may read <c>user.employee</c> or <c>user.discipline</c> (a plain text test: a false yes only costs the two reads).</summary>
    public static bool Needs(string? expression)
        => expression is not null && (expression.Contains("employee", StringComparison.Ordinal) || expression.Contains("discipline", StringComparison.Ordinal));

    /// <summary>Whether a list of rules (<c>[{ when, message }]</c>, the deny shape) reads them.</summary>
    public static bool Needs(JsonNode? rules) => rules is JsonArray list && list.OfType<JsonObject>().Any(r => Needs(EntityJson.Str(r["when"])));

    /// <summary>The user with the employee and discipline read; <paramref name="employee"/> when the caller has it already (it is not read again).</summary>
    public static async Task<FlowUser> OfAsync(PEMSDbContext db, string? name, IReadOnlyCollection<string> roles, CancellationToken ct, int? employee = null)
    {
        employee ??= await ModelFlowActors.EmployeeOfAsync(db, name, ct);
        var discipline = employee is { } id ? await db.Employees.AsNoTracking().Where(e => e.EmployeeId == id).Select(e => (int?)e.DisciplineId).FirstOrDefaultAsync(ct) : null;
        return new FlowUser(name, roles) { Employee = employee, Discipline = discipline };
    }

    /// <summary>The user for <paramref name="expressions"/>: with the employee and discipline when one of them names them, else name and roles only.</summary>
    public static async Task<FlowUser> ForAsync(PEMSDbContext db, string? name, IReadOnlyCollection<string> roles, IEnumerable<string?> expressions, CancellationToken ct)
        => expressions.Any(Needs) ? await OfAsync(db, name, roles, ct) : Of(name, roles);

    /// <summary>The first deny rule that holds over the row, the posted values and the user (read with the employee and discipline only when a rule names them); null when none holds.</summary>
    public static async Task<TranslatableText?> DeniedAsync(PEMSDbContext db, JsonNode? deny, IReadOnlyDictionary<string, object?>? row, IReadOnlyDictionary<string, string?> values, string? name,
        IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (deny is not JsonArray) return null;
        var user = Needs(deny) ? await OfAsync(db, name, roles, ct) : Of(name, roles);
        return EntityJson.Denied(deny, row, values, user);
    }
}
