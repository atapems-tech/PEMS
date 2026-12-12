using System.Globalization;
using System.Text.Json.Nodes;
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

/// <summary>One row access rule: the roles it is for, and the condition (field to value, "$user", or { "in": [...] }); no condition = every row.</summary>
public sealed record RowAccessRule(IReadOnlyList<string> Roles, JsonObject? Where);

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
    public const string Exists = "exists";
    public const int MaxMatch = 3;
    public const int MaxGrantValues = 500;

    /// <summary>SCRUM-1032: the rules of the array form, or the "rules" of the object form.</summary>
    private static JsonNode? RulesNode(JsonNode? node) => node is JsonObject o ? o["rules"] : node;

    /// <summary>SCRUM-1032: whether a role that no rule names sees every row (object form with "default": "all").</summary>
    public static bool DefaultAll(JsonNode? node) => node is JsonObject o && EntityJson.Str(o["default"]) is "all";

    /// <summary>The rules of a valid <c>rowAccess</c> node; null when the record type declares none.</summary>
    public static IReadOnlyList<RowAccessRule>? Parse(JsonNode? node)
        => RulesNode(node) is JsonArray rules
            ? rules.OfType<JsonObject>().Select(r => new RowAccessRule(EntityJson.Names(r["roles"]).ToList(), r["where"] is JsonObject w ? (JsonObject)w.DeepClone() : null)).ToList()
            : null;

    /// <summary>SCRUM-1310: the grant of the object form (<c>{ field, source, through }</c>), or null.</summary>
    public static RowAccessGrant? ParseGrant(JsonNode? node)
        => node is JsonObject o && o["grant"] is JsonObject g && EntityJson.Str(g["field"]) is { } field && EntityJson.Str(g["source"]) is { } source
            ? new RowAccessGrant(field, source, EntityJson.Str(g["through"]))
            : null;

    /// <summary>The definition check of <c>rowAccess</c>; <paramref name="type"/> is the record type parsed from the same payload (its fields and system columns).</summary>
    public static void Validate(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        var root = "/rowAccess";
        if (node is JsonObject form)   // SCRUM-1032: { "default": "none" | "all", "rules": [ ... ] }
        {
            foreach (var p in form) if (p.Key is not ("default" or "rules" or "grant")) errors.Add(new($"{root}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of rowAccess."));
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
            foreach (var p in rule) if (p.Key is not ("roles" or "where")) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a row access rule."));
            if (rule["roles"] is not JsonArray roles || roles.Count == 0 || roles.Any(r => string.IsNullOrWhiteSpace(EntityJson.Str(r))))
                errors.Add(new($"{at}/roles", "required", "Def_Err_Required", "roles is a list of role names."));
            if (rule["where"] is null) continue;
            if (rule["where"] is not JsonObject where) { errors.Add(new($"{at}/where", "wrong-type", "Def_Err_Type", "where is an object: field to value.")); continue; }
            foreach (var (name, value) in where)
            {
                if (name == Exists) { ValidateExists(value, type, $"{at}/where/{Exists}", errors); continue; }   // SCRUM-1302 (E1-A2)
                if (RecordFields.Of(type, name) is not { } field) { errors.Add(new($"{at}/where/{name}", "unknown-field", "Def_Err_UnknownField", $"'{name}' is not a field of the record type.")); continue; }
                if (EntityJson.Str(value) is UserDepartment or UserDisciplines)   // SCRUM-1032: compared with a department id; SCRUM-1302: a discipline id
                {
                    if (field.Type is not ("lookup" or "number")) errors.Add(new($"{at}/where/{name}", "wrong-type", "Def_Err_Type", $"{EntityJson.Str(value)} fits a lookup or number field that holds an id."));
                    continue;
                }
                foreach (var v in Values(value))
                    if (v is JsonObject or JsonArray || (EntityJson.Str(v) is not User && v is not null && RecordValues.Convert(field, EntityJson.Str(v) ?? v.ToJsonString(), null) is EntityJson.NotConvertible))
                        errors.Add(new($"{at}/where/{name}", "wrong-type", "Def_Err_Type", "A value is a value of the field, \"$user\", \"$userDepartment\", \"$userDisciplines\", null or { \"in\": [ ... ] }."));
                if (value is JsonObject o && (o.Count != 1 || o["in"] is not JsonArray list || list.Count is 0 or > MaxInValues))
                    errors.Add(new($"{at}/where/{name}", "wrong-type", "Def_Err_Type", $"An in list is {{ \"in\": [ 1 to {MaxInValues} values ] }}."));
            }
        }
    }

    /// <summary>
    /// SCRUM-1310: the check of a grant: <c>field</c> a field of the type, <c>source</c> the name of a grant source (lowercase slugs joined by dots), and the optional <c>through</c> a field
    /// name of the target of <c>field</c>, which is then a lookup. Whether the target has that field is checked when the grant is bound (missing = no row).
    /// </summary>
    private static void ValidateGrant(JsonNode node, RecordType type, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject grant) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "grant is { field, source, through }.")); return; }
        foreach (var p in grant) if (p.Key is not ("field" or "source" or "through")) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of grant."));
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
        foreach (var p in e) if (p.Key is not ("model" or "match" or "user" or "where")) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of exists."));
        if (!Slug.TryParseKey(SlugKinds.Model, EntityJson.Str(e["model"]), out _, out _, out _)) errors.Add(new($"{at}/model", "required", "Def_Err_Required", "model names the member model as module.model."));
        if (e["match"] is not JsonObject match || match.Count is 0 or > MaxMatch) errors.Add(new($"{at}/match", "wrong-type", "Def_Err_Type", $"match is 1 to {MaxMatch} entries {{ member field: field of this record }}."));
        else
            foreach (var (member, own) in match)
                if (!Slug.IsValid(member) || RecordFields.Of(type, EntityJson.Str(own)) is null) errors.Add(new($"{at}/match/{member}", "unknown-field", "Def_Err_UnknownField", "A match entry is { member field: field of this record }."));
        if (!Slug.IsValid(EntityJson.Str(e["user"]))) errors.Add(new($"{at}/user", "required", "Def_Err_Required", "user names the member model's user field."));
        if (e["where"] is { } whereNode && (whereNode is not JsonObject memberWhere || memberWhere.Any(w => !Slug.IsValid(w.Key) || w.Value is JsonObject or JsonArray)))
            errors.Add(new($"{at}/where", "wrong-type", "Def_Err_Type", "where is { member field: value }."));
    }

    /// <summary>
    /// SCRUM-1302 (E1-A2): the start check of the memberships of <paramref name="type"/>'s row access: the member model exists among <paramref name="types"/> and has the match, user and where
    /// fields (a missing one would give no row; it is reported, not hidden).
    /// </summary>
    public static IEnumerable<string> Problems(RecordType type, IReadOnlyDictionary<string, RecordType> types)
    {
        foreach (var rule in type.RowAccess ?? [])
        {
            if (rule.Where?[Exists] is not JsonObject e) continue;
            var modelKey = EntityJson.Str(e["model"]) ?? "";
            if (!types.TryGetValue(modelKey, out var member)) { yield return $"{(type.IsModel ? "model" : "record-type")} {type.Key}: rowAccess exists names '{modelKey}', which is not a model."; continue; }
            var names = (e["match"] as JsonObject ?? []).Select(m => m.Key).Append(EntityJson.Str(e["user"]) ?? "").Concat((e["where"] as JsonObject ?? []).Select(w => w.Key));
            foreach (var name in names.Where(n => RecordFields.Of(member, n) is null).Distinct(StringComparer.Ordinal))
                yield return $"{(type.IsModel ? "model" : "record-type")} {type.Key}: rowAccess exists: '{name}' is not a field of {modelKey}.";
        }
    }

    /// <summary>
    /// SCRUM-1302 (E1-A2; E2 IB3's rank gate builds its membership with it): the SQL condition of an <c>exists</c> membership on rows of <paramref name="type"/> read from its own table (no
    /// alias): a row of the member model matches the row, names <paramref name="userName"/> in its user field and holds the <c>where</c> values. "1 = 0" without a user or for a membership
    /// that does not check (fail closed).
    /// </summary>
    public static string ExistsCondition(RecordType type, JsonObject? exists, string? userName, Func<object?, string> param)
    {
        if (userName is null || exists is null || EntityJson.Str(exists["model"]) is not { } modelKey || !Slug.TryParseKey(SlugKinds.Model, modelKey, out _, out _, out _)
            || EntityJson.Str(exists["user"]) is not { } user || !Slug.IsValid(user) || exists["match"] is not JsonObject { Count: > 0 } match) return "1 = 0";
        var conditions = new List<string>();
        foreach (var (member, own) in match)
        {
            if (!Slug.IsValid(member) || EntityJson.Str(own) is not { } ownName || RecordFields.Of(type, ownName) is null) return "1 = 0";
            conditions.Add($"a_m.{ModelSql.Name(member)} = {RecordSql.Quoted(type.Key)}.{RecordSql.Column(type, ownName)}");
        }
        conditions.Add($"a_m.{ModelSql.Name(user)} = {param(userName)}");
        foreach (var (member, value) in exists["where"] as JsonObject ?? [])
        {
            if (!Slug.IsValid(member) || value is JsonObject or JsonArray) return "1 = 0";
            object? plain = value is JsonValue v ? (v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<decimal>(out var d) ? d : EntityJson.Str(v)) : null;
            conditions.Add(plain is null ? $"a_m.{ModelSql.Name(member)} IS NULL" : $"a_m.{ModelSql.Name(member)} = {param(plain)}");
        }
        return $"EXISTS (SELECT 1 FROM {RecordSql.Quoted(modelKey)} a_m WHERE {string.Join(" AND ", conditions)})";
    }

    private static IEnumerable<JsonNode?> Values(JsonNode? value) => value is JsonObject o && o["in"] is JsonArray list ? list.ToList() : value is JsonObject ? new List<JsonNode?>() : new List<JsonNode?> { value };   // not a JsonArray: a node keeps its one parent

    /// <summary>
    /// The SQL condition of the rows the user may see, or null when the user may see every row (no rowAccess, or a rule without where). "1 = 0" when no rule is for the user's roles or a value does not
    /// fit its field (fail closed). <paramref name="param"/> adds a parameter and gives its name.
    /// </summary>
    public static string? Condition(RecordType type, IReadOnlyCollection<string> roles, string? userName, Func<object?, string> param)
    {
        if (type.RowAccess is not { } rules) return null;
        var mine = rules.Where(r => r.Roles.Any(role => roles.Contains(role, StringComparer.OrdinalIgnoreCase))).ToList();
        if (mine.Count == 0) return type.RowAccessDefaultAll ? null : GrantCondition(type, param) ?? "1 = 0";   // SCRUM-1032: default all opens every row; SCRUM-1310: else the granted rows
        if (mine.Any(r => r.Where is null || r.Where.Count == 0)) return null;
        var any = new List<string>();
        foreach (var rule in mine)
        {
            var all = new List<string>();
            foreach (var (name, value) in rule.Where!)
            {
                if (name == Exists) { all.Add(ExistsCondition(type, value as JsonObject, userName, param)); continue; }   // SCRUM-1302 (E1-A2): a membership
                var field = RecordFields.Of(type, name);
                if (field is null) { all.Add("1 = 0"); continue; }
                var column = RecordSql.Column(type, name);
                if (value is null) { all.Add(column + " IS NULL"); continue; }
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
                var converted = new List<object?>();
                foreach (var v in Values(value))
                {
                    var text = EntityJson.Str(v) is User ? userName : EntityJson.Str(v) ?? v?.ToJsonString();
                    var c = text is null ? null : RecordValues.Convert(field, text, userName);
                    converted.Add(c);
                }
                if (converted.Count == 0 || converted.Any(c => c is null or EntityJson.NotConvertible)) { all.Add("1 = 0"); continue; }   // "$user" of no user, or a value that does not fit
                all.Add(converted.Count == 1 && value is not JsonObject ? $"{column} = {param(converted[0])}" : $"{column} IN ({string.Join(", ", converted.Select(param))})");
            }
            any.Add("(" + string.Join(" AND ", all) + ")");
        }
        if (GrantCondition(type, param) is { } granted) any.Add(granted);   // SCRUM-1310: or a granted row
        return "(" + string.Join(" OR ", any) + ")";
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
    public static bool Reaches(RecordType type, IReadOnlyCollection<string> roles)
        => type.RowGrant is null || type.RowAccessDefaultAll || type.RowGranted is { Values.Count: > 0 }
            || (type.RowAccess ?? []).Any(r => r.Roles.Any(role => roles.Contains(role, StringComparer.OrdinalIgnoreCase)));

    /// <summary>Adds the condition to a record filter (nothing when the user may see every row).</summary>
    internal static void Apply(RecordFilter filter, RecordType type, IReadOnlyCollection<string> roles, string? userName)
    {
        if (Condition(type, roles, userName, filter.Param) is { } condition) filter.Add(condition);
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
