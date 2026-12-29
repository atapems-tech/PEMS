using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// The rows of a model a role may see. The engine applies it to every read (record grid and its lookups, record-options, record-aggregate, the form loader, the
// source of record.createFrom) and before every write by id (record.update, record.delete, record.toggle, workflow.start), so no data source or action can
// bypass it.

/// <summary>One row access rule: the roles it is for, and the condition (field to value, "$user", or { "in": [...] }); no condition = every row.</summary>
public sealed record RowAccessRule(IReadOnlyList<string> Roles, JsonObject? Where)
{
    /// <summary>The permission (Module.Action) whose holders the rule is for; null = a rule of roles.</summary>
    public string? Permission { get; init; }

    /// <summary>The rule is for every signed-in user. Not written when false (the default, as a rule without "everyone" reads), so a described rule of roles
    /// stays as it was.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Everyone { get; init; }

    /// <summary>A lookup field of the type to a model: the rule lets through the rows whose lookup points to a row the user may see by that model's own row
    /// access (a child reads what its parent shows).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public string? From { get; init; }
}

// A where of a row access rule, of a named gate and of a named condition (RecordGates) also takes "$or": [ { where }, { where } ] one of the branches holds
// (each branch is a where of the same grammar) "work-space.owner-department".

/// <summary>What the row access of a type needs from the reader that SQL cannot ask.</summary>
public sealed record RowAccessBound(IReadOnlySet<string> Permissions, IReadOnlyDictionary<string, AdoptedTable?> Entities)
{
    /// <summary>The models the lookups of a path or of a gate's <c>on</c> point to, by key, bound to the reader themselves.</summary>
    public IReadOnlyDictionary<string, RecordModel> Targets { get; init; } = new Dictionary<string, RecordModel>(StringComparer.Ordinal);

    public IReadOnlyCollection<string> Roles { get; init; } = [];
}

/// <summary>The grant of a row access: the row's <paramref name="Field"/> (a lookup when <paramref name="Through"/> names a field of its target) and the source
/// of the granted values.</summary>
public sealed record RowAccessGrant(string Field, string Source, string? Through);

/// <summary>A grant bound to one user: the values the source granted, and the target type of a grant through a lookup (null when missing: no row).</summary>
public sealed record RowAccessGranted(IReadOnlyList<string> Values, RecordModel? Through);

/// <summary>A source of granted values for a row access grant, registered by name. It never widens a type that does not name it.</summary>
public interface IRowGrantSource
{
    string Name { get; }

    Task<IReadOnlyCollection<string>> GrantedAsync(IServiceProvider services, IReadOnlyCollection<string> roles, CancellationToken ct);
}
