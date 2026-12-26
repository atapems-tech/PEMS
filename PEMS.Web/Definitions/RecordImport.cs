using System.Globalization;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Uploads;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1070: record.import, the one-step import of a reference list into a model: the rows of the first sheet are matched by a key field, new rows are added, held rows are brought up to date and
// nothing is deleted. A file whose lines need a review first (errors a person decides on) is the staged import (record.import.stage), not this.
//   { "handler": "record.import", "parameters": { "recordType": "shop.colour", "gate": "admin", "file": "file", "maxFileMb": 15, "maxRows": 100000,
//       "columns": ["code", "name"], "required": ["code", "name"], "key": "code", "skipRows": 1, "header": ["Code"],
//       "values": { "is-old": "endsWith(lower(row.name), '(old)')" }, "existing": "update", "restore": { "is-active": true }, "settle": { "to-confirm": false } } }
// columns: the field of each column, in the order of the sheet. required: a row without one of them is skipped. key: the field that names a row (compared without case); a key that comes twice in the
// file is read once. skipRows (default 1): the heading rows. header: words; the first row that is read is left out when its first cell is one of them (a list that may or may not have a heading).
// values: field to an expression over row (the imported values of the line). existing: "update" (default) writes the differences of a held row, "fill" writes only its empty fields, "keep" leaves it as it is. restore: fixed values a held
// row is brought back to (an inactive row that is in the file is active again). settle: fixed values written only together with another change. A held row without a difference is not written.
// lookups: the columns that name a row of another list by its text (RecordImportLookups); "-" in columns is a column that is not read. keyOptional: a row without the key is added.
// Every row goes through the write pipeline of the model (rules, unique, audit) in one transaction. The import is refused when no row could be used and there were errors.
public sealed class RecordImportAction(IServiceScopeFactory scopes, IUploadGuard guard) : RecordWriteAction(scopes, RecordImportAction.HandlerKey)
{
    public const string HandlerKey = "record.import";
    public const int DefaultMaxRows = 5000, AbsoluteMaxRows = 100_000, ShownErrors = 5;
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:record.import");
    public static readonly IReadOnlyCollection<string> Roots = ["row"];

    protected override string? PermissionOf(RecordType t) => t.CreatePermission;
    protected override bool NeedsMap => false;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (parameters is null) return errors;
        foreach (var p in parameters) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of record.import."));
        var columns = EntityJson.Names(parameters["columns"]);
        if (columns.Count is 0 or > 50) errors.Add(new("/columns", "required", "Def_Err_Required", "columns lists the field of each column of the sheet, in order."));
        RecordFields.CheckNames(columns.Where(c => c != RecordImportLookups.Unread), "/columns", errors);
        RecordImportLookups.Check(parameters, columns, errors);
        if (EntityJson.Str(parameters["key"]) is not { } key || key == RecordImportLookups.Unread || !columns.Contains(key)) errors.Add(new("/key", "required", "Def_Err_Required", "key names the column that identifies a row."));
        if (EntityJson.Names(parameters["required"]).Any(r => !columns.Contains(r))) errors.Add(new("/required", "unknown-field", "Def_Err_UnknownField", "required names columns of the sheet."));
        foreach (var name in new[] { "restore", "settle" })
            if (parameters[name] is { } node)
            {
                if (node is not JsonObject fixedValues) errors.Add(new("/" + name, "wrong-type", "Def_Err_Type", $"{name} is an object: field to value."));
                else RecordFields.CheckNames(fixedValues.Select(f => f.Key), "/" + name, errors);
            }
        if (parameters["values"] is { } valuesNode)
        {
            if (valuesNode is not JsonObject values) errors.Add(new("/values", "wrong-type", "Def_Err_Type", "values is an object: field to an expression over row."));
            else
            {
                RecordFields.CheckNames(values.Select(v => v.Key), "/values", errors);
                foreach (var (field, node) in values)
                    if (EntityJson.Str(node) is not { Length: > 0 } source) errors.Add(new("/values/" + field, "wrong-type", "Def_Err_Type", "An expression over row is expected."));
                    else if (!ExpressionCompiler.TryCompile(source, out _, out var problem, Roots)) errors.Add(new("/values/" + field, problem!.Code, "Def_Err_Expression", problem.Message));
            }
        }
        if (parameters["existing"] is { } existing && EntityJson.Str(existing) is not ("update" or "fill" or "keep")) errors.Add(new("/existing", "wrong-type", "Def_Err_Type", "existing is \"update\", \"fill\" or \"keep\"."));
        if (parameters["keyOptional"] is { } optional && !(optional is JsonValue flag && flag.TryGetValue<bool>(out _))) errors.Add(new("/keyOptional", "wrong-type", "Def_Err_Type", "keyOptional is true or false."));
        if (parameters["header"] is { } header && (header is not JsonArray { Count: >= 1 and <= 20 } words || words.Any(w => string.IsNullOrWhiteSpace(EntityJson.Str(w))))) errors.Add(new("/header", "wrong-type", "Def_Err_Type", "header lists the words a heading row starts with."));
        void Range(string name, int from, int to) { if (parameters[name] is { } n && !(n is JsonValue v && v.TryGetValue<int>(out var number) && number >= from && number <= to)) errors.Add(new("/" + name, "range", "Def_Err_Range", $"{name} is a whole number from {from} to {to}.")); }
        Range("skipRows", 0, 10);
        Range("maxRows", 1, AbsoluteMaxRows);
        Range("maxFileMb", 1, 50);
        return errors;
    }

    private static int Number(JsonObject p, string name, int fallback) => p[name] is JsonValue v && v.TryGetValue<int>(out var n) ? n : fallback;

    /// <summary>The text of a cell: a whole number without decimals or an exponent (10100), another number with up to nine decimals, else the trimmed text.</summary>
    public static string Cell(IXLCell cell)
    {
        if (cell.IsEmpty()) return "";
        if (cell.DataType != XLDataType.Number) return cell.GetString().Trim();
        var number = cell.GetDouble();
        return number == Math.Floor(number) ? ((long)number).ToString(CultureInfo.InvariantCulture) : number.ToString("0.#########", CultureInfo.InvariantCulture);
    }

    /// <summary>The lines of the first sheet as texts per column, with their row number: heading rows and empty lines left out. Null when there are more than <paramref name="maxRows"/>.</summary>
    public static List<(int Row, string[] Cells)>? Lines(Stream workbookStream, int columns, int skipRows, IReadOnlyList<string> header, int maxRows)
    {
        using var workbook = new XLWorkbook(workbookStream);
        if (workbook.Worksheets.First().RangeUsed() is not { } used) return [];
        var lines = new List<(int, string[])>();
        var first = true;
        foreach (var row in used.Rows().Skip(skipRows))
        {
            var cells = Enumerable.Range(1, columns).Select(c => Cell(row.Cell(c))).ToArray();
            var heading = first && header.Contains(cells[0], StringComparer.OrdinalIgnoreCase);
            first = false;
            if (heading || cells.All(c => c.Length == 0)) continue;
            lines.Add((row.RowNumber(), cells));
            if (lines.Count > maxRows) return null;
        }
        return lines;
    }

    /// <summary>The changes a held row needs: every field of <paramref name="wanted"/> that differs; with one of them the <paramref name="settle"/> values too. Empty: nothing to write. Pure.</summary>
    public static Dictionary<string, object?> ChangedValues(IReadOnlyDictionary<string, object?> held, IReadOnlyDictionary<string, object?> wanted, IReadOnlyDictionary<string, object?> settle)
    {
        var changes = wanted.Where(w => !Same(w.Value, held.GetValueOrDefault(w.Key))).ToDictionary(w => w.Key, w => w.Value, StringComparer.Ordinal);
        if (changes.Count > 0) foreach (var (field, value) in settle) changes[field] = value;
        return changes;
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (await RecordGates.RefusalAsync(services, db, type, p, new Dictionary<string, object?>(StringComparer.Ordinal), invocation, ct) is { } gated) return gated;
        var posted = EntityJson.Str(p["file"]) ?? "file";
        var columns = EntityJson.Names(p["columns"]).ToList();
        var (lines, unread) = await SheetAsync(p, posted, columns.Count, invocation, ct);
        if (unread is not null) return unread;

        var key = EntityJson.Str(p["key"])!;
        var keyAt = columns.IndexOf(key);
        var required = EntityJson.Names(p["required"]);
        var existing = EntityJson.Str(p["existing"]);
        var keyOptional = p["keyOptional"] is JsonValue optional && optional.TryGetValue<bool>(out var may) && may;
        var (lists, unreadable) = await RecordImportLookups.ReadAsync(services, db, type, p, invocation.Roles, ct);
        if (unreadable is not null) return ActionOutcome.Refused(posted, unreadable);
        var worked = (p["values"] as JsonObject ?? []).ToDictionary(v => v.Key, v => ExpressionCompiler.Compile(EntityJson.Str(v.Value)!, Roots), StringComparer.Ordinal);
        Dictionary<string, object?> Fixed(string name) => (p[name] as JsonObject ?? []).ToDictionary(v => v.Key, v => RecordValues.Convert(RecordFields.Of(type, v.Key)!, EntityJson.Str(v.Value) ?? v.Value?.ToJsonString(), invocation.UserName), StringComparer.Ordinal);
        var restore = Fixed("restore");
        var settle = Fixed("settle");
        var read = columns.Where(c => c != RecordImportLookups.Unread).Concat(worked.Keys).Concat(restore.Keys).Concat(settle.Keys).Append("id").Distinct(StringComparer.Ordinal).ToList();
        var held = new Dictionary<string, Dictionary<string, object?>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in await RecordDb.RowsAsync(db, $"SELECT {string.Join(", ", read.Select(n => RecordSql.Column(type, n)))} FROM {RecordSql.Quoted(type.Key)} ORDER BY {RecordSql.Sys(type, "id")};", [], read, ct))
            held.TryAdd(EntityJson.Show(RecordValues.Shown(row[key])).Trim(), new Dictionary<string, object?>(row, StringComparer.Ordinal));

        int added = 0, updated = 0, unchanged = 0, skipped = 0;
        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        async Task<ActionOutcome> Write()
        {
            foreach (var (number, written) in lines)
            {
                var (cells, unknown) = RecordImportLookups.Resolve(columns, written, lists);
                if (unknown is not null) { skipped++; errors.Add($"{number}: {unknown.Resolve(CultureInfo.CurrentUICulture)}"); continue; }
                var keyless = cells[keyAt].Length == 0;
                if (required.Any(r => cells[columns.IndexOf(r)].Length == 0) || (keyless ? !keyOptional : !seen.Add(cells[keyAt]))) { skipped++; continue; }
                var (values, wrong) = ValuesOf(type, columns, written, cells, worked, invocation.UserName);
                if (wrong is not null) { skipped++; errors.Add($"{number}: {wrong}"); continue; }

                ActionOutcome? refused;
                if (!keyless && held.TryGetValue(cells[keyAt], out var row))
                {
                    if (existing == "keep") { unchanged++; continue; }
                    var wanted = (existing == "fill" ? RecordImportLookups.Missing(row, values) : values).Where(v => v.Key != key).Concat(restore).ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
                    var changes = ChangedValues(row, wanted, settle);
                    if (changes.Count == 0) { unchanged++; continue; }
                    var id = RecordLookups.Id(row["id"])!.Value;
                    if (await RecordFields.RowAsync(db, type, id, ct) is not { } current) { skipped++; continue; }
                    refused = await RecordWrites.UpdateAsync(services, db, type, id, current, changes, invocation.UserName, ct);
                    if (refused is null) updated++;
                }
                else
                {
                    refused = await RecordWrites.CreateAsync(services, db, type, values, invocation.UserName, invocation.Roles, null, ct);
                    if (refused is null) added++;
                }
                if (refused is null) continue;
                skipped++;
                var reason = refused.Reason ?? refused.Message;
                errors.Add($"{number}: {reason?.Resolve(CultureInfo.CurrentUICulture)}");
            }
            return Summary(posted, added, updated, unchanged, skipped, errors);
        }
        return await RecordTransaction.RunAsync(db, Write, ct);
    }

    /// <summary>The lines of the posted spreadsheet, or why it is refused: missing, too large, no spreadsheet or too many rows.</summary>
    private async Task<(List<(int Row, string[] Cells)> Lines, ActionOutcome? Refused)> SheetAsync(JsonObject p, string posted, int columns, ActionInvocation invocation, CancellationToken ct)
    {
        (List<(int Row, string[] Cells)>, ActionOutcome?) No(string en, string fa) => ([], ActionOutcome.Refused(posted, Msg(en, fa)));
        var file = invocation.Files?.FirstOrDefault(f => f.Field == posted);
        if (file is null || file.Length == 0) return No("Choose a file to import.", "یک فایل انتخاب کنید.");
        var maxMb = Number(p, "maxFileMb", 0);
        if (maxMb > 0 && file.Length > maxMb * 1024L * 1024L) return No($"The file is larger than {maxMb} MB.", $"حجم فایل بیش از {maxMb} مگابایت است.");
        if (!(await guard.CheckAsync(UploadProfile.Spreadsheet, file.FileName, file.ContentType, file.Length, file.Open, ct)).Ok)
            return No("This file is not accepted: choose an .xlsx spreadsheet.", "این فایل پذیرفته نشد؛ یک فایل اکسل (xlsx) انتخاب کنید.");
        var maxRows = Number(p, "maxRows", DefaultMaxRows);
        try
        {
            await using var stream = file.Open();
            var lines = Lines(stream, columns, Number(p, "skipRows", 1), (p["header"] as JsonArray ?? []).Select(EntityJson.Str).OfType<string>().ToList(), maxRows);
            if (lines is null) return No($"The sheet has more than {maxRows} rows.", $"فایل بیش از {maxRows} ردیف دارد.");
            return (lines, null);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IOException or FormatException)
        {
            return No("The file could not be read as a spreadsheet.", "فایل به‌عنوان صفحه‌گسترده خوانده نشد.");
        }
    }

    /// <summary>The values of one line: its cells, then the worked out ones; <c>Wrong</c> names the first that does not fit its field.</summary>
    private static (Dictionary<string, object?> Values, string? Wrong) ValuesOf(RecordType type, List<string> columns, string[] written, string[] cells, Dictionary<string, CompiledExpression> worked, string? user)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        var texts = columns.Select((c, i) => (c, written[i])).Where(x => x.c != RecordImportLookups.Unread).ToDictionary(x => x.c, x => (object?)x.Item2, StringComparer.Ordinal);
        string? wrong = null;
        void Put(string name, string? text)
        {
            var value = RecordValues.Convert(RecordFields.Of(type, name)!, string.IsNullOrEmpty(text) ? null : text, user);
            if (value is EntityJson.NotConvertible) wrong ??= name; else values[name] = value;
        }
        for (var i = 0; i < columns.Count; i++) if (columns[i] != RecordImportLookups.Unread) Put(columns[i], cells[i]);
        try
        {
            var context = new ExpressionContext(new Dictionary<string, object?> { ["row"] = texts }, DateTime.Now);
            foreach (var (name, expression) in worked) Put(name, EntityJson.Show(expression.Evaluate(context)));
        }
        catch (ExpressionException) { wrong ??= "values"; }
        return (values, wrong);
    }

    private static ActionOutcome Summary(string posted, int added, int updated, int unchanged, int skipped, List<string> errors)
    {
        var shown = string.Join(" | ", errors.Take(ShownErrors));
        if (errors.Count > 0 && added + updated == 0)
            return ActionOutcome.Refused(posted, Msg($"No row could be imported. Rows with a problem: {shown}", $"هیچ ردیفی وارد نشد. ردیف‌های دارای اشکال: {shown}"));
        string Count(int n) => n.ToString(CultureInfo.InvariantCulture);
        var (problems, problemsFa) = errors.Count == 0 ? ("", "") : ($" Rows with a problem: {shown}", $" ردیف‌های دارای اشکال: {shown}");
        return ActionOutcome.Done(Msg($"Import finished: {added} added, {updated} updated, {unchanged} unchanged, {skipped} skipped.{problems}", $"ایمپورت تمام شد: {added} اضافه، {updated} به‌روز، {unchanged} بدون تغییر، {skipped} رد شد.{problemsFa}"), null,
            new Dictionary<string, string?> { ["added"] = Count(added), ["updated"] = Count(updated), ["unchanged"] = Count(unchanged), ["skipped"] = Count(skipped) });
    }
}
