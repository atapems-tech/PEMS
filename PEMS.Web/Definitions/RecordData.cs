using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-34 (#10), ADR-0017: reads of record types. The providers know no module: the record type (a definition) says which columns exist and who may read them; the data source definition says which of them
// a grid shows, searches, sorts and filters. Every identifier comes from the record type and is quoted, every value is a parameter, and the read permission and roles of the record type (plus the grants of
// the definition, SCRUM-591) are checked on every call.

/// <summary>The access check of a record type: its permissions and roles, and the grants kept for it.</summary>
public static class RecordAccess
{
    public static async Task<bool> CanReadAsync(IServiceProvider scope, RecordType t, IReadOnlyCollection<string> roles, CancellationToken ct)
        => (t.ReadRoles is null || t.ReadRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase))) && await scope.GetRequiredService<IDefinitionAccess>().CanOpenAsync(KindOf(t), t.Key, t.ReadPermission, roles, ct);

    public static async Task<bool> CanWriteAsync(IServiceProvider scope, RecordType t, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct)
        => (t.WriteRoles is null || t.WriteRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase))) && await scope.GetRequiredService<IDefinitionAccess>().CanOpenAsync(KindOf(t), t.Key, permission, roles, ct);

    /// <summary>
    /// SCRUM-1283: the gate of a provider that reads the record type (or model) its parameters name: the type (null when unknown; the provider refuses that for another reason) and whether the
    /// caller may read it. The providers' runs call this, and so does their <see cref="IAccessGate{TRequest}.MayAsync"/>.
    /// </summary>
    public static async Task<(RecordType? Type, bool May)> ReadGateAsync(IServiceProvider scope, IReadOnlyDictionary<string, string?> parameters, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var type = await scope.GetRequiredService<RecordTypeRegistry>().GetAsync(parameters.GetValueOrDefault("recordType"), ct);
        if (type is null) return (null, true);
        // SCRUM-1310: the type bound to the user's row grant, which the run filters by; a grant that gives the user no row at all closes the type
        // SCRUM-1364: or the type under the permission the source names ("permission")
        if (await ReaderAsync(scope, type, parameters.GetValueOrDefault(Permission), roles, ct) is not { } bound) return (type, false);
        return (bound, AllRows(parameters) || RecordRowAccess.Reaches(bound, roles));
    }

    /// <summary>
    /// SCRUM-1364: <c>"permission": "Module.Action"</c> on a part that reads the rows of a model for another module (a step, a data source, the source of record.createFrom, a lookup): who holds
    /// that permission reads, through this part only, every row its own conditions keep; the model's read right and row access are not asked (the twin of <c>permission</c> of entity.read). So the
    /// model keeps its own readers and no rule for the other module, whose users find nothing through the model's derived parts, lists, options or search. Field roles still hold.
    /// </summary>
    public const string Permission = "permission";

    /// <summary>The definition check of <see cref="Permission"/>: Module.Action, or several with | between them, of which the reader holds one (SCRUM-1374).</summary>
    public static void CheckPermission(JsonNode? permission, string at, List<DefinitionFieldError> errors)
    {
        if (permission is not null && !(EntityJson.Str(permission) is { } named && named.Split('|').All(p => RecordSql.Permission.IsMatch(p)))) errors.Add(new(at, "invalid-name", "Def_Err_Key", "permission is Module.Action, or several with | between them."));
    }

    /// <summary>The rows of the type as the part sees them: bound to the reader, or every row for a holder of the named <paramref name="permission"/>; null when the reader does not hold it. No read right is asked without one.</summary>
    public static async Task<RecordType?> RowsForAsync(IServiceProvider scope, RecordType type, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(permission)) return await RecordRowAccess.BindAsync(scope, type, roles, ct);
        if (!await scope.GetRequiredService<IDefinitionAccess>().CanOpenAsync(KindOf(type), type.Key, permission, roles, ct)) return null;
        return EveryRow(await RecordRowAccess.BindAsync(scope, type, roles, ct));
    }

    /// <summary>The type without its row access (its gates and field roles stay). Pure.</summary>
    public static RecordType EveryRow(RecordType type) => type with { RowAccess = null, RowGrant = null, RowGranted = null };

    /// <summary>The type for a read: under the model's read right and row access, or under the named <paramref name="permission"/>; null when the reader may not read it.</summary>
    public static async Task<RecordType?> ReaderAsync(IServiceProvider scope, RecordType type, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct)
        => !string.IsNullOrEmpty(permission) || await CanReadAsync(scope, type, roles, ct) ? await RowsForAsync(scope, type, permission, roles, ct) : null;

    /// <summary>
    /// SCRUM-1250 (wave 2d): <c>"allRows": true</c> in a record grid: the source reads every row its <c>where</c> keeps, without the model's row access (its read permission and the source's own
    /// permission stay). Only for a list or count whose where is bound by a request parameter or by the signed-in user (<see cref="CheckAllRows"/>): what is related to one record that every reader
    /// may see, or what is the user's own.
    /// </summary>
    public static bool AllRows(IReadOnlyDictionary<string, string?> parameters) => string.Equals(parameters.GetValueOrDefault("allRows"), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>The definition check of <c>allRows</c>: true, with a where that holds a request parameter (<c>param:name</c>) or a value of the signed-in user (<c>$userEmployee</c>), so the source can never read the whole model.</summary>
    public static void CheckAllRows(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["allRows"] is not { } node) return;
        if (!(node is JsonValue v && v.TryGetValue<bool>(out var on)))
            errors.Add(new("/allRows", "wrong-type", "Def_Err_Type", "allRows is true or false."));
        else if (on && !(parameters["where"] is JsonObject where && (EntityFilters.HasParam(where) || where.Any(w => EntityJson.Str(w.Value) is { } text && text.StartsWith("$user", StringComparison.Ordinal)))))
            errors.Add(new("/allRows", "required", "Def_Err_Required", "A source that reads every row names a where with a request parameter (param:name) or a user value ($userEmployee): it never reads the whole model."));
    }

    /// <summary>SCRUM-1283: <see cref="ReadGateAsync"/> in its own scope, for <see cref="IAccessGate{TRequest}.MayAsync"/>.</summary>
    public static async Task<bool> MayReadAsync(IServiceScopeFactory scopes, IReadOnlyDictionary<string, string?> parameters, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return (await ReadGateAsync(scope.ServiceProvider, parameters, roles, ct)).May;
    }

    /// <summary>The definition kind whose grants count for the type: <c>record-type</c>, or (SCRUM-1258) <c>model</c> for a model of the redesign.</summary>
    internal static string KindOf(RecordType t) => t.IsModel ? SlugKinds.Model : "record-type";
}

/// <summary>Plain ADO.NET on the connection (and the running transaction) of the context, so a record write takes part in an <c>action.steps</c> transaction like an entity write.</summary>
internal static class RecordDb
{
    public static async Task<T> RunAsync<T>(PEMSDbContext db, string sql, IReadOnlyList<object?> parameters, Func<DbCommand, Task<T>> body, CancellationToken ct)
    {
        if (!db.Database.IsSqlServer()) throw new GridQueryException("Record types need SQL Server.");
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = sql;
            cmd.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            for (var i = 0; i < parameters.Count; i++)
            {
                var p = cmd.CreateParameter();
                p.ParameterName = "@p" + i.ToString(CultureInfo.InvariantCulture);
                p.Value = parameters[i] ?? DBNull.Value;
                if (parameters[i] is DateTime) p.DbType = DbType.DateTime2;
                cmd.Parameters.Add(p);
            }
            return await body(cmd);
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    public static Task<int> ExecuteAsync(PEMSDbContext db, string sql, IReadOnlyList<object?> parameters, CancellationToken ct)
        => RunAsync(db, sql, parameters, c => c.ExecuteNonQueryAsync(ct), ct);

    public static Task<object?> ScalarAsync(PEMSDbContext db, string sql, IReadOnlyList<object?> parameters, CancellationToken ct)
        => RunAsync(db, sql, parameters, async c => { var v = await c.ExecuteScalarAsync(ct); return v is DBNull ? null : v; }, ct);

    /// <summary>The rows of a query as name to value; the names are the ones given in <paramref name="names"/>, in column order.</summary>
    public static Task<List<Dictionary<string, object?>>> RowsAsync(PEMSDbContext db, string sql, IReadOnlyList<object?> parameters, IReadOnlyList<string> names, CancellationToken ct)
        => RunAsync(db, sql, parameters, async c =>
        {
            var rows = new List<Dictionary<string, object?>>();
            await using var reader = await c.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var row = new Dictionary<string, object?>(StringComparer.Ordinal);
                for (var i = 0; i < names.Count; i++) row[names[i]] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                rows.Add(row);
            }
            return rows;
        }, ct);
}

/// <summary>A WHERE clause built from definition data and the grid request: names are checked against the record type, values are parameters.</summary>
public sealed class RecordFilter(RecordType type, List<object?> parameters)
{
    private readonly List<string> _conditions = [];

    public string Param(object? value) { parameters.Add(value); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); }

    public string Sql => _conditions.Count == 0 ? "" : " WHERE " + string.Join(" AND ", _conditions);

    public void Add(string condition) => _conditions.Add(condition);

    /// <summary>SCRUM-1250 (P8): the target model of each lookup a path of the where goes through (<see cref="RecordWhere.PrepareAsync"/>); null for a where without paths.</summary>
    public IReadOnlyDictionary<string, RecordType>? Targets { get; set; }

    /// <summary>SCRUM-1250 (P8): a filter of its own conditions over the same parameters: a group of <c>$or</c>, or (<paramref name="other"/>) the rows of the model a path points to.</summary>
    internal RecordFilter Branch(RecordType? other = null) => new(other ?? type, parameters) { Targets = other is null ? Targets : null, RowsIn = RowsIn };

    /// <summary>SCRUM-1087: the rows of other models the entries <c>inRows</c> of the where name (<see cref="RecordRowsIn"/>), looked up when the where was prepared.</summary>
    internal List<RecordRowsIn.Rows> RowsIn { get; init; } = [];

    /// <summary>
    /// The fixed filters of a definition (<c>where</c>): name to value; <c>"$user"</c> is the signed-in user name. SCRUM-1027: a text on a lookup field to a record type is the row key
    /// (RecordKey) of the target row, as in reference data (<c>"group": "STAFF"</c>); no such row matches nothing.
    /// </summary>
    public void Fixed(JsonObject? where, string? userName)
    {
        if (where is null) return;
        foreach (var (name, given) in where)
        {
            if (RecordWhere.Special(this, type, name, given, userName)) continue;   // SCRUM-1250 (P8, P4): $or, exists, notExists, a path, a user word, linked ids
            var v = RecordWhere.Dated(given);   // SCRUM-1250 (P8): "$today"
            var field = RecordFields.Of(type, name) ?? throw new GridQueryException($"'{name}' is not a field of {type.Key}.");
            if (v is null) { Add(RecordSql.Column(type, name) + " IS NULL"); continue; }
            if (v is JsonObject operators) { Operators(name, operators); continue; }   // SCRUM-1250 (E13)
            if (field.Type == "lookup" && field.Target is { } target && RecordSql.TypeKey.IsMatch(target) && EntityJson.Str(v) is { } rowKey
                && !int.TryParse(rowKey, NumberStyles.None, CultureInfo.InvariantCulture, out _) && rowKey != "$user")
            {
                Add($"{RecordSql.Column(type, name)} = (SELECT TOP (1) [Id] FROM {RecordSql.Quoted(target)} WHERE [RecordKey] = {Param(rowKey)})");
                continue;
            }
            var value = RecordValues.Convert(field, EntityJson.Str(v) ?? v.ToJsonString(), userName);
            if (value is EntityJson.NotConvertible) throw new GridQueryException($"The value of '{name}' does not fit its type.");
            Add(value is null ? RecordSql.Column(type, name) + " IS NULL" : RecordSql.Column(type, name) + " = " + Param(value));
        }
    }

    /// <summary>
    /// SCRUM-1250 (E13): the shape of a fixed <c>where</c>: an object of field names, each a plain value (or null) or the operator form (<see cref="WhereOperators"/>; <c>in</c> and <c>notIn</c> a
    /// list of 1 to 50 plain values, <c>null</c> true or false, the others one plain value). <paramref name="requireEntry"/>: at least one entry. The names are checked against the record type when it runs.
    /// </summary>
    public static bool IsWhere(JsonNode? node, bool requireEntry = false) => RecordWhere.IsWhere(node, requireEntry);   // SCRUM-1250 (P8): one grammar, with the parts of RecordWhere

    /// <summary>SCRUM-1250 (E13): the operators the object form of a fixed <c>where</c> entry may name (the grammar of <see cref="EntityFilters"/>, without paths, lookups and user values).</summary>
    /// <summary>SCRUM-1250 (P8): the words of the where grammar, for a definition error.</summary>
    public const string WhereShape = "where is an object: a field to a value or to operators (eq, ne, gt, gte, lt, lte, in, notIn, null), a path lookup.field, \"$or\" (2 to 10 groups), exists / notExists ({ model | entity, match, user | userId | employee, where }), and on a link list linkedFrom / linkedTo ({ model, field, id }).";

    public static readonly IReadOnlySet<string> WhereOperators = new HashSet<string>(StringComparer.Ordinal) { "eq", "ne", "gt", "gte", "lt", "lte", "in", "notIn", "contains", EntityFilters.IsNull, RecordCodeKey.Equal, RecordCodeKey.Has };   // SCRUM-1250 (ERP round 1): codeEq, codeHas (RecordCodeKey)

    /// <summary>SCRUM-1250 (E13): the conditions so far, ANDed, without <c>WHERE</c> (<c>1 = 1</c> for none): a measure's own where inside a <c>CASE</c>.</summary>
    /// <summary>The most values of one <c>in</c> list (a statement takes about two thousand parameters).</summary>
    public const int MaxListed = 1000;

    public string Condition => _conditions.Count == 0 ? "1 = 1" : string.Join(" AND ", _conditions);

    /// <summary>
    /// SCRUM-1250 (E13 of the MOC pilot): the object form of a fixed <c>where</c> entry, in the grammar the entity providers already speak (<see cref="EntityFilters.FromWhere"/>):
    /// <c>"status": { "notIn": ["closed", "rejected"] }</c>, <c>{ "ne": "low" }</c>, <c>{ "in": [...] }</c>, <c>gt</c>, <c>gte</c>, <c>lt</c>, <c>lte</c> (<c>"$now"</c> is the time of the read) and
    /// <c>{ "null": true }</c>. Each operator becomes the grid filter of the same name on the field (<see cref="Column"/>); <c>notIn</c> is one <c>ne</c> per value.
    /// </summary>
    private void Operators(string name, JsonObject operators)
    {
        foreach (var (op, value) in operators)
        {
            if (!WhereOperators.Contains(op)) throw new GridQueryException($"'{op}' is not an operator of a where.");
            if (op == EntityFilters.IsNull)
            {
                Add(RecordSql.Column(type, name) + (value is JsonValue nv && nv.TryGetValue<bool>(out var isNull) && !isNull ? " IS NOT NULL" : " IS NULL"));
                continue;
            }
            if (op is RecordCodeKey.Equal or RecordCodeKey.Has)   // SCRUM-1250 (ERP round 1): a typed code against the code of a text field, separators and case left out
            {
                if (RecordFields.Of(type, name) is not { IsText: true }) throw new GridQueryException($"'{op}' compares a text field.");
                Add(RecordCodeKey.Condition(op, RecordSql.Column(type, name), value, Param));
                continue;
            }
            foreach (var filter in EntityFilters.FromWhere(new JsonObject { [name] = new JsonObject { [op] = value?.DeepClone() } }))
                Column(filter, [name]);
        }
    }

    /// <summary>One column filter of the grid (the operators of <see cref="GridFilter"/>) on an exposed name.</summary>
    public void Column(GridFilter f, IReadOnlyCollection<string> exposed)
    {
        var name = exposed.FirstOrDefault(n => string.Equals(n, f.Field, StringComparison.OrdinalIgnoreCase)) ?? throw new GridQueryException($"'{f.Field}' cannot be filtered.");
        var field = RecordFields.Of(type, name)!;
        var column = RecordSql.Column(type, name);
        object? Value(string text)
        {
            var v = RecordValues.Convert(field, text, null);
            return v is EntityJson.NotConvertible ? throw new GridQueryException($"'{text}' is not a value of '{name}'.") : v;
        }
        var op = f.Op is "" ? (field.IsText ? "contains" : "eq") : f.Op;
        switch (op)
        {
            case "eq": Add(field.IsText ? $"LOWER({column}) = LOWER({Param(f.Value.Trim())})" : $"{column} = {Param(Value(f.Value))}"); break;
            case "ne": Add(field.IsText ? $"({column} IS NULL OR LOWER({column}) <> LOWER({Param(f.Value.Trim())}))" : $"({column} IS NULL OR {column} <> {Param(Value(f.Value))})"); break;
            case "contains" or "startsWith" or "endsWith":
                if (!field.IsText) throw new GridQueryException($"'{name}' is not text.");
                Add($"{column} LIKE {Param(RecordSql.Like(f.Value.Trim(), op != "startsWith", op != "endsWith"))} ESCAPE '\\'"); break;
            case "gt": Add($"{column} > {Param(Value(f.Value))}"); break;
            case "gte": Add($"{column} >= {Param(Value(f.Value))}"); break;
            case "lt": Add($"{column} < {Param(Value(f.Value))}"); break;
            case "lte": Add($"{column} <= {Param(Value(f.Value))}"); break;
            case "in":
                var items = f.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (items.Length == 0) throw new GridQueryException("in takes at least one value.");
                var listed = items.Select(i => field.IsText ? i : Value(i));
                // SCRUM-1384: a list longer than the parameters of a statement is one parameter, read by the database
                Add($"{column} IN ({(items.Length <= MaxListed ? string.Join(", ", listed.Select(Param)) : $"SELECT [value] FROM OPENJSON({Param(new JsonArray(listed.Select(i => (JsonNode?)RowsPipelineStages.Text(i)).ToArray()).ToJsonString())})")})"); break;
            case "range":
                var parts = f.Value.Split("..");
                if (parts.Length != 2) throw new GridQueryException("range is from..to.");
                if (parts[0].Length > 0) Add($"{column} >= {Param(Value(parts[0]))}");
                if (parts[1].Length > 0) Add($"{column} < {Param(Value(parts[1]))}");
                break;
            case "empty": Add(field.IsText ? $"({column} IS NULL OR {column} = N'')" : $"{column} IS NULL"); break;
            default: throw new GridQueryException($"'{f.Op}' is not a filter operator.");
        }
    }

    /// <summary>The quick search: any of the searched text names contains the text.</summary>
    public void Search(string? q, IReadOnlyList<string> searched, IReadOnlyList<string>? expressions = null, bool words = false)
    {
        if (string.IsNullOrWhiteSpace(q) || searched.Count + (expressions?.Count ?? 0) == 0) return;
        if (words)   // SCRUM-1250 (ERP round 1): every word in one of the columns, separators ignored (RecordSearchWords)
        {
            var columns = searched.Select(s => RecordSql.Column(type, s)).Concat(expressions ?? []).Select(RecordSearchWords.Bare).ToList();
            foreach (var word in RecordSearchWords.Split(q))
            {
                var like = Param(RecordSql.Like(word, true, true));
                Add("(" + string.Join(" OR ", columns.Select(c => $"{c} LIKE {like} ESCAPE '\\'")) + ")");
            }
            return;
        }
        var p = Param(RecordSql.Like(q.Trim(), true, true));
        Add("(" + string.Join(" OR ", searched.Select(s => RecordSql.Column(type, s)).Concat(expressions ?? []).Select(c => $"{c} LIKE {p} ESCAPE '\\'")) + ")");   // SCRUM-1250 (G5): expressions = a property of a looked-up row
    }
}

/// <summary>The fields and system columns of a record type by name, as field descriptions.</summary>
public static class RecordFields
{
    /// <summary>SCRUM-1003 (bilingual rule): the column of a field as a reader in <paramref name="culture"/> sees it: for a Persian reader the Persian twin (<c>{name}Fa</c>) when it is not empty, else the
    /// field itself. Used for what is shown and sorted, never for what is written or filtered.</summary>
    public static string Shown(RecordType type, string name, string? culture)
        => culture is not null && culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase) && type.Twin(name) is { } twin
            ? $"COALESCE(NULLIF({RecordSql.Column(type, twin.Name)}, N''), {RecordSql.Column(type, name)})"
            : RecordSql.Column(type, name);

    private static readonly Dictionary<string, RecordField> SystemFields = new(StringComparer.Ordinal)
    {
        ["id"] = new("id", "number", null, false, 18, 2, false, false, null, null, null, null, null, null),
        ["recordKey"] = new("recordKey", "choice", null, false, 18, 2, false, false, null, null, null, null, null, null),
        ["isActive"] = new("isActive", "bool", null, false, 18, 2, false, false, null, null, null, null, null, null),
        ["createdAtUtc"] = new("createdAtUtc", "datetime", null, false, 18, 2, false, false, null, null, null, null, null, null),
        ["createdBy"] = new("createdBy", "user", null, false, 18, 2, false, false, null, null, null, null, null, null),
        ["updatedAtUtc"] = new("updatedAtUtc", "datetime", null, false, 18, 2, false, false, null, null, null, null, null, null),
        ["updatedBy"] = new("updatedBy", "user", null, false, 18, 2, false, false, null, null, null, null, null, null),
    };

    /// <summary>SCRUM-1258: the system columns of a model by their slugs (<see cref="RecordSql.ModelSystemColumns"/>).</summary>
    private static readonly Dictionary<string, RecordField> ModelSystemFields = new(StringComparer.Ordinal)
    {
        ["id"] = new("id", "number", null, false, 18, 2, false, false, null, null, null, null, null, null),
        ["record-key"] = new("record-key", "choice", null, false, 18, 2, false, false, null, null, null, null, null, null),   // SCRUM-1303 (G-RD), as a record type's recordKey
        ["is-active"] = new("is-active", "bool", null, false, 18, 2, false, false, null, null, null, null, null, null),
        ["created-at"] = new("created-at", "datetime", null, false, 18, 2, false, false, null, null, null, null, null, null),
        ["created-by"] = new("created-by", "user", null, false, 18, 2, false, false, null, null, null, null, null, null),
        ["updated-at"] = new("updated-at", "datetime", null, false, 18, 2, false, false, null, null, null, null, null, null),
        ["updated-by"] = new("updated-by", "user", null, false, 18, 2, false, false, null, null, null, null, null, null),
    };

    private static Dictionary<string, RecordField> SystemOf(RecordType type)
        => type.Adopt is { } adopt   // SCRUM-1302 (A7): an adopted model has its id and the system columns it maps
            ? ModelSystemFields.Where(s => s.Key == "id" || adopt.System.ContainsKey(s.Key) || (adopt.Absent.Contains(s.Key) && ModelAdoptions.Required.Contains(s.Key)))   // SCRUM-1250 (P2): read as a constant
                .ToDictionary(s => s.Key, s => s.Value, StringComparer.Ordinal)
            : type.IsModel ? ModelSystemFields : SystemFields;

    public static RecordField? Of(RecordType type, string? name) => name is null ? null : type.Field(name) ?? SystemOf(type).GetValueOrDefault(name);

    /// <summary>Every column of a row: the system columns, then the fields.</summary>
    public static IReadOnlyList<string> All(RecordType type) => SystemOf(type).Keys.Concat(type.Fields.Select(f => f.Name)).ToList();

    /// <summary>One row by id, as name to value; null when there is none.</summary>
    public static async Task<Dictionary<string, object?>?> RowAsync(PEMSDbContext db, RecordType type, int id, CancellationToken ct)
    {
        var names = All(type);
        var sql = $"SELECT {string.Join(", ", names.Select(n => RecordSql.Column(type, n)))} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Sys(type, "id")} = @p0;";
        return (await RecordDb.RowsAsync(db, sql, [id], names, ct)).FirstOrDefault();
    }

    /// <summary>Checks the names a definition uses; the first unknown one, or null.</summary>
    public static string? Unknown(RecordType type, IEnumerable<string> names) => names.FirstOrDefault(n => Of(type, n) is null);

    /// <summary>The structural check of a data source or action naming a record type: the key and the shape of the names (the names themselves are checked against the record type when it runs).</summary>
    public static void CheckKey(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (EntityJson.Str(parameters?["recordType"]) is not { } key || !RecordSql.IsTypeKey(key))   // SCRUM-1258: or the address m.x of a model
            errors.Add(new("/recordType", "required", "Def_Err_Required", "parameters.recordType is the key of a record type (small letters, digits and -) or the address of a model (module.model)."));
    }

    public static void CheckNames(IEnumerable<string> names, string at, List<DefinitionFieldError> errors)
    {
        foreach (var n in names)
            if (!RecordSql.IsName(n)) errors.Add(new(at, "invalid-name", "Def_Err_Key", $"'{n}' is not a field name."));   // SCRUM-1258: a slug names a field of a model
    }
}

/// <summary>
/// Grid rows of a record type: <c>{ "kind": "grid", "provider": "record", "parameters": { "recordType": "tool-loans-loan", "fields": ["code", "toolName", "dueDate", "isActive"], "search": ["code", "toolName"],
/// "sort": ["-dueDate"], "where": { "borrower": "$user" }, "lookups": [ { "name": "categoryName", "field": "categoryId", "label": "title" } ] } }</c>. <c>id</c> is always returned. A lookup adds the label of
/// the row a lookup field points to (read with the target's own rights).
/// SCRUM-1034: <c>"tree": { "parent": "parentId", "label": "title" }</c> reads a hierarchy (a lookup of the type to itself) in tree order: children after their parent, siblings in the
/// grid's sort, each row with <c>depth</c> and <c>treeLabel</c> (the label indented by its depth); a row whose parent is filtered out stands at the top level. At most <see cref="MaxTreeRows"/> rows.
/// </summary>
public sealed class RecordGridProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>, IReadsUnderPermission
{
    public Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);   // SCRUM-1283

    /// <summary>SCRUM-1086: a parameter of the request, also when the page sends it as a filter ("f.id=7"): the where of a count binds it as the where of the source does.</summary>
    private static string? Asked(GridDataRequest request, string name)
        => request.Query?.GetValueOrDefault(name) ?? request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value;

    public string Key => "record";
    public IReadOnlyCollection<string>? AllowedRoles => null;
    public const int MaxTreeRows = 2000;

    /// <summary>
    /// SCRUM-1250 (MOC pilot): <c>"as": { "mocNumber": "moc-number", "mocId": "id", "discipline": "disciplineName" }</c> copies a read column (a field, id or a lookup name) to a second name
    /// in every row, and the grid's sort and filters may name the second name of a field. The value is the same; nothing else is read.
    /// </summary>
    public const string AliasParameter = "as";
    public const int MaxAliases = 50;
    private const int MaxTreeDepth = 12;

    /// <summary>SCRUM-1034: the rows in tree order with their depth: children after their parent, siblings in the order given; a row whose parent is not among the rows (filtered out or
    /// empty) is at the top level; rows caught in a loop of parents follow at the top level. Pure.</summary>
    public static IReadOnlyList<(Dictionary<string, object?> Row, int Depth)> Walk(IReadOnlyList<Dictionary<string, object?>> rows, string parent)
    {
        static string? KeyOf(object? v) => v is null or DBNull ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
        var ids = rows.Select(r => KeyOf(r.GetValueOrDefault("id"))).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var children = rows.GroupBy(r => KeyOf(r.GetValueOrDefault(parent)) is { } p && ids.Contains(p) ? p : "", StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var result = new List<(Dictionary<string, object?> Row, int Depth)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string key, int depth)
        {
            if (depth > MaxTreeDepth || !children.TryGetValue(key, out var list)) return;
            foreach (var row in list)
            {
                if (!seen.Add(KeyOf(row.GetValueOrDefault("id")) ?? "")) continue;
                result.Add((row, depth));
                Add(KeyOf(row.GetValueOrDefault("id")) ?? "", depth + 1);
            }
        }
        Add("", 0);
        foreach (var row in rows)
        {
            var id = KeyOf(row.GetValueOrDefault("id")) ?? "";
            if (!seen.Add(id)) continue;
            result.Add((row, 0));
            Add(id, 1);
        }
        return result;
    }

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        var fields = EntityJson.Names(parameters?["fields"]);
        if (fields.Count == 0) errors.Add(new("/fields", "required", "Def_Err_Required", "A grid needs the list of fields it exposes."));
        RecordFields.CheckNames(fields, "/fields", errors);
        foreach (var s in EntityJson.Names(parameters?["search"])) if (!fields.Contains(s) && !(LabelSort(s) is { } sl && fields.Contains(sl.Lookup))) errors.Add(new("/search", "not-exposed", "Def_Err_NotReadable", $"The searched '{s}' must be one of the fields, or lookup.property of a lookup field among them."));   // SCRUM-1250 (G5)
        if (parameters?["searchParam"] is { } sparam && !(EntityJson.Str(sparam) is { } spn && RecordLookups.Label.IsMatch(spn))) errors.Add(new("/searchParam", "wrong-type", "Def_Err_Type", "searchParam names the request parameter whose text searches the grid (letters and digits)."));
        RecordRowsFrom.Check(parameters, fields, errors);   // SCRUM-1250 (G7)
        RecordSearchWords.Check(parameters, errors);   // SCRUM-1250 (ERP round 1)
        RecordLinkTexts.Check(parameters, fields, errors);   // SCRUM-1250 (ERP round 1): the names of the rows a link-list field links
        // SCRUM-1250 (wave 2): "category.name" orders by a field of the record a lookup field (one of the fields) points to
        foreach (var s in EntityJson.Names(parameters?["sort"])) if (s.TrimStart('-') != "id" && !fields.Contains(s.TrimStart('-')) && !(LabelSort(s) is { } label && fields.Contains(label.Lookup)) && !RecordShownColumns.Sorts(parameters, s.TrimStart('-'))) errors.Add(new("/sort", "not-exposed", "Def_Err_NotReadable", $"The default sort '{s}' must be one of the fields, or lookup.field: a field of the record a lookup field of the grid points to."));
        RecordOrderBy.Check(parameters, errors);   // SCRUM-1069
        // SCRUM-1009: value and label name two of the fields, so the grid can feed a dependent select (items[].value / items[].label)
        foreach (var k in new[] { "value", "label" })
            if (parameters?[k] is { } vl && (EntityJson.Str(vl) is not { } vn || !(fields.Contains(vn) || vn == "id"
                || (parameters["labels"] as JsonArray ?? []).OfType<JsonObject>().Any(l => EntityJson.Str(l["name"]) == vn))))   // SCRUM-1250 (ERP round 1): or a "labels" column, so a choice may read "name-code"
                errors.Add(new("/" + k, "not-exposed", "Def_Err_NotReadable", $"{k} names one of the fields, or a labels column."));
        PhaseColumns.Validate(parameters?[PhaseColumns.Property], fields, errors);   // SCRUM-1350
        foreach (var named in new[] { "inactiveParam", "versionAs" })   // SCRUM-1250 (wave 2c)
            if (parameters?[named] is { } nameNode && !(EntityJson.Str(nameNode) is { } nameText && RecordLookups.ColumnName.IsMatch(nameText)))
                errors.Add(new("/" + named, "wrong-type", "Def_Err_Type", named == "inactiveParam" ? "inactiveParam names the request parameter that adds the inactive rows when it is true (letters and digits)." : "versionAs names the new column that carries the row version (letters and digits)."));
        RecordRootsOnly.Validate(parameters?[RecordRootsOnly.Parameter], fields, errors);   // SCRUM-1082
        if (parameters?["asStored"] is { } stored && !(stored is JsonValue sv0 && sv0.TryGetValue<bool>(out _))) errors.Add(new("/asStored", "wrong-type", "Def_Err_Type", "asStored is true or false: the fields as they are stored, without the Persian twin."));
        if (parameters?["where"] is { } w && w is not JsonObject) errors.Add(new("/where", "wrong-type", "Def_Err_Type", "where is an object: field to value."));
        else if (parameters?["where"] is JsonObject whereShape && !RecordFilter.IsWhere(whereShape)) errors.Add(new("/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));   // SCRUM-1250 (P8)
        RecordAccess.CheckAllRows(parameters, errors);   // SCRUM-1250 (wave 2d)
        RecordAccess.CheckPermission(parameters?[RecordAccess.Permission], "/permission", errors);   // SCRUM-1364
        RecordGates.CheckParameter(parameters, errors);   // SCRUM-1111 (ERP finish B3): "gate" names a row gate of the model
        RecordOtherSide.Check(parameters, fields, errors);   // SCRUM-1250 (wave 2, P22): the other side of a two-sided link row
        RecordLookups.Check(parameters, RecordOtherSide.Name(parameters) is { } otherName ? [.. fields, otherName] : fields, "fields", errors);
        // SCRUM-1250 (wave 2, P5): the read-time columns (counts, labels, computed) and the cap; their names are new columns beside the fields, the lookup columns and the second names
        RecordReadColumns.Check(parameters, fields.Concat(RecordOtherSide.Added(parameters)).Concat((parameters?["lookups"] as JsonArray ?? []).OfType<JsonObject>()
            .SelectMany(l => new[] { EntityJson.Str(l["name"]), EntityJson.Str(l["visibleAs"]) }.Concat((l["columns"] as JsonObject)?.Select(c => (string?)c.Key) ?? [])).OfType<string>())
            .Concat((parameters?[AliasParameter] as JsonObject)?.Select(a => a.Key) ?? []).Concat(PhaseColumns.Names(parameters?[PhaseColumns.Property])), errors);   // SCRUM-1350: and the phase columns
        // SCRUM-1250 (MOC pilot): "as" gives a read column a second name, so a page keeps binding the names it bound before (a model's slugs are kebab case)
        if (parameters?[AliasParameter] is { } aliasNode)
        {
            var lookupNames = (parameters["lookups"] as JsonArray ?? []).OfType<JsonObject>().Select(l => EntityJson.Str(l["name"])).OfType<string>().ToList();
            if (aliasNode is not JsonObject aliases || aliases.Count is 0 or > MaxAliases
                || aliases.Any(a => !RecordLookups.Label.IsMatch(a.Key) || EntityJson.Str(a.Value) is not { } source || !(fields.Contains(source) || source == "id" || lookupNames.Contains(source) || RecordReadColumns.Added(parameters).Contains(source))))
                errors.Add(new("/" + AliasParameter, "not-exposed", "Def_Err_NotReadable", $"as maps 1 to {MaxAliases} column names (letters and digits) to a field, id, a lookup name or an added column of the source: the row carries the same value under both."));
        }
        if (parameters?["tree"] is { } tree)   // SCRUM-1034
        {
            if (tree is not JsonObject t || EntityJson.Str(t["parent"]) is not { } tp || !fields.Contains(tp))
                errors.Add(new("/tree/parent", "not-exposed", "Def_Err_NotReadable", "tree names its parent lookup (parent), one of the fields."));
            else if (t["label"] is { } tl && (EntityJson.Str(tl) is not { } tln || !fields.Contains(tln)))
                errors.Add(new("/tree/label", "not-exposed", "Def_Err_NotReadable", "The label of a tree is one of the fields."));
        }
        if (parameters?["nodes"] is { } nodesNode)   // SCRUM-1302 (A13)
        {
            if (nodesNode is not JsonObject nodesObject || EntityJson.Str(nodesObject["parent"]) is not { } nodesParent || !fields.Contains(nodesParent))
                errors.Add(new("/nodes/parent", "not-exposed", "Def_Err_NotReadable", "nodes names its parent lookup (parent), one of the fields."));
            else if (nodesObject["label"] is { } nodesLabel && (EntityJson.Str(nodesLabel) is not { } nodesLabelName || !(fields.Contains(nodesLabelName) || nodesLabelName == "id")))
                errors.Add(new("/nodes/label", "not-exposed", "Def_Err_NotReadable", "The label of the nodes is one of the fields or id."));
            if (parameters?["tree"] is not null) errors.Add(new("/nodes", "overlap", "Def_Err_Overlap", "A source reads the whole tree in order (tree) or one level at a time (nodes), not both."));
        }
        return errors;
    }

    /// <summary>SCRUM-1250 (wave 2): a default sort by a field of a looked-up record, <c>"category.name"</c> (or <c>"-category.name"</c>): the lookup field and the field of its target; null for a plain name.</summary>
    public static (string Lookup, string Field)? LabelSort(string sort)
        => sort.TrimStart('-').Split('.') is { Length: 2 } parts && parts[0].Length > 0 && parts[1].Length > 0 ? (parts[0], parts[1]) : null;

    /// <summary>The order of <see cref="LabelSort"/>: the value of <paramref name="field"/> of the row of <paramref name="target"/> the lookup points to, as a reader in <paramref name="culture"/> sees it
    /// (the Persian twin for a Persian reader). The target's columns are read inside their own select, so a column of the same name in both tables stays the row's.</summary>
    public static string LabelOrderSql(RecordType type, string lookup, RecordType target, string field, string? culture)
        => $"(SELECT TOP (1) t.[v] FROM (SELECT {RecordSql.Sys(target, "id")} AS [k], {RecordFields.Shown(target, field, culture)} AS [v] FROM {RecordSql.Quoted(target.Key)}) t WHERE t.[k] = {RecordSql.Column(type, lookup)})";

    /// <summary>SCRUM-1250 (wave 2): the order by a property of the entity row the lookup field points to; null when the field is no lookup to an entity or the property is unknown.</summary>
    public static string? EntityLabelOrderSql(RecordType type, string lookup, string property)
    {
        if (type.Field(lookup) is not { Type: "lookup", Target: { } target } || RecordEntityLookups.EntityName(target) is not { } entityName
            || RecordWhere.EntityKeyTable(entityName) is not { } entity || !entity.Columns.TryGetValue(property, out var column)) return null;
        var own = RecordSql.Column(type, lookup);
        return $"(SELECT TOP (1) e_s.{column} FROM {entity.Table} e_s WHERE e_s.{entity.Key} = {(own.StartsWith('[') ? RecordSql.Quoted(type.Key) + "." : "")}{own})";
    }

    /// <summary>
    /// SCRUM-1250 (G5): the SQL value of <paramref name="field"/> of the row a lookup field points to (a property of the entity row, or a text field of the target model that the reader may read), for a
    /// search over <c>lookup.property</c>; null when the lookup or the property does not fit. Shared by a grid's quick search and the global search of a record type.
    /// </summary>
    public static async Task<string?> SearchViaSqlAsync(IServiceProvider services, RecordType type, string lookup, string field, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (EntityLabelOrderSql(type, lookup, field) is { } viaEntity) return viaEntity;
        return type.Field(lookup) is { Type: "lookup", Target: { } viaKey } && RecordSql.IsModelKey(viaKey, out _, out _)
            && await services.GetRequiredService<RecordTypeRegistry>().GetAsync(viaKey, ct) is { } viaTarget && RecordFields.Of(viaTarget, field) is { IsText: true } && !viaTarget.HiddenFrom(roles).Contains(field)
            ? LabelOrderSql(type, lookup, viaTarget, field, null) : null;
    }

    /// <summary>SCRUM-1080: the order with the id last, once: SQL Server refuses a column that stands twice in an ORDER BY (error 169), so a sort that names the id keeps its own place and direction. Pure.</summary>
    public static List<string> WithId(IEnumerable<string> order, string idColumn)
    {
        var list = order.ToList();
        var first = list.FindIndex(o => o.StartsWith(idColumn + " ", StringComparison.OrdinalIgnoreCase));
        if (first < 0) list.Add(idColumn + " ASC");
        else for (var i = list.Count - 1; i > first; i--) if (list[i].StartsWith(idColumn + " ", StringComparison.OrdinalIgnoreCase)) list.RemoveAt(i);
        return list;
    }

    /// <summary>The field a sort names: the field its second name ("as") stands for, else the field of that very name (the second name stands for a looked-up label), else none.</summary>
    public static string? SortField(IReadOnlyList<string> fields, string source, string asked)
        => fields.FirstOrDefault(n => string.Equals(n, source, StringComparison.OrdinalIgnoreCase)) ?? fields.FirstOrDefault(n => string.Equals(n, asked, StringComparison.OrdinalIgnoreCase));

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var (gated, may) = await RecordAccess.ReadGateAsync(scope.ServiceProvider, request.Parameters, request.Roles, ct);   // SCRUM-1283: the gate MayAsync asks
        var type = gated ?? throw new GridQueryException("unknown record type");
        if (!may) throw new UnauthorizedAccessException();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        string[] Names(string key) => EntityJson.Names(JsonNode.Parse(request.Parameters.GetValueOrDefault(key) ?? "[]")).ToArray();
        var sentHidden = EntityJson.HiddenNames(JsonNode.Parse(request.Parameters.GetValueOrDefault("fields") ?? "[]"));   // SCRUM-1250 (G8)
        var fields = Names("fields").Append("id").Distinct(StringComparer.Ordinal).ToList();
        if (RecordFields.Unknown(type, fields.Concat(Names("search").Where(n => !n.Contains('.')))) is { } unknown) throw new GridQueryException($"'{unknown}' is not a field of {type.Key}.");
        // SCRUM-1263: a field the reader may not read (its read roles) is read as empty and is never filtered, searched or sorted by, so no value of it leaks (grid, detail, export, API)
        var hidden = type.HiddenFrom(request.Roles);
        var open = hidden.Count == 0 ? fields : fields.Where(n => !hidden.Contains(n)).ToList();
        // SCRUM-1250 (wave 2): "asStored": true reads and sorts the fields as they are stored, without the Persian twin: a list that shows both names side by side, or feeds an edit
        var shownIn = string.Equals(request.Parameters.GetValueOrDefault("asStored"), "true", StringComparison.OrdinalIgnoreCase) ? null : request.Culture;
        string Read(string n) => hidden.Contains(n) ? "NULL" : RecordFields.Shown(type, n, shownIn);

        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        if (!RecordAccess.AllRows(request.Parameters)) RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);   // SCRUM-1005; SCRUM-1250 (wave 2d): allRows reads the rows the where keeps
        if (request.Parameters.GetValueOrDefault("gate") is { } rowGate) filter.Add(RecordGates.Sql(type, rowGate, request.UserName, filter.Param));   // SCRUM-1111 (ERP finish B3): only the rows the named gate of the model lets through
        // SCRUM-1250 (P8): a parameter of the where comes from the url equality filter of the same name ("f.id=7"), which it consumes, as in the entity grid; else from the query
        var consumed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // SCRUM-1250 (wave 2c): "inactiveParam": the rows are the active ones, unless the request's parameter of that name (the url filter "f.name=true", or the query) says "true"
        if (request.Parameters.GetValueOrDefault("inactiveParam") is { Length: > 0 } inactiveName)
        {
            consumed.Add(inactiveName);
            var withInactive = request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, inactiveName, StringComparison.OrdinalIgnoreCase))?.Value ?? request.Query?.GetValueOrDefault(inactiveName);
            if (!string.Equals(withInactive?.Trim(), "true", StringComparison.OrdinalIgnoreCase)) filter.Add(RecordSql.Sys(type, "isActive") + " = 1");
        }
        if (request.Parameters.GetValueOrDefault("searchParam") is { Length: > 0 } searchName) consumed.Add(searchName);   // SCRUM-1250 (wave 2c): the url filter "f.name=text" of the search parameter is the search text, no column filter
        string? Consumed(string name)
        {
            consumed.Add(name);
            return request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value ?? request.Query?.GetValueOrDefault(name);
        }
        var fixedWhere = await RecordWhere.PrepareAsync(scope.ServiceProvider, filter, type, JsonNode.Parse(request.Parameters.GetValueOrDefault("where") ?? "{}") as JsonObject, Consumed, ct);
        filter.Fixed(fixedWhere, request.UserName);
        RecordRootsOnly.Apply(filter, type, JsonNode.Parse(request.Parameters.GetValueOrDefault(RecordRootsOnly.Parameter) ?? "null") as JsonObject, Consumed);
        var pageFilters = consumed.Count == 0 ? request.Grid.Filters : request.Grid.Filters.Where(f => !(f.Op is "eq" or "" && consumed.Contains(f.Field))).ToList();
        // SCRUM-1250 (wave 2, P5): "limit" caps the rows under the fixed conditions; what the user adds (filters, search, a tree level) then filters within them
        var cap = RecordReadColumns.Limit(request.Parameters.GetValueOrDefault("limit"));
        var fixedSql = filter.Sql;
        if (cap is not null) filter = new RecordFilter(type, parameters) { Targets = filter.Targets };
        // SCRUM-1250: a sort or filter may name the second name ("as") of a field
        var aliases = (JsonNode.Parse(request.Parameters.GetValueOrDefault(AliasParameter) ?? "{}") as JsonObject ?? []).Select(a => (Name: a.Key, Source: EntityJson.Str(a.Value))).Where(a => a.Source is not null).ToList();
        string Source(string name) => aliases.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)).Source ?? name;
        // SCRUM-1086 (ERP finish B3): a name that is no field may be a lookup column: its filter and sort are by the label it shows (RecordLabelColumns)
        var labelled = JsonNode.Parse(request.Parameters.GetValueOrDefault("lookups") ?? "[]") as JsonArray;
        async Task<string?> LabelSqlAsync(string name) => cap is not null || fields.Contains(Source(name), StringComparer.OrdinalIgnoreCase) ? null
            : await RecordLabelColumns.SqlAsync(scope.ServiceProvider, type, labelled, name, open, request.Roles, request.Culture, ct)
              ?? await RecordLabelTemplates.SqlAsync(scope.ServiceProvider, type, labelled, name, open, request.Roles, request.Culture, ct);   // SCRUM-1350: or a template, "{FirstName} {LastName}"
        // SCRUM-1086 (ERP finish B3): or a count or a path: its filter and sort are by the value it shows (RecordShownColumns)
        var counted = JsonNode.Parse(request.Parameters.GetValueOrDefault("counts") ?? "[]") as JsonArray;
        Task<RecordShownColumns.Column?> CountedAsync(string name)
            => RecordShownColumns.OfAsync(scope.ServiceProvider, type, counted, labelled, name, open, request.Roles, request.UserName, request.Culture, n => Asked(request, n), parameters, ct);
        // SCRUM-1384: or a computed column or a composed label the database can work out
        JsonArray? List(string key) => JsonNode.Parse(request.Parameters.GetValueOrDefault(key) ?? "[]") as JsonArray;
        async Task<(string Sql, SqlKind Kind)?> GivenAsync(string name)
            => fields.Contains(name) ? (labelled ?? []).Concat(counted ?? []).Any(o => EntityJson.Str((o as JsonObject)?["name"]) == name) ? null : hidden.Contains(name) ? ("NULL", SqlKind.Nothing) : RecordComputedSql.Field(RecordFields.Of(type, name)!, Read(name))
                : await LabelSqlAsync(name) is { } text ? (text, SqlKind.Text) : await CountedAsync(name) is { } number ? RecordComputedSql.Field(number.Field, number.Sql) : null;
        var reckoned = new RecordComputedSql(List("labels"), List("computed"), CultureInfo.CurrentUICulture.Name, GivenAsync,
            () => RecordComputedSql.ContextAsync(scope.ServiceProvider, db, (List("computed") ?? []).OfType<JsonObject>(), request.Roles, request.UserName, ct));
        async Task<RecordShownColumns.Column?> ShownAsync(string name) => cap is not null || fields.Contains(Source(name), StringComparer.OrdinalIgnoreCase) ? null
            : await CountedAsync(Source(name)) ?? await reckoned.OfAsync(Source(name));
        // SCRUM-1086 (ERP finish B3): else a column worked out after the read: the list is then narrowed and ordered in memory (RecordWholeList)
        var added = RecordWholeList.Added(request.Parameters);
        var worked = new List<string>();
        foreach (var asked in request.Grid.Sort.Take(5).Select(s => s.Field).Concat(pageFilters.Select(f => f.Field)).Distinct(StringComparer.OrdinalIgnoreCase))
            if (!fields.Contains(Source(asked), StringComparer.OrdinalIgnoreCase) && added.FirstOrDefault(a => string.Equals(a, Source(asked), StringComparison.OrdinalIgnoreCase)) is not null
                && (cap is not null || RecordShownColumns.Count(counted, Source(asked)) is null && RecordShownColumns.PathLookup(labelled, Source(asked)) is null && await LabelSqlAsync(asked) is null && await reckoned.OfAsync(Source(asked)) is null))
                worked.Add(aliases.Select(a => a.Name).Concat(added).First(n => string.Equals(n, asked, StringComparison.OrdinalIgnoreCase)));
        if (worked.Count > 0)
        {
            // the other columns of the order: a field or a column with a value in the database, by the name its row has
            var names = aliases.Select(a => a.Name).Concat(added).Concat(open).ToList();
            var asked = request.Grid.Sort.Take(5).Select(s => s with { Field = names.FirstOrDefault(n => string.Equals(n, s.Field, StringComparison.OrdinalIgnoreCase)) ?? throw new GridQueryException($"'{s.Field}' cannot be sorted.") }).ToList();
            return await RecordWholeList.ReadAsync(request, worked, asked, r => QueryAsync(r, ct));
        }
        foreach (var f in pageFilters)
            if (await LabelSqlAsync(f.Field) is { } labelSql) filter.Add(RecordLabelColumns.Condition(labelSql, f, filter.Param));
            else if (await ShownAsync(f.Field) is { } shownColumn) filter.Add(RecordShownColumns.Condition(shownColumn, f, filter.Param));
            else filter.Column(f with { Field = Source(f.Field) }, open);
        // SCRUM-1250 (G5): the text may come from a named request parameter, and "lookup.property" searches a property of the row a lookup points to
        var searchText = string.IsNullOrWhiteSpace(request.Grid.Search) && request.Parameters.GetValueOrDefault("searchParam") is { Length: > 0 } searchParam ? request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, searchParam, StringComparison.OrdinalIgnoreCase))?.Value ?? request.Query?.GetValueOrDefault(searchParam) : request.Grid.Search;
        var searchedVia = new List<string>();
        foreach (var dotted in Names("search").Where(n => n.Contains('.')))
        {
            if (LabelSort(dotted) is not { } via || hidden.Contains(via.Lookup) || !fields.Contains(via.Lookup)) continue;
            if (await SearchViaSqlAsync(scope.ServiceProvider, type, via.Lookup, via.Field, request.Roles, ct) is { } viaSql) searchedVia.Add(viaSql);
        }
        filter.Search(searchText, Names("search").Where(s => !s.Contains('.') && !hidden.Contains(s) && RecordFields.Of(type, s)!.IsText).ToList(), searchedVia, RecordSearchWords.On(request.Parameters.GetValueOrDefault(RecordSearchWords.Key)));
        // SCRUM-1302 (A13): one level of a tree for the tree picker: the children of ?parentId= (none: the roots); a search of two characters or more is a flat list over the whole tree
        var nodes = JsonNode.Parse(request.Parameters.GetValueOrDefault("nodes") ?? "null") as JsonObject;
        var nodeParent = EntityJson.Str(nodes?["parent"]) is { } np && fields.Contains(np) ? np : null;
        if (nodeParent is not null && request.Grid.Search is not { Length: >= 2 })
        {
            var parentId = request.Query?.GetValueOrDefault("parentId");
            filter.Column(string.IsNullOrWhiteSpace(parentId) ? new GridFilter(nodeParent, "empty", "") : new GridFilter(nodeParent, "eq", parentId.Trim()), open);
        }

        var sorts = request.Grid.Sort.Count > 0 ? request.Grid.Sort : Names("sort").Select(s => new GridSort(s.TrimStart('-'), s.StartsWith('-'))).ToList();
        var order = request.Grid.Sort.Count > 0 ? [] : RecordOrderBy.Sql(type, request.Parameters.GetValueOrDefault(RecordOrderBy.Parameter), hidden);   // SCRUM-1069: the default order by an expression comes first
        foreach (var s in sorts.Take(5))
        {
            if (request.Grid.Sort.Count == 0 && LabelSort(s.Field) is { } label)   // SCRUM-1250 (wave 2): only a default sort names a field of a looked-up record
            {
                // SCRUM-1250 (wave 2): and by a property of the entity row a lookup to an entity points to ("employee.FirstName")
                if (!hidden.Contains(label.Lookup) && fields.Contains(label.Lookup) && EntityLabelOrderSql(type, label.Lookup, label.Field) is { } entityOrder)
                {
                    order.Add(entityOrder + (s.Descending ? " DESC" : " ASC"));
                    continue;
                }
                if (hidden.Contains(label.Lookup) || !fields.Contains(label.Lookup) || type.Field(label.Lookup) is not { Type: "lookup", Target: { } targetKey } || !RecordSql.IsModelKey(targetKey, out _, out _)
                    || await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(targetKey, ct) is not { } target || RecordFields.Of(target, label.Field) is null)
                    throw new GridQueryException($"'{s.Field}' cannot be sorted.");
                if (!target.HiddenFrom(request.Roles).Contains(label.Field)) order.Add(LabelOrderSql(type, label.Lookup, target, label.Field, request.Culture) + (s.Descending ? " DESC" : " ASC"));
                continue;
            }
            if ((await LabelSqlAsync(s.Field) ?? (await ShownAsync(s.Field))?.Sql) is { } sortedValue) { order.Add(sortedValue + (s.Descending ? " DESC" : " ASC")); continue; }   // SCRUM-1086 (ERP finish B3)
            if (request.Grid.Sort.Count == 0 && !fields.Contains(Source(s.Field)) && RecordShownColumns.Is(counted, labelled, s.Field)) continue;   // a default sort by a label this reader may not see: the order would show it
            // SCRUM-1250 (wave 2): a second name that stands for a looked-up label ("category": the category's name) is no field; the field of that name is then the order
            var name = SortField(fields, Source(s.Field), s.Field) ?? throw new GridQueryException($"'{s.Field}' cannot be sorted.");
            if (hidden.Contains(name)) continue;   // SCRUM-1263: the order of a hidden field would show its values
            order.Add(RecordFields.Shown(type, name, shownIn) + (s.Descending ? " DESC" : " ASC"));
        }
        order = WithId(order, RecordSql.Sys(type, "id"));   // deterministic paging: a page never repeats a row

        var from = cap is { } capRows
            ? RecordReadColumns.CappedFrom(type, capRows, fixedSql, string.Join(", ", WithId(Names("sort").Where(s => !hidden.Contains(s.TrimStart('-')) && fields.Contains(s.TrimStart('-')))
                .Select(s => RecordFields.Shown(type, s.TrimStart('-'), shownIn) + (s.StartsWith('-') ? " DESC" : " ASC")), RecordSql.Sys(type, "id"))), filter.Sql)
            : $" FROM {RecordSql.Quoted(type.Key)}{filter.Sql}";
        var total = Convert.ToInt32(await RecordDb.ScalarAsync(db, "SELECT COUNT(*)" + from + ";", parameters, ct), CultureInfo.InvariantCulture);
        List<Dictionary<string, object?>> rows;
        if (nodeParent is null && JsonNode.Parse(request.Parameters.GetValueOrDefault("tree") ?? "null") is JsonObject tree && EntityJson.Str(tree["parent"]) is { } parent && fields.Contains(parent))
        {
            // SCRUM-1034: the whole hierarchy in tree order (at most MaxTreeRows), then the page of it
            var label = EntityJson.Str(tree["label"]) is { } l && fields.Contains(l) ? l : type.TitleField is { } tf && fields.Contains(tf) ? tf : "id";
            var all = new List<object?>(parameters) { MaxTreeRows };
            var allSql = $"SELECT TOP (@p{all.Count - 1}) {string.Join(", ", fields.Select(Read))}{from} ORDER BY {string.Join(", ", order)};";
            var read = await RecordDb.RowsAsync(db, allSql, all, fields, ct);
            foreach (var row in read) foreach (var k in row.Keys.ToList()) row[k] = RecordValues.Shown(row[k]);
            var walked = Walk(read, parent);
            foreach (var (row, depth) in walked)
            {
                row["depth"] = depth;
                row["treeLabel"] = new string('\u00A0', depth * 4) + Convert.ToString(row.GetValueOrDefault(label), CultureInfo.InvariantCulture);
            }
            total = Math.Min(total, walked.Count);
            rows = walked.Select(w => w.Row).Skip((request.Grid.Page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).ToList();
        }
        else
        {
            var paged = new List<object?>(parameters) { (request.Grid.Page - 1) * request.Grid.PageSize, request.Grid.PageSize };
            var sql = $"SELECT {string.Join(", ", fields.Select(Read))}{from} ORDER BY {string.Join(", ", order)} OFFSET @p{paged.Count - 2} ROWS FETCH NEXT @p{paged.Count - 1} ROWS ONLY;";
            rows = await RecordDb.RowsAsync(db, sql, paged, fields, ct);
            foreach (var row in rows) foreach (var k in row.Keys.ToList()) row[k] = RecordValues.Shown(row[k]);
        }

        // SCRUM-1250 (wave 2, P22): the other side and the direction of a two-sided link row, before the lookups (one lookup labels the other side)
        var lookupType = RecordOtherSide.Apply(type, rows, request.Parameters.GetValueOrDefault(RecordOtherSide.Parameter),
            name => request.Query?.GetValueOrDefault(name) ?? request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value);
        await RecordLookups.ApplyAsync(scope.ServiceProvider, db, lookupType, rows, request.Parameters.GetValueOrDefault("lookups"), request.Roles, request.UserName, request.Culture, ct);
        // SCRUM-1250 (wave 2c): "versionAs": a column with the row version (hex) of each row, for a page that posts it back to an update or a move with a stale check
        if (request.Parameters.GetValueOrDefault("versionAs") is { Length: > 0 } versionName)
        {
            var versions = await ModelViews.VersionsAsync(db, type, rows.Select(r => RecordLookups.Id(r.GetValueOrDefault("id"))).OfType<int>().ToList(), ct);
            foreach (var row in rows) row[versionName] = RecordLookups.Id(row.GetValueOrDefault("id")) is { } versionId ? versions.GetValueOrDefault(versionId) : null;
        }
        // SCRUM-1250: the second names. (wave 2) Each takes the value its source had as read, whatever the order of the names (a second name may be the name of another field),
        // and a second name of an added column waits for that column
        var addedColumns = new[] { "counts", RecordSourceCounts.Property, RecordNearest.Property, "labels", "computed" }.SelectMany(k => (JsonNode.Parse(request.Parameters.GetValueOrDefault(k) ?? "[]") as JsonArray ?? []).OfType<JsonObject>())
            .Select(o => EntityJson.Str(o["name"])).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var readAliases = aliases.Where(a => !addedColumns.Contains(a.Source!)).ToList();
        foreach (var row in rows)
        {
            var read = readAliases.Select(a => row.GetValueOrDefault(a.Source!)).ToList();
            for (var i = 0; i < readAliases.Count; i++) row[readAliases[i].Name] = read[i];
        }
        // SCRUM-1250 (wave 2, P5): the read-time columns of the page (a hidden field was read empty above, so nothing of it reaches a template or an expression)
        // SCRUM-1350: the phase access of the record a row belongs to, before the computed columns (they may read it)
        if (JsonNode.Parse(request.Parameters.GetValueOrDefault(PhaseColumns.Property) ?? "null") is JsonObject phase)
            await PhaseColumns.FillAsync(scope.ServiceProvider, phase, EntityJson.Str(phase["record"]) ?? "id", rows, request.Roles, request.Culture);
        await RecordReadColumns.ApplyAsync(scope.ServiceProvider, db, rows, request.Parameters, request.Roles, request.UserName, name => Asked(request, name), ct);
        await RecordLinkTexts.ApplyAsync(scope.ServiceProvider, rows, request.Parameters, request.Roles, ct);   // SCRUM-1250 (ERP round 1)
        // SCRUM-1250 (wave 2): a second name may stand for an added column (a count, a label, a computed column): the code stays under one name, its text takes the old name
        if (addedColumns.Count > 0) foreach (var row in rows) foreach (var (aliasName, aliasSource) in aliases) if (addedColumns.Contains(aliasSource!)) row[aliasName] = row.GetValueOrDefault(aliasSource!);
        // SCRUM-1009: the option shape of a dependent select (GET /d/{key}?f.{arg}=value answers items[].value and items[].label)
        var valueField = request.Parameters.GetValueOrDefault("value");
        var labelField = request.Parameters.GetValueOrDefault("label");
        if (valueField is not null || labelField is not null)
            foreach (var row in rows)
            {
                row["value"] = row.GetValueOrDefault(valueField ?? "id");
                row["label"] = row.GetValueOrDefault(labelField ?? type.TitleField ?? "id");
            }
        if (nodeParent is not null)
        {
            var nodeLabel = EntityJson.Str(nodes!["label"]) is { } nl && fields.Contains(nl) ? nl : type.TitleField is { } ntf && fields.Contains(ntf) ? ntf : "id";
            await NodesAsync(db, type, request, rows, nodeParent, nodeLabel, fixedWhere, filter.Targets, ct);
        }
        if (request.Parameters.GetValueOrDefault("rowsFrom") is { } rowsFromText) rows = RecordRowsFrom.Apply(rows, JsonNode.Parse(rowsFromText) as JsonObject);   // SCRUM-1250 (G7)
        if (sentHidden.Count > 0) foreach (var row in rows) foreach (var h in sentHidden) row.Remove(h);   // SCRUM-1250 (G8): helper columns are read, not sent
        return (rows.Cast<object>().ToList(), total);
    }

    /// <summary>
    /// SCRUM-1302 (A13): the node shape of the tree picker (pems-tree-select) on each row: <c>value</c> the id, <c>text</c> the label, <c>hasChildren</c> whether a row the reader may see (row access
    /// and the fixed <c>where</c>) has it as its parent. One read for the page.
    /// </summary>
    private static async Task NodesAsync(PEMSDbContext db, RecordType type, GridDataRequest request, List<Dictionary<string, object?>> rows, string parent, string label,
        JsonObject? fixedWhere, IReadOnlyDictionary<string, RecordType>? targets, CancellationToken ct)
    {
        var ids = rows.Select(r => RecordLookups.Id(r.GetValueOrDefault("id"))).OfType<int>().ToList();
        var withChildren = new HashSet<int>();
        if (ids.Count > 0)
        {
            var parameters = new List<object?>();
            var filter = new RecordFilter(type, parameters) { Targets = targets };
            RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);
            filter.Fixed(fixedWhere, request.UserName);   // SCRUM-1250 (P8): the where the page was read with (its parameters bound)
            var column = RecordSql.Column(type, parent);
            filter.Add($"{column} IN ({string.Join(", ", ids.Select(i => filter.Param(i)))})");
            foreach (var found in await RecordDb.RowsAsync(db, $"SELECT DISTINCT {column} FROM {RecordSql.Quoted(type.Key)}{filter.Sql};", parameters, ["parent"], ct))
                if (RecordLookups.Id(found.GetValueOrDefault("parent")) is int p) withChildren.Add(p);
        }
        foreach (var row in rows)
        {
            row["value"] = Convert.ToString(row.GetValueOrDefault("id"), CultureInfo.InvariantCulture);
            row["text"] = Convert.ToString(row.GetValueOrDefault(label), CultureInfo.InvariantCulture) ?? "";
            row["hasChildren"] = RecordLookups.Id(row.GetValueOrDefault("id")) is int id && withChildren.Contains(id);
        }
    }
}

/// <summary>The options of a field from a record type: <c>{ "kind": "provider", "provider": "record-options", "parameters": { "recordType": "tool-loans-tool-category", "value": "id", "label": "title",
/// "activeOnly": true, "where": { } } }</c>. <c>value</c> defaults to <c>id</c>, <c>label</c> to the record type's title field; inactive rows are left out unless <c>activeOnly</c> is false.
/// SCRUM-1250 (wave 2, P7): <c>label</c> and <c>value</c> may be templates over the row's fields (<c>"{name} ({state})"</c>; <c>"{module}|{category}"</c> gives a composite value), <c>first</c>
/// puts fixed options before the rows and <c>exclude</c> leaves out the rows that have a row of another model (<see cref="OptionInputs"/>), and <c>"distinct": true</c> gives one option per
/// distinct value and label. SCRUM-1350: <c>"permission": "Module.Action"</c> names the permission the rows are read under in place of the model's row access (as the step <c>record.read</c>), so a
/// form of another module offers them and the model itself opens to nobody new.</summary>
public sealed class RecordOptionsProvider(IServiceScopeFactory scopes) : IDataSourceProvider, IAccessGate<DataSourceRequest>
{
    public async Task<bool> MayAsync(DataSourceRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return (await RecordAccess.ReadGateAsync(scope.ServiceProvider, request.Parameters, request.Roles, ct)).May;   // SCRUM-1283
    }

    public const int MaxOptions = 2000;
    public string Key => "record-options";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        foreach (var k in new[] { "value", "label", "order" })   // SCRUM-1009: order, the field that orders the options (for example sortOrder)
            if (parameters?[k] is { } n && !RecordSql.IsName(k == "order" ? OptionInputs.OrderField(EntityJson.Str(n)) : EntityJson.Str(n))
                && !(k != "order" && EntityLabel.IsTemplate(EntityJson.Str(n)) && RecordLookups.IsLabel(EntityJson.Str(n)) && RecordLookups.Names(EntityJson.Str(n)!).All(RecordSql.IsName)))   // SCRUM-1250 (wave 2, P7)
                errors.Add(new("/" + k, "invalid-name", "Def_Err_Key", k == "order" ? "parameters.order is a field name, with - in front for the largest first." : $"parameters.{k} is a field name, or a template of field names such as \"{{name}} ({{state}})\"."));
        if (parameters?["activeOnly"] is { } a && !(a is JsonValue av && av.TryGetValue<bool>(out _))) errors.Add(new("/activeOnly", "wrong-type", "Def_Err_Type", "activeOnly is true or false."));
        if (parameters?["where"] is { } w && w is not JsonObject) errors.Add(new("/where", "wrong-type", "Def_Err_Type", "where is an object: field to value."));
        else if (parameters?["where"] is JsonObject whereShape && !RecordFilter.IsWhere(whereShape)) errors.Add(new("/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
        if (parameters?["limit"] is { } limit && !(limit is JsonValue lv && lv.TryGetValue<int>(out var most) && most is >= 1 and <= MaxOptions)) errors.Add(new("/limit", "out-of-range", "Def_Err_Range", $"limit is a number from 1 to {MaxOptions}."));   // SCRUM-1069
        RecordAccess.CheckPermission(parameters?[RecordAccess.Permission], "/permission", errors);   // SCRUM-1364
        // SCRUM-1250 (wave 2, P7)
        OptionInputs.CheckFirst(parameters, errors);
        OptionInputs.CheckExclude(parameters, errors);
        if (parameters?["exclude"] is not null && (parameters["where"] as JsonObject)?[RecordWhere.NotExists] is not null)
            errors.Add(new("/exclude", "overlap", "Def_Err_Overlap", "A source has an exclude or a notExists in its where, not both."));
        if (parameters?["distinct"] is { } distinct && !(distinct is JsonValue dv && dv.TryGetValue<bool>(out _))) errors.Add(new("/distinct", "wrong-type", "Def_Err_Type", "distinct is true or false."));
        RecordLookupPaths.CheckOptions(parameters, errors);   // SCRUM-1250 (ERP round 1): options labelled by their path in a tree model
        RecordOptionRows.Check(parameters, errors);   // SCRUM-1350: more than the usual 2000 options
        return errors;
    }

    /// <summary>SCRUM-1250 (wave 2, P7): the fields a value or a label reads: itself, or the placeholders of a template.</summary>
    public static IReadOnlyList<string> Reads(string valueOrLabel) => RecordLookups.Names(valueOrLabel);

    /// <summary>SCRUM-1250 (wave 2, P7): the where of the request with its <c>exclude</c> as the <c>notExists</c> it stands for.</summary>
    public static JsonObject? WhereOf(IReadOnlyDictionary<string, string?> parameters)
    {
        var where = JsonNode.Parse(parameters.GetValueOrDefault("where") ?? "{}") as JsonObject;
        if (parameters.GetValueOrDefault("exclude") is not { } exclude || JsonNode.Parse(exclude) is not JsonObject excluded) return where;
        where ??= [];
        where[RecordWhere.NotExists] = excluded;
        return where;
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, P7): the read of the options: the columns the value and the label read (<paramref name="columns"/>, each a field or NULL for one hidden from the reader), the
    /// rows of <paramref name="filterSql"/>, in the order field's order, then the label's, then the id's; <paramref name="distinct"/> reads each set of values once (its order is then
    /// the order field when the options read it, and the columns).
    /// </summary>
    public static string OptionsSql(RecordType type, IReadOnlyList<string> columns, string filterSql, string? orderColumn, IReadOnlyList<string> labelColumns, bool distinct, int limit = MaxOptions, bool descending = false)
    {
        var direction = descending ? " DESC" : "";
        if (!distinct)
            return $"SELECT TOP ({limit}) {string.Join(", ", columns)} FROM {RecordSql.Quoted(type.Key)}{filterSql} ORDER BY {string.Join(", ", new[] { orderColumn }.OfType<string>().Select(c => c + direction).Concat(labelColumns).Append(RecordSql.Sys(type, "id")))};";
        // a distinct read orders by what it selects only
        var ordered = orderColumn is not null && columns.Contains(orderColumn, StringComparer.Ordinal) ? new[] { orderColumn }.Concat(labelColumns) : labelColumns;
        return $"SELECT DISTINCT TOP ({limit}) {string.Join(", ", columns)} FROM {RecordSql.Quoted(type.Key)}{filterSql} ORDER BY {string.Join(", ", ordered.Concat(columns).Where(c => c != "NULL").Distinct(StringComparer.Ordinal).Select(c => c == orderColumn ? c + direction : c))};";
    }

    /// <summary>SCRUM-1250 (wave 2, P7): one option of a read row: a template label drops its empty parts (as a lookup label), a template value keeps every part where it stands (a composite key).</summary>
    public static FieldOption Option(string value, string label, IReadOnlyDictionary<string, object?> row)
        => new()
        {
            Value = EntityLabel.IsTemplate(value) ? RecordLookups.Names(value).Aggregate(value, (text, name) => text.Replace("{" + name + "}", EntityJson.Show(row.GetValueOrDefault(name)), StringComparison.Ordinal)) : EntityJson.Show(row.GetValueOrDefault(value)),
            Label = TranslatableText.Literal(EntityLabel.IsTemplate(label) ? RecordLookups.Compose(label, n => row.GetValueOrDefault(n)) ?? "" : EntityJson.Show(row.GetValueOrDefault(label))),
        };

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var (gated, may) = await RecordAccess.ReadGateAsync(scope.ServiceProvider, request.Parameters, request.Roles, ct);   // SCRUM-1283: the gate MayAsync asks
        var type = gated ?? throw new InvalidOperationException("unknown record type");
        if (!may) return [];
        var value = request.Parameters.GetValueOrDefault("value") ?? "id";
        var label = request.Parameters.GetValueOrDefault("label") ?? type.TitleField ?? "id";
        var order = OptionInputs.OrderField(request.Parameters.GetValueOrDefault("order"));
        var descending = request.Parameters.GetValueOrDefault("order")?.StartsWith('-') == true;
        var limit = int.TryParse(request.Parameters.GetValueOrDefault("limit"), out var most) ? Math.Clamp(most, 1, MaxOptions) : RecordOptionRows.Of(request.Parameters);
        if (RecordFields.Unknown(type, Reads(value).Concat(Reads(label)).Concat(order is null ? [] : [order])) is { } unknown) throw new InvalidOperationException($"'{unknown}' is not a field of {type.Key}.");
        // SCRUM-1263: a value field the reader may not read gives no options; a hidden label or order falls back to the id
        var hidden = type.HiddenFrom(request.Roles);
        if (Reads(value).Any(hidden.Contains)) return [];
        if (hidden.Contains(label)) label = "id";
        if (order is not null && hidden.Contains(order)) order = null;
        var first = request.Parameters.GetValueOrDefault("first");
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);   // SCRUM-1005
        if (request.Parameters.GetValueOrDefault("activeOnly") is not "false") filter.Add(RecordSql.Sys(type, "isActive") + " = 1");
        filter.Fixed(await RecordWhere.PrepareAsync(scope.ServiceProvider, filter, type, WhereOf(request.Parameters),
            name => request.Query?.GetValueOrDefault(name), ct), request.UserName);   // SCRUM-1250 (P8): the parameters of the request; (wave 2, P7): exclude
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var distinct = request.Parameters.GetValueOrDefault("distinct") is "true";
        // SCRUM-1250 (ERP round 1): the options of a tree model labelled by their path among the options read, in the order of the path
        if (JsonNode.Parse(request.Parameters.GetValueOrDefault(RecordLookupPaths.Property) ?? "null") is { } path && RecordLookupPaths.IsPath(path) && RecordLookupPaths.ParentOf(type) is { } treeParent)
            return OptionInputs.WithFirst(first, await RecordLookupPaths.OptionsAsync(db, type, treeParent, value, label, filter.Sql, parameters, RecordLookupPaths.Separator(path), request.Culture, limit, ct));
        if (EntityLabel.IsTemplate(value) || EntityLabel.IsTemplate(label) || distinct)
        {
            // SCRUM-1250 (wave 2, P7): every field the value and the label read, once; the label's fields as a Persian reader sees them, a hidden one empty
            var names = Reads(value).Concat(Reads(label)).Distinct(StringComparer.Ordinal).ToList();
            string Read(string n) => hidden.Contains(n) ? "NULL" : Reads(value).Contains(n) ? RecordSql.Column(type, n) : RecordFields.Shown(type, n, request.Culture);
            var wide = OptionsSql(type, names.Select(Read).ToList(), filter.Sql, order is null ? null : RecordSql.Column(type, order), Reads(label).Where(n => !hidden.Contains(n)).Select(Read).ToList(), distinct, limit, descending);
            return OptionInputs.WithFirst(first, (await RecordDb.RowsAsync(db, wide, parameters, names, ct)).Select(r => Option(value, label, r)).ToList());
        }
        var shown = RecordFields.Shown(type, label, request.Culture);   // SCRUM-1003: the Persian twin of the label for a Persian reader
        var sql = $"SELECT TOP ({limit}) {RecordSql.Column(type, value)}, {shown} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {(order is null ? "" : RecordSql.Column(type, order) + (descending ? " DESC, " : ", "))}{shown}, {RecordSql.Sys(type, "id")};";
        var rows = await RecordDb.RowsAsync(db, sql, parameters, ["value", "label"], ct);
        return OptionInputs.WithFirst(first, rows.Select(r => new FieldOption { Value = EntityJson.Show(r["value"]), Label = TranslatableText.Literal(EntityJson.Show(r["label"])) }).ToList());
    }
}

/// <summary>
/// Aggregates of a record type for dashboards and reports: <c>{ "kind": "grid", "provider": "record-aggregate", "parameters": { "recordType": "tool-loans-loan", "groupBy": "status",
/// "measures": [ { "name": "loans", "fn": "count" }, { "name": "items", "fn": "sum", "field": "quantity" } ], "where": { "isActive": true }, "maxRows": 50000 } }</c>. Same grouping (in the
/// database, <see cref="RecordAggregateSql"/>; <c>maxRows</c> is the most groups), sorting and paging as <see cref="EntityAggregateProvider"/>. SCRUM-1009: <c>groupBy</c> may be a list of two fields (a likelihood by impact matrix in one read); a measure <c>{ "fn": "share", "of": "loans" }</c> is
/// a measure's part of its total over all groups (0 to 1) and <c>{ "fn": "ratio", "of": "weighted", "by": "weights" }</c> one measure divided by another (a weighted average); both name earlier
/// measures and give null when they would divide by zero. SCRUM-1209: <c>{ "name": "score", "fn": "expr", "expr": "measures.weight * measures.rating" }</c> works out an expression (ADR-0015) per group
/// over <c>measures</c> (the group's values and the measures before it) and, with <c>"settings": "x-settings"</c>, <c>settings</c> (the newest active row of that record type, as in a computed
/// field, SCRUM-1027); null when it does not work out or the settings row is missing. Without <c>groupBy</c> the result is one row of totals (a KPI strip over the whole record type). SCRUM-1204: <c>"filterable": ["parentId"]</c>
/// lets the page filter those fields (<c>/d/x?f.parentId=7</c>, the operators of the record grid); other request filters are refused, and without it none is applied.
/// </summary>
public sealed class RecordAggregateProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>, IReadsUnderPermission
{
    /// <summary>SCRUM-1082: one row may hold the count of every folder of a list page.</summary>
    public const int MaxMeasures = 20;

    /// <summary>SCRUM-1283: the read of the type, as the query asks it first; SCRUM-1301: and no field hidden from the reader in what the definition reads (<see cref="ReadsHidden"/>).</summary>
    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var (type, may) = await OpenCounts.GateAsync(scope.ServiceProvider, request.Parameters, request.Roles, ct);
        if (type is null || !may) return may;
        try { return !ReadsHidden(type, request.Roles, Read(request.Parameters)); }
        catch (System.Text.Json.JsonException) { return true; }   // a malformed definition: refused for that, not for the user
    }

    /// <summary>
    /// What the query reads, from its parameters: the group fields, the measures (the derived ones included), the fields the plain measures read and the fields a page may filter. SCRUM-1250 (E13):
    /// and the fields the measures' own <c>where</c> test.
    /// </summary>
    private sealed record Reads(IReadOnlyList<string> Groups, IReadOnlyList<JsonObject> Measures, List<string> ValueFields, List<string> Filterable)
    {
        public List<string> Conditioned { get; init; } = [];

        /// <summary>SCRUM-1250 (wave 2c): the own fields a distinct count and a days measure read (they need not be numbers, and a hidden one may not be read).</summary>
        public List<string> Other { get; init; } = [];
    }

    private static Reads Read(IReadOnlyDictionary<string, string?> parameters)
    {
        var allNodes = (JsonNode.Parse(parameters.GetValueOrDefault("measures") ?? "[]") as JsonArray ?? []).OfType<JsonObject>().ToList();
        return new Reads(GroupNames(parameters.GetValueOrDefault("groupBy")), allNodes,
            allNodes.Where(m => !Derived.Contains(EntityJson.Str(m["fn"]) ?? "") && EntityJson.Str(m["fn"]) is not ("count" or "countDistinct") && m["days"] is null).Select(m => EntityJson.Str(m["field"])!).Distinct(StringComparer.Ordinal).ToList(),
            EntityJson.Names(JsonNode.Parse(parameters.GetValueOrDefault("filterable") ?? "[]")).Where(n => n.Length > 0).ToList())
        {
            Other = allNodes.Where(m => EntityJson.Str(m["fn"]) == "countDistinct").Select(m => EntityJson.Str(m["field"]))
                .Concat(allNodes.Where(m => m["days"] is JsonObject).SelectMany(m => new[] { EntityJson.Str(m["days"]!["from"]), EntityJson.Str(m["days"]!["to"]) }))
                .OfType<string>().Where(n => !RecordChildPick.Read(parameters.GetValueOrDefault("with")).ContainsKey(n)).Distinct(StringComparer.Ordinal).ToList(),   // SCRUM-1250 (wave 2c)
            Conditioned = allNodes.Select(m => m["where"]).OfType<JsonObject>().SelectMany(w => RecordWhere.FieldNames(w)).Distinct(StringComparer.Ordinal).ToList(),   // SCRUM-1250 (E13; P8: the own fields of the new parts)
        };
    }

    /// <summary>SCRUM-1263: whether a total, group or filter is over a field the reader may not read, which would show its values. SCRUM-1301: one check, asked by the query and by <see cref="MayAsync"/>.</summary>
    private static bool ReadsHidden(RecordType type, IReadOnlyCollection<string> roles, Reads reads)
        => type.HiddenFrom(roles) is { Count: > 0 } hidden && reads.Groups.Concat(reads.ValueFields).Concat(reads.Filterable).Concat(reads.Conditioned).Concat(reads.Other).Any(hidden.Contains);

    private static readonly HashSet<string> Functions = new(StringComparer.Ordinal) { "count", "countDistinct", "sum", "avg", "min", "max" };
    private static readonly HashSet<string> Derived = new(StringComparer.Ordinal) { "share", "ratio", "expr" };
    private static readonly IReadOnlyCollection<string> ExprRoots = ["measures", "settings"];   // SCRUM-1209
    public string Key => "record-aggregate";

    /// <summary>The group fields: one name, or a list of one or two (JSON text in the request).</summary>
    public static IReadOnlyList<string> GroupNames(JsonNode? node)
    {
        if (node is JsonArray a) return a.Select(x => EntityJson.Str(x) ?? "").ToList();
        if (node is null || EntityJson.Str(node) is not { } s) return Array.Empty<string>();
        return s.TrimStart().StartsWith('[') ? GroupNames(JsonNode.Parse(s)) : new[] { s };
    }

    public static IReadOnlyList<string> GroupNames(string? text) => text is null ? Array.Empty<string>() : GroupNames(JsonValue.Create(text));

    /// <summary>SCRUM-1250 (E6): the group field is a date taken by month (<c>yyyy-MM</c>); with <see cref="Months"/> only the last months up to the one of <see cref="Now"/> are kept, a month without rows counting 0.</summary>
    public sealed record MonthBucket(int? Months, DateTime Now, bool Empty = false);   // SCRUM-1087: Empty, every month between the first and the last

    /// <summary>SCRUM-1250 (E6): <c>"bucket": "month"</c> (and <c>"months": n</c>) of the parameters; null when the source does not bucket.</summary>
    private static MonthBucket? BucketOf(IReadOnlyDictionary<string, string?> parameters)
        => parameters.GetValueOrDefault("bucket") == "month"
            ? new MonthBucket(int.TryParse(parameters.GetValueOrDefault("months"), CultureInfo.InvariantCulture, out var window) ? Math.Clamp(window, 1, EntityAggregateProvider.MaxMonths) : null, DateTime.Now, parameters.GetValueOrDefault("emptyMonths") == "true") : null;

    /// <summary>A measure worked out from other measures after the grouping: share of the total of <c>Of</c>, or <c>Of</c> divided by <c>By</c>.</summary>
    public sealed record DerivedMeasure(string Name, string Function, string Of, string? By, string? Expr = null, string? Settings = null);

    /// <summary>Groups the rows (the group values first, then the measured values) by one or two fields and adds the derived measures. Pure, so it is tested without a database.</summary>
    public static List<Dictionary<string, object?>> Compute(IEnumerable<object?[]> rows, IReadOnlyList<string> groups, IReadOnlyList<AggregateMeasure> measures, IReadOnlyList<DerivedMeasure> derived,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>? settings = null, MonthBucket? bucket = null)
    {
        List<Dictionary<string, object?>> result;
        if (groups.Count == 0)
        {
            // no groupBy: one row of totals over all the rows read (a count of 0 when there are none)
            const string all = "\u001Fall";
            var shiftedUp = measures.Select(m => m with { ValueIndex = m.ValueIndex + 1, FilterIndex = m.FilterIndex + 1 }).ToList();   // SCRUM-1250 (E13): a measure's where column too
            result = EntityAggregateProvider.Aggregate(rows.Select(r => new object?[] { "" }.Concat(r).ToArray()), all, shiftedUp)
                .Select(row => row.Where(kv => kv.Key != all).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal)).ToList();
            if (result.Count == 0) result.Add(measures.ToDictionary(m => m.Name, m => m.Function == "count" ? (object?)0 : null, StringComparer.Ordinal));
        }
        else if (groups.Count == 1)
            result = bucket is null ? EntityAggregateProvider.Aggregate(rows, groups[0], measures) : EntityAggregateProvider.Months(rows, groups[0], measures, bucket.Months, bucket.Now, bucket.Empty);   // SCRUM-1250 (E6)
        else
        {
            const string sep = "\u001F", key = "\u001Fgroup";
            var originals = new Dictionary<string, (object? A, object? B)>(StringComparer.Ordinal);
            var keyed = rows.Select(r =>
            {
                var k = (r[0]?.ToString() ?? "") + sep + (r[1]?.ToString() ?? "");
                originals.TryAdd(k, (r[0], r[1]));
                return new object?[] { k }.Concat(r.Skip(2)).ToArray();
            }).ToList();
            var shifted = measures.Select(m => m with { ValueIndex = m.ValueIndex - 1, FilterIndex = m.FilterIndex - 1 }).ToList();   // SCRUM-1250 (E13): a measure's where column too
            result = EntityAggregateProvider.Aggregate(keyed, key, shifted).Select(row =>
            {
                var (a, b) = originals[(string)row[key]!];
                var shaped = new Dictionary<string, object?>(StringComparer.Ordinal) { [groups[0]] = a ?? "", [groups[1]] = b ?? "" };
                foreach (var (n, v) in row) if (n != key) shaped[n] = v;
                return shaped;
            }).ToList();
        }
        foreach (var d in derived)
        {
            if (d.Function == "expr")   // SCRUM-1209: an expression over the group's values, the measures before it and a settings row
            {
                IReadOnlyDictionary<string, object?>? settingsRow = null;
                var missing = d.Settings is { } settingsKey && (settings is null || !settings.TryGetValue(settingsKey, out settingsRow));
                var compiled = !missing && ExpressionCompiler.TryCompile(d.Expr ?? "", out var c, out _, ExprRoots) ? c : null;
                var shownSettings = settingsRow is null ? new Dictionary<string, object?>() : RecordRules.Shown(settingsRow);
                foreach (var r in result)
                {
                    object? value = null;
                    if (compiled is not null)
                        try
                        {
                            value = compiled.Evaluate(new ExpressionContext(new Dictionary<string, object?>
                                { ["measures"] = new Dictionary<string, object?>(r, StringComparer.Ordinal), ["settings"] = shownSettings }, DateTime.Today)) switch
                            {
                                double n when double.IsFinite(n) => Math.Round((decimal)n, 6),
                                bool b => b,
                                string t => t,
                                _ => null,
                            };
                        }
                        catch (ExpressionException) { value = null; }
                        catch (OverflowException) { value = null; }
                    r[d.Name] = value;
                }
            }
            else if (d.Function == "share")
            {
                var total = result.Sum(r => Num(r.GetValueOrDefault(d.Of)) ?? 0m);
                foreach (var r in result) r[d.Name] = total == 0m || Num(r.GetValueOrDefault(d.Of)) is not { } part ? null : (object?)Math.Round(part / total, 6);
            }
            else
                foreach (var r in result)
                    r[d.Name] = Num(r.GetValueOrDefault(d.Of)) is { } top && Num(r.GetValueOrDefault(d.By!)) is { } bottom && bottom != 0m ? (object?)Math.Round(top / bottom, 6) : null;
        }
        return result;
    }

    private static decimal? Num(object? v) => v switch
    {
        null => null,
        decimal m => m,
        int i => i,
        long l => l,
        double d => (decimal)d,
        _ => decimal.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Number, CultureInfo.InvariantCulture, out var x) ? x : null,
    };
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        RecordAccess.CheckAllRows(parameters, errors);   // SCRUM-1250 (wave 2d)
        OpenCounts.Check(parameters, errors);   // SCRUM-1087
        RecordAccess.CheckPermission(parameters?[RecordAccess.Permission], "/permission", errors);   // SCRUM-1364
        var groups = GroupNames(parameters?["groupBy"]);
        var groupNode = parameters?["groupBy"];
        if ((groupNode is not null && groups.Count == 0) || groups.Count > 2 || groups.Any(g => !RecordSql.IsName(g)) || groups.Distinct(StringComparer.Ordinal).Count() != groups.Count)
            errors.Add(new("/groupBy", "invalid-name", "Def_Err_Key", "groupBy is a field name or a list of two different field names; left out, the result is one row of totals."));
        if (parameters?["bucket"] is { } bucketNode && (EntityJson.Str(bucketNode) != "month" || groups.Count != 1))   // SCRUM-1250 (E6)
            errors.Add(new("/bucket", "wrong-type", "Def_Err_Type", "bucket is \"month\" and groups the one date field of groupBy by month (yyyy-MM)."));
        if (parameters?["emptyMonths"] is { } emptyNode && (parameters["bucket"] is null || parameters["months"] is not null || !(emptyNode is JsonValue ev && ev.TryGetValue<bool>(out _))))   // SCRUM-1087
            errors.Add(new("/emptyMonths", "wrong-type", "Def_Err_Type", "emptyMonths is true or false, with bucket \"month\" and without months: a month without rows between the first and the last one counts 0."));
        if (parameters?["months"] is { } monthsNode && (parameters["bucket"] is null || !(monthsNode is JsonValue mo && mo.TryGetValue<int>(out var months) && months is >= 1 and <= EntityAggregateProvider.MaxMonths)))
            errors.Add(new("/months", "range", "Def_Err_Range", $"months is a whole number from 1 to {EntityAggregateProvider.MaxMonths}, with bucket \"month\": the last months up to the current one, a month without rows counting 0."));
        if (parameters?["maxRows"] is { } mr && !(mr is JsonValue mv && mv.TryGetValue<int>(out var max) && max is >= 1 and <= EntityAggregateProvider.AbsoluteMaxRows)) errors.Add(new("/maxRows", "range", "Def_Err_Range", $"maxRows is a whole number from 1 to {EntityAggregateProvider.AbsoluteMaxRows}."));
        if (parameters?["measures"] is not JsonArray measures || measures.Count is 0 or > MaxMeasures) { errors.Add(new("/measures", "required", "Def_Err_Required", $"measures is a list of 1 to {MaxMeasures} aggregates.")); return errors; }
        var names = new HashSet<string>(groups, StringComparer.Ordinal);
        var measured = new HashSet<string>(StringComparer.Ordinal);   // the plain measures a share or ratio may name
        for (var i = 0; i < measures.Count; i++)
        {
            if (measures[i] is not JsonObject m) { errors.Add(new($"/measures/{i}", "wrong-type", "Def_Err_Type", "A measure is an object.")); continue; }
            var name = EntityJson.Str(m["name"]);
            if (name is null || string.IsNullOrWhiteSpace(name) || !names.Add(name)) errors.Add(new($"/measures/{i}/name", "duplicate", "Def_Err_Duplicate", "A measure has a name of its own (the column key)."));
            var fn = EntityJson.Str(m["fn"]);
            if (fn == "expr")   // SCRUM-1209
            {
                if (EntityJson.Str(m["expr"]) is not { } source || !ExpressionCompiler.TryCompile(source, out _, out _, ExprRoots))
                    errors.Add(new($"/measures/{i}/expr", "invalid-expression", "Def_Err_Type", "expr is an expression over measures (the group values and the measures before it) and settings."));
                if (m["settings"] is { } st && (EntityJson.Str(st) is not { } sk || !RecordSql.TypeKey.IsMatch(sk)))
                    errors.Add(new($"/measures/{i}/settings", "invalid-name", "Def_Err_Key", "settings names the record type whose newest active row the expression reads."));
                continue;
            }
            if (fn is not null && Derived.Contains(fn))
            {
                if (EntityJson.Str(m["of"]) is not { } of || !measured.Contains(of)) errors.Add(new($"/measures/{i}/of", "unknown-measure", "Def_Err_Type", $"{fn} names an earlier count, sum, avg, min or max measure (of)."));
                if (fn == "ratio" && (EntityJson.Str(m["by"]) is not { } by || !measured.Contains(by))) errors.Add(new($"/measures/{i}/by", "unknown-measure", "Def_Err_Type", "ratio divides by an earlier count, sum, avg, min or max measure (by)."));
                continue;
            }
            // SCRUM-1250 (E13): a plain measure may count or total only the rows that pass its own where (the record where grammar, with the operator form)
            if (m["where"] is { } measureWhere && !RecordFilter.IsWhere(measureWhere, requireEntry: true))
                errors.Add(new($"/measures/{i}/where", "wrong-type", "Def_Err_Type", "A measure where is an object of at least one field: a value, or operators (eq, ne, gt, gte, lt, lte, in, notIn, null)."));
            if (fn is null || !Functions.Contains(fn)) errors.Add(new($"/measures/{i}/fn", "unknown-function", "Def_Err_Type", "fn is count, sum, avg, min, max, share, ratio or expr."));
            else if (m["days"] is { } daysNode)   // SCRUM-1250 (wave 2c)
            {
                if (fn is "count" or "countDistinct" || daysNode is not JsonObject { Count: 2 } days || !RecordSql.IsName(EntityJson.Str(days["from"])) || !RecordSql.IsName(EntityJson.Str(days["to"])))
                    errors.Add(new($"/measures/{i}/days", "wrong-type", "Def_Err_Type", "days is { from, to }: two date fields (or aliases of with) of a sum, avg, min or max measure; its value is the days from the first to the second."));
                else if (name is not null) measured.Add(name);
            }
            else if (fn != "count" && !RecordSql.IsName(EntityJson.Str(m["field"]))) errors.Add(new($"/measures/{i}/field", "required", "Def_Err_Required", $"{fn} reads a number field (field)."));
            else if (name is not null) measured.Add(name);
        }
        if (parameters["where"] is { } w && w is not JsonObject) errors.Add(new("/where", "wrong-type", "Def_Err_Type", "where is an object: field to value."));
        foreach (var problem in RecordChildPick.Check(parameters["with"])) errors.Add(new("/with", "wrong-type", "Def_Err_Type", problem));   // SCRUM-1250 (wave 2c)
        if (parameters["limit"] is { } lim && !(lim is JsonValue lv && lv.TryGetValue<int>(out var limit) && limit is >= 1 and <= 1000)) errors.Add(new("/limit", "range", "Def_Err_Range", "limit is a whole number from 1 to 1000: the groups kept after the sort."));
        if (parameters["sort"] is { } srt && (srt is not JsonArray sa || sa.Count is 0 or > 3 || EntityJson.Names(sa).Any(n => !RecordSql.IsName(n.TrimStart('-'))))) errors.Add(new("/sort", "invalid-name", "Def_Err_Key", "sort is a list of up to 3 group or measure names, a leading - for descending: the order when the request asks for none."));
        if (parameters["filterable"] is { } fl && (fl is not JsonArray || EntityJson.Names(fl).Any(n => !RecordSql.IsName(n))))   // SCRUM-1204
            errors.Add(new("/filterable", "invalid-name", "Def_Err_Key", "filterable is a list of the field names a page may filter (f.{field})."));
        RecordLookups.Check(parameters, groups, "groupBy fields", errors);   // SCRUM-1028: the label of a lookup group
        return errors;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var (gated, may) = await OpenCounts.GateAsync(scope.ServiceProvider, request.Parameters, request.Roles, ct);   // SCRUM-1283: the gate MayAsync asks
        var type = gated ?? throw new GridQueryException("unknown record type");
        if (!may) throw new UnauthorizedAccessException();
        var reads = Read(request.Parameters);
        var (groups, allNodes, valueFields, filterable) = reads;
        if (groups.Count > 2) throw new GridQueryException("groupBy names at most two fields");
        var measureNodes = allNodes.Where(m => !Derived.Contains(EntityJson.Str(m["fn"]) ?? "")).ToList();
        var derived = allNodes.Where(m => Derived.Contains(EntityJson.Str(m["fn"]) ?? "")).Select(m => new DerivedMeasure(EntityJson.Str(m["name"])!, EntityJson.Str(m["fn"])!, EntityJson.Str(m["of"]) ?? "", EntityJson.Str(m["by"]), EntityJson.Str(m["expr"]), EntityJson.Str(m["settings"]))).ToList();
        if (RecordFields.Unknown(type, groups.Concat(valueFields)) is { } unknown) throw new GridQueryException($"'{unknown}' is not a field of {type.Key}.");
        var bucket = BucketOf(request.Parameters);   // SCRUM-1250 (E6)
        if (bucket is not null && groups.Count == 1 && RecordFields.Of(type, groups[0]) is not { Type: "date" or "datetime" }) throw new GridQueryException($"'{groups[0]}' is not a date field of {type.Key}: a month bucket groups a date.");
        if (valueFields.FirstOrDefault(v => RecordFields.Of(type, v)!.Type is not ("number" or "decimal")) is { } notNumber) throw new GridQueryException($"'{notNumber}' is not a number field.");
        // SCRUM-1250 (E13): each distinct measure where is one bit column after the values; its measure counts or totals the rows where it is 1
        var measureWheres = measureNodes.Select(m => m["where"]).OfType<JsonObject>().Select(w => w.ToJsonString()).Distinct(StringComparer.Ordinal).ToList();
        // SCRUM-1250 (wave 2c): after the measure wheres come one column for each days measure (the days from one date to another, worked out by the database) and each distinct count (the field)
        var extra = new List<(JsonObject Node, string Sql)>();
        var picks = RecordChildPick.Read(request.Parameters.GetValueOrDefault("with"));
        if (RecordFields.Unknown(type, RecordChildPick.OwnFields(picks)) is { } notTied) throw new GridQueryException($"'{notTied}' is not a field of {type.Key}.");
        if (RecordFields.Unknown(type, reads.Other) is { } notRead) throw new GridQueryException($"'{notRead}' is not a field of {type.Key}.");
        string DateColumn(string name)
            => picks.TryGetValue(name, out var pick) ? RecordChildPick.Sql(type, pick) ?? throw new GridQueryException($"The pick '{name}' of with is not set up.")
                : RecordFields.Of(type, name) is { Type: "date" or "datetime" } ? RecordSql.Column(type, name) : throw new GridQueryException($"'{name}' is not a date field of {type.Key} or an alias of with.");
        foreach (var m in measureNodes)
            if (m["days"] is JsonObject days) extra.Add((m, $"CAST(DATEDIFF_BIG(second, {DateColumn(EntityJson.Str(days["from"])!)}, {DateColumn(EntityJson.Str(days["to"])!)}) AS float) / 86400.0"));
            else if (EntityJson.Str(m["fn"]) == "countDistinct") extra.Add((m, RecordSql.Column(type, EntityJson.Str(m["field"])!)));
        var asked = measureNodes.Select(m => new RecordAggregateSql.Asked(EntityJson.Str(m["fn"])!,
            extra.FindIndex(e => e.Node == m) is var at and >= 0 ? groups.Count + valueFields.Count + measureWheres.Count + at
                : EntityJson.Str(m["fn"]) == "count" ? null : valueFields.IndexOf(EntityJson.Str(m["field"])!) + groups.Count,
            m["where"] is JsonObject mw ? groups.Count + valueFields.Count + measureWheres.IndexOf(mw.ToJsonString()) : null)).ToList();
        var measures = measureNodes.Select((m, i) => AggregateMeasure.Grouped(m, groups.Count + i)).ToList();
        var maxRows = int.TryParse(request.Parameters.GetValueOrDefault("maxRows"), CultureInfo.InvariantCulture, out var configured) ? Math.Clamp(configured, 1, EntityAggregateProvider.AbsoluteMaxRows) : EntityAggregateProvider.DefaultMaxRows;

        var parameters = new List<object?> { maxRows + 1 };
        var filter = new RecordFilter(type, parameters);
        if (!RecordAccess.AllRows(request.Parameters)) RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);   // SCRUM-1005: a count never includes a row the user may not see; SCRUM-1250 (wave 2d): allRows counts the rows the where keeps
        string? Asked(string name) => request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value ?? request.Query?.GetValueOrDefault(name);
        filter.Fixed(await RecordWhere.PrepareAsync(scope.ServiceProvider, filter, type, JsonNode.Parse(request.Parameters.GetValueOrDefault("where") ?? "{}") as JsonObject, Asked, ct), request.UserName);   // SCRUM-1250 (P8)
        // SCRUM-1204: the page filters (f.{field}) on the fields named in filterable, so a detail page totals the children of its own record; without filterable they are not applied
        if (RecordFields.Unknown(type, filterable) is { } notField) throw new GridQueryException($"'{notField}' is not a field of {type.Key}.");
        if (filterable.Count > 0) foreach (var f in request.Grid.Filters) filter.Column(f, filterable);
        if (ReadsHidden(type, request.Roles, reads)) throw new UnauthorizedAccessException();   // SCRUM-1263, SCRUM-1301: the check MayAsync asks
        if (RecordFields.Unknown(type, reads.Conditioned) is { } notTested) throw new GridQueryException($"'{notTested}' is not a field of {type.Key}.");   // SCRUM-1250 (E13)
        var columns = groups.Concat(valueFields).ToList();
        var selected = columns.Select(c => RecordSql.Column(type, c)).ToList();
        foreach (var measureWhere in measureWheres)   // SCRUM-1250 (E13): the measure's where as a bit, its values parameters of the same read
        {
            var tested = new RecordFilter(type, parameters);
            tested.Fixed(await RecordWhere.PrepareAsync(scope.ServiceProvider, tested, type, JsonNode.Parse(measureWhere) as JsonObject, Asked, ct), request.UserName);   // SCRUM-1087: a measure may test a path, and its parameters
            selected.Add($"CAST(CASE WHEN {tested.Condition} THEN 1 ELSE 0 END AS bit)");
        }
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        selected.AddRange(extra.Select(e => e.Sql));
        // SCRUM-1384: the database groups, over every row the filter keeps; a month bucket is read as a date (not its text), so the months are cut from the value
        var keys = groups.Select(g => bucket is not null ? RecordAggregateSql.GroupKey.Month : RecordFields.Of(type, g) is { Type: "date" or "datetime" } ? RecordAggregateSql.GroupKey.Second : RecordAggregateSql.GroupKey.Plain).ToList();
        var names = Enumerable.Range(0, groups.Count + measures.Count).Select(at => "v" + at.ToString(CultureInfo.InvariantCulture)).ToList();
        var rows = await RecordDb.RowsAsync(db, RecordAggregateSql.Of(selected, RecordSql.Quoted(type.Key) + filter.Sql, keys, asked), parameters, names, ct);
        EntityGroups.Refuse(rows.Count, maxRows);
        var settingsKeys = derived.Select(d => d.Settings).OfType<string>().Distinct(StringComparer.Ordinal).ToList();   // SCRUM-1209
        var settings = settingsKeys.Count == 0 ? null : await RecordRules.SettingsAsync(scope.ServiceProvider, db, settingsKeys, ct);
        var grouped = Compute(rows.Select(r => names.Select((n, at) => bucket is not null && at == 0 ? r[n] : RecordValues.Shown(r[n])).ToArray()), groups, measures, derived, settings, bucket);
        // SCRUM-1028: a group by a lookup field gets the label of the row it points to (lookups name group fields)
        await RecordLookups.ApplyAsync(scope.ServiceProvider, db, type, grouped, request.Parameters.GetValueOrDefault("lookups"), request.Roles, request.UserName, request.Culture, ct);
        // SCRUM-1250 (wave 2c): `sort` is the order when the request asks for none, `limit` keeps the first groups of the order
        var sortRequest = request.Grid;
        if (sortRequest.Sort.Count == 0 && JsonNode.Parse(request.Parameters.GetValueOrDefault("sort") ?? "[]") is JsonArray defaultSort && defaultSort.Count > 0)
            sortRequest = sortRequest with { Sort = EntityJson.Names(defaultSort).Select(n => new GridSort(n.TrimStart('-'), n.StartsWith('-'))).ToList() };
        if (int.TryParse(request.Parameters.GetValueOrDefault("limit"), CultureInfo.InvariantCulture, out var keep) && keep > 0)
        {
            var all = EntityAggregateProvider.Shape(grouped, sortRequest with { Page = 1, PageSize = Math.Max(1, keep) });
            grouped = all.Items.Cast<Dictionary<string, object?>>().ToList();
            sortRequest = sortRequest with { Page = request.Grid.Page, PageSize = request.Grid.PageSize };
        }
        return EntityAggregateProvider.Shape(grouped, sortRequest);
    }
}

/// <summary>
/// The schema of the record types (SCRUM-38, ADR-0017 point 4): after the system definitions are shipped, every published record type gets its table in schema <c>mod</c> and every field its column.
/// Additive only: a missing table is created, a missing column is added; a removed field stays, a changed type or size is reported and waits for the schema-change planner (#13). Nothing is ever dropped
/// or altered. Then the data sources and actions that name a record type are checked against it, so a misspelled field is reported at start, not when a user opens the page.
/// </summary>
public static class RecordSchemaApplier
{
    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("RecordSchemaApplier");
        var db = services.GetRequiredService<PEMSDbContext>();
        var problems = new List<string>();
        if (!db.Database.IsSqlServer()) { log?.LogInformation("Record types: skipped, the database is not SQL Server."); return problems; }
        RecordWhere.UseModel(db.Model);   // SCRUM-1250 (P8): the entities an exists of a where may name
        var registry = new RecordTypeRegistry(services.GetRequiredService<IDefinitionStore>());
        var types = await registry.AllAsync(ct);
        var models = await registry.ModelsAsync(ct);   // SCRUM-1260: the models [m].[x] (their tables are the model schema applier's) join the rules and rollups checks
        if (types.Count == 0 && models.Count == 0) return problems;
        // SCRUM-1302 (A7): the dbo table and columns of each adopted model, from the EF metadata of its catalog entity
        if (services.GetService<EntityCatalog>() is { } adoptCatalog)
            foreach (var adopted in models.Where(m => m.Adopt is not null))
            {
                problems.AddRange(ModelAdoptions.Register(adopted, adoptCatalog, db.Model));
                // SCRUM-1250 (P1): the view a table-per-type adoption reads, made again at every start (CREATE OR ALTER), so a changed column map is followed
                if (ModelAdoptions.TableOf(adopted.Key) is not { Parts: not null } split) continue;
                try
                {
                    await RecordDb.ExecuteAsync(db, ModelSql.EnsureSchema(adopted.Module!), [], ct);
                    await RecordDb.ExecuteAsync(db, ModelAdoptions.ViewSql(split), [], ct);
                }
                catch (DbException ex) { problems.Add($"model {adopted.Key}: adopt: the view over the two tables could not be made: {ex.Message}"); }
            }
        await RecordDb.ExecuteAsync(db, RecordSql.EnsureSchema, [], ct);
        // SCRUM-1270 (recovery): the record types whose table a model took over (its legacy); a table of theirs that is gone (moved) is not made again, empty, while one is still published
        var takenOver = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var d in await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Model, "core", ct))
            if (ModelTable.From(d)?.Legacy is { } legacy) takenOver.TryAdd(legacy.RecordType, d.Key);
        int created = 0, added = 0;
        var addedRollups = new Dictionary<RecordType, List<string>>();   // SCRUM-35: rollup columns added to a table that has rows
        foreach (var type in types)
        {
            try
            {
                var table = $"{RecordSql.Schema}.{type.Table}";
                var exists = Convert.ToInt32(await RecordDb.ScalarAsync(db, RecordSql.TableExists.Replace("@table", "@p0"), [table], ct), CultureInfo.InvariantCulture) == 1;
                if (!exists && takenOver.TryGetValue(type.Key, out var model))
                {
                    problems.Add($"record-type {type.Key}: the model {model} took over its table; it is not made again. Retire the record type (its module now runs on models).");
                    continue;
                }
                if (!exists)
                {
                    await RecordDb.ExecuteAsync(db, RecordSql.CreateTable(type), [], ct);
                    await RecordDb.ExecuteAsync(db, RecordSql.CreateRecordKeyIndex(type), [], ct);
                    created++;
                    continue;
                }
                var columns = await RecordDb.RowsAsync(db, RecordSql.Columns.Replace("@table", "@p0"), [table], ["name", "type", "max", "precision", "scale"], ct);
                var declared = columns.ToDictionary(c => (string)c["name"]!, c => RecordSql.Declared((string)c["type"]!, Convert.ToInt32(c["max"], CultureInfo.InvariantCulture), Convert.ToInt32(c["precision"], CultureInfo.InvariantCulture), Convert.ToInt32(c["scale"], CultureInfo.InvariantCulture)), StringComparer.OrdinalIgnoreCase);
                foreach (var field in type.Fields)
                {
                    if (!declared.TryGetValue(field.Name, out var existing))
                    {
                        await RecordDb.ExecuteAsync(db, RecordSql.AddColumn(type, field), [], ct);
                        added++;
                        if (field.Rollup is not null) (addedRollups.TryGetValue(type, out var list) ? list : addedRollups[type] = []).Add(field.Name);
                        continue;
                    }
                    if (!string.Equals(existing, field.SqlType, StringComparison.OrdinalIgnoreCase))
                        problems.Add($"record-type {type.Key}: the column '{field.Name}' is {existing}, the definition says {field.SqlType}; it is kept as it is until the schema-change planner moves it.");
                }
            }
            catch (DbException ex) { problems.Add($"record-type {type.Key}: {ex.Message}"); }
        }
        problems.AddRange(await CheckUsagesAsync(services.GetRequiredService<IDefinitionStore>(), types.Concat(models).ToList(), ct));   // SCRUM-1258: a data source or action may name a model m.x
        // SCRUM-1006: a lookup to a platform entity names an entity of the catalog with a whole-number key; SCRUM-1302 (E1-A9 part a): a model's too, and its targetLabel is readable
        if (services.GetService<EntityCatalog>() is { } catalog)
            foreach (var t in types.Concat(models)) problems.AddRange(RecordEntityLookups.Problems(t, catalog).Concat(RecordLinkTargets.Problems(t, catalog)));   // SCRUM-1080: the targets of the link lists
        // SCRUM-1007: the settings and counted record types of the save rules exist and have the names the rules use
        var typesByKey = types.Concat(models).ToDictionary(t => t.Key, StringComparer.Ordinal);   // SCRUM-1260: a rule or rollup may name a model, a model's a record type
        foreach (var t in types.Concat(models)) problems.AddRange(RecordRules.Problems(t, typesByKey));
        foreach (var t in types.Concat(models)) problems.AddRange(RecordRowAccess.Problems(t, typesByKey));   // SCRUM-1302 (E1-A2): the member models of exists
        foreach (var t in types.Concat(models)) problems.AddRange(RecordTrees.Problems(t));   // SCRUM-1302 (A11): a tree lookup points to its own model
        // SCRUM-35: the child record types of the rollup fields exist and point back; a rollup column just added is worked out for the rows the table has
        foreach (var t in types.Concat(models)) problems.AddRange(RecordRollups.Problems(t, typesByKey));
        foreach (var (t, names) in addedRollups)
        {
            try { await RecordRollups.RecomputeAsync(db, t, names, typesByKey, ct); }
            catch (DbException ex) { problems.Add($"record-type {t.Key}: the rollup fields could not be worked out: {ex.Message}"); }
        }
        log?.LogInformation("Record types: {Types} read, {Created} tables created, {Added} columns added.", types.Count, created, added);
        foreach (var p in problems) log?.LogError("Record type problem: {Problem}", p);
        return problems;
    }

    /// <summary>The record names used by data sources and actions (steps included) that the record types do not have.</summary>
    public static async Task<IReadOnlyList<string>> CheckUsagesAsync(IDefinitionStore store, IReadOnlyList<RecordType> types, CancellationToken ct)
    {
        var byKey = types.ToDictionary(t => t.Key, StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (var d in await store.ListPublishedAsync("data-source", "core", ct))
            if (JsonNode.Parse(d.PayloadJson) is JsonObject root && EntityJson.Str(root["provider"]) is "record" or "record-options" or "record-aggregate")
                problems.AddRange(Usage($"data-source {d.Key}", root["parameters"] as JsonObject, byKey));
        foreach (var d in await store.ListPublishedAsync("action", "core", ct))
        {
            if (JsonNode.Parse(d.PayloadJson) is not JsonObject root) continue;
            // SCRUM-1236: an override of a conventional action is checked against the record type its key names
            if (EntityJson.Str(root["kind"]) == ActionConventions.Kind)
            {
                if (!ActionConventions.TryParse(d.Key, out var typeKey, out var verb)) { problems.Add($"action {d.Key}: an action of kind convention has a key {{recordType}}-{{create|edit|update|toggle|delete}} or {{module}}.{{model}}.{{create|edit|update|toggle|delete}}."); continue; }
                var overrides = (root["parameters"] as JsonObject)?.DeepClone() as JsonObject ?? [];
                overrides["recordType"] = typeKey;
                root = new JsonObject { ["handler"] = ActionConventions.HandlerOf(verb), ["parameters"] = overrides };
            }
            var steps = new List<JsonObject> { root };
            if ((root["parameters"] as JsonObject)?["steps"] is JsonArray s) steps.AddRange(s.OfType<JsonObject>());
            foreach (var step in steps)
                if (EntityJson.Str(step["handler"]) is { } h && h.StartsWith("record.", StringComparison.Ordinal) && h != RecordBulkAction.HandlerKey)   // SCRUM-1250: record.bulk names no record type of its own
                {
                    problems.AddRange(Usage($"action {d.Key}", step["parameters"] as JsonObject, byKey));
                    if (NotApplicable(h, step["parameters"] as JsonObject, byKey) is { } notApplicable) problems.Add($"action {d.Key}: {notApplicable}");   // SCRUM-1250 (P2)
                    problems.AddRange(SourceUsage($"action {d.Key}", step["parameters"] as JsonObject, byKey));   // SCRUM-1004
                }
        }
        return problems;
    }

    /// <summary>
    /// SCRUM-1250 (P2): why the handler <paramref name="handler"/> does not apply to the record type its parameters name (not-applicable): <c>record.toggle</c> of the active switch and
    /// <c>record.delete</c> with <c>deactivate</c> on a model whose adopted table has no active column; null when it applies.
    /// </summary>
    public static string? NotApplicable(string handler, JsonObject? parameters, IReadOnlyDictionary<string, RecordType> types)
    {
        if (EntityJson.Str(parameters?["recordType"]) is not { } key || !types.TryGetValue(key, out var type) || !ModelAdoptions.LacksActive(type)) return null;
        var switchesOff = handler == "record.toggle" && (EntityJson.Str(parameters!["field"]) ?? "is-active") == "is-active"
            || handler == "record.delete" && parameters!["deactivate"] is JsonValue d && d.TryGetValue<bool>(out var deactivate) && deactivate;
        return switchesOff ? $"not-applicable: {handler} cannot switch off a record of {type.Key}, whose table has no active column (\"is-active\": null)." : null;
    }

    public static IEnumerable<string> Usage(string where, JsonObject? parameters, IReadOnlyDictionary<string, RecordType> types)
    {
        var key = EntityJson.Str(parameters?["recordType"]);
        if (key is null || !types.TryGetValue(key, out var type)) { yield return $"{where}: the record type '{key}' does not exist."; yield break; }
        var names = new List<string>();
        names.AddRange(EntityJson.Names(parameters!["fields"]));
        names.AddRange(EntityJson.Names(parameters["search"]).Select(n => RecordGridProvider.LabelSort(n)?.Lookup ?? n));   // SCRUM-1250 (G5): lookup.property names the lookup
        names.AddRange(EntityJson.Names(parameters["required"]));
        if (parameters["rowsFrom"] is JsonObject rowsFrom) names.AddRange(EntityJson.Names(rowsFrom["columns"]));   // SCRUM-1250 (G7)
        foreach (var k in new[] { "value", "label", "field", "order" }) if (EntityJson.Str(parameters[k]) is { } n) names.AddRange(k is "value" or "label" ? RecordLookups.Names(n) : [n]);   // SCRUM-1250 (wave 2, P7): a template names its fields
        if (parameters["exclude"] is JsonObject excluded) names.AddRange(RecordWhere.FieldNames(new JsonObject { [RecordWhere.NotExists] = excluded.DeepClone() }));
        names.AddRange(RecordAggregateProvider.GroupNames(parameters["groupBy"]));   // SCRUM-1009: one or two group fields
        names.AddRange(EntityJson.Names(parameters["filterable"]));   // SCRUM-1204
        if (parameters["tree"] is JsonObject tree) foreach (var k in new[] { "parent", "label" }) if (EntityJson.Str(tree[k]) is { } n) names.Add(n);   // SCRUM-1034
        if (parameters["map"] is JsonObject map) names.AddRange(map.Select(m => EntityJson.Str(m.Value) ?? ""));
        if (parameters["defaults"] is JsonObject defaults) names.AddRange(defaults.Select(x => x.Key));
        names.AddRange(RecordWhere.FieldNames(parameters["where"] as JsonObject));   // SCRUM-1250 (P8): the own fields a where reads ($or, exists, a path)
        if (parameters["unique"] is JsonArray unique) foreach (var u in unique.OfType<JsonObject>()) names.AddRange(EntityJson.Names(u["fields"]));
        if (parameters["measures"] is JsonArray measures) foreach (var m in measures.OfType<JsonObject>()) if (EntityJson.Str(m["field"]) is { } f) names.Add(f);
        foreach (var n in names.Distinct(StringComparer.Ordinal))
            if (RecordFields.Of(type, n) is null) yield return $"{where}: '{n}' is not a field of the record type {type.Key}.";
        foreach (var problem in RecordReadColumns.Problems(where, parameters, type, types)) yield return problem;   // SCRUM-1250 (wave 2, P5): the child of each count
    }

    /// <summary>SCRUM-1004: the names record.createFrom reads from its source record type (the keys of map, where, match, and order).</summary>
    public static IEnumerable<string> SourceUsage(string where, JsonObject? parameters, IReadOnlyDictionary<string, RecordType> types)
    {
        if (parameters?["source"] is not JsonObject source) yield break;
        var key = EntityJson.Str(source["recordType"]);
        if (key is null || !types.TryGetValue(key, out var type)) { yield return $"{where}: the source record type '{key}' does not exist."; yield break; }
        var names = new List<string>();
        if (parameters["map"] is JsonObject map) names.AddRange(map.Select(m => m.Key));
        if (source["match"] is JsonObject matched) names.AddRange(matched.Select(x => x.Key));
        names.AddRange(RecordWhere.FieldNames(source["where"] as JsonObject));   // SCRUM-1250 (P8)
        if (EntityJson.Str(source["order"]) is { } order) names.Add(order);
        foreach (var n in names.Distinct(StringComparer.Ordinal))
            if (RecordFields.Of(type, n) is null) yield return $"{where}: '{n}' is not a field of the source record type {type.Key}.";
    }
}
