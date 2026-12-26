using System.Globalization;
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

public static class RecordRowAccess
{
    public const int MaxRules = 20;
    public const int MaxInValues = 50;
    public const string User = "$user";
    public const string UserDepartment = "$userDepartment";
    public const string UserDisciplines = "$userDisciplines";
    public const string UserId = "$userId";            // SCRUM-1324 (G-RA)
    public const string UserEmployee = "$userEmployee";  // SCRUM-1324 (G-RA)
    public const string Exists = "exists";
    public const string Or = "$or";                          // SCRUM-1250 (wave 2, P19)
    public const string ActiveEmployee = "activeEmployee";  // SCRUM-1250 (wave 2, P19)
    public const string NoEmployee = "noEmployee";          // SCRUM-1415
    public const string Candidate = "candidate";            // SCRUM-1069
    public const int MaxOr = 6;
    public const int MaxMatch = 3;
    public const int MaxGrantValues = 500;

    /// <summary>SCRUM-1032: the rules of the array form, or the "rules" of the object form.</summary>
    private static JsonNode? RulesNode(JsonNode? node) => node is JsonObject o ? o["rules"] : node;

    /// <summary>SCRUM-1032: whether a role that no rule names sees every row (object form with "default": "all").</summary>
    public static bool DefaultAll(JsonNode? node) => node is JsonObject o && EntityJson.Str(o["default"]) is "all";

    /// <summary>The rules of a valid <c>rowAccess</c> node; null when the record type declares none.</summary>
    public static IReadOnlyList<RowAccessRule>? Parse(JsonNode? node)
        => RulesNode(node) is JsonArray rules
            ? rules.OfType<JsonObject>().Select(r => new RowAccessRule(EntityJson.Names(r["roles"]).ToList(), WhereOf(r))
                { Permission = EntityJson.Str(r["permission"]), Everyone = r["everyone"] is JsonValue ev && ev.TryGetValue<bool>(out var every) && every, From = EntityJson.Str(r["from"]) }).ToList()   // SCRUM-1324 (G-RA)
            : null;

    /// <summary>SCRUM-1310: the grant of the object form (<c>{ field, source, through }</c>), or null.</summary>
    /// <summary>SCRUM-1250 (wave 2, P19): the where of a rule; a rule's own <c>activeEmployee</c> is one more entry of it.</summary>
    private static JsonObject? WhereOf(JsonObject rule)
    {
        var where = rule["where"] is JsonObject w ? (JsonObject)w.DeepClone() : null;
        if (rule[ActiveEmployee] is JsonValue v && v.TryGetValue<bool>(out var active) && active) (where ??= [])[ActiveEmployee] = true;
        return where;
    }

    /// <summary>SCRUM-1250 (wave 2, P19): every where inside <paramref name="where"/>: itself and the branches of its <c>$or</c>, at any depth.</summary>
    public static IEnumerable<JsonObject> Branches(JsonObject? where)
    {
        if (where is null) yield break;
        yield return where;
        foreach (var branch in (where[Or] as JsonArray ?? []).OfType<JsonObject>())
            foreach (var inner in Branches(branch)) yield return inner;
    }

    /// <summary>SCRUM-1069: the condition "the user's employee is a selected candidate of the row's open flow task" (no user, no employee or no task: false).</summary>
    public static string CandidateCondition(RecordType type, string? userName, Func<object?, string> param)
        => userName is null || !RecordSql.IsModelKey(type.FlowKey, out var module, out var model) ? "1 = 0"
            : $"EXISTS (SELECT 1 FROM [admin].[workflow-task] c_t INNER JOIN [admin].[workflow-candidate] c_c ON c_c.[task] = c_t.[id] INNER JOIN [AspNetUsers] c_u ON c_u.[EmployeeId] = c_c.[employee] WHERE c_t.[module] = {param(module)} AND c_t.[model] = {param(model)} AND c_t.[record] = {RecordSql.Sys(type, "id")} AND c_t.[closed-at] IS NULL AND c_c.[selected] = 1 AND c_u.[UserName] = {param(userName)})";

    /// <summary>SCRUM-1250 (wave 2, P19): the condition "the user's employee is active" (no user or no employee: false).</summary>
    public static string ActiveEmployeeCondition(string? userName, Func<object?, string> param)
        => userName is null ? "1 = 0"
            : $"EXISTS (SELECT 1 FROM [AspNetUsers] a_au INNER JOIN [Employees] a_ae ON a_ae.[EmployeeId] = a_au.[EmployeeId] WHERE a_au.[UserName] = {param(userName)} AND a_ae.[IsActive] = 1)";

    /// <summary>SCRUM-1415: the condition "the user's account belongs to no employee" (no user: false).</summary>
    public static string NoEmployeeCondition(string? userName, Func<object?, string> param)
        => userName is null ? "1 = 0" : $"EXISTS (SELECT 1 FROM [AspNetUsers] n_u WHERE n_u.[UserName] = {param(userName)} AND n_u.[EmployeeId] IS NULL)";

    /// <summary>SCRUM-1415: <paramref name="type"/> with the row access <paramref name="access"/> in place of its own, not bound to a reader yet.</summary>
    public static RecordType With(RecordType type, JsonObject access)
        => type with { RowAccess = Parse(access), RowAccessDefaultAll = DefaultAll(access), RowGrant = ParseGrant(access), RowGranted = null, RowBound = null };

    /// <summary>
    /// SCRUM-1250 (wave 2, P19): the SQL of one where on the rows of <paramref name="type"/>, with the grammar and the code of the row access rules (<see cref="Condition"/>): the where is
    /// read as the one rule of every user. An empty where holds for every row.
    /// </summary>
    public static string WhereCondition(RecordType type, JsonObject? where, string? userName, Func<object?, string> param)
        => where is null || where.Count == 0 ? "1 = 1"
            : Condition(type with { RowAccess = [new RowAccessRule([], where) { Everyone = true }], RowAccessDefaultAll = false, RowGrant = null }, [], userName, param) ?? "1 = 1";

    /// <summary>SCRUM-1250 (wave 2, P19): one of the branches of a <c>$or</c> holds; no valid branch lets no row through.</summary>
    private static string OrCondition(RecordType type, JsonNode? value, string? userName, Func<object?, string> param)
        => value is JsonArray { Count: > 0 } branches && branches.All(b => b is JsonObject { Count: > 0 })
            ? "(" + string.Join(" OR ", branches.Select(b => WhereCondition(type, (JsonObject)b!, userName, param))) + ")"
            : "1 = 0";

    /// <summary>SCRUM-1250 (wave 2, P19): <c>lookup.field: value</c>, the row the lookup points to holds the value (the target is bound; else no row).</summary>
    private static string PathCondition(RecordType type, string path, JsonNode? value, string? userName, Func<object?, string> param)
    {
        var parts = path.Split('.');
        if (parts.Length is < 2 or > RecordPathHops.MaxParts || type.Field(parts[0]) is not { Type: "lookup", Target: { } targetKey } || type.RowBound?.Targets.GetValueOrDefault(targetKey) is not { } target || target.Key == type.Key) return "1 = 0";
        var inner = WhereCondition(target, new JsonObject { [string.Join('.', parts[1..])] = value?.DeepClone() }, userName, param);   // SCRUM-1250 (ERP round 1): lookup.lookup.field asks the next model the same way
        return $"{RecordSql.Column(type, parts[0])} IN (SELECT {RecordSql.Sys(target, "id")} FROM {RecordSql.Quoted(target.Key)} WHERE {inner})";
    }

    public static RowAccessGrant? ParseGrant(JsonNode? node)
        => node is JsonObject o && o["grant"] is JsonObject g && EntityJson.Str(g["field"]) is { } field && EntityJson.Str(g["source"]) is { } source
            ? new RowAccessGrant(field, source, EntityJson.Str(g["through"]))
            : null;

    /// <summary>The definition check of <c>rowAccess</c>; <paramref name="type"/> is the record type parsed from the same payload (its fields and system columns).</summary>
    public static void Validate(JsonNode? node, RecordType type, List<DefinitionFieldError> errors, string root = "/rowAccess")
    {
        if (node is null) return;
        if (node is JsonObject form)   // SCRUM-1032: { "default": "none" | "all", "rules": [ ... ] }
        {
            foreach (var p in form) if (!CatalogInputs.Of("rowAccess").Contains(p.Key)) errors.Add(new($"{root}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of rowAccess."));
            if (form["default"] is { } d && EntityJson.Str(d) is not ("none" or "all")) errors.Add(new($"{root}/default", "wrong-type", "Def_Err_Type", "default is \"none\" or \"all\"."));
            if (form["grant"] is { } grantNode) ValidateGrant(grantNode, type, $"{root}/grant", errors);   // SCRUM-1310
            root += "/rules";
        }
        if (RulesNode(node) is not JsonArray rules || rules.Count == 0) { errors.Add(new(root, "wrong-type", "Def_Err_Type", "rowAccess is a list of rules { roles, where }, or { default, rules }.")); return; }
        if (rules.Count > MaxRules) errors.Add(new(root, "too-many", "Def_Err_Range", $"rowAccess has at most {MaxRules} rules."));
        for (var i = 0; i < rules.Count; i++)
        {
            var at = $"{root}/{i}";
            if (rules[i] is not JsonObject rule) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A rule is { roles, where }.")); continue; }
            foreach (var p in rule) if (!CatalogInputs.Of("rowAccess.rule").Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a row access rule."));
            if (rule["from"] is { } fromNode && !(EntityJson.Str(fromNode) is { } fromName && RecordFields.Of(type, fromName) is { Type: "lookup", Target: { } fromTarget } && fromTarget != type.Key && Slug.TryParseKey(SlugKinds.Model, fromTarget, out _, out _, out _)))
                errors.Add(new($"{at}/from", "wrong-type", "Def_Err_Type", "from names a lookup field of this record to another model: the rows whose lookup points to a row the user may see there."));   // SCRUM-1250 (G3)
            // SCRUM-1324 (G-RA): a rule is for roles, for the holders of one permission, or for every signed-in user: exactly one of the three
            var forWhom = (rule["roles"] is null ? 0 : 1) + (rule["permission"] is null ? 0 : 1) + (rule["everyone"] is null ? 0 : 1);
            if (forWhom > 1) errors.Add(new(at, "wrong-type", "Def_Err_Type", "A rule names one of roles, permission or everyone."));
            if (rule["permission"] is { } permissionNode)
            {
                if (EntityJson.Str(permissionNode) is not { } permission || !RecordSql.Permission.IsMatch(permission))
                    errors.Add(new($"{at}/permission", "wrong-type", "Def_Err_Type", "permission is a permission name (Module.Action)."));
            }
            else if (rule["everyone"] is { } everyoneNode)
            {
                if (everyoneNode is not JsonValue ev || !ev.TryGetValue<bool>(out var every) || !every)
                    errors.Add(new($"{at}/everyone", "wrong-type", "Def_Err_Type", "everyone is true: the rule is for every signed-in user."));
            }
            else if (rule["roles"] is not JsonArray roles || roles.Count == 0 || roles.Any(r => string.IsNullOrWhiteSpace(EntityJson.Str(r))))
                errors.Add(new($"{at}/roles", "required", "Def_Err_Required", "roles is a list of role names."));
            if (rule["where"] is null) continue;
            if (rule["where"] is not JsonObject where) { errors.Add(new($"{at}/where", "wrong-type", "Def_Err_Type", "where is an object: field to value.")); continue; }
            foreach (var (name, value) in where)
            {
                if (name == Exists) { ValidateExists(value, type, $"{at}/where/{Exists}", errors); continue; }   // SCRUM-1302 (E1-A2)
                if (ValidateMore(name, value, type, $"{at}/where/{name}", errors)) continue;   // SCRUM-1250 (wave 2, P19): $or, activeEmployee, a path
                if (RecordFields.Of(type, name) is not { } field) { errors.Add(new($"{at}/where/{name}", "unknown-field", "Def_Err_UnknownField", $"'{name}' is not a field of the record type.")); continue; }
                if (EntityJson.Str(value) is UserDepartment or UserDisciplines or UserId or UserEmployee)   // SCRUM-1032: a department id; SCRUM-1302: a discipline id; SCRUM-1324: a user or employee id
                {
                    if (field.Type is not ("lookup" or "number")) errors.Add(new($"{at}/where/{name}", "wrong-type", "Def_Err_Type", $"{EntityJson.Str(value)} fits a lookup or number field that holds an id."));
                    continue;
                }
                if (IsEmptyTest(value) is not null) continue;
                foreach (var v in Values(value))
                    if (v is JsonObject or JsonArray || (EntityJson.Str(v) is not User && v is not null && RecordValues.Convert(field, EntityJson.Str(v) ?? v.ToJsonString(), null) is EntityJson.NotConvertible))
                        errors.Add(new($"{at}/where/{name}", "wrong-type", "Def_Err_Type", "A value is a value of the field, \"$user\", \"$userId\", \"$userEmployee\", \"$userDepartment\", \"$userDisciplines\", null, { \"in\": [ ... ] }, { \"notIn\": [ ... ] } or { \"null\": true | false }."));
                if (value is JsonObject o && (o.Count != 1 || (o["in"] ?? o["notIn"]) is not JsonArray list || list.Count is 0 or > MaxInValues))
                    errors.Add(new($"{at}/where/{name}", "wrong-type", "Def_Err_Type", $"An in list is {{ \"in\": [ 1 to {MaxInValues} values ] }} or {{ \"notIn\": [ 1 to {MaxInValues} values ] }}; an empty test is {{ \"null\": true | false }}."));
            }
        }
    }

    /// <summary>
    /// SCRUM-1310: the check of a grant: <c>field</c> a field of the type, <c>source</c> the name of a grant source (lowercase slugs joined by dots), and the optional <c>through</c> a field
    /// name of the target of <c>field</c>, which is then a lookup. Whether the target has that field is checked when the grant is bound (missing = no row).
    /// </summary>
    /// <summary>
    /// SCRUM-1250 (wave 2, P19): the check of one where at <paramref name="at"/> (a gate's, a condition's, a branch of a <c>$or</c>), by the check of the row access rules itself:
    /// the where is checked as the one rule of every user and the pointers are moved to <paramref name="at"/>.
    /// </summary>
    public static void ValidateWhere(JsonNode? where, RecordType type, string at, List<DefinitionFieldError> errors)
    {
        if (where is not JsonObject w || w.Count == 0) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A where is an object: field to value.")); return; }
        var found = new List<DefinitionFieldError>();
        Validate(new JsonArray(new JsonObject { ["everyone"] = true, ["where"] = w.DeepClone() }), type, found);
        errors.AddRange(found.Select(e => e with { Pointer = at + (e.Pointer.StartsWith("/rowAccess/0/where", StringComparison.Ordinal) ? e.Pointer["/rowAccess/0/where".Length..] : "") }));
    }

    /// <summary>SCRUM-1250 (wave 2, P19): the check of a where entry that is a <c>$or</c>, an <c>activeEmployee</c> or a path; false when the entry is none of them.</summary>
    private static bool ValidateMore(string name, JsonNode? value, RecordType type, string at, List<DefinitionFieldError> errors)
    {
        if (name == Or)
        {
            if (value is not JsonArray branches || branches.Count is < 2 or > MaxOr) errors.Add(new(at, "wrong-type", "Def_Err_Type", $"$or is a list of 2 to {MaxOr} wheres."));
            else for (var i = 0; i < branches.Count; i++) ValidateWhere(branches[i], type, $"{at}/{i}", errors);
            return true;
        }
        if (name == ActiveEmployee)
        {
            if (value is not JsonValue v || !v.TryGetValue<bool>(out var active) || !active) errors.Add(new(at, "wrong-type", "Def_Err_Type", "activeEmployee is true: the user's employee is active."));
            return true;
        }
        if (name == NoEmployee)   // SCRUM-1415
        {
            if (value is not JsonValue n || !n.TryGetValue<bool>(out var none) || !none) errors.Add(new(at, "wrong-type", "Def_Err_Type", "noEmployee is true: the user's account belongs to no employee."));
            return true;
        }
        if (name == Candidate)   // SCRUM-1069
        {
            if (value is not JsonValue c || !c.TryGetValue<bool>(out var candidate) || !candidate || !type.IsModel) errors.Add(new(at, "wrong-type", "Def_Err_Type", "candidate is true: the user is a selected candidate of the record's open flow task (a model's rows only)."));
            return true;
        }
        if (!name.Contains('.')) return false;
        var parts = name.Split('.');
        if (parts.Length is < 2 or > RecordPathHops.MaxParts || !parts.Skip(1).All(part => Slug.IsValid(part)) || RecordFields.Of(type, parts[0]) is not { Type: "lookup", Target: { } target } || !Slug.TryParseKey(SlugKinds.Model, target, out _, out _, out _))
            errors.Add(new(at, "unknown-field", "Def_Err_UnknownField", "A path is lookup.field (or lookup.lookup.field, up to three lookups): a lookup of this record to a model, then a field of that model."));
        else if (value is JsonObject or JsonArray && IsEmptyTest(value) is null && !(value is JsonObject o && o.Count == 1 && (o["in"] ?? o["notIn"]) is JsonArray))
            errors.Add(new(at, "wrong-type", "Def_Err_Type", "The value of a path is a value of the target's field, a $user value, null, { \"in\": [ ... ] }, { \"notIn\": [ ... ] } or { \"null\": true | false }."));
        return true;
    }

    private static void ValidateGrant(JsonNode node, RecordType type, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject grant) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "grant is { field, source, through }.")); return; }
        foreach (var p in grant) if (!CatalogInputs.Of("rowAccess.grant").Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of grant."));
        var granted = RecordFields.Of(type, EntityJson.Str(grant["field"]));
        if (granted is null) errors.Add(new($"{at}/field", "unknown-field", "Def_Err_UnknownField", "field is a field of the record type."));
        if (EntityJson.Str(grant["source"]) is not { Length: > 0 } source || !source.Split('.').All(Slug.IsValid))
            errors.Add(new($"{at}/source", "required", "Def_Err_Required", "source names a grant source (lowercase slugs joined by dots)."));
        if (grant["through"] is { } through && (!RecordSql.IsName(EntityJson.Str(through)) || granted is not { Type: "lookup" }))
            errors.Add(new($"{at}/through", "wrong-type", "Def_Err_Type", "through names a field of the target of field, which is then a lookup."));
    }

    /// <summary>
    /// SCRUM-1302 (E1-A2): the check of an <c>exists</c> membership: <c>model</c> a model key m.y, <c>match</c> 1 to 3 entries member field (a slug) to a field of this type, <c>user</c> the
    /// member's user field, and an optional <c>where</c> of member fields (slugs) to plain values. Whether m.y has these fields is checked at start (<see cref="Problems"/>).
    /// </summary>
    private static void ValidateExists(JsonNode? node, RecordType type, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject e) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "exists is { model, match, user, where }.")); return; }
        foreach (var p in e) if (!CatalogInputs.Of("exists").Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of exists."));
        // SCRUM-1324 (G-RA): the member is a model (slug names) or a mapped entity of the database (property names, checked when the type is bound: a missing one gives no row)
        var entity = e["entity"] is not null;
        bool IsMemberName(string? name) => entity ? RecordSql.FieldName.IsMatch(name ?? "") || IsPropertyName(name) : Slug.IsValid(name);
        if (entity == e["model"] is not null) errors.Add(new($"{at}/model", "required", "Def_Err_Required", "exists names the member model as module.model, or a platform entity as entity."));
        else if (entity ? !IsPropertyName(EntityJson.Str(e["entity"])) : !Slug.TryParseKey(SlugKinds.Model, EntityJson.Str(e["model"]), out _, out _, out _))
            errors.Add(new($"{at}/{(entity ? "entity" : "model")}", "required", "Def_Err_Required", entity ? "entity names a platform entity (its class name)." : "model names the member model as module.model."));
        if (e["match"] is not JsonObject match || match.Count is 0 or > MaxMatch) errors.Add(new($"{at}/match", "wrong-type", "Def_Err_Type", $"match is 1 to {MaxMatch} entries {{ member field: field of this record }}."));
        else
            foreach (var (member, own) in match)
                if (!IsMemberName(member) || RecordFields.Of(type, EntityJson.Str(own)) is null) errors.Add(new($"{at}/match/{member}", "unknown-field", "Def_Err_UnknownField", "A match entry is { member field: field of this record }."));
        var userKeys = new[] { "user", "userId", "employee" }.Where(k => e[k] is not null).ToList();
        // SCRUM-1250 (wave 2): a membership may name no user field when a where value is a user word ($userDepartment, $userEmployee, $userId): the member row is then picked by the user's own value
        var userWords = (e["where"] as JsonObject ?? []).Any(w => EntityJson.Str(w.Value) is { } text && UserWords.Contains(text));
        if (userKeys.Count > 1 || userKeys.Count == 0 && !userWords || userKeys.Count == 1 && !IsMemberName(EntityJson.Str(e[userKeys[0]])))
            errors.Add(new($"{at}/user", "required", "Def_Err_Required", "One of user (the user name), userId or employee names the member's user field."));
        if (e["where"] is { } whereNode && (whereNode is not JsonObject memberWhere || memberWhere.Any(w => !IsMemberName(w.Key) || w.Value is JsonObject or JsonArray)))
            errors.Add(new($"{at}/where", "wrong-type", "Def_Err_Type", "where is { member field: value }."));
    }

    /// <summary>SCRUM-1250 (wave 2): the user words a membership's where may hold: the value is the signed-in user's employee, id or department.</summary>
    public static readonly IReadOnlyCollection<string> UserWords = ["$userEmployee", "$userId", "$userDepartment"];

    /// <summary>SCRUM-1324 (G-RA): a C# property or class name (letters and digits, a letter first, at most 64).</summary>
    private static bool IsPropertyName(string? name) => name is { Length: > 0 and <= 64 } && char.IsAsciiLetter(name[0]) && name.All(char.IsAsciiLetterOrDigit);

    /// <summary>
    /// SCRUM-1302 (E1-A2): the start check of the memberships of <paramref name="type"/>'s row access: the member model exists among <paramref name="types"/> and has the match, user and where
    /// fields (a missing one would give no row; it is reported, not hidden).
    /// </summary>
    public static IEnumerable<string> Problems(RecordType type, IReadOnlyDictionary<string, RecordType> types)
    {
        foreach (var rule in type.RowAccess ?? [])
        {
            if (rule.Where?[Exists] is not JsonObject e || e["entity"] is not null) continue;   // SCRUM-1324: an entity membership is resolved when bound
            var modelKey = EntityJson.Str(e["model"]) ?? "";
            if (!types.TryGetValue(modelKey, out var member)) { yield return $"{(type.IsModel ? "model" : "record-type")} {type.Key}: rowAccess exists names '{modelKey}', which is not a model."; continue; }
            var names = (e["match"] as JsonObject ?? []).Select(m => m.Key).Append(EntityJson.Str(e["user"] ?? e["userId"] ?? e["employee"]) ?? "").Where(n => n != "").Concat((e["where"] as JsonObject ?? []).Select(w => w.Key));
            foreach (var name in names.Where(n => RecordFields.Of(member, n) is null).Distinct(StringComparer.Ordinal))
                yield return $"{(type.IsModel ? "model" : "record-type")} {type.Key}: rowAccess exists: '{name}' is not a field of {modelKey}.";
        }
    }

    /// <summary>
    /// SCRUM-1302 (E1-A2; E2 IB3's rank gate builds its membership with it): the SQL condition of an <c>exists</c> membership on rows of <paramref name="type"/> read from its own table (no
    /// alias): a row of the member model matches the row, names <paramref name="userName"/> in its user field and holds the <c>where</c> values. "1 = 0" without a user or for a membership
    /// that does not check (fail closed).
    /// </summary>
    public static string ExistsCondition(RecordType type, JsonObject? exists, string? userName, Func<object?, string> param, Func<string, string?>? own = null)
    {
        if (userName is null || exists is null || exists["match"] is not JsonObject { Count: > 0 } match) return "1 = 0";
        // SCRUM-1324 (G-RA): the member's user column holds the user name (user), the user's id (userId) or the user's employee id (employee)
        var (userKey, user) = exists["user"] is { } u0 ? ("user", EntityJson.Str(u0)) : exists["userId"] is { } u1 ? ("userId", EntityJson.Str(u1)) : exists["employee"] is { } u2 ? ("employee", EntityJson.Str(u2)) : ("none", "");
        if (user is null || userKey == "none" && !(exists["where"] as JsonObject ?? []).Any(w => EntityJson.Str(w.Value) is { } word && UserWords.Contains(word))) return "1 = 0";
        string table;
        Func<string, string?> memberColumn;
        if (EntityJson.Str(exists["entity"]) is { } entityName)   // SCRUM-1324 (G-RA): a mapped entity's table, resolved when the type was bound (not bound or not mapped: no row)
        {
            if (type.RowBound?.Entities.GetValueOrDefault(entityName) is not { } entityTable) return "1 = 0";
            table = entityTable.Table;
            memberColumn = name => IsPropertyName(name) ? entityTable.Columns.GetValueOrDefault(name) : null;
        }
        else
        {
            if (EntityJson.Str(exists["model"]) is not { } modelKey || !Slug.TryParseKey(SlugKinds.Model, modelKey, out _, out _, out _)) return "1 = 0";
            table = RecordSql.Quoted(modelKey);
            var adopted = ModelAdoptions.TableOf(modelKey);   // SCRUM-1324: an adopted member model reads the entity's columns
            memberColumn = name => !Slug.IsValid(name) ? null : adopted is not null ? adopted.Columns.GetValueOrDefault(name) : ModelSql.Name(name);
        }
        var conditions = new List<string>();
        foreach (var (member, ownNode) in match)
        {
            if (memberColumn(member) is not { } memberCol || EntityJson.Str(ownNode) is not { } ownName || RecordFields.Of(type, ownName) is null) return "1 = 0";
            // SCRUM-1250 (wave 2, P19): own gives the SQL of this record's side (a posted value of a create gate); null there lets no row through
            if (own is not null && own(ownName) is null) return "1 = 0";
            conditions.Add($"a_m.{memberCol} = {own?.Invoke(ownName) ?? RecordSql.Quoted(type.Key) + "." + RecordSql.Column(type, ownName)}");
        }
        var userCol = userKey == "none" ? "" : memberColumn(user);
        if (userCol is null) return "1 = 0";
        if (userKey != "none") conditions.Add(userKey switch
        {
            "userId" => $"a_m.{userCol} IN (SELECT a_u.[Id] FROM [AspNetUsers] a_u WHERE a_u.[UserName] = {param(userName)})",
            "employee" => $"a_m.{userCol} IN (SELECT a_u.[EmployeeId] FROM [AspNetUsers] a_u WHERE a_u.[UserName] = {param(userName)} AND a_u.[EmployeeId] IS NOT NULL)",
            _ => $"a_m.{userCol} = {param(userName)}",
        });
        foreach (var (member, value) in exists["where"] as JsonObject ?? [])
        {
            if (memberColumn(member) is not { } whereCol || value is JsonObject or JsonArray) return "1 = 0";
            if (EntityJson.Str(value) is { } word && UserWords.Contains(word))   // SCRUM-1250 (wave 2): the member field equals the signed-in user's employee, id or department
            {
                conditions.Add($"a_m.{whereCol} = " + word switch
                {
                    "$userId" => $"(SELECT a_u.[Id] FROM [AspNetUsers] a_u WHERE a_u.[UserName] = {param(userName)})",
                    "$userEmployee" => $"(SELECT a_u.[EmployeeId] FROM [AspNetUsers] a_u WHERE a_u.[UserName] = {param(userName)})",
                    _ => $"(SELECT a_e.[DepartmentId] FROM [AspNetUsers] a_u JOIN [Employees] a_e ON a_e.[EmployeeId] = a_u.[EmployeeId] WHERE a_u.[UserName] = {param(userName)})",
                });
                continue;
            }
            object? plain = value is JsonValue v ? (v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<decimal>(out var d) ? d : EntityJson.Str(v)) : null;
            conditions.Add(plain is null ? $"a_m.{whereCol} IS NULL" : $"a_m.{whereCol} = {param(plain)}");
        }
        if (exists[ActiveEmployee] is JsonValue aev && aev.TryGetValue<bool>(out var activeOnly) && activeOnly) conditions.Add(ActiveEmployeeCondition(userName, param));   // SCRUM-1250 (wave 2, P19)
        return $"EXISTS (SELECT 1 FROM {table} a_m WHERE {string.Join(" AND ", conditions)})";
    }

    private static IEnumerable<JsonNode?> Values(JsonNode? value) => value is JsonObject o && (o["in"] ?? o["notIn"]) is JsonArray list ? list.ToList() : value is JsonObject ? new List<JsonNode?>() : new List<JsonNode?> { value };   // not a JsonArray: a node keeps its one parent; SCRUM-1324: or a notIn list

    /// <summary>SCRUM-1324 (G-RA): whether a where value is <c>{ "notIn": [...] }</c>.</summary>
    private static bool IsNotIn(JsonNode? value) => value is JsonObject o && o["notIn"] is JsonArray;

    /// <summary>SCRUM-1374: the value of <c>{ "null": true | false }</c>, the field is empty or not; null for any other where value.</summary>
    private static bool? IsEmptyTest(JsonNode? value) => value is JsonObject { Count: 1 } o && o["null"] is JsonValue v && v.TryGetValue<bool>(out var empty) ? empty : null;

    /// <summary>
    /// The SQL condition of the rows the user may see, or null when the user may see every row (no rowAccess, or a rule without where). "1 = 0" when no rule is for the user's roles or a value does not
    /// fit its field (fail closed). <paramref name="param"/> adds a parameter and gives its name.
    /// </summary>
    public static string? Condition(RecordType type, IReadOnlyCollection<string> roles, string? userName, Func<object?, string> param)
    {
        if (type.RowAccess is not { } rules) return null;
        var mine = rules.Where(r => IsFor(type, r, roles)).ToList();
        if (mine.Count == 0) return type.RowAccessDefaultAll ? null : GrantCondition(type, param) ?? "1 = 0";   // SCRUM-1032: default all opens every row; SCRUM-1310: else the granted rows
        if (mine.Any(r => (r.Where is null || r.Where.Count == 0) && r.From is null)) return null;
        var any = new List<string>();
        foreach (var rule in mine)
        {
            var all = new List<string>();
            if (rule.From is { } from) all.Add(FromCondition(type, from, roles, userName, param));   // SCRUM-1250 (G3)
            foreach (var (name, value) in rule.Where ?? [])
            {
                if (name == Exists) { all.Add(ExistsCondition(type, value as JsonObject, userName, param)); continue; }   // SCRUM-1302 (E1-A2): a membership
                // SCRUM-1250 (wave 2, P19): one of several wheres, the user's active employee, the field of a looked-up row
                if (name == Or) { all.Add(OrCondition(type, value, userName, param)); continue; }
                if (name == ActiveEmployee) { all.Add(ActiveEmployeeCondition(userName, param)); continue; }
                if (name == NoEmployee) { all.Add(NoEmployeeCondition(userName, param)); continue; }   // SCRUM-1415
                if (name == Candidate) { all.Add(CandidateCondition(type, userName, param)); continue; }   // SCRUM-1069
                if (name.Contains('.')) { all.Add(PathCondition(type, name, value, userName, param)); continue; }
                var field = RecordFields.Of(type, name);
                if (field is null) { all.Add("1 = 0"); continue; }
                var column = RecordSql.Column(type, name);
                if (value is null) { all.Add(column + " IS NULL"); continue; }
                if (IsEmptyTest(value) is { } empty) { all.Add(column + (empty ? " IS NULL" : " IS NOT NULL")); continue; }   // SCRUM-1374
                if (EntityJson.Str(value) is UserDepartment)   // SCRUM-1032: the department of the user's employee; no user or no employee = no row
                {
                    all.Add(userName is null ? "1 = 0"
                        : $"{column} IN (SELECT e.[DepartmentId] FROM [Employees] e INNER JOIN [AspNetUsers] u ON u.[EmployeeId] = e.[EmployeeId] WHERE u.[UserName] = {param(userName)})");
                    continue;
                }
                if (EntityJson.Str(value) is UserDisciplines)   // SCRUM-1302 (E1-A2): the discipline of the user's employee; no user or no employee = no row
                {
                    all.Add(userName is null ? "1 = 0"
                        : $"{column} IN (SELECT e.[DisciplineId] FROM [Employees] e INNER JOIN [AspNetUsers] u ON u.[EmployeeId] = e.[EmployeeId] WHERE u.[UserName] = {param(userName)})");
                    continue;
                }
                if (EntityJson.Str(value) is UserId or UserEmployee)   // SCRUM-1324 (G-RA): the user's id, or the user's employee; no user or no employee = no row
                {
                    var userColumn = EntityJson.Str(value) is UserId ? "[Id]" : "[EmployeeId]";
                    all.Add(userName is null ? "1 = 0"
                        : $"{column} IN (SELECT u.{userColumn} FROM [AspNetUsers] u WHERE u.[UserName] = {param(userName)} AND u.{userColumn} IS NOT NULL)");
                    continue;
                }
                var converted = new List<object?>();
                foreach (var v in Values(value))
                {
                    var text = EntityJson.Str(v) is User ? userName : EntityJson.Str(v) ?? v?.ToJsonString();
                    var c = text is null ? null : RecordValues.Convert(field, text, userName);
                    converted.Add(c);
                }
                if (converted.Count == 0 || converted.Any(c => c is null or EntityJson.NotConvertible)) { all.Add("1 = 0"); continue; }   // "$user" of no user, or a value that does not fit
                if (IsNotIn(value)) { all.Add($"({column} IS NULL OR {column} NOT IN ({string.Join(", ", converted.Select(param))}))"); continue; }   // SCRUM-1324 (G-RA)
                all.Add(converted.Count == 1 && value is not JsonObject ? $"{column} = {param(converted[0])}" : $"{column} IN ({string.Join(", ", converted.Select(param))})");
            }
            any.Add("(" + string.Join(" AND ", all) + ")");
        }
        if (GrantCondition(type, param) is { } granted) any.Add(granted);   // SCRUM-1310: or a granted row
        return "(" + string.Join(" OR ", any) + ")";
    }

    /// <summary>SCRUM-1250 (G3): the lookup <paramref name="from"/> points to a row the user may see by the target's own row access (the target is bound with the type; else no row).</summary>
    private static string FromCondition(RecordType type, string from, IReadOnlyCollection<string> roles, string? userName, Func<object?, string> param)
    {
        if (type.Field(from) is not { Type: "lookup", Target: { } targetKey } || type.RowBound?.Targets.GetValueOrDefault(targetKey) is not { } target || target.Key == type.Key) return "1 = 0";
        var inner = Condition(target, roles, userName, param);
        return $"{RecordSql.Column(type, from)} IN (SELECT {RecordSql.Sys(target, "id")} FROM {RecordSql.Quoted(target.Key)}{(inner is null ? "" : " WHERE " + inner)})";
    }

    /// <summary>
    /// SCRUM-1310: the condition of the rows the grant of <paramref name="type"/> lets the bound user see, or null when the type names no grant. "1 = 0" when the type is not bound to the user
    /// (<see cref="BindAsync"/>), nothing is granted, or a field or the lookup's target is missing (fail closed).
    /// </summary>
    private static string? GrantCondition(RecordType type, Func<object?, string> param)
    {
        if (type.RowGrant is not { } grant) return null;
        if (type.RowGranted is not { Values.Count: > 0 } granted || RecordFields.Of(type, grant.Field) is not { } field) return "1 = 0";
        var on = type;
        var compared = field;
        if (grant.Through is not null)
        {
            if (field.Type != "lookup" || granted.Through is not { } target || RecordFields.Of(target, grant.Through) is not { } throughField) return "1 = 0";
            on = target;
            compared = throughField;
        }
        var values = granted.Values.Select(v => RecordValues.Convert(compared, v, null)).Where(v => v is not null and not EntityJson.NotConvertible).ToList();
        if (values.Count == 0) return "1 = 0";
        var inList = string.Join(", ", values.Select(param));
        var column = RecordSql.Column(type, grant.Field);
        return ReferenceEquals(on, type)
            ? $"({column} IN ({inList}))"
            : $"({column} IN (SELECT g_t.{RecordSql.Sys(on, "id")} FROM {RecordSql.Quoted(on.Key)} g_t WHERE g_t.{RecordSql.Column(on, grant.Through!)} IN ({inList})))";
    }

    /// <summary>
    /// SCRUM-1310: <paramref name="type"/> bound to the user: when its row access names a grant, the values its source grants <paramref name="roles"/> (at most <see cref="MaxGrantValues"/>)
    /// and the target of a grant through a lookup. A type without a grant, or one already bound, comes back as it is. An unknown source grants nothing (no row).
    /// </summary>
    public static async Task<RecordType> BindAsync(IServiceProvider services, RecordType type, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        type = await BindRulesAsync(services, type, roles, ct);   // SCRUM-1324 (G-RA)
        if (type.RowGrant is not { } grant || type.RowGranted is not null) return type;
        var source = services.GetServices<IRowGrantSource>().FirstOrDefault(s => string.Equals(s.Name, grant.Source, StringComparison.Ordinal));
        var values = source is null ? new List<string>() : (await source.GrantedAsync(services, roles, ct)).Distinct(StringComparer.Ordinal).Take(MaxGrantValues).ToList();
        RecordType? through = null;
        if (grant.Through is not null && RecordFields.Of(type, grant.Field) is { Type: "lookup", Target: { } target })
            through = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(target, ct);
        return type with { RowGranted = new RowAccessGranted(values, through) };
    }

    /// <summary>
    /// SCRUM-1310: whether the row access can show the user any row: false only for a bound type with a grant when no rule is for the user's roles, the type does not open every row, and
    /// nothing is granted. The read gate refuses then, so a data source over the type is closed, not empty.
    /// </summary>
    public static bool Reaches(RecordType type, IReadOnlyCollection<string> roles) => type.RowGrant is null || Opens(type, roles);

    /// <summary>Whether the row access of a bound type has anything for these roles: no rule at all, every row, a granted value, or a rule that is for them. Without it a list is always empty for them.</summary>
    public static bool Opens(RecordType type, IReadOnlyCollection<string> roles)
        => type is { RowAccess: null, RowGrant: null } || type.RowAccessDefaultAll || type.RowGranted is { Values.Count: > 0 } || (type.RowAccess ?? []).Any(r => IsFor(type, r, roles));

    /// <summary>
    /// SCRUM-1324 (G-RA): whether <paramref name="rule"/> is for a user with <paramref name="roles"/>: one of its roles, every signed-in user, or a holder of its permission as bound
    /// (<see cref="BindRulesAsync"/>; a type that is not bound holds none, so the rule is for nobody: fail closed).
    /// </summary>
    public static bool IsFor(RecordType type, RowAccessRule rule, IReadOnlyCollection<string> roles)
        => rule.Everyone
           || (rule.Permission is { } permission ? type.RowBound?.Permissions.Contains(permission) == true : rule.Roles.Any(role => roles.Contains(role, StringComparer.OrdinalIgnoreCase)));

    /// <summary>
    /// SCRUM-1324 (G-RA): <paramref name="type"/> bound to the reader for its permission rules (each asked with the read gate's check, <see cref="IDefinitionAccess.CanOpenAsync(string?, IReadOnlyCollection{string}, CancellationToken)"/>)
    /// and its entity memberships (the entity's table and columns from the database model; an entity that is not mapped gives no row). A type without either, or already bound, comes back
    /// as it is.
    /// </summary>
    private static readonly AsyncLocal<bool> Binding = new();

    public static async Task<RecordType> BindRulesAsync(IServiceProvider services, RecordType type, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (type.RowBound is not null || (type.RowAccess is null && type.Gates is null)) return type;
        var rules = type.RowAccess ?? [];
        // SCRUM-1250 (wave 2, P19): with the model's named gates and conditions, the branches of a $or, and the targets of the paths and of a gate's "on"
        var wheres = rules.Select(r => r.Where).Concat(RecordGates.Wheres(type)).SelectMany(Branches).ToList();
        var permissions = rules.Select(r => r.Permission).Concat(RecordGates.Permissions(type)).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var entityNames = wheres.Select(w => w[Exists] is JsonObject e ? EntityJson.Str(e["entity"]) : null).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var targetKeys = wheres.SelectMany(w => w.Select(e => e.Key)).Where(k => k.Contains('.')).Select(k => k.Split('.')[0]).Concat(RecordGates.Lookups(type)).Concat(rules.Select(r => r.From).OfType<string>())
            .Select(f => type.Field(f) is { Type: "lookup", Target: { } target } && target != type.Key ? target : null).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        if (permissions.Count == 0 && entityNames.Count == 0 && targetKeys.Count == 0 && !RecordGates.AsksRoles(type)) return type;
        var held = new HashSet<string>(StringComparer.Ordinal);
        if (permissions.Count > 0)
        {
            var access = services.GetRequiredService<IDefinitionAccess>();
            foreach (var permission in permissions)
                if (await access.CanOpenAsync(permission, roles, ct)) held.Add(permission);
        }
        var entities = new Dictionary<string, AdoptedTable?>(StringComparer.Ordinal);
        if (entityNames.Count > 0)
        {
            var model = services.GetRequiredService<PEMSDbContext>().Model;
            foreach (var name in entityNames) entities[name] = EntityTable(model, name);
        }
        var targets = new Dictionary<string, RecordType>(StringComparer.Ordinal);
        if (targetKeys.Count > 0 && !Binding.Value)   // one level: a target is bound for its own rules and gates, its targets are not followed
        {
            Binding.Value = true;
            try
            {
                var registry = services.GetRequiredService<RecordTypeRegistry>();
                foreach (var key in targetKeys)
                    if (await registry.GetAsync(key, ct) is { } target) targets[key] = await BindRulesAsync(services, target, roles, ct);
            }
            finally { Binding.Value = false; }
        }
        foreach (var deep in wheres.SelectMany(w => w.Select(e => e.Key)).Select(k => k.Split('.')).Where(k => k.Length > 2))
            await RecordPathHops.BindHopAsync(services, type, targets, deep, ct);
        return type with { RowBound = new RowAccessBound(held, entities) { Targets = targets, Roles = roles } };
    }

    /// <summary>
    /// SCRUM-1324 (G-RA): the table of the mapped entity whose class is named <paramref name="name"/>, with the bracketed column of each of its mapped properties; null when no entity of the
    /// model has that name or it has no table. SCRUM-1398: a secret property is left out, so no condition, label or step can name it.
    /// </summary>
    public static AdoptedTable? EntityTable(Microsoft.EntityFrameworkCore.Metadata.IModel model, string name)
    {
        var efType = model.GetEntityTypes().FirstOrDefault(t => !t.IsOwned() && t.ClrType.Name == name && t.GetTableName() is not null);
        if (efType?.GetTableName() is not { } tableName) return null;
        var store = Microsoft.EntityFrameworkCore.Metadata.StoreObjectIdentifier.Table(tableName, efType.GetSchema());
        var columns = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in efType.GetProperties())
            if (!property.IsSecret() && property.GetColumnName(store) is { } column) columns[property.Name] = "[" + column.Replace("]", "]]") + "]";
        return new AdoptedTable($"[{(efType.GetSchema() ?? "dbo").Replace("]", "]]")}].[{tableName.Replace("]", "]]")}]", columns);
    }

    /// <summary>Adds the condition to a record filter (nothing when the user may see every row).</summary>
    internal static void Apply(RecordFilter filter, RecordType type, IReadOnlyCollection<string> roles, string? userName)
    {
        if (Condition(type, roles, userName, filter.Param) is { } condition) filter.Add(condition);
    }

    /// <summary>SCRUM-1417: whether a row the user may see meets <paramref name="where"/> (the words of a rule); its values are parameters.</summary>
    internal static async Task<bool> AnyAsync(PEMSDbContext db, RecordType type, JsonObject where, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        var parameters = new List<object?>();
        string Param(object? v) => RecordDb.Param(parameters, v);
        var conditions = new[] { WhereCondition(type, where, userName, Param), Condition(type, roles, userName, Param) }.OfType<string>();
        var sql = $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {RecordSql.Quoted(type.Key)} WHERE {string.Join(" AND ", conditions)}) THEN 1 ELSE 0 END;";
        return System.Convert.ToInt32(await RecordDb.ScalarAsync(db, sql, parameters, ct), CultureInfo.InvariantCulture) == 1;
    }

    /// <summary>Whether the user may see the row <paramref name="id"/> (true without rowAccess, so no extra read is made then).</summary>
    internal static async Task<bool> CanSeeAsync(PEMSDbContext db, RecordType type, int id, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        if (type.RowAccess is null) return true;
        var parameters = new List<object?> { id };
        string Param(object? v) { parameters.Add(v); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); }
        var condition = Condition(type, roles, userName, Param);
        if (condition is null) return true;
        var sql = $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Sys(type, "id")} = @p0 AND {condition}) THEN 1 ELSE 0 END;";
        return System.Convert.ToInt32(await RecordDb.ScalarAsync(db, sql, parameters, ct), CultureInfo.InvariantCulture) == 1;
    }
}
