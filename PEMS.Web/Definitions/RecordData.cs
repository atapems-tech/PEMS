using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// ADR-0017: reads of record types. The providers know no module: the record type (a definition) says which columns exist and who may read them; the data source
// definition says which of them a grid shows, searches, sorts and filters. Every identifier comes from the record type and is quoted, every value is a
// parameter, and the read permission and roles of the record type (plus the grants of the definition) are checked on every call.

/// <summary>The access check of a record type: its permissions and roles, and the grants kept for it.</summary>
public static class RecordAccess
{
    public static async Task<bool> CanReadAsync(IServiceProvider scope, RecordType t, IReadOnlyCollection<string> roles, CancellationToken ct)
        => (t.ReadRoles is null || t.ReadRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase)))
            && await OpensAsync(scope, t, t.ReadPermission, roles, ct);

    public static async Task<bool> CanWriteAsync(IServiceProvider scope, RecordType t, string? permission, IReadOnlyCollection<string> roles,
        CancellationToken ct)
        => (t.WriteRoles is null || t.WriteRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase)))
            && await OpensAsync(scope, t, permission, roles, ct);

    /// <summary>
    /// the gate of a provider that reads the record type (or model) its parameters name: the type (null when unknown; the provider refuses that for another
    /// reason) and whether the caller may read it. The providers' runs call this, and so does their <see cref="IAccessGate{TRequest}.MayAsync"/>.
    /// </summary>
    public static async Task<(RecordType? Type, bool May)> ReadGateAsync(IServiceProvider scope, IReadOnlyDictionary<string, string?> parameters,
        IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var type = await scope.GetRequiredService<RecordTypeRegistry>().GetAsync(parameters.GetValueOrDefault("recordType"), ct);
        if (type is null) return (null, true);
        // the type bound to the user's row grant, which the run filters by; a grant that gives the user no row at all closes the type
        // or the type under the permission the source names ("permission")
        if (await ReaderAsync(scope, type, parameters.GetValueOrDefault(Permission), roles, ct) is not { } bound) return (type, false);
        return (bound, AllRows(parameters) || RecordRowAccess.Reaches(bound, roles));
    }

    /// <summary>
    /// <c>"permission": "Module.Action"</c> on a part that reads the rows of a model for another module (a step, a data source, the source of
    /// record.createFrom, a lookup): who holds that permission reads, through this part only, every row its own conditions keep; the model's read right and row
    /// access are not asked. So the model keeps its own readers and no rule for the other module, whose users find nothing through the model's derived parts,
    /// lists, options or search. Field roles still hold.
    /// </summary>
    public const string Permission = "permission";

    /// <summary>The definition check of <see cref="Permission"/>: Module.Action, or several with | between them, of which the reader holds one .</summary>
    public static void CheckPermission(JsonNode? permission, string at, List<DefinitionFieldError> errors)
    {
        if (permission is not null && !(Str(permission) is { } named && named.Split('|').All(p => RecordSql.Permission.IsMatch(p))))
            errors.InvalidName(at, "permission is Module.Action, or several with | between them.");
    }

    /// <summary>The rows of the type as the part sees them: bound to the reader, or every row for a holder of the named <paramref name="permission"/>; null
    /// when the reader does not hold it. No read right is asked without one.</summary>
    public static async Task<RecordType?> RowsForAsync(IServiceProvider scope, RecordType type, string? permission, IReadOnlyCollection<string> roles,
        CancellationToken ct)
    {
        // a named permission opens nothing of a model with fixed access
        if (type.Fixed && !await CanReadAsync(scope, type, roles, ct)) return null;
        if (string.IsNullOrEmpty(permission) || type.Fixed) return await RecordRowAccess.BindAsync(scope, type, roles, ct);
        if (!await OpensAsync(scope, type, permission, roles, ct)) return null;
        return EveryRow(await RecordRowAccess.BindAsync(scope, type, roles, ct));
    }

    /// <summary>The type without its row access (its gates and field roles stay). Pure.</summary>
    public static RecordType EveryRow(RecordType type) => type with { RowAccess = null, RowGrant = null, RowGranted = null };

    /// <summary>The type for a read: under the model's read right and row access, or under the named <paramref name="permission"/>; null when the reader may
    /// not read it.</summary>
    public static async Task<RecordType?> ReaderAsync(IServiceProvider scope, RecordType type, string? permission, IReadOnlyCollection<string> roles,
        CancellationToken ct)
        => !string.IsNullOrEmpty(permission) || await CanReadAsync(scope, type, roles, ct) ? await RowsForAsync(scope, type, permission, roles, ct) : null;

    /// <summary>
    /// <c>"allRows": true</c> in a record grid: the source reads every row its <c>where</c> keeps, without the model's row access (its read permission and the
    /// source's own permission stay). Only for a list or count whose where is bound by a request parameter or by the signed-in user, or that names a permission
    /// (<see cref="CheckAllRows"/>): what is related to one record that every reader may see, or what is the user's own.
    /// </summary>
    public static bool AllRows(IReadOnlyDictionary<string, string?> parameters)
        => string.Equals(parameters.GetValueOrDefault("allRows"), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>The definition check of <c>allRows</c>: true, with a <see cref="Permission"/> or a where bound to the request or the signed-in user
    /// (<see cref="WhereWords.IsBound"/>), so nobody reads the whole model by leaving a parameter out .</summary>
    public static void CheckAllRows(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["allRows"] is not { } node) return;
        if (!IsYesNo(node)) errors.WrongType("/allRows", "allRows is true or false.");
        else if (On(node) && Str(parameters[Permission]) is null && !WhereWords.IsBound(parameters["where"]))
            errors.Required("/allRows", "A source that reads every row names a permission, or a where with a parameter the request must give (param:name, not "
                + "param:name?) or a user value ($userEmployee): it never reads the whole model.");
    }

    /// <summary><see cref="ReadGateAsync"/> in its own scope, for <see cref="IAccessGate{TRequest}.MayAsync"/>.</summary>
    public static async Task<bool> MayReadAsync(IServiceScopeFactory scopes, IReadOnlyDictionary<string, string?> parameters, IReadOnlyCollection<string> roles,
        CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return (await ReadGateAsync(scope.ServiceProvider, parameters, roles, ct)).May;
    }

    /// <summary>Whether the caller of an action may read the type it names; an action that names none is open here, its run refuses it.</summary>
    public static async Task<bool> MayReadAsync(IServiceScopeFactory scopes, ActionInvocation invocation, CancellationToken ct)
    {
        if (Str(invocation.Parameters?["recordType"]) is not { } key) return true;
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct);
        return type is not null && await CanReadAsync(scope.ServiceProvider, type, invocation.Roles, ct);
    }

    /// <summary>The definition kind whose grants count for the type: <c>record-type</c>, or <c>model</c> for a model of the redesign.</summary>
    internal static string KindOf(RecordType t) => t.IsModel ? SlugKinds.Model : DerivedDataSources.RecordTypeKind;

    /// <summary>The permission with the grants of the type; a model converted from a record type answers to the grants of its old key too.</summary>
    internal static Task<bool> OpensAsync(IServiceProvider scope, RecordType t, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var names = new List<(string Kind, string Key)> { (KindOf(t), t.Key) };
        if (t.IsModel && t.KeptKey != t.Key) names.Add((DerivedDataSources.RecordTypeKind, t.KeptKey));
        return scope.GetRequiredService<IDefinitionAccess>().CanOpenAsync(names, permission, roles, ct);
    }
}

/// <summary>Plain ADO.NET on the connection (and the running transaction) of the context, so a record write takes part in an <c>action.steps</c> transaction
/// like an entity write.</summary>
internal static class RecordDb
{
    /// <summary>Adds a value to the parameters of a statement; its name in the SQL.</summary>
    public static string Param(List<object?> parameters, object? value)
    {
        parameters.Add(value);
        return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The condition that a column holds a value, added to <paramref name="parameters"/>; an empty text counts as no value.</summary>
    public static string Holds(string column, object? value, List<object?> parameters)
        => column + (value is null or "" ? " IS NULL" : " = " + Param(parameters, value));

    /// <summary>The names of the parameters of a statement whose parameters are <paramref name="values"/>, for an IN list.</summary>
    public static string Marks<T>(IReadOnlyCollection<T> values) => string.Join(", ", values.Select((_, i) => "@p" + i.ToString(CultureInfo.InvariantCulture)));

    public static async Task<T> RunAsync<T>(PEMSDbContext db, string sql, IReadOnlyList<object?> parameters, Func<DbCommand, Task<T>> body,
        CancellationToken ct)
    {
        if (!db.Database.IsSqlServer()) throw new GridQueryException("Record types need SQL Server.");
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandTimeout = Math.Max(cmd.CommandTimeout, db.Database.GetCommandTimeout() ?? 120);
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

    /// <summary>The whole number a statement answers: a count, or 1 and 0.</summary>
    public static async Task<int> CountAsync(PEMSDbContext db, string sql, IReadOnlyList<object?> parameters, CancellationToken ct)
        => Convert.ToInt32(await ScalarAsync(db, sql, parameters, ct), CultureInfo.InvariantCulture);

    /// <summary>The id of a read row, which always carries one.</summary>
    public static int IdOf(IReadOnlyDictionary<string, object?> row) => Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);

    /// <summary>The rows of a query as name to value; the names are the ones given in <paramref name="names"/>, in column order.</summary>
    public static Task<List<Dictionary<string, object?>>> RowsAsync(PEMSDbContext db, string sql, IReadOnlyList<object?> parameters,
        IReadOnlyList<string> names, CancellationToken ct)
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

/// <summary>The fields and system columns of a record type by name, as field descriptions.</summary>
public static class RecordFields
{
    /// <summary>The column of a field as a reader in <paramref name="culture"/> sees it: for a Persian reader the Persian twin (<c>{name}Fa</c>) when it is not
    /// empty, else the field itself. Used for what is shown and sorted, never for what is written or filtered.</summary>
    public static string Shown(RecordType type, string name, string? culture)
        => culture is not null && culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase) && type.Twin(name) is { } twin
            ? $"COALESCE(NULLIF({RecordSql.Column(type, twin.Name)}, N''), {RecordSql.Column(type, name)})"
            : RecordSql.Column(type, name);

    private static Dictionary<string, RecordField> Columns(params (string Name, string Type)[] columns)
        => columns.ToDictionary(c => c.Name, c => new RecordField(c.Name, c.Type, null, false, 18, 2, false, false, null, null, null, null, null, null),
            StringComparer.Ordinal);

    private static readonly Dictionary<string, RecordField> SystemFields = Columns(("id", "number"), ("recordKey", "choice"), ("isActive", "bool"),
        ("createdAtUtc", "datetime"), ("createdBy", "user"), ("updatedAtUtc", "datetime"), ("updatedBy", "user"));

    /// <summary>The system columns of a model by their slugs (<see cref="RecordSql.ModelSystemColumns"/>); Record-key as a record type's recordKey.</summary>
    private static readonly Dictionary<string, RecordField> ModelSystemFields = Columns(("id", "number"), ("record-key", "choice"), ("is-active", "bool"),
        ("created-at", "datetime"), ("created-by", "user"), ("updated-at", "datetime"), ("updated-by", "user"));

    private static Dictionary<string, RecordField> SystemOf(RecordType type)
        => type.Adopt is { } adopt   // an adopted model has its id and the system columns it maps
            // read as a constant
            ? ModelSystemFields.Where(s => s.Key == "id" || adopt.System.ContainsKey(s.Key)
                || (adopt.Absent.Contains(s.Key) && ModelAdoptions.Required.Contains(s.Key)))
                .ToDictionary(s => s.Key, s => s.Value, StringComparer.Ordinal)
            : type.IsModel ? ModelSystemFields : SystemFields;

    /// <summary>Whether a column is kept in UTC: the stamps of a table the engine made. An adopted table keeps local time (guideline 14).</summary>
    public static bool IsUtc(RecordType type, string name)
        => type.Adopt is null && type.Field(name) is null && name is ("created-at" or "updated-at" or "createdAtUtc" or "updatedAtUtc");

    public static RecordField? Of(RecordType type, string? name) => name is null ? null : type.Field(name) ?? SystemOf(type).GetValueOrDefault(name);

    /// <summary>Every column of a row: the system columns, then the fields.</summary>
    public static IReadOnlyList<string> All(RecordType type) => SystemOf(type).Keys.Concat(type.Fields.Select(f => f.Name)).ToList();

    /// <summary>One row by id, as name to value; null when there is none.</summary>
    public static async Task<Dictionary<string, object?>?> RowAsync(PEMSDbContext db, RecordType type, int id, CancellationToken ct)
    {
        var names = All(type);
        var sql = $"SELECT {string.Join(", ", names.Select(n => RecordSql.Column(type, n)))} FROM {RecordSql.Quoted(type.Key)} WHERE "
            + $"{RecordSql.Sys(type, "id")} = @p0;";
        return (await RecordDb.RowsAsync(db, sql, [id], names, ct)).FirstOrDefault();
    }

    /// <summary>Checks the names a definition uses; the first unknown one, or null.</summary>
    public static string? Unknown(RecordType type, IEnumerable<string> names) => names.FirstOrDefault(n => Of(type, n) is null);

    /// <summary>The structural check of a data source or action naming a record type: the key and the shape of the names (the names themselves are checked
    /// against the record type when it runs).</summary>
    public static void CheckKey(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (Str(parameters?["recordType"]) is not { } key || !RecordSql.IsTypeKey(key))   // or the address m.x of a model
            errors.Required("/recordType", "parameters.recordType is the key of a record type (small letters, digits and -) or the address of a model "
                + "(module.model).");
    }

    public static void CheckNames(IEnumerable<string> names, string at, List<DefinitionFieldError> errors)
    {
        foreach (var n in names)
            if (!RecordSql.IsName(n)) errors.InvalidName(at, $"'{n}' is not a field name.");   // a slug names a field of a model
    }
}

/// <summary>What a request sends beside its paging: the parameters of the definition as JSON, and the values the page sends by name.</summary>
internal static class RecordRequests
{
    /// <summary>A parameter of the definition as JSON; null when there is none.</summary>
    public static JsonNode? Json(this IReadOnlyDictionary<string, string?> parameters, string key) => parameters.GetValueOrDefault(key) is { } text
        ? JsonNode.Parse(text) : null;

    /// <summary>Texts by name as the root of an expression ("values", "posted").</summary>
    public static Dictionary<string, object?> AsRoot(this IReadOnlyDictionary<string, string?> texts)
        => texts.ToDictionary(t => t.Key, t => (object?)t.Value, StringComparer.Ordinal);

    /// <summary>The value of the url equality filter of that name ("f.id=7").</summary>
    public static string? Filtered(this GridDataRequest request, string name)
        => request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value;

    /// <summary>The value of that name in the query of the request.</summary>
    public static string? Queried(this GridDataRequest request, string name) => request.Query?.GetValueOrDefault(name);

    /// <summary>The value the page sends by that name: its filter, else its query.</summary>
    public static string? Asked(this GridDataRequest request, string name) => request.Filtered(name) ?? request.Queried(name);

    /// <summary>The type a gate gives to a read; an unknown type or a reader without the right ends the request.</summary>
    public static RecordType Readable(this (RecordType? Type, bool May) gate)
    {
        var type = gate.Type ?? throw new GridQueryException("unknown record type");
        return gate.May ? type : throw new UnauthorizedAccessException();
    }
}
