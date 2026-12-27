using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The rows as they reach the table: insert, number, place and update.</summary>
public static partial class RecordWrites
{
    /// <summary>
    /// Inserts one row and writes its new id (and the number of a numbered field left empty) back into <paramref name="row"/>. SCRUM-1004: shared by record.create and record.createFrom.
    /// Never refuses (null). SCRUM-1250: with its audit row (<see cref="RecordAudit"/>).
    /// </summary>
    internal static async Task<ActionOutcome?> InsertAsync(PEMSDbContext db, RecordType type, Dictionary<string, object?> row, string? userName, CancellationToken ct,
        IReadOnlyDictionary<string, string>? tokens = null)
    {
        // SCRUM-1250 (P3, P4): a field stored in a side row or in link rows is written after the record's own row, in one transaction with it
        if (RecordSideRows.Any(type, row) && db.Database.CurrentTransaction is null)
            return await RecordTransaction.RunAsync(db, () => InsertAsync(db, type, row, userName, ct, tokens), _ => true, ct);
        // SCRUM-35: a numbered field left empty gets the next number of its pattern inside the insert (one statement, update lock)
        var numbered = type.Fields.FirstOrDefault(f => f.Numbering is not null && !ModelAdoptions.Waits(type, f.Name) && row.GetValueOrDefault(f.Name) is null or "");
        foreach (var f in type.Fields.Where(f => f.Rollup is { Measure: "count" or "sum" }))
            row[f.Name] = f.Type == "decimal" ? 0m : 0;   // SCRUM-35: a new record has no children yet
        // SCRUM-1350: two fields may read one column (the text of a status and the flow over it): the column is named once, by the flow's status field, else by the first field
        var status = ModelFlow.StatusField(type)?.Name;
        var writable = row.Where(r => r.Key != "id" && r.Key != numbered?.Name).OrderBy(r => r.Key == status ? 0 : 1).ToList();
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parameters = new List<object?> { PEMS.Application.Common.ActorName.Resolve(userName) };
        var columns = new List<string>();
        var values = new List<string>();
        void Set(string column, string value) { columns.Add(column); values.Add(value); }
        // SCRUM-1323 (G-WA): only where the table has it (an adopted table may not)
        if (ModelAdoptions.HasSystem(type, "createdBy")) Set(RecordSql.Sys(type, "createdBy"), "@p0");
        foreach (var (name, value) in writable)
            foreach (var (column, stored) in ModelAdoptions.WriteColumns(type, name, value))   // SCRUM-1302 (A8): a reference on an adopted table fills two columns
                if (named.Add(column)) Set(column, RecordDb.Param(parameters, stored));
        // SCRUM-1302 (A7): the entity's table has none of the engine's defaults: a new row is active (unless the save sets it) and stamped
        if (type.Adopt is { Write: true })
        {
            // SCRUM-1250 (P2): only the columns the table has
            if (ModelAdoptions.HasSystem(type, "isActive") && !row.ContainsKey(RecordSql.SystemName(type, "isActive"))) Set(RecordSql.Sys(type, "isActive"), "1");
            // SCRUM-1250: local time, as the entity's own services
            if (ModelAdoptions.HasSystem(type, "createdAtUtc")) Set(RecordSql.Sys(type, "createdAtUtc"), ModelAdoptions.Now(type));
        }
        var output = "INSERTED." + RecordSql.Sys(type, "id");
        if (numbered is not null)
        {
            var prefix = tokens is null ? RecordNumbering.Prefix(numbered.Numbering!, Clock.Now) : RecordNumbering.Prefix(numbered.Numbering!, Clock.Now, tokens);   // SCRUM-1302 (A9)
            var prefixParam = RecordDb.Param(parameters, prefix);
            var scope = RecordNumbering.ScopeWhere(type, numbered, row, parameters);   // SCRUM-1250: numberingScope, the sequence per document
            Set(RecordSql.Column(type, numbered.Name), RecordNumbering.NextSql(type, numbered, prefixParam, prefix.Length, scope));
            output += ", INSERTED." + RecordSql.Column(type, numbered.Name);
        }
        var sql = $"INSERT INTO {RecordSql.Quoted(type.Key)} ({string.Join(", ", columns)}) OUTPUT {output} VALUES ({string.Join(", ", values)});";
        var names = numbered is null ? new[] { "id" } : new[] { "id", numbered.Name };
        // SCRUM-1250 (P1): the base row, then the child row
        var inserted = type.Adopt is not null && ModelAdoptions.TableOf(type.Key) is { Parts: not null } split
            ? await RecordAudit.InsertSplitAsync(db, type, split, columns, values, parameters, numbered is null ? null : RecordSql.Column(type, numbered.Name), numbered?.Name, userName, ct)
            : await RecordAudit.InsertAsync(db, type, sql, parameters, names, userName, ct);
        row["id"] = RecordDb.IdOf(inserted);
        if (numbered is not null) row[numbered.Name] = inserted[numbered.Name];
        await RecordSideRows.WriteAsync(db, type, (int)row["id"]!, row, userName, ct);   // SCRUM-1250 (P3, P4)
        return null;
    }

    /// <summary>
    /// SCRUM-1379: inserts working rows of the engine (the lines of a staged file) in their order, many in one statement. They are no records of their own, so they have no number and no audit row
    /// (SCRUM-1250); every row names the same fields.
    /// </summary>
    internal static async Task InsertWorkRowsAsync(PEMSDbContext db, RecordType type, IReadOnlyList<Dictionary<string, object?>> rows, string? userName, CancellationToken ct)
    {
        if (rows.Count == 0) return;
        var names = rows[0].Keys.Where(n => RecordFields.Of(type, n) is not null).ToList();   // a customer's own definition of a work table may not have the newest field yet
        var columns = string.Join(", ", names.Select(n => RecordSql.Column(type, n)).Prepend(RecordSql.Sys(type, "createdBy")));
        foreach (var part in rows.Chunk(2000 / names.Count))   // SQL Server takes at most 2100 parameters
        {
            var parameters = new List<object?> { PEMS.Application.Common.ActorName.Resolve(userName) };
            var values = part.Select(row => "(@p0, " + string.Join(", ", names.Select(n => RecordDb.Param(parameters, row[n]))) + ")").ToList();
            await RecordDb.ExecuteAsync(db, $"INSERT INTO {RecordSql.Quoted(type.Key)} ({columns}) VALUES {string.Join(", ", values)};", parameters, ct);
        }
    }

    /// <summary>
    /// SCRUM-1302 (E1-A6 part b, A9): the number of a model's numbered field left empty. An active admin numbering scheme for the model key (<see cref="PEMS.Application.Interfaces.INumberingService.ResolveNumberAsync"/>,
    /// which answers empty when there is none) gives it; otherwise the pattern's lookup tokens are read (the field of the row each lookup points to) for the insert's prefix. A token
    /// whose value is empty refuses the save on its lookup field.
    /// </summary>
    public static async Task<(ActionOutcome? Refusal, IReadOnlyDictionary<string, string>? Tokens)> NumberingAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject? parameters,
        Dictionary<string, object?> row, CancellationToken ct, string? userName = null)
    {
        if (type.Fields.FirstOrDefault(f => f.Numbering is not null && row.GetValueOrDefault(f.Name) is null or "") is not { } found) return (null, null);
        var numbered = found.NumberingCases is null ? found : found with { Numbering = found.NumberingOf(row) };   // SCRUM-1130
        if (services.GetService<PEMS.Application.Interfaces.INumberingService>() is { } schemes && await schemes.ResolveNumberAsync(type.Key, null) is { Length: > 0 } number)
        {
            row[numbered.Name] = number;
            return (null, null);
        }
        // SCRUM-1250 (wave 2, P11): a composed pattern (platform counter, tails, codes) is worked out whole, before the insert
        if (RecordNumbers.IsComposed(numbered.Numbering))
        {
            var (composed, refusal) = await RecordNumbers.ComposeAsync(services, db, type, row, numbered.Numbering!, null, ct, userName, numbered.Name);
            if (refusal is not null || composed is null)
                return (ActionOutcome.Refused(refusal ?? Msg("The number is not set up.", "شماره‌گذاری درست تنظیم نشده است.")), null);
            row[numbered.Name] = composed;
            return (null, null);
        }
        var paths = RecordNumbering.Tokens(numbered.Numbering);
        if (paths.Count == 0) return (null, null);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            var parts = path.Split('.');
            values[path] = await TokenAsync(services, db, type, row, parts[0], parts[1], ct);
            if (values[path].Length > 0) continue;
            var text = Msg($"The number needs a value of '{path}', which is empty.", $"شماره به مقدارِ «{path}» نیاز دارد که خالی است.");
            return (Refusal(parameters, parts[0], text), null);
        }
        return (null, values);
    }

    /// <summary>The value of one lookup token of a number: the field <paramref name="name"/> of the row the lookup points to; empty when there is none.</summary>
    private static async Task<string> TokenAsync(IServiceProvider services, PEMSDbContext db, RecordType type, Dictionary<string, object?> row, string lookup, string name, CancellationToken ct)
    {
        var field = type.Field(lookup);
        var id = RecordLookups.Id(row.GetValueOrDefault(lookup));
        // SCRUM-1250 (E10): the id is the lookup's own value
        if (name == RecordNumbering.IdToken && field?.Type == "lookup") return id?.ToString(CultureInfo.InvariantCulture) ?? "";
        if (field?.Target is not { } key || await services.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct) is not { } target) return "";
        if (id is not { } targetId || RecordFields.Of(target, name) is null) return "";
        return (await RecordFields.RowAsync(db, target, targetId, ct))?.GetValueOrDefault(name) is { } value ? EntityJson.Show(value).Trim() : "";
    }

    /// <summary>SCRUM-1302 (A7): the refusal of any write to a model that adopts a dbo table read only (<c>adopt.write</c> false) or, SCRUM-1398, with a fixed access the caller did not pass; null for every other type.</summary>
    public static ActionOutcome? ReadOnly(RecordType type)
        => type.Adopt is { Write: false } || type is { Fixed: true, Admitted: false } ? ActionOutcome.Refused(Msg("These records are read only here.", "این رکوردها در اینجا فقط‌خواندنی هستند.")) : null;

    /// <summary>SCRUM-1302 (A13): the bytes of a row version sent as hex text; null when it is not one.</summary>
    public static byte[]? Version(string? hex)
    {
        if (string.IsNullOrEmpty(hex)) return null;
        if (hex.Length % 2 == 0)
        {
            try { return Convert.FromHexString(hex); }
            catch (FormatException) { }
        }
        try { return Convert.FromBase64String(hex); }   // SCRUM-1250 (Tasks): a version a page shows as base64 text
        catch (FormatException) { return null; }
    }

    /// <summary>
    /// SCRUM-1302 (A13, E2 IB7): cleans the rich-text fields <paramref name="row"/> carries (<see cref="RecordHtml.Clean(PEMS.Application.Interfaces.IRichTextSanitizerService, IEnumerable{string}, IDictionary{string, object?})"/>),
    /// so the stored HTML is safe and an empty editor is empty for required. Never refuses (null).
    /// </summary>
    private static ActionOutcome? CleanHtml(IServiceProvider services, RecordType type, Dictionary<string, object?> row)
    {
        var sanitizer = services.GetRequiredService<PEMS.Application.Interfaces.IRichTextSanitizerService>();
        RecordHtml.Clean(sanitizer, type.Fields.Where(f => RecordHtml.IsHtml(f.Format)).Select(f => f.Name), row);
        FieldNormalize.Sanitize(sanitizer, type, row);   // SCRUM-1250 (wave 2, P16)
        return null;
    }

    /// <summary>
    /// SCRUM-1302 (A13, E2 IB3): each rank field of <paramref name="row"/> left empty on create, or (<paramref name="current"/>: the stored row on update) left as it was while a scope field
    /// changed, gets the rank after the last row of its scope (<see cref="RecordRanks.Place"/> over the scope's rows, inactive ones included). Never refuses (null).
    /// </summary>
    private static async Task<ActionOutcome?> PlaceAsync(PEMSDbContext db, RecordType type, Dictionary<string, object?> row, IReadOnlyDictionary<string, object?>? current, CancellationToken ct)
    {
        foreach (var field in type.Fields.Where(f => f.Rank is not null))
        {
            var spec = field.Rank!;
            var place = current is null ? row.GetValueOrDefault(field.Name) is null or "" : Same(row, current, field.Name) && !spec.Scope.All(s => Same(row, current, s));
            if (!place) continue;
            var scope = RecordRanks.ScopeOf(spec, row);
            var parameters = new List<object?>();
            var where = spec.Scope.Select(s => RecordDb.Holds(RecordSql.Column(type, s), row.GetValueOrDefault(s), parameters)).ToList();
            var sql = $"SELECT {RecordSql.Sys(type, "id")}, {RecordSql.Column(type, field.Name)} FROM {RecordSql.Quoted(type.Key)}{(where.Count == 0 ? "" : " WHERE " + string.Join(" AND ", where))};";
            var rows = await RecordDb.RowsAsync(db, sql, parameters, ["id", "rank"], ct);
            var ranked = rows.Select(r => new RankedRow(RecordDb.IdOf(r), Convert.ToDecimal(r["rank"], CultureInfo.InvariantCulture), true, scope)).ToList();
            row[field.Name] = RecordRanks.Place(ranked, scope);
        }
        return null;
    }

    private static async Task<int> UpdateRowAsync(PEMSDbContext db, RecordType type, int id, IReadOnlyDictionary<string, object?> changes, string? userName, CancellationToken ct, byte[]? version = null)
    {
        // SCRUM-1250 (P3, P4): the record's own row, then its side rows and link rows, in one transaction
        if (!RecordSideRows.Any(type, changes)) return await UpdateOwnRowAsync(db, type, id, changes, userName, ct, version);
        return await RecordTransaction.RunAsync(db, async () =>
        {
            var own = changes.Where(c => !type.Adopt!.IsSide(c.Key)).ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal);
            var met = await UpdateOwnRowAsync(db, type, id, own, userName, ct, version);
            if (met > 0) await RecordSideRows.WriteAsync(db, type, id, changes, userName, ct);
            return met;
        }, _ => true, ct);
    }

    private static Task<int> UpdateOwnRowAsync(PEMSDbContext db, RecordType type, int id, IReadOnlyDictionary<string, object?> changes, string? userName, CancellationToken ct, byte[]? version = null)
    {
        var parameters = new List<object?> { PEMS.Application.Common.ActorName.Resolve(userName), id };
        var sets = new List<string>();   // SCRUM-1323 (G-WA): the change stamp, only the columns the table has
        // SCRUM-1250: local time on an adopted table
        if (ModelAdoptions.HasSystem(type, "updatedAtUtc")) sets.Add(RecordSql.Sys(type, "updatedAtUtc") + " = " + ModelAdoptions.Now(type));
        if (ModelAdoptions.HasSystem(type, "updatedBy")) sets.Add(RecordSql.Sys(type, "updatedBy") + " = @p0");
        foreach (var (name, value) in changes.Where(c => c.Key != "id"))
            foreach (var (column, stored) in ModelAdoptions.WriteColumns(type, name, value))   // SCRUM-1302 (A8): a reference on an adopted table fills two columns
                sets.Add($"{column} = {RecordDb.Param(parameters, stored)}");
        // SCRUM-1302 (A13): the model's [row-version], a record type's [RowVersion]; SCRUM-1311: an adopted table's mapped one
        var still = version is not null && ModelViews.VersionColumnOf(type) is { } versionColumn ? $" AND {versionColumn} = {RecordDb.Param(parameters, version)}" : "";
        // SCRUM-1323 (G-WA): nothing to write on a table without stamp columns: the row (at the expected version) is only counted, as the update would have counted it
        if (sets.Count == 0)
            return RecordDb.CountAsync(db, $"SELECT COUNT(*) FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Sys(type, "id")} = @p1{still};", parameters, ct);
        // SCRUM-1250: with its audit row
        return RecordAudit.UpdateAsync(db, type, string.Join(", ", sets), $"{RecordSql.Sys(type, "id")} = @p1{still}", parameters, changes, userName, ct);
    }

    /// <summary>SCRUM-35: the rollups of the parents of <paramref name="rows"/>. Never refuses (null).</summary>
    internal static async Task<ActionOutcome?> RollupsAsync(IServiceProvider services, PEMSDbContext db, RecordType type, IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, string? userName, CancellationToken ct)
    {
        await RecordRollups.RefreshAsync(services, db, type, rows, userName, ct);
        return null;
    }
}
