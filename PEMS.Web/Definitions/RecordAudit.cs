using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1250: the audit log of the record engine. The EF context writes one audit row for each entity it saves (PEMSDbContext.PrepareAuditEntries); the engine writes its tables by SQL, so it writes the
// same rows here: entity, key, action (Insert, Update, Delete), "Prop: old -> new | ..." for an update, user and local time, in the transaction of the write. An adopted table keeps the names of its entity
// and properties, so its old and new history read as one; a model or record type is named by its key and field names. The old and new values come from the UPDATE itself (OUTPUT), so no extra read is made.
// Never written: the technical and secret properties the EF audit leaves out, and the value of a field with read roles of its own ("[changed]"): the log's readers may not be among them.

/// <summary>One column an audited statement sets: the bracketed column, its name in the log, the value given (<see cref="RecordAudit.AsStored"/>: as the statement stored it) and whether its value stays out of the log.</summary>
public sealed record RecordAuditColumn(string Column, string Name, object? Given, bool Masked);

/// <summary>One row of the audit log, without who and when.</summary>
public sealed record RecordAuditRow(string Entity, string Key, string Action, string? Changes);

public static class RecordAudit
{
    /// <summary>The value of a change the statement works out itself (a toggle, a total): the log shows what was stored.</summary>
    public static readonly object AsStored = new();

    /// <summary>The field of a table of the engine that is masked by its name: it has no property that could carry the mark (<see cref="SecretColumns"/>).</summary>
    private static readonly IReadOnlySet<string> OwnSecrets = new HashSet<string>(StringComparer.Ordinal) { "PasswordHash" };

    /// <summary>The audit rows one INSERT carries at most (SQL Server takes 2100 parameters).</summary>
    public const int MaxRows = 200;

    /// <summary>The entity name of the log: the EF entity of an adopted table, else the key of the model or record type.</summary>
    public static string EntityOf(RecordType type) => type.Adopt?.Entity ?? type.Key;

    /// <summary>
    /// The columns the log compares for a write of <paramref name="changes"/> (field or system column to its new value). An adopted table's change stamps are among them, as the EF audit names them;
    /// the engine's own stamps are not (the audit row says who and when).
    /// </summary>
    public static IReadOnlyList<RecordAuditColumn> Columns(RecordType type, IReadOnlyDictionary<string, object?> changes)
    {
        var columns = new List<RecordAuditColumn>();
        void Add(string column, string name, object? given, bool masked)
        {
            if (!Among(PEMSDbContext.NeverAuditedProperties, name)) columns.Add(new RecordAuditColumn(column, name, given, masked || Among(OwnSecrets, name) || AdoptedSecrets.Has(type.Adopt, RecordWhere.Model, name)));
        }
        foreach (var (field, value) in changes)
        {
            if (field == "id") continue;
            var names = Names(type, field);
            var written = ModelAdoptions.WriteColumns(type, field, value);
            for (var i = 0; i < written.Count; i++) Add(written[i].Column, names[i], written[i].Value, type.Field(field)?.ReadRoles is not null);
        }
        if (type.Adopt is { } adopt)
            foreach (var (system, slug) in new[] { ("updatedAtUtc", "updated-at"), ("updatedBy", "updated-by") })
                if (ModelAdoptions.HasSystem(type, system)) Add(RecordSql.Sys(type, system), adopt.System.GetValueOrDefault(slug) ?? slug, AsStored, false);
        return columns;
    }

    /// <summary>The names the log gives a field, one for each column a write of it sets: the entity's properties for an adopted table, else the field's own name.</summary>
    private static IReadOnlyList<string> Names(RecordType type, string field)
    {
        if (type.Adopt is not { } adopt) return [field];
        if (adopt.References.GetValueOrDefault(field) is { } reference) return reference.Type is null ? [reference.Id] : [reference.Id, reference.Type];
        if (adopt.Values.GetValueOrDefault(field) is { } values) return [values.Column];
        return [adopt.Columns.GetValueOrDefault(field) ?? adopt.System.GetValueOrDefault(field) ?? field];
    }

    /// <summary>Whether <paramref name="name"/> is one of the property names, also as a slug or in camel case (payload-json, payloadJson).</summary>
    private static bool Among(IReadOnlySet<string> names, string name)
    {
        var plain = name.Replace("-", "", StringComparison.Ordinal);
        return names.Any(n => string.Equals(n, plain, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The OUTPUT clause of an audited UPDATE: the id, then the old and the new value of each column.</summary>
    public static string Output(RecordType type, IReadOnlyList<RecordAuditColumn> columns)
        => $" OUTPUT INSERTED.{RecordSql.Sys(type, "id")}{string.Concat(columns.Select(c => $", DELETED.{c.Column}, INSERTED.{c.Column}"))}";

    /// <summary>
    /// The changed fields of one row as the EF audit writes them (<c>Prop: old -> new | Prop: old -> new</c>, "null" for no value); null when nothing changed, which writes no audit row. The new value is
    /// shown as it was given, as EF shows it (13, not the 13.0000 of the column).
    /// </summary>
    public static string? Summary(IReadOnlyList<RecordAuditColumn> columns, IReadOnlyList<(object? Old, object? New)> values)
    {
        var changes = new List<string>();
        for (var i = 0; i < columns.Count; i++)
        {
            var (old, stored) = values[i];
            if (Equals(old, stored)) continue;
            if (columns[i].Masked) { changes.Add($"{columns[i].Name}: [changed]"); continue; }
            var before = Text(old);
            var after = Text(ReferenceEquals(columns[i].Given, AsStored) ? stored : columns[i].Given);
            if (before != after) changes.Add($"{columns[i].Name}: {before} -> {after}");
        }
        return changes.Count == 0 ? null : string.Join(" | ", changes);
    }

    private static string Text(object? value) => value is null or DBNull ? "null" : value.ToString() ?? "null";

    /// <summary>The statement that writes <paramref name="rows"/> audit rows: @p0 the user name, @p1 its normalized form (for the user id), @p2 the time, then entity, key, action and changes of each row.</summary>
    public static string InsertSql(int rows)
    {
        static string P(int i) => "@p" + i.ToString(CultureInfo.InvariantCulture);
        var values = Enumerable.Range(0, rows).Select(r => 3 + r * 4).Select(i => $"({P(i)}, {P(i + 1)}, {P(i + 2)}, {P(i + 3)})");
        return "INSERT INTO [dbo].[AuditLogs] ([EntityName], [EntityKeyValue], [Action], [ChangedFieldsSummary], [UserId], [UserName], [Timestamp], [IsAIAssisted]) "
            + "SELECT v.[entity], v.[key], v.[action], v.[changes], (SELECT TOP (1) [Id] FROM [dbo].[AspNetUsers] WHERE [NormalizedUserName] = @p1), @p0, @p2, 0 "
            + $"FROM (VALUES {string.Join(", ", values)}) v ([entity], [key], [action], [changes]);";
    }

    internal static async Task WriteAsync(PEMSDbContext db, IReadOnlyList<RecordAuditRow> entries, string? userName, CancellationToken ct)
    {
        foreach (var part in entries.Chunk(MaxRows))
        {
            userName = PEMS.Application.Common.ActorName.Resolve(userName);
            var parameters = new List<object?> { userName, userName.ToUpperInvariant(), DateTime.Now };
            foreach (var entry in part)
            {
                parameters.Add(entry.Entity);
                parameters.Add(entry.Key);
                parameters.Add(entry.Action);
                parameters.Add(entry.Changes);
            }
            await RecordDb.ExecuteAsync(db, InsertSql(part.Length), parameters, ct);
        }
    }

    /// <summary>The write and its audit rows together: in the running transaction, else in one of their own.</summary>
    private static Task<T> TogetherAsync<T>(PEMSDbContext db, Func<Task<T>> body, CancellationToken ct)
        => db.Database.IsSqlServer() ? RecordTransaction.RunAsync(db, body, _ => true, ct) : body();   // another provider is refused by RecordDb

    /// <summary>Runs an INSERT of one row whose OUTPUT gives <paramref name="names"/> (the first is <c>id</c>), and writes its audit row. Returns the output.</summary>
    internal static Task<Dictionary<string, object?>> InsertAsync(PEMSDbContext db, RecordType type, string sql, IReadOnlyList<object?> parameters, IReadOnlyList<string> names, string? userName, CancellationToken ct)
        => TogetherAsync(db, async () =>
        {
            var inserted = (await RecordDb.RowsAsync(db, sql, parameters, names, ct))[0];
            await WriteAsync(db, [new RecordAuditRow(EntityOf(type), Text(inserted["id"]), "Insert", null)], userName, ct);
            return inserted;
        }, ct);

    /// <summary>
    /// Runs <c>UPDATE table SET set WHERE where</c> and writes an audit row for each row it changed. <paramref name="changes"/> names what <paramref name="set"/> sets, with the new values
    /// (<see cref="AsStored"/> for one the statement works out). Returns the number of rows the statement met, as a plain UPDATE does.
    /// </summary>
    internal static Task<int> UpdateAsync(PEMSDbContext db, RecordType type, string set, string where, IReadOnlyList<object?> parameters, IReadOnlyDictionary<string, object?> changes, string? userName, CancellationToken ct)
    {
        var columns = Columns(type, changes);
        if (type.Adopt is not null && ModelAdoptions.TableOf(type.Key) is { Parts: not null } split) return UpdateSplitAsync(db, type, split, set, where, parameters, columns, userName, ct);   // SCRUM-1250 (P1)
        return RunAsync(db, type, columns, $"UPDATE {RecordSql.Quoted(type.Key)} SET {set}{Output(type, columns)} WHERE {where};", parameters, userName, ct);
    }

    /// <summary>One UPDATE of a table-per-type write: the real table, its SQL without the id list (<c>... WHERE [Key] IN (</c>) and the positions of the audit columns its OUTPUT carries.</summary>
    public sealed record SplitUpdate(string Table, string Sql, IReadOnlyList<int> Columns);

    /// <summary>
    /// SCRUM-1250 (P1): the UPDATEs of a SET list over the two real tables of a table-per-type adoption: the items (<see cref="RecordSql.SplitSet"/>) grouped by the table that owns their
    /// column, the child first; each statement outputs its key and the old and new value of its own audit columns and ends with <c>WHERE key IN (</c>, where the ids follow. Pure.
    /// </summary>
    public static IReadOnlyList<SplitUpdate> SplitPlan(AdoptedTable table, string set, IReadOnlyList<RecordAuditColumn> columns)
    {
        var parts = table.Parts ?? throw new ArgumentException("The table is not a table-per-type adoption.", nameof(table));
        static string ColumnOf(string item) => item[..item.IndexOf('=', StringComparison.Ordinal)].Trim();
        var plan = new List<SplitUpdate>();
        foreach (var inBase in new[] { false, true })
        {
            var items = RecordSql.SplitSet(set).Where(i => table.BaseColumns.Contains(ColumnOf(i)) == inBase).ToList();
            if (items.Count == 0) continue;
            var own = Enumerable.Range(0, columns.Count).Where(i => table.BaseColumns.Contains(columns[i].Column) == inBase).ToList();
            var (real, key) = inBase ? (parts.Base, parts.BaseKey) : (parts.Child, parts.Key);
            plan.Add(new SplitUpdate(real, $"UPDATE {real} SET {string.Join(", ", items)} OUTPUT INSERTED.{key}{string.Concat(own.Select(i => $", DELETED.{columns[i].Column}, INSERTED.{columns[i].Column}"))} WHERE {key} IN (", own));
        }
        return plan;
    }

    /// <summary>
    /// SCRUM-1250 (P1): an audited UPDATE of a table-per-type adoption. The rows the WHERE meets are read from the view under an update lock, then each real table is updated for those ids
    /// (<see cref="SplitPlan"/>); the old and new values of the two statements make ONE audit row per record, under the adopted entity's name. Returns the number of rows met.
    /// </summary>
    private static Task<int> UpdateSplitAsync(PEMSDbContext db, RecordType type, AdoptedTable table, string set, string where, IReadOnlyList<object?> parameters, IReadOnlyList<RecordAuditColumn> columns,
        string? userName, CancellationToken ct)
        => TogetherAsync(db, async () =>
        {
            var met = await RecordDb.RowsAsync(db, $"SELECT {RecordSql.Sys(type, "id")} FROM {RecordSql.Quoted(type.Key)} WITH (UPDLOCK) WHERE {where};", parameters, ["id"], ct);
            var ids = met.Select(r => Convert.ToInt32(r["id"], CultureInfo.InvariantCulture)).ToList();
            if (ids.Count == 0) return 0;
            var values = ids.ToDictionary(id => id, _ => new (object? Old, object? New)[columns.Count]);
            foreach (var update in SplitPlan(table, set, columns))
            {
                var names = new List<string> { "id" };
                foreach (var i in update.Columns) { names.Add("old" + i.ToString(CultureInfo.InvariantCulture)); names.Add("new" + i.ToString(CultureInfo.InvariantCulture)); }
                foreach (var row in await RecordDb.RowsAsync(db, update.Sql + string.Join(", ", ids.Select(i => i.ToString(CultureInfo.InvariantCulture))) + ");", parameters, names, ct))
                    if (values.TryGetValue(Convert.ToInt32(row["id"], CultureInfo.InvariantCulture), out var held))
                        foreach (var i in update.Columns) held[i] = (row["old" + i.ToString(CultureInfo.InvariantCulture)], row["new" + i.ToString(CultureInfo.InvariantCulture)]);
            }
            var entries = new List<RecordAuditRow>();
            foreach (var id in ids)
                if (Summary(columns, values[id]) is { } changed) entries.Add(new RecordAuditRow(EntityOf(type), Text(id), "Update", changed));
            await WriteAsync(db, entries, userName, ct);
            return ids.Count;
        }, ct);

    /// <summary>The two INSERTs of a new row of a table-per-type adoption: the base row (its OUTPUT gives the key), then the child row with that key in <c>IdParam</c>; <c>NumberFrom</c> says which OUTPUT carries the number.</summary>
    public sealed record SplitInsert(string BaseSql, string ChildSql, string? NumberFrom);

    /// <summary>
    /// SCRUM-1250 (P1): the INSERT of a new row split over the two real tables: <paramref name="columns"/> and <paramref name="values"/> (pairwise) go to the table that owns each column;
    /// the base row is inserted first and gives the key, which the child row takes from the parameter <paramref name="idParam"/>. <paramref name="numberColumn"/>: the column of a numbered
    /// field, whose value the owning statement outputs after the key. Pure.
    /// </summary>
    public static SplitInsert SplitInsertPlan(AdoptedTable table, IReadOnlyList<string> columns, IReadOnlyList<string> values, string idParam, string? numberColumn = null)
    {
        var parts = table.Parts ?? throw new ArgumentException("The table is not a table-per-type adoption.", nameof(table));
        var inBase = Enumerable.Range(0, columns.Count).Where(i => table.BaseColumns.Contains(columns[i])).ToList();
        var inChild = Enumerable.Range(0, columns.Count).Except(inBase).ToList();
        var numberInBase = numberColumn is not null && table.BaseColumns.Contains(numberColumn);
        var baseOutput = $"OUTPUT INSERTED.{parts.BaseKey}{(numberInBase ? ", INSERTED." + numberColumn : "")}";
        var baseSql = inBase.Count == 0 ? $"INSERT INTO {parts.Base} {baseOutput} DEFAULT VALUES;"
            : $"INSERT INTO {parts.Base} ({string.Join(", ", inBase.Select(i => columns[i]))}) {baseOutput} VALUES ({string.Join(", ", inBase.Select(i => values[i]))});";
        var childOutput = numberColumn is not null && !numberInBase ? $" OUTPUT INSERTED.{numberColumn}" : "";
        var childSql = $"INSERT INTO {parts.Child} ({string.Join(", ", inChild.Select(i => columns[i]).Prepend(parts.Key))}){childOutput} VALUES ({string.Join(", ", inChild.Select(i => values[i]).Prepend(idParam))});";
        return new SplitInsert(baseSql, childSql, numberColumn is null ? null : numberInBase ? "base" : "child");
    }

    /// <summary>SCRUM-1250 (P1): runs <see cref="SplitInsertPlan"/> and writes ONE audit row; the output as <see cref="InsertAsync"/> gives it (<c>id</c>, then the number).</summary>
    internal static Task<Dictionary<string, object?>> InsertSplitAsync(PEMSDbContext db, RecordType type, AdoptedTable table, IReadOnlyList<string> columns, IReadOnlyList<string> values, IReadOnlyList<object?> parameters,
        string? numberColumn, string? numberName, string? userName, CancellationToken ct)
        => TogetherAsync(db, async () =>
        {
            var plan = SplitInsertPlan(table, columns, values, "@p" + parameters.Count.ToString(CultureInfo.InvariantCulture), numberColumn);
            var first = (await RecordDb.RowsAsync(db, plan.BaseSql, parameters, plan.NumberFrom == "base" ? ["id", "number"] : ["id"], ct))[0];
            var inserted = new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = first["id"] };
            var withId = new List<object?>(parameters) { first["id"] };
            if (plan.NumberFrom == "child") inserted[numberName!] = (await RecordDb.RowsAsync(db, plan.ChildSql, withId, ["number"], ct))[0]["number"];
            else await RecordDb.ExecuteAsync(db, plan.ChildSql, withId, ct);
            if (plan.NumberFrom == "base") inserted[numberName!] = first["number"];
            await WriteAsync(db, [new RecordAuditRow(EntityOf(type), Text(inserted["id"]), "Insert", null)], userName, ct);
            return inserted;
        }, ct);

    /// <summary>Runs an UPDATE that carries <see cref="Output"/> of <paramref name="columns"/> and writes its audit rows; the number of rows it met.</summary>
    internal static Task<int> RunAsync(PEMSDbContext db, RecordType type, IReadOnlyList<RecordAuditColumn> columns, string sql, IReadOnlyList<object?> parameters, string? userName, CancellationToken ct)
        => TogetherAsync(db, async () =>
        {
            static string Old(int i) => "old" + i.ToString(CultureInfo.InvariantCulture);
            static string New(int i) => "new" + i.ToString(CultureInfo.InvariantCulture);
            var names = new List<string> { "id" };
            for (var i = 0; i < columns.Count; i++) { names.Add(Old(i)); names.Add(New(i)); }
            var rows = await RecordDb.RowsAsync(db, sql, parameters, names, ct);
            var entries = new List<RecordAuditRow>();
            foreach (var row in rows)
                if (Summary(columns, columns.Select((_, i) => (row[Old(i)], row[New(i)])).ToList()) is { } changed)
                    entries.Add(new RecordAuditRow(EntityOf(type), Text(row["id"]), "Update", changed));
            await WriteAsync(db, entries, userName, ct);
            return rows.Count;
        }, ct);

    /// <summary>Deletes the row <paramref name="id"/> and writes its audit row; the number of rows deleted.</summary>
    internal static Task<int> DeleteAsync(PEMSDbContext db, RecordType type, int id, string? userName, CancellationToken ct)
        => TogetherAsync(db, async () =>
        {
            int deleted;
            if (type.Adopt is not null && ModelAdoptions.TableOf(type.Key) is { Parts: { } parts })   // SCRUM-1250 (P1): the child row first, then its base row
            {
                deleted = await RecordDb.ExecuteAsync(db, $"DELETE FROM {parts.Child} WHERE {parts.Key} = @p0;", [id], ct);
                if (deleted > 0) await RecordDb.ExecuteAsync(db, $"DELETE FROM {parts.Base} WHERE {parts.BaseKey} = @p0;", [id], ct);
            }
            else deleted = await RecordDb.ExecuteAsync(db, $"DELETE FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Sys(type, "id")} = @p0;", [id], ct);
            if (deleted > 0) await WriteAsync(db, [new RecordAuditRow(EntityOf(type), Text(id), "Delete", null)], userName, ct);
            return deleted;
        }, ct);
}

/// <summary>
/// SCRUM-1250 (wave 2, P9): the audit history of one record as a grid source:
/// <c>{ "kind": "grid", "provider": "record-audit", "parameters": { "recordType": "help.article", "also": ["HelpArticleTranslation"], "limit": 100, "roles": ["SystemAdmin"] } }</c>, asked as
/// <c>/d/{key}?f.id={id}</c>. The rows of the audit log whose entity is the record type's (<see cref="RecordAudit.EntityOf"/>) or one of <c>also</c> and whose key is the id, newest first
/// (then the highest log id): <c>timestamp</c>, <c>entityName</c>, <c>action</c>, <c>changes</c> (the summary as it was written: a masked value stays <c>[changed]</c>), <c>userName</c>, <c>id</c>.
/// <c>limit</c> is 1 to 500 (100 when left out). The reader needs the read right of the record type, the record must exist and pass row access (a record the reader may not see has no
/// history), and <c>roles</c>, when given, names who may read the history. Read only: the log feeds no decision.
/// </summary>
public sealed class RecordAuditProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    public const int DefaultLimit = 100, MaxLimit = 500, MaxAlso = 5;
    public string Key => "record-audit";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static readonly System.Text.RegularExpressions.Regex EntityName = new("^[A-Za-z][A-Za-z0-9.-]{0,127}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        if (parameters?["also"] is { } also && (also is not JsonArray names || names.Count is 0 or > MaxAlso || names.Any(n => !EntityName.IsMatch(EntityJson.Str(n) ?? ""))))
            errors.Add(new("/also", "wrong-type", "Def_Err_Type", $"also is a list of 1 to {MaxAlso} entity names whose audit rows carry the same key (for example the rows of a side table)."));
        if (parameters?["limit"] is { } limit && !(limit is JsonValue lv && lv.TryGetValue<int>(out var cap) && cap is >= 1 and <= MaxLimit))
            errors.Add(new("/limit", "wrong-type", "Def_Err_Type", $"limit is a whole number from 1 to {MaxLimit} ({DefaultLimit} when left out)."));
        // SCRUM-1082: "fields": only the changes of these columns (a row without one of them is left out); "gate": a named row gate of the model the reader must pass, else there is no history
        if (parameters?["fields"] is { } only && (only is not JsonArray onlyNames || onlyNames.Count is 0 or > 20 || onlyNames.Any(n => !EntityName.IsMatch(EntityJson.Str(n) ?? ""))))
            errors.Add(new("/fields", "wrong-type", "Def_Err_Type", "fields is a list of 1 to 20 column names as the audit log writes them."));
        if (parameters?["gate"] is { } gate && EntityJson.Str(gate) is not { Length: > 0 }) errors.Add(new("/gate", "wrong-type", "Def_Err_Type", "gate is the name of a row gate of the model."));
        if (parameters?["roles"] is { } roles && (roles is not JsonArray list || list.Count == 0 || list.Any(r => string.IsNullOrWhiteSpace(EntityJson.Str(r)))))
            errors.Add(new("/roles", "wrong-type", "Def_Err_Type", "roles is a list of role names: who may read the history beside the read right of the record."));
        return errors;
    }

    /// <summary>The roles the definition names (null: none named) hold one of the reader's.</summary>
    public static bool RoleAllows(string? rolesJson, IReadOnlyCollection<string> roles)
    {
        if (rolesJson is null) return true;
        JsonNode? node;
        try { node = JsonNode.Parse(rolesJson); }
        catch (System.Text.Json.JsonException) { return false; }
        return node is JsonArray named && named.Select(EntityJson.Str).OfType<string>().Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The entity names the history reads: the record type's own, then <c>also</c>.</summary>
    public static IReadOnlyList<string> Entities(RecordType type, string? alsoJson)
    {
        JsonNode? node;
        try { node = alsoJson is null ? null : JsonNode.Parse(alsoJson); }
        catch (System.Text.Json.JsonException) { node = null; }
        return (node as JsonArray ?? []).Select(EntityJson.Str).OfType<string>().Where(n => EntityName.IsMatch(n)).Take(MaxAlso).Prepend(RecordAudit.EntityOf(type)).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>SCRUM-1082: the parts of a change summary ("Name: old -> new | ...") that are of <paramref name="fields"/>; null when it has none. Pure.</summary>
    public static string? Only(string? summary, IReadOnlyCollection<string> fields)
    {
        var parts = (summary ?? "").Split(" | ").Where(p => fields.Any(f => p.StartsWith(f + ": ", StringComparison.OrdinalIgnoreCase))).ToList();
        return parts.Count == 0 ? null : string.Join(" | ", parts);
    }

    /// <summary>The cap of a source (<c>limit</c>, else <see cref="DefaultLimit"/>).</summary>
    public static int Limit(string? limit) => int.TryParse(limit, NumberStyles.None, CultureInfo.InvariantCulture, out var cap) && cap is >= 1 and <= MaxLimit ? cap : DefaultLimit;

    /// <summary>The read of the history of the record <paramref name="id"/>; the values go into <paramref name="parameters"/>.</summary>
    public static string Sql(IReadOnlyList<string> entities, int id, int limit, List<object?> parameters)
    {
        string Param(object? value) { parameters.Add(value); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); }
        var top = Param(limit);
        var names = string.Join(", ", entities.Select(e => Param(e)));
        return $"SELECT TOP ({top}) [Timestamp], [EntityName], [Action], [ChangedFieldsSummary], [UserName] FROM [dbo].[AuditLogs] WHERE [EntityName] IN ({names}) AND [EntityKeyValue] = {Param(id.ToString(CultureInfo.InvariantCulture))} ORDER BY [Timestamp] DESC, [AuditLogId] DESC;";
    }

    /// <summary>SCRUM-1283: the read of the record type and the named roles, as the run asks them first.</summary>
    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
        => await RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct) && RoleAllows(request.Parameters.GetValueOrDefault("roles"), request.Roles);

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var asked = request.Grid.Filters.FirstOrDefault(f => string.Equals(f.Field, "id", StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
        if (!int.TryParse(asked, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return ([], 0);
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        // the gate, in order: the read right of the record type, the record (it exists and the reader may see it), then the named roles
        var (gated, may) = await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct);
        var type = gated ?? throw new GridQueryException("unknown record type");
        if (!may) throw new UnauthorizedAccessException();
        var db = services.GetRequiredService<PEMSDbContext>();
        if (await RecordFields.RowAsync(db, type, id, ct) is null || !await RecordRowAccess.CanSeeAsync(db, type, id, request.Roles, request.UserName, ct)) return ([], 0);
        if (!RoleAllows(request.Parameters.GetValueOrDefault("roles"), request.Roles)) throw new UnauthorizedAccessException();
        if (request.Parameters.GetValueOrDefault("gate") is { Length: > 0 } gateName && !(await RecordGates.AllowedAsync(services, db, type, gateName, [id], request.Roles, request.UserName, ct)).Contains(id)) return ([], 0);   // SCRUM-1082
        var parameters = new List<object?>();
        var sql = Sql(Entities(type, request.Parameters.GetValueOrDefault("also")), id, Limit(request.Parameters.GetValueOrDefault("limit")), parameters);
        var rows = await RecordDb.RowsAsync(db, sql, parameters, ["timestamp", "entityName", "action", "changes", "userName"], ct);
        if (request.Parameters.GetValueOrDefault("fields") is { } onlyJson)   // SCRUM-1082
        {
            var only = EntityJson.Names(JsonNode.Parse(onlyJson)).ToList();
            foreach (var row in rows) row["changes"] = Only(row["changes"] as string, only);
            rows = rows.Where(r => r["changes"] is not null).ToList();
        }
        foreach (var row in rows)
        {
            foreach (var k in row.Keys.ToList()) row[k] = RecordValues.Shown(row[k]);
            row["id"] = id;
        }
        return (rows.Cast<object>().ToList(), rows.Count);
    }
}
