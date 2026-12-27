using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Uploads;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// record.import, the one-step import of a reference list into a model: the rows of the first sheet are matched by a key field, new rows are added, held rows
// are brought up to date and nothing is deleted. A file whose lines need a review first (errors a person decides on) is the staged import
// (record.import.stage), not this.
//   { "handler": "record.import", "parameters": { "recordType": "shop.colour", "gate": "admin", "file": "file", "maxFileMb": 15, "maxRows": 100000,
//       "columns": ["code", "name"], "required": ["code", "name"], "key": "code", "skipRows": 1, "header": ["Code"],
//       "values": { "is-old": "endsWith(lower(row.name), '(old)')" }, "existing": "update", "restore": { "is-active": true }, "settle": { "to-confirm": false }
//       } }
// columns: the field of each column, in the order of the sheet. required: a row without one of them is skipped. key: the field that names a row (compared
// without case); a key that comes twice in the file is read once. skipRows (default 1): the heading rows. header: words; the first row that is read is left out
// when its first cell is one of them (a list that may or may not have a heading).
// values: field to an expression over row (the imported values of the line). existing: "update" (default) writes the differences of a held row, "fill" writes
// only its empty fields, "keep" leaves it as it is. restore: fixed values a held row is brought back to (an inactive row that is in the file is active again).
// settle: fixed values written only together with another change. A held row without a difference is not written.
// lookups: the columns that name a row of another list by its text (RecordImportLookups); "-" in columns is a column that is not read. keyOptional: a row
// without the key is added. Every row goes through the write pipeline of the model (rules, unique, audit) in one transaction. The import is refused when no row
// could be used and there were errors.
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
        errors.ExpectOnly(parameters, Allowed, "", "a parameter of record.import");
        var columns = EntityJson.Names(parameters["columns"]);
        if (columns.Count is 0 or > 50) errors.Required("/columns", "columns lists the field of each column of the sheet, in order.");
        RecordFields.CheckNames(columns.Where(c => c != RecordImportLookups.Unread), "/columns", errors);
        RecordImportLookups.Check(parameters, columns, errors);
        if (Str(parameters["key"]) is not { } key || key == RecordImportLookups.Unread || !columns.Contains(key))
            errors.Required("/key", "key names the column that identifies a row.");
        if (EntityJson.Names(parameters["required"]).Any(r => !columns.Contains(r))) errors.UnknownField("/required", "required names columns of the sheet.");
        foreach (var name in new[] { "restore", "settle" })
            if (parameters[name] is { } node)
            {
                if (node is not JsonObject fixedValues) errors.WrongType("/" + name, $"{name} is an object: field to value.");
                else RecordFields.CheckNames(fixedValues.Select(f => f.Key), "/" + name, errors);
            }
        if (parameters["values"] is { } valuesNode)
        {
            if (valuesNode is not JsonObject values) errors.WrongType("/values", "values is an object: field to an expression over row.");
            else
            {
                RecordFields.CheckNames(values.Select(v => v.Key), "/values", errors);
                foreach (var (field, node) in values)
                    errors.ExpectExpression(node, Roots, "/values/" + field, "An expression over row is expected.", int.MaxValue);
            }
        }
        if (parameters["existing"] is { } existing && Str(existing) is not ("update" or "fill" or "keep"))
            errors.WrongType("/existing", "existing is \"update\", \"fill\" or \"keep\".");
        errors.Expect(parameters["keyOptional"], IsYesNo, "/keyOptional", "keyOptional is true or false.");
        if (parameters["header"] is { } header
            && (header is not JsonArray { Count: >= 1 and <= 20 } words || words.Any(w => string.IsNullOrWhiteSpace(Str(w)))))
            errors.WrongType("/header", "header lists the words a heading row starts with.");
        void Range(string name, int from,
            int to) { if (parameters[name] is { } n
            && !(n is JsonValue v && v.TryGetValue<int>(out var number) && number >= from && number <= to)) errors.OutOfRange("/" + name,
            $"{name} is a whole number from {from} to {to}."); }
        Range("skipRows", 0, 10);
        Range("maxRows", 1, AbsoluteMaxRows);
        Range("maxFileMb", 1, 50);
        return errors;
    }

    private static int Number(JsonObject p, string name, int fallback) => WholeNumber(p[name]) ?? fallback;

    /// <summary>The changes a held row needs: every field of <paramref name="wanted"/> that differs; with one of them the <paramref name="settle"/> values too.
    /// Empty: nothing to write. Pure.</summary>
    public static Dictionary<string, object?> ChangedValues(IReadOnlyDictionary<string, object?> held, IReadOnlyDictionary<string, object?> wanted,
        IReadOnlyDictionary<string, object?> settle)
    {
        var changes = wanted.Where(w => !Same(w.Value, held.GetValueOrDefault(w.Key))).ToDictionary(w => w.Key, w => w.Value, StringComparer.Ordinal);
        if (changes.Count > 0) foreach (var (field, value) in settle) changes[field] = value;
        return changes;
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p,
        ActionInvocation invocation, CancellationToken ct)
    {
        if (await RecordGates.RefusalAsync(services, db, type, p, new Dictionary<string, object?>(StringComparer.Ordinal), invocation, ct) is { } gated)
            return gated;
        var posted = Str(p["file"]) ?? "file";
        var columns = EntityJson.Names(p["columns"]).ToList();
        var (lines, unread) = await SheetAsync(p, posted, columns.Count, invocation, ct);
        if (unread is not null) return unread;
        var (lists, unreadable) = await RecordImportLookups.ReadAsync(services, db, type, p, invocation.Roles, ct);
        if (unreadable is not null) return ActionOutcome.Refused(posted, unreadable);
        var import = new Import(services, db, type, p, invocation, columns, lists);
        await ReadHeldAsync(import, ct);

        var counts = Enum.GetValues<LineEnd>().ToDictionary(e => e, _ => 0);
        var errors = new List<string>();
        async Task<ActionOutcome> Write()
        {
            foreach (var (number, written) in lines)
            {
                var (end, error) = await WriteLineAsync(import, written, ct);
                counts[end]++;
                if (error is not null) errors.Add($"{number}: {error}");
            }
            return Summary(posted, counts[LineEnd.Added], counts[LineEnd.Updated], counts[LineEnd.Unchanged], counts[LineEnd.Skipped], errors);
        }
        return await RecordTransaction.RunAsync(db, Write, ct);
    }

    /// <summary>What became of a line of the sheet.</summary>
    private enum LineEnd { Added, Updated, Unchanged, Skipped }

    /// <summary>What every line is written with: the settings of the action, the lists its lookups read and the rows that are held.</summary>
    private sealed record Import(IServiceProvider Services, PEMSDbContext Db, RecordType Type, JsonObject P, ActionInvocation Invocation, List<string> Columns,
        IReadOnlyDictionary<string, IReadOnlyList<StagedImportClassifier.LookupCandidate>> Lists)
    {
        public string Key { get; } = Str(P["key"])!;
        public int KeyAt { get; } = Columns.IndexOf(Str(P["key"])!);
        public bool KeyOptional { get; } = On(P["keyOptional"]);
        public IReadOnlyList<string> Required { get; } = EntityJson.Names(P["required"]);
        public string? Existing { get; } = Str(P["existing"]);
        public Dictionary<string, CompiledExpression> Worked { get; }
            = (P["values"] as JsonObject ?? []).ToDictionary(v => v.Key, v => ExpressionCompiler.Compile(Str(v.Value)!, Roots), StringComparer.Ordinal);
        public Dictionary<string, object?> Restore { get; } = FixedValues(Type, P["restore"], Invocation.UserName);
        public Dictionary<string, object?> Settle { get; } = FixedValues(Type, P["settle"], Invocation.UserName);

        /// <summary>The rows of the model by the text of their key.</summary>
        public Dictionary<string, Dictionary<string, object?>> Held { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The keys of the lines read so far: a key that comes twice is read once.</summary>
        public HashSet<string> Seen { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, object?> FixedValues(RecordType type, JsonNode? values, string? userName)
        => (values as JsonObject ?? []).ToDictionary(v => v.Key,
            v => RecordValues.Convert(RecordFields.Of(type, v.Key)!, AsText(v.Value), userName), StringComparer.Ordinal);

    private static async Task ReadHeldAsync(Import import, CancellationToken ct)
    {
        var type = import.Type;
        var read = import.Columns.Where(c => c != RecordImportLookups.Unread).Concat(import.Worked.Keys).Concat(import.Restore.Keys).Concat(import.Settle.Keys)
            .Append("id").Distinct(StringComparer.Ordinal).ToList();
        var columns = string.Join(", ", read.Select(n => RecordSql.Column(type, n)));
        var sql = $"SELECT {columns} FROM {RecordSql.Quoted(type.Key)} ORDER BY {RecordSql.Sys(type, "id")};";
        foreach (var row in await RecordDb.RowsAsync(import.Db, sql, [], read, ct))
            import.Held.TryAdd(EntityJson.Show(RecordValues.Shown(row[import.Key])).Trim(), new Dictionary<string, object?>(row, StringComparer.Ordinal));
    }

    /// <summary>Writes one line of the sheet; a line that is left out for a reason the user has to know has its text.</summary>
    private static async Task<(LineEnd End, string? Error)> WriteLineAsync(Import import, string[] written, CancellationToken ct)
    {
        var (columns, keyAt, invocation) = (import.Columns, import.KeyAt, import.Invocation);
        var (cells, unknown) = RecordImportLookups.Resolve(columns, written, import.Lists);
        if (unknown is not null) return (LineEnd.Skipped, Said(unknown));
        var keyless = cells[keyAt].Length == 0;
        if (import.Required.Any(r => cells[columns.IndexOf(r)].Length == 0) || (keyless ? !import.KeyOptional : !import.Seen.Add(cells[keyAt])))
            return (LineEnd.Skipped, null);
        var (values, wrong) = ValuesOf(import.Type, columns, written, cells, import.Worked, invocation.UserName);
        if (wrong is not null) return (LineEnd.Skipped, wrong);
        if (!keyless && import.Held.TryGetValue(cells[keyAt], out var row)) return await WriteHeldAsync(import, row, values, ct);
        var refused = await RecordWrites.CreateAsync(import.Services, import.Db, import.Type, values, invocation.UserName, invocation.Roles, null, ct);
        return refused is null ? (LineEnd.Added, null) : (LineEnd.Skipped, Said(refused.Reason ?? refused.Message));
    }

    /// <summary>Brings a held row up to date with its line, as <c>existing</c> says; a row without a difference is not written.</summary>
    private static async Task<(LineEnd End, string? Error)> WriteHeldAsync(Import import, Dictionary<string, object?> row,
        Dictionary<string, object?> values, CancellationToken ct)
    {
        if (import.Existing == "keep") return (LineEnd.Unchanged, null);
        var wanted = (import.Existing == "fill" ? RecordImportLookups.Missing(row, values) : values).Where(v => v.Key != import.Key).Concat(import.Restore)
            .ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
        var changes = ChangedValues(row, wanted, import.Settle);
        if (changes.Count == 0) return (LineEnd.Unchanged, null);
        var id = RecordLookups.Id(row["id"])!.Value;
        if (await RecordFields.RowAsync(import.Db, import.Type, id, ct) is not { } current) return (LineEnd.Skipped, null);
        var refused = await RecordWrites.UpdateAsync(import.Services, import.Db, import.Type, id, current, changes, import.Invocation.UserName, ct);
        return refused is null ? (LineEnd.Updated, null) : (LineEnd.Skipped, Said(refused.Reason ?? refused.Message));
    }

    private static string Said(TranslatableText? text) => text?.Resolve(CultureInfo.CurrentUICulture) ?? "";

    /// <summary>The lines of the posted spreadsheet, or why it is refused: missing, too large, no spreadsheet or too many rows.</summary>
    private async Task<(List<(int Row, string[] Cells)> Lines, ActionOutcome? Refused)> SheetAsync(JsonObject p, string posted, int columns,
        ActionInvocation invocation, CancellationToken ct)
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
            var lines = StagedImportReader.Lines(stream, columns, Number(p, "skipRows", 1),
                (p["header"] as JsonArray ?? []).Select(Str).OfType<string>().ToList(), maxRows);
            if (lines is null) return No($"The sheet has more than {maxRows} rows.", $"فایل بیش از {maxRows} ردیف دارد.");
            return (lines, null);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IOException or FormatException)
        {
            return No("The file could not be read as a spreadsheet.", "فایل به‌عنوان صفحه‌گسترده خوانده نشد.");
        }
    }

    /// <summary>The values of one line: its cells, then the worked out ones; <c>Wrong</c> names the first that does not fit its field.</summary>
    private static (Dictionary<string, object?> Values, string? Wrong) ValuesOf(RecordType type, List<string> columns, string[] written, string[] cells,
        Dictionary<string, CompiledExpression> worked, string? user)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        var texts = columns.Select((c, i) => (c, written[i])).Where(x => x.c != RecordImportLookups.Unread)
            .ToDictionary(x => x.c, x => (object?)x.Item2, StringComparer.Ordinal);
        string? wrong = null;
        void Put(string name, string? text)
        {
            var value = RecordValues.Convert(RecordFields.Of(type, name)!, string.IsNullOrEmpty(text) ? null : text, user);
            if (value is EntityJson.NotConvertible) wrong ??= name; else values[name] = value;
        }
        for (var i = 0; i < columns.Count; i++) if (columns[i] != RecordImportLookups.Unread) Put(columns[i], cells[i]);
        try
        {
            var context = new ExpressionContext(new Dictionary<string, object?> { ["row"] = texts }, Clock.Now);
            foreach (var (name, expression) in worked) Put(name, EntityJson.Show(expression.Evaluate(context)));
        }
        catch (ExpressionException) { wrong ??= "values"; }
        return (values, wrong);
    }

    private static ActionOutcome Summary(string posted, int added, int updated, int unchanged, int skipped, List<string> errors)
    {
        var shown = string.Join(" | ", errors.Take(ShownErrors));
        if (errors.Count > 0 && added + updated == 0)
            return ActionOutcome.Refused(posted,
                Msg($"No row could be imported. Rows with a problem: {shown}", $"هیچ ردیفی وارد نشد. ردیف‌های دارای اشکال: {shown}"));
        string Count(int n) => n.ToString(CultureInfo.InvariantCulture);
        var (problems, problemsFa) = errors.Count == 0 ? ("", "") : ($" Rows with a problem: {shown}", $" ردیف‌های دارای اشکال: {shown}");
        return ActionOutcome.Done(Msg($"Import finished: {added} added, {updated} updated, {unchanged} unchanged, "
            + $"{skipped} skipped.{problems}", $"ایمپورت تمام شد: {added} اضافه، {updated} به‌روز، {unchanged} بدون تغییر، {skipped} رد شد.{problemsFa}"),
            null,
            new Dictionary<string, string?> { ["added"] = Count(added), ["updated"] = Count(updated), ["unchanged"] = Count(unchanged),
                ["skipped"] = Count(skipped) });
    }
}
