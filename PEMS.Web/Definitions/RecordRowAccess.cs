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

/// <summary>One row access rule: the roles it is for, and the condition (field to value, "$user", or { "in": [...] }); no condition = every row.</summary>
public sealed record RowAccessRule(IReadOnlyList<string> Roles, JsonObject? Where);

public static class RecordRowAccess
{
    public const int MaxRules = 20;
    public const int MaxInValues = 50;

    /// <summary>The rules of a valid <c>rowAccess</c> node; null when the record type declares none.</summary>
    public static IReadOnlyList<RowAccessRule>? Parse(JsonNode? node)
        => node is JsonArray rules
            ? rules.OfType<JsonObject>().Select(r => new RowAccessRule(EntityJson.Names(r["roles"]).ToList(), r["where"] is JsonObject w ? (JsonObject)w.DeepClone() : null)).ToList()
            : null;

    /// <summary>The definition check of <c>rowAccess</c>; <paramref name="type"/> is the record type parsed from the same payload (its fields and system columns).</summary>
    public static void Validate(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonArray rules || rules.Count == 0) { errors.Add(new("/rowAccess", "wrong-type", "Def_Err_Type", "rowAccess is a list of rules { roles, where }.")); return; }
        if (rules.Count > MaxRules) errors.Add(new("/rowAccess", "too-many", "Def_Err_Range", $"rowAccess has at most {MaxRules} rules."));
        for (var i = 0; i < rules.Count; i++)
        {
            var at = $"/rowAccess/{i}";
            if (rules[i] is not JsonObject rule) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A rule is { roles, where }.")); continue; }
            foreach (var p in rule) if (p.Key is not ("roles" or "where")) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a row access rule."));
            if (rule["roles"] is not JsonArray roles || roles.Count == 0 || roles.Any(r => string.IsNullOrWhiteSpace(EntityJson.Str(r))))
                errors.Add(new($"{at}/roles", "required", "Def_Err_Required", "roles is a list of role names."));
            if (rule["where"] is null) continue;
            if (rule["where"] is not JsonObject where) { errors.Add(new($"{at}/where", "wrong-type", "Def_Err_Type", "where is an object: field to value.")); continue; }
            foreach (var (name, value) in where)
            {
                if (RecordFields.Of(type, name) is not { } field) { errors.Add(new($"{at}/where/{name}", "unknown-field", "Def_Err_UnknownField", $"'{name}' is not a field of the record type.")); continue; }
                foreach (var v in Values(value))
                    if (v is JsonObject or JsonArray || (EntityJson.Str(v) is not "$user" && v is not null && RecordValues.Convert(field, EntityJson.Str(v) ?? v.ToJsonString(), null) is EntityJson.NotConvertible))
                        errors.Add(new($"{at}/where/{name}", "wrong-type", "Def_Err_Type", "A value is a value of the field, \"$user\", null or { \"in\": [ ... ] }."));
                if (value is JsonObject o && (o.Count != 1 || o["in"] is not JsonArray list || list.Count is 0 or > MaxInValues))
                    errors.Add(new($"{at}/where/{name}", "wrong-type", "Def_Err_Type", $"An in list is {{ \"in\": [ 1 to {MaxInValues} values ] }}."));
            }
        }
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
        if (mine.Count == 0) return "1 = 0";
        if (mine.Any(r => r.Where is null || r.Where.Count == 0)) return null;
        var any = new List<string>();
        foreach (var rule in mine)
        {
            var all = new List<string>();
            foreach (var (name, value) in rule.Where!)
            {
                var field = RecordFields.Of(type, name);
                if (field is null) { all.Add("1 = 0"); continue; }
                var column = RecordSql.Column(type, name);
                if (value is null) { all.Add(column + " IS NULL"); continue; }
                var converted = new List<object?>();
                foreach (var v in Values(value))
                {
                    var text = EntityJson.Str(v) is "$user" ? userName : EntityJson.Str(v) ?? v?.ToJsonString();
                    var c = text is null ? null : RecordValues.Convert(field, text, userName);
                    converted.Add(c);
                }
                if (converted.Count == 0 || converted.Any(c => c is null or EntityJson.NotConvertible)) { all.Add("1 = 0"); continue; }   // "$user" of no user, or a value that does not fit
                all.Add(converted.Count == 1 && value is not JsonObject ? $"{column} = {param(converted[0])}" : $"{column} IN ({string.Join(", ", converted.Select(param))})");
            }
            any.Add("(" + string.Join(" AND ", all) + ")");
        }
        return "(" + string.Join(" OR ", any) + ")";
    }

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
        var sql = $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {RecordSql.Quoted(type.Key)} WHERE [Id] = @p0 AND {condition}) THEN 1 ELSE 0 END;";
        return System.Convert.ToInt32(await RecordDb.ScalarAsync(db, sql, parameters, ct), CultureInfo.InvariantCulture) == 1;
    }
}
