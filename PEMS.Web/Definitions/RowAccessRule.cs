using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1005 (ADR-0017, OWASP ASVS V4: access control enforced on the server on every path): the rows of a record type a role may see. A record type may declare
//   "rowAccess": [ { "roles": ["Administrator"] }, { "roles": ["RiskOfficer"], "where": { "level": { "in": ["public", "internal"] } } }, { "roles": ["Staff"], "where": { "owner": "$user" } } ]
// A user sees a row when one rule of one of the user's roles holds; a rule without where lets its roles see every row; a user with no rule sees nothing. Without rowAccess the record type keeps the
// table-wide read and write roles only. The engine applies it to every read (record grid and its lookups, record-options, record-aggregate, the form loader, the source of record.createFrom) and
// before every write by id (record.update, record.delete, record.toggle, workflow.start), so no data source or action can bypass it. A row the user may not see is "not found", never "forbidden".
// SCRUM-1032: "$userDepartment" is the department of the signed-in user's employee (a lookup or number field holding a department id; no employee = no row), and the object form
//   "rowAccess": { "default": "all", "rules": [ { "roles": ["UnitUser"], "where": { "unitId": "$userDepartment" } } ] }
// opens every row to a role that no rule names ("default": "none", the array form's behaviour, keeps such a role out).
// SCRUM-1302 (E1-A2): "$userDisciplines" is the discipline of the signed-in user's employee (as "$userDepartment"), and the reserved where key "exists" is a membership in a member model:
//   { "roles": ["Docs.Reader"], "where": { "exists": { "model": "docs.recipient", "match": { "letter": "id" }, "user": "user", "where": { "role": "Lead" } } } }
// a row is seen when a row of docs.recipient points to it (each match entry: member field = this row's field), names the user in its user field (a user field: the user name) and, with the
// optional where (E2 IB3's rank gate), holds those values. No user, or a member model that is missing at start (Problems), sees no row.
// SCRUM-1310: the object form may also name a grant, a row gate keyed by a right that a named source resolves for the user's roles:
//   "rowAccess": { "default": "none", "rules": [ { "roles": ["SystemAdmin"] } ], "grant": { "field": "profileKey", "source": "staged-import.read" } }
//   "rowAccess": { "default": "none", "rules": [ { "roles": ["SystemAdmin"] } ], "grant": { "field": "batchId", "through": "profileKey", "source": "staged-import.read" } }
// A user also sees a row whose field (or, with through, the field of the row its lookup points to) holds one of the values the source (IRowGrantSource) grants the user. The values
// are asked once per read (BindAsync, in the read gate and the write gate, so the gate and the run decide alike); a type that is not bound sees no granted row (fail closed).
// SCRUM-1324 (G-RA, rows that are confidential to their author, approvers, recipients and referral targets, as the letters): a rule may be for the users who hold a permission instead of
// roles, or for every signed-in user, and a where may compare with the user's id or employee, exclude values, and test a membership in a platform entity's table:
//   "rowAccess": { "default": "none", "rules": [
//     { "roles": ["SystemAdmin"] },
//     { "permission": "Correspondence.Approve" },
//     { "everyone": true, "where": { "registered-by": "$userId" } },
//     { "everyone": true, "where": { "status": { "notIn": ["Draft"] }, "exists": { "entity": "LetterReferral", "match": { "LetterId": "id" }, "employee": "ReferredToEmployeeId" } } } ] }
// "$userId" is the signed-in user's id (AspNetUsers.Id), "$userEmployee" the employee of that user (no user or no employee = no row); { "notIn": [...] } lets a row through whose value is
// not in the list (an empty value passes, as a C# "not contains" did); { "null": false } lets a row through whose value is not empty, { "null": true } one whose value is (SCRUM-1374). An exists names either a model (its user field holds the user name, as before) or, with "entity", a mapped entity of
// the database whose match keys and user column are its property names; the member's user column is one of "user" (the user name), "userId" (the user's id) or "employee" (the user's
// employee id). A permission rule and an entity membership are resolved when the type is bound to the reader (BindAsync, with the read gate's permission check, IDefinitionAccess); a type
// that is not bound lets neither through (fail closed): every read path that serves such a model binds it (record grid, options, aggregate, lookups, form loader, createFrom, search).

/// <summary>
/// One row access rule: the roles it is for, and the condition (field to value, "$user", or { "in": [...] }); no condition = every row. SCRUM-1324 (G-RA): <see cref="Permission"/> makes it
/// a rule for the users who hold that permission, <see cref="Everyone"/> a rule for every signed-in user (then <see cref="Roles"/> is empty).
/// </summary>
public sealed record RowAccessRule(IReadOnlyList<string> Roles, JsonObject? Where)
{
    /// <summary>SCRUM-1324 (G-RA): the permission (Module.Action) whose holders the rule is for; null = a rule of roles.</summary>
    public string? Permission { get; init; }

    /// <summary>SCRUM-1324 (G-RA): the rule is for every signed-in user. Not written when false (the default, as a rule without "everyone" reads), so a described rule of roles stays as it was.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Everyone { get; init; }

    /// <summary>SCRUM-1250 (G3): a lookup field of the type to a model: the rule lets through the rows whose lookup points to a row the user may see by that model's own row access (a child reads what its
    /// parent shows). One level; alone it is the whole rule, with a where both must hold.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public string? From { get; init; }
}

// SCRUM-1250 (wave 2, batch B; P19): a where of a row access rule, of a named gate and of a named condition (RecordGates) also takes
//   "$or": [ { where }, { where } ]                    one of the branches holds (each branch is a where of the same grammar)
//   "work-space.owner-department": "$userDepartment"   a path of one step: the field of the row a lookup to a model points to
//   "candidate": true                                  the user's employee is a selected candidate of the row's open flow task (who may act on it now; SCRUM-1069)
//   "activeEmployee": true                             the user's employee is active (also as a property of a rule and of an exists)
//   "noEmployee": true                                 the user's account belongs to no employee (SCRUM-1415)
// The lookups' target models are read when the type is bound (RowAccessBound.Targets); a path whose target is not bound lets no row through.

/// <summary>
/// SCRUM-1324 (G-RA): what the row access of a type needs from the reader that SQL cannot ask: the permissions of its permission rules that the reader's roles hold, and the tables of its
/// entity memberships (entity name to its table and the bracketed column of each property; null when the entity is not mapped: no row).
/// </summary>
public sealed record RowAccessBound(IReadOnlySet<string> Permissions, IReadOnlyDictionary<string, AdoptedTable?> Entities)
{
    /// <summary>SCRUM-1250 (wave 2, P19): the models the lookups of a path or of a gate's <c>on</c> point to, by key, bound to the reader themselves.</summary>
    public IReadOnlyDictionary<string, RecordType> Targets { get; init; } = new Dictionary<string, RecordType>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (ERP round 1): the roles of the reader, for a gate that asks one (<c>"roles"</c>).</summary>
    public IReadOnlyCollection<string> Roles { get; init; } = [];
}

/// <summary>SCRUM-1310: the grant of a row access: the row's <paramref name="Field"/> (a lookup when <paramref name="Through"/> names a field of its target) and the source of the granted values.</summary>
public sealed record RowAccessGrant(string Field, string Source, string? Through);

/// <summary>SCRUM-1310: a grant bound to one user: the values the source granted, and the target type of a grant through a lookup (null when missing: no row).</summary>
public sealed record RowAccessGranted(IReadOnlyList<string> Values, RecordType? Through);

/// <summary>
/// SCRUM-1310: a source of granted values for a row access grant, registered by name. It answers the values of the grant's field whose rows the roles may see, with the same check the
/// runs over those rows use. It never widens a type that does not name it.
/// </summary>
public interface IRowGrantSource
{
    /// <summary>The name a grant's <c>source</c> uses.</summary>
    string Name { get; }

    /// <summary>The granted values for <paramref name="roles"/>; empty for none. <paramref name="services"/> is the scope of the read.</summary>
    Task<IReadOnlyCollection<string>> GrantedAsync(IServiceProvider services, IReadOnlyCollection<string> roles, CancellationToken ct);
}
