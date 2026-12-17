using System.Globalization;
using Microsoft.EntityFrameworkCore;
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
            if (!Among(PEMSDbContext.NeverAuditedProperties, name)) columns.Add(new RecordAuditColumn(column, name, given, masked || Among(PEMSDbContext.MaskedAuditProperties, name)));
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

    private static async Task WriteAsync(PEMSDbContext db, IReadOnlyList<RecordAuditRow> entries, string? userName, CancellationToken ct)
    {
        foreach (var part in entries.Chunk(MaxRows))
        {
            var parameters = new List<object?> { userName, userName?.ToUpperInvariant(), DateTime.Now };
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
        return RunAsync(db, type, columns, $"UPDATE {RecordSql.Quoted(type.Key)} SET {set}{Output(type, columns)} WHERE {where};", parameters, userName, ct);
    }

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
            var deleted = await RecordDb.ExecuteAsync(db, $"DELETE FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Sys(type, "id")} = @p0;", [id], ct);
            if (deleted > 0) await WriteAsync(db, [new RecordAuditRow(EntityOf(type), Text(id), "Delete", null)], userName, ct);
            return deleted;
        }, ct);
}
