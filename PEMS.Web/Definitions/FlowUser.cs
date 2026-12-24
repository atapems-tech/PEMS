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
/// SCRUM-1350: also <c>user.domain</c> (the organization domain of that employee: of the own department or the nearest parent that has one, null for none) and, in the rules of a flow step,
/// <c>user.steps</c> (the steps of this record's flow the employee has taken), each read only when an expression names it.
/// </summary>
public sealed record FlowUser(string? Name, IReadOnlyCollection<string> Roles)
{
    /// <summary>The user's employee id; null when the user has none or it was not read (no expression names it).</summary>
    public int? Employee { get; init; }

    /// <summary>The discipline id of the user's employee; null when there is none or it was not read.</summary>
    public int? Discipline { get; init; }

    /// <summary>SCRUM-1350: the organization domain of the user's employee; null when there is none or it was not read.</summary>
    public string? Domain { get; init; }

    /// <summary>SCRUM-1350: the steps of one record's flow the user's employee has taken (imported ones included); empty when it was not read.</summary>
    public IReadOnlyCollection<string> Steps { get; init; } = [];

    /// <summary>SCRUM-1080: the permissions among the ones the rules ask (<c>hasPermission('X.Y')</c>) that the user has; empty when they were not read (<see cref="ForDenyAsync"/>).</summary>
    public IReadOnlyCollection<string> Permissions { get; init; } = [];

    /// <summary>SCRUM-1080: the user's id and full name (the user name when there is none); null when no expression names <c>user.id</c> or <c>user.fullName</c>.</summary>
    public int? Id { get; init; }
    public string? FullName { get; init; }

    /// <summary>The <c>user</c> root of an expression context.</summary>
    public Dictionary<string, object?> Root() => new(StringComparer.Ordinal)
    {
        ["name"] = Name, ["roles"] = Roles.ToList(), ["employee"] = Employee, ["discipline"] = Discipline, ["domain"] = Domain, ["id"] = Id, ["fullName"] = FullName,
        ["steps"] = Steps.Cast<object?>().ToList(),
    };

    /// <summary>SCRUM-1080: whether an expression may read <c>user.id</c> or <c>user.fullName</c>.</summary>
    public static bool NeedsName(string? expression)
        => expression is not null && (expression.Contains("user.id", StringComparison.Ordinal) || expression.Contains("user.fullName", StringComparison.Ordinal));

    /// <summary>SCRUM-1080: the user with the id and the full name read.</summary>
    public static async Task<FlowUser> WithNameAsync(PEMSDbContext db, FlowUser user, CancellationToken ct)
    {
        var found = string.IsNullOrEmpty(user.Name) ? null : await db.Users.AsNoTracking().Where(u => u.UserName == user.Name).Select(u => new { u.Id, u.FullName }).FirstOrDefaultAsync(ct);
        return found is null ? user : user with { Id = found.Id, FullName = string.IsNullOrWhiteSpace(found.FullName) ? user.Name : found.FullName };
    }

    /// <summary>The user with name and roles only (no expression names the employee or the discipline).</summary>
    public static FlowUser Of(string? name, IReadOnlyCollection<string> roles) => new(name, roles);

    /// <summary>Whether an expression may read more of the user than the name and the roles (a plain text test: a false yes only costs the two reads).</summary>
    public static bool Needs(string? expression)
        => expression is not null && (expression.Contains("employee", StringComparison.Ordinal) || expression.Contains("discipline", StringComparison.Ordinal) || NeedsDomain(expression) || NeedsSteps(expression));

    /// <summary>SCRUM-1350: whether an expression reads <c>user.domain</c>.</summary>
    public static bool NeedsDomain(string? expression) => expression?.Contains("user.domain", StringComparison.Ordinal) == true;

    /// <summary>SCRUM-1350: whether an expression reads <c>user.steps</c>.</summary>
    public static bool NeedsSteps(string? expression) => expression?.Contains("user.steps", StringComparison.Ordinal) == true;

    /// <summary>The expressions of a list of rules (<c>[{ when, message }]</c>).</summary>
    public static IEnumerable<string?> Whens(JsonNode? rules) => (rules as JsonArray ?? []).OfType<JsonObject>().Select(r => EntityJson.Str(r["when"]));

    /// <summary>Whether a list of rules (<c>[{ when, message }]</c>, the deny shape) reads them.</summary>
    public static bool Needs(JsonNode? rules) => Whens(rules).Any(Needs);

    /// <summary>The user with the employee and discipline read (and, with <paramref name="domain"/>, the organization domain); <paramref name="employee"/> when the caller has it already (it is not read again).</summary>
    public static async Task<FlowUser> OfAsync(PEMSDbContext db, string? name, IReadOnlyCollection<string> roles, CancellationToken ct, int? employee = null, bool domain = false)
    {
        employee ??= await ModelFlowActors.EmployeeOfAsync(db, name, ct);
        var discipline = employee is { } id ? await db.Employees.AsNoTracking().Where(e => e.EmployeeId == id).Select(e => (int?)e.DisciplineId).FirstOrDefaultAsync(ct) : null;
        return new FlowUser(name, roles)
        {
            Employee = employee, Discipline = discipline,
            Domain = domain && employee is not null ? (await new PEMS.Persistence.Services.OrganizationResolver(db).GetDomainAndDisciplineAsync(employee, ct)).Domain : null,
        };
    }

    /// <summary>The user for <paramref name="expressions"/>: with the employee and discipline when one of them names them, else name and roles only.</summary>
    public static async Task<FlowUser> ForAsync(PEMSDbContext db, string? name, IReadOnlyCollection<string> roles, IEnumerable<string?> expressions, CancellationToken ct)
    {
        var read = expressions.ToList();
        var user = read.Any(Needs) ? await OfAsync(db, name, roles, ct, null, read.Any(NeedsDomain)) : Of(name, roles);
        return read.Any(NeedsName) ? await WithNameAsync(db, user, ct) : user;   // SCRUM-1080
    }

    /// <summary>SCRUM-1350: the user for the rules of a flow step on the record <paramref name="id"/>: as <see cref="ForAsync"/>, and with <see cref="Steps"/> when a rule names them.</summary>
    public static async Task<FlowUser> ForStepAsync(PEMSDbContext db, RecordType type, int? id, string? name, IReadOnlyCollection<string> roles, IReadOnlyCollection<string?> expressions, CancellationToken ct)
    {
        var user = await ForAsync(db, name, roles, expressions, ct);
        if (user.Employee is not { } employee || id is not { } record || !expressions.Any(NeedsSteps)) return user;
        return user with { Steps = (await StepsAsync(db, type, employee, record, ct)).GetValueOrDefault(record) ?? [] };
    }

    /// <summary>SCRUM-1350: the steps one employee has taken, by record: of the record <paramref name="id"/>, or of every record of the model (My Work reads them once).</summary>
    public const string StepsSelect = """
        SELECT DISTINCT TOP (5000) [record], [transition] FROM [admin].[workflow-history]
        WHERE [module] = @p0 AND [model] = @p1 AND [employee] = @p2 AND (@p3 IS NULL OR [record] = @p3) AND [transition] IS NOT NULL;
        """;

    /// <summary>Reads <see cref="StepsSelect"/>: record to the slugs of the steps.</summary>
    public static async Task<IReadOnlyDictionary<int, IReadOnlyCollection<string>>> StepsAsync(PEMSDbContext db, RecordType type, int employee, int? id, CancellationToken ct)
    {
        RecordSql.IsModelKey(type.Key, out var module, out var model);
        var rows = await RecordDb.RowsAsync(db, StepsSelect, [module, model, employee, id], ["record", "transition"], ct);
        return rows.GroupBy(r => Convert.ToInt32(r["record"], System.Globalization.CultureInfo.InvariantCulture))
            .ToDictionary(g => g.Key, g => (IReadOnlyCollection<string>)g.Select(r => r["transition"]).OfType<string>().ToList());
    }

    /// <summary>
    /// SCRUM-1080: the user the <paramref name="deny"/> rules of a record action read: with the employee and discipline when a rule names them, and with the answer of every permission a rule asks
    /// by <c>hasPermission('X.Y')</c> (through <see cref="IDefinitionAccess"/>, as a gate asks it). A list without rules reads nothing.
    /// </summary>
    public static async Task<FlowUser> ForDenyAsync(IServiceProvider services, PEMSDbContext db, JsonNode? deny, string? name, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (deny is not JsonArray rules) return Of(name, roles);
        var user = await ForAsync(db, name, roles, Whens(deny), ct);
        var asked = rules.OfType<JsonObject>().Select(r => EntityJson.Str(r["when"])).OfType<string>()
            .SelectMany(w => PEMS.Application.Expressions.ExpressionCompiler.TryCompile(w, out var e, out _, EntityJson.RuleRoots) ? e!.Permissions : []).Distinct(StringComparer.Ordinal).ToList();
        if (asked.Count == 0) return user;
        var access = services.GetRequiredService<IDefinitionAccess>();
        var held = new List<string>();
        foreach (var permission in asked) if (await access.CanOpenAsync(permission, roles, ct)) held.Add(permission);
        return user with { Permissions = held };
    }

    /// <summary>The first deny rule that holds over the row, the posted values and the user (read with the employee and discipline only when a rule names them); null when none holds.</summary>
    public static async Task<TranslatableText?> DeniedAsync(PEMSDbContext db, JsonNode? deny, IReadOnlyDictionary<string, object?>? row, IReadOnlyDictionary<string, string?> values, string? name,
        IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (deny is not JsonArray) return null;
        var user = await ForAsync(db, name, roles, Whens(deny), ct);
        return EntityJson.Denied(deny, row, values, user);
    }
}
