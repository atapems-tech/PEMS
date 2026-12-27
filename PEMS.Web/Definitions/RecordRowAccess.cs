using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

public static partial class RecordRowAccess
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
    public static bool DefaultAll(JsonNode? node) => node is JsonObject o && Str(o["default"]) is "all";

    /// <summary>The rules of a valid <c>rowAccess</c> node; null when the record type declares none.</summary>
    public static IReadOnlyList<RowAccessRule>? Parse(JsonNode? node)
        => RulesNode(node) is JsonArray rules
            ? rules.OfType<JsonObject>().Select(r => new RowAccessRule(EntityJson.Names(r["roles"]).ToList(), WhereOf(r))
            {
                Permission = Str(r["permission"]),   // SCRUM-1324 (G-RA)
                Everyone = On(r["everyone"]),
                From = Str(r["from"]),
            }).ToList()
            : null;

    /// <summary>SCRUM-1250 (wave 2, P19): the where of a rule; a rule's own <c>activeEmployee</c> is one more entry of it.</summary>
    private static JsonObject? WhereOf(JsonObject rule)
    {
        var where = rule["where"] is JsonObject w ? (JsonObject)w.DeepClone() : null;
        if (On(rule[ActiveEmployee])) (where ??= [])[ActiveEmployee] = true;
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
    {
        if (where is null || where.Count == 0) return "1 = 1";
        var everyone = new RowAccessRule([], where) { Everyone = true };
        return Condition(type with { RowAccess = [everyone], RowAccessDefaultAll = false, RowGrant = null }, [], userName, param) ?? "1 = 1";
    }

    /// <summary>SCRUM-1250 (wave 2, P19): one of the branches of a <c>$or</c> holds; no valid branch lets no row through.</summary>
    private static string OrCondition(RecordType type, JsonNode? value, string? userName, Func<object?, string> param)
        => value is JsonArray { Count: > 0 } branches && branches.All(b => b is JsonObject { Count: > 0 })
            ? "(" + string.Join(" OR ", branches.Select(b => WhereCondition(type, (JsonObject)b!, userName, param))) + ")"
            : "1 = 0";

    /// <summary>SCRUM-1250 (wave 2, P19): <c>lookup.field: value</c>, the row the lookup points to holds the value (the target is bound; else no row).</summary>
    private static string PathCondition(RecordType type, string path, JsonNode? value, string? userName, Func<object?, string> param)
    {
        var parts = path.Split('.');
        if (parts.Length is < 2 or > RecordPathHops.MaxParts || BoundTarget(type, parts[0]) is not { } target) return "1 = 0";
        // SCRUM-1250 (ERP round 1): lookup.lookup.field asks the next model the same way
        var inner = WhereCondition(target, new JsonObject { [string.Join('.', parts[1..])] = value?.DeepClone() }, userName, param);
        return $"{RecordSql.Column(type, parts[0])} IN (SELECT {RecordSql.Sys(target, "id")} FROM {RecordSql.Quoted(target.Key)} WHERE {inner})";
    }

    /// <summary>The other type a lookup points to, as it was bound to the reader with this one; null when the field is no lookup, or its target is not bound or is the type itself.</summary>
    private static RecordType? BoundTarget(RecordType type, string lookup)
        => type.Field(lookup) is { Type: "lookup", Target: { } key } && key != type.Key ? type.RowBound?.Targets.GetValueOrDefault(key) : null;

    /// <summary>The model a lookup of the type points to; null when the field is no lookup to a model.</summary>
    internal static string? ModelOf(RecordType type, string? lookup)
        => RecordFields.Of(type, lookup) is { Type: "lookup", Target: { } target } && RecordSql.IsModel(target) ? target : null;

    /// <summary>SCRUM-1310: the grant of the object form (<c>{ field, source, through }</c>), or null.</summary>
    public static RowAccessGrant? ParseGrant(JsonNode? node)
        => node is JsonObject o && o["grant"] is JsonObject g && Str(g["field"]) is { } field && Str(g["source"]) is { } source
            ? new RowAccessGrant(field, source, Str(g["through"]))
            : null;

    /// <summary>
    /// SCRUM-1302 (E1-A2; E2 IB3's rank gate builds its membership with it): the SQL condition of an <c>exists</c> membership on rows of <paramref name="type"/> read from its own table (no
    /// alias): a row of the member model matches the row, names <paramref name="userName"/> in its user field and holds the <c>where</c> values. "1 = 0" without a user or for a membership
    /// that does not check (fail closed).
    /// </summary>
    public static string ExistsCondition(RecordType type, JsonObject? exists, string? userName, Func<object?, string> param, Func<string, string?>? own = null)
    {
        // a member row of nobody in particular would open the rows to everybody: the membership names the reader by a user field or by a word of its where
        var ofReader = exists is not null && ((exists["user"] ?? exists["userId"] ?? exists["employee"]) is not null || AsksUserWord(exists));
        if (userName is null || !ofReader || exists!["match"] is not JsonObject { Count: > 0 }) return "1 = 0";
        return WhereSql.Membership(type, exists, userName, param, entity => type.RowBound?.Entities.GetValueOrDefault(entity), own);
    }

    // not a JsonArray: a node keeps its one parent; SCRUM-1324: or a notIn list
    private static List<JsonNode?> Values(JsonNode? value)
        => value is not JsonObject o ? [value] : (o["in"] ?? o["notIn"]) is JsonArray list ? list.ToList() : [];

    /// <summary>SCRUM-1324 (G-RA): whether a where value is <c>{ "notIn": [...] }</c>.</summary>
    private static bool IsNotIn(JsonNode? value) => value is JsonObject o && o["notIn"] is JsonArray;

    /// <summary>SCRUM-1374: the value of <c>{ "null": true | false }</c>, the field is empty or not; null for any other where value.</summary>
    private static bool? IsEmptyTest(JsonNode? value) => value is JsonObject { Count: 1 } o && IsYesNo(o["null"]) ? On(o["null"]) : null;

    /// <summary>The condition of <see cref="Condition"/> to add to a WHERE that exists, its values added to <paramref name="parameters"/>; empty when the user sees every row.</summary>
    public static string AndCondition(RecordType type, IReadOnlyCollection<string> roles, string? userName, List<object?> parameters)
        => Condition(type, roles, userName, v => RecordDb.Param(parameters, v)) is { } condition ? " AND " + condition : "";

    /// <summary>
    /// The SQL condition of the rows the user may see, or null when the user may see every row (no rowAccess, or a rule without where). "1 = 0" when no rule is for the user's roles or a value does not
    /// fit its field (fail closed). <paramref name="param"/> adds a parameter and gives its name.
    /// </summary>
    public static string? Condition(RecordType type, IReadOnlyCollection<string> roles, string? userName, Func<object?, string> param)
    {
        if (type.RowAccess is not { } rules) return null;
        var mine = rules.Where(r => IsFor(type, r, roles)).ToList();
        // SCRUM-1032: default all opens every row; SCRUM-1310: else the granted rows
        if (mine.Count == 0) return type.RowAccessDefaultAll ? null : GrantCondition(type, param) ?? "1 = 0";
        if (mine.Any(r => (r.Where is null || r.Where.Count == 0) && r.From is null)) return null;
        var any = new List<string>();
        foreach (var rule in mine)
        {
            var all = new List<string>();
            if (rule.From is { } from) all.Add(FromCondition(type, from, roles, userName, param));   // SCRUM-1250 (G3)
            foreach (var (name, value) in rule.Where ?? []) all.Add(EntryCondition(type, name, value, userName, param));
            any.Add("(" + string.Join(" AND ", all) + ")");
        }
        if (GrantCondition(type, param) is { } granted) any.Add(granted);   // SCRUM-1310: or a granted row
        return "(" + string.Join(" OR ", any) + ")";
    }

    /// <summary>The condition of one entry of a where; "1 = 0" for an entry that does not check and for a value the user does not have (fail closed).</summary>
    private static string EntryCondition(RecordType type, string name, JsonNode? value, string? userName, Func<object?, string> param)
    {
        switch (name)
        {
            case Exists: return ExistsCondition(type, value as JsonObject, userName, param);   // SCRUM-1302 (E1-A2): a membership
            case Or: return OrCondition(type, value, userName, param);   // SCRUM-1250 (wave 2, P19): one of several wheres
            case ActiveEmployee: return ActiveEmployeeCondition(userName, param);
            case NoEmployee: return NoEmployeeCondition(userName, param);   // SCRUM-1415
            case Candidate: return CandidateCondition(type, userName, param);   // SCRUM-1069
        }
        if (name.Contains('.')) return PathCondition(type, name, value, userName, param);   // SCRUM-1250 (wave 2, P19): the field of a looked-up row
        if (RecordFields.Of(type, name) is not { } field) return "1 = 0";
        var column = RecordSql.Column(type, name);
        if (value is null) return column + " IS NULL";
        if (IsEmptyTest(value) is { } empty) return column + (empty ? " IS NULL" : " IS NOT NULL");   // SCRUM-1374
        var word = Str(value);
        if (word is not null && WhereSql.IsUserWord(word)) return WhereSql.UserWord(column, word, userName, param);   // no employee = no row
        var texts = Values(value).Select(v => Str(v) is User ? userName : Str(v) ?? v?.ToJsonString());
        var converted = texts.Select(text => text is null ? null : RecordValues.Convert(field, text, userName)).ToList();
        // "$user" of no user, or a value that does not fit
        if (converted.Count == 0 || converted.Any(c => c is null or EntityJson.NotConvertible)) return "1 = 0";
        if (converted.Count == 1 && value is not JsonObject) return $"{column} = {param(converted[0])}";
        var list = string.Join(", ", converted.Select(param));
        return IsNotIn(value) ? $"({column} IS NULL OR {column} NOT IN ({list}))" : $"{column} IN ({list})";   // SCRUM-1324 (G-RA)
    }

    /// <summary>SCRUM-1250 (G3): the lookup <paramref name="from"/> points to a row the user may see by the target's own row access (the target is bound with the type; else no row).</summary>
    private static string FromCondition(RecordType type, string from, IReadOnlyCollection<string> roles, string? userName, Func<object?, string> param)
    {
        if (BoundTarget(type, from) is not { } target) return "1 = 0";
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
        var granted = source is null ? [] : await source.GrantedAsync(services, roles, ct);
        var values = granted.Distinct(StringComparer.Ordinal).Take(MaxGrantValues).ToList();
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
        => type is { RowAccess: null, RowGrant: null } || type.RowAccessDefaultAll || type.RowGranted is { Values.Count: > 0 }
            || (type.RowAccess ?? []).Any(r => IsFor(type, r, roles));

    /// <summary>
    /// SCRUM-1324 (G-RA): whether <paramref name="rule"/> is for a user with <paramref name="roles"/>: one of its roles, every signed-in user, or a holder of its permission as bound
    /// (<see cref="BindRulesAsync"/>; a type that is not bound holds none, so the rule is for nobody: fail closed).
    /// </summary>
    public static bool IsFor(RecordType type, RowAccessRule rule, IReadOnlyCollection<string> roles)
    {
        if (rule.Everyone) return true;
        if (rule.Permission is { } permission) return type.RowBound?.Permissions.Contains(permission) == true;
        return rule.Roles.Any(role => roles.Contains(role, StringComparer.OrdinalIgnoreCase));
    }

    private static readonly AsyncLocal<bool> Binding = new();

    /// <summary>
    /// SCRUM-1324 (G-RA): <paramref name="type"/> bound to the reader for its permission rules (each asked with the read gate's check, <see cref="IDefinitionAccess.CanOpenAsync(string?, IReadOnlyCollection{string}, CancellationToken)"/>)
    /// and its entity memberships (the entity's table and columns from the database model; an entity that is not mapped gives no row). A type without either, or already bound, comes back
    /// as it is.
    /// </summary>
    public static async Task<RecordType> BindRulesAsync(IServiceProvider services, RecordType type, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (type.RowBound is not null || (type.RowAccess is null && type.Gates is null)) return type;
        var rules = type.RowAccess ?? [];
        // SCRUM-1250 (wave 2, P19): with the model's named gates and conditions, the branches of a $or, and the targets of the paths and of a gate's "on"
        var wheres = rules.Select(r => r.Where).Concat(RecordGates.Wheres(type)).SelectMany(Branches).ToList();
        var permissions = rules.Select(r => r.Permission).Concat(RecordGates.Permissions(type)).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var entityNames = wheres.Select(w => Str((w[Exists] as JsonObject)?["entity"])).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var ofPaths = wheres.SelectMany(w => w.Select(e => e.Key)).Where(k => k.Contains('.')).Select(k => k.Split('.')[0]);
        var lookups = ofPaths.Concat(RecordGates.Lookups(type)).Concat(rules.Select(r => r.From).OfType<string>());
        var targetKeys = lookups.Select(f => type.Field(f) is { Type: "lookup", Target: { } target } && target != type.Key ? target : null)
            .OfType<string>().Distinct(StringComparer.Ordinal).ToList();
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
        return await RecordDb.CountAsync(db, sql, parameters, ct) == 1;
    }

    /// <summary>Whether the user may see the row <paramref name="id"/> (true without rowAccess, so no extra read is made then).</summary>
    internal static async Task<bool> CanSeeAsync(PEMSDbContext db, RecordType type, int id, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        if (type.RowAccess is null) return true;
        var parameters = new List<object?> { id };
        string Param(object? v) => RecordDb.Param(parameters, v);
        var condition = Condition(type, roles, userName, Param);
        if (condition is null) return true;
        var sql = $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Sys(type, "id")} = @p0 AND {condition}) THEN 1 ELSE 0 END;";
        return await RecordDb.CountAsync(db, sql, parameters, ct) == 1;
    }
}
