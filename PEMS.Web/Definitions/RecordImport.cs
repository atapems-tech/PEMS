using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Uploads;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// record.import, the one-step import of a reference list into a model: the rows of the first sheet are matched by a key field, new rows are added, held rows
// are brought up to date and nothing is deleted.
public sealed class RecordImportAction(IServiceScopeFactory scopes, IUploadGuard guard) : RecordWriteAction(scopes, RecordImportAction.HandlerKey)
{
    public const string HandlerKey = "record.import";
    public const int DefaultMaxRows = 5000, ShownErrors = 5;
    public static readonly IReadOnlyCollection<string> Roots = ["row"];

    /// <summary>The name of a column of the sheet that is not read.</summary>
    private const string Unread = "-";

    protected override string? PermissionOf(RecordModel t) => t.CreatePermission;
    protected override bool NeedsMap => false;

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        base.Check(parameters, errors);
        if (parameters is null) return;
        var columns = EntityJson.Names(parameters["columns"]);
        if (columns.Count is 0 or > 50) errors.Required("/columns", "columns lists the field of each column of the sheet, in order.");
        RecordFields.CheckNames(columns.Where(c => c != Unread), "/columns", errors);
        foreach (var (field, _) in parameters["lookups"] as JsonObject ?? [])
            if (!columns.Contains(field)) errors.UnknownField("/lookups/" + field, $"'{field}' is not a column of the sheet.");
        if (Str(parameters["key"]) is not { } key || key == Unread || !columns.Contains(key))
            errors.Required("/key", "key names the column that identifies a row.");
        if (EntityJson.Names(parameters["required"]).Any(r => !columns.Contains(r))) errors.UnknownField("/required", "required names columns of the sheet.");
        foreach (var name in new[] { "restore", "settle", "values" })
            RecordFields.CheckNames((parameters[name] as JsonObject ?? []).Select(f => f.Key), "/" + name, errors);
        foreach (var (field, node) in parameters["values"] as JsonObject ?? [])
            errors.ExpectExpression(node, Roots, "/values/" + field, "An expression over row is expected.", int.MaxValue);
        if (parameters["header"] is { } header
            && (header is not JsonArray { Count: >= 1 and <= 20 } words || words.Any(w => string.IsNullOrWhiteSpace(Str(w)))))
            errors.WrongType("/header", "header lists the words a heading row starts with.");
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

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, JsonObject p,
        ActionInvocation invocation, CancellationToken ct)
    {
        if (await RecordGates.RefusalAsync(services, db, type, p, new Dictionary<string, object?>(StringComparer.Ordinal), invocation, ct) is { } gated)
            return gated;
        var posted = Str(p["file"]) ?? "file";
        var columns = EntityJson.Names(p["columns"]).ToList();
        var (lines, unread) = await SheetAsync(p, posted, columns.Count, invocation, ct);
        if (unread is not null) return unread;
        var (lists, unreadable) = await StagedImportStageAction.LookupsAsync(services, db, services.GetRequiredService<RecordModelRegistry>(), type,
            new Dictionary<string, RecordModel>(), p, new Dictionary<string, object?>(), invocation.Roles, ct);
        if (unreadable is not null) return ActionOutcome.Refused(posted, unreadable);
        var import = new Import(services, db, type, p, invocation, columns, lists ?? new(StringComparer.Ordinal));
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
    private sealed record Import(IServiceProvider Services, PEMSDbContext Db, RecordModel Type, JsonObject P, ActionInvocation Invocation, List<string> Columns,
        IReadOnlyDictionary<string, IReadOnlyList<StagedImportClassifier.LookupCandidate>> Lists)
    {
        public string Key { get; } = Str(P["key"])!;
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

    private static Dictionary<string, object?> FixedValues(RecordModel type, JsonNode? values, string? userName)
        => (values as JsonObject ?? []).ToDictionary(v => v.Key,
            v => RecordValues.Convert(RecordFields.Of(type, v.Key)!, AsText(v.Value), userName), StringComparer.Ordinal);

    private static async Task ReadHeldAsync(Import import, CancellationToken ct)
    {
        var type = import.Type;
        var read = import.Columns.Where(c => c != Unread).Concat(import.Worked.Keys).Concat(import.Restore.Keys).Concat(import.Settle.Keys)
            .Append("id").Distinct(StringComparer.Ordinal).ToList();
        var columns = string.Join(", ", read.Select(n => RecordSql.Column(type, n)));
        var sql = $"SELECT {columns} FROM {RecordSql.Quoted(type.Key)} ORDER BY {RecordSql.Column(type, "id")};";
        foreach (var row in await RecordDb.RowsAsync(import.Db, sql, [], read, ct))
            import.Held.TryAdd(EntityJson.Show(RecordValues.Shown(row[import.Key])).Trim(), new Dictionary<string, object?>(row, StringComparer.Ordinal));
    }

    private static async Task<(LineEnd End, string? Error)> WriteLineAsync(Import import, string[] written, CancellationToken ct)
    {
        var invocation = import.Invocation;
        var texts = import.Columns.Zip(written).Where(x => x.First != Unread).ToDictionary(x => x.First, x => x.Second, StringComparer.Ordinal);
        var (values, problems) = StagedImportClassifier.ValuesOf(import.Type, texts, import.Lists, invocation.UserName);
        if (Unnamed(problems, texts) is { } unnamed) return (LineEnd.Skipped, Said(unnamed));
        // a row that names another one is known by the id of that row
        var key = import.Lists.ContainsKey(import.Key) ? EntityJson.Show(values[import.Key]) : texts[import.Key];
        if (import.Required.Any(r => texts[r].Length == 0) || (key.Length == 0 ? !import.KeyOptional : !import.Seen.Add(key))) return (LineEnd.Skipped, null);
        if ((problems.FirstOrDefault()?.Text ?? WorkOut(import.Type, import.Worked, texts, values, invocation.UserName)) is { } wrong)
            return (LineEnd.Skipped, Said(wrong));
        if (key.Length > 0 && import.Held.TryGetValue(key, out var row)) return await WriteHeldAsync(import, row, values, ct);
        var refused = await RecordWrites.CreateAsync(import.Services, import.Db, import.Type, values, invocation.UserName, invocation.Roles, null, ct);
        return refused is null ? (LineEnd.Added, null) : (LineEnd.Skipped, Said(refused.Reason ?? refused.Message));
    }

    private static async Task<(LineEnd End, string? Error)> WriteHeldAsync(Import import, Dictionary<string, object?> row,
        Dictionary<string, object?> values, CancellationToken ct)
    {
        if (import.Existing == "keep") return (LineEnd.Unchanged, null);
        var wanted = values.Where(v => v.Key != import.Key
                && (import.Existing != "fill" || StagedImportClassifier.FillsBlank(row.GetValueOrDefault(v.Key), v.Value)))
            .Concat(import.Restore).ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
        var changes = ChangedValues(row, wanted, import.Settle);
        if (changes.Count == 0) return (LineEnd.Unchanged, null);
        var id = RecordLookups.Id(row["id"])!.Value;
        if (await RecordFields.RowAsync(import.Db, import.Type, id, ct) is not { } current) return (LineEnd.Skipped, null);
        var refused = await RecordWrites.UpdateAsync(import.Services, import.Db, import.Type, id, current, changes, import.Invocation.UserName, ct);
        return refused is null ? (LineEnd.Updated, null) : (LineEnd.Skipped, Said(refused.Reason ?? refused.Message));
    }

    private static string Said(TranslatableText? text) => text?.Resolve(CultureInfo.CurrentUICulture) ?? "";

    private async Task<(List<(int Row, string[] Cells)> Lines, ActionOutcome? Refused)> SheetAsync(JsonObject p, string posted, int columns,
        ActionInvocation invocation, CancellationToken ct)
    {
        (List<(int Row, string[] Cells)>, ActionOutcome?) No(TranslatableText text) => ([], ActionOutcome.Refused(posted, text));
        var file = invocation.Files?.FirstOrDefault(f => f.Field == posted);
        if (file is null || file.Length == 0) return No(EngineText("record.chooseFileImport"));
        var maxMb = Number(p, "maxFileMb", 0);
        if (maxMb > 0 && file.Length > maxMb * 1024L * 1024L) return No(EngineText("record.fileLargerThanMb", maxMb));
        var check = await guard.CheckAsync(UploadProfile.Spreadsheet, file.FileName, file.ContentType, file.Length, file.Open, ct);
        if (!check.Ok)
            return No(check.Error == UploadErrors.TypeNotAllowed ? EngineText("record.fileNotAcceptedChooseXlsx") : FileUploadAction.Reason(check, file.FileName));
        var maxRows = Number(p, "maxRows", DefaultMaxRows);
        try
        {
            await using var stream = file.Open();
            var lines = StagedImportReader.Lines(stream, columns, Number(p, "skipRows", 1),
                (p["header"] as JsonArray ?? []).Select(Str).OfType<string>().ToList(), maxRows);
            if (lines is null) return No(EngineText("record.sheetMoreThanRows", maxRows));
            return (lines, null);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IOException or FormatException)
        {
            return No(EngineText("record.fileCouldNotReadAs"));
        }
    }

    /// <summary>What is wrong with the first cell that does not name exactly one active row of its list; null when every one does.</summary>
    public static TranslatableText? Unnamed(IReadOnlyList<StagedImportClassifier.Message> problems, IReadOnlyDictionary<string, string> texts)
        => problems.FirstOrDefault(m => m.Code != "invalid") is not { Field: { } field, Code: var code } ? null
            : code == "ambiguous" ? EngineText("record.fitsSeveralRows", texts[field]) : EngineText("record.notFoundOrInactive", texts[field]);

    /// <summary>Adds the <paramref name="worked"/> out values of a line to <paramref name="values"/>; what is wrong with the one that does not fit, else
    /// null.</summary>
    public static TranslatableText? WorkOut(RecordModel type, IReadOnlyDictionary<string, CompiledExpression> worked, IReadOnlyDictionary<string, string> texts,
        Dictionary<string, object?> values, string? userName)
    {
        try
        {
            var row = texts.ToDictionary(x => x.Key, x => (object?)x.Value, StringComparer.Ordinal);
            var context = new ExpressionContext(new Dictionary<string, object?> { ["row"] = row }, Clock.Now);
            foreach (var (name, expression) in worked)
            {
                var text = EntityJson.Show(expression.Evaluate(context));
                var field = RecordFields.Of(type, name)!;
                var value = RecordValues.Convert(field, text.Length == 0 ? null : text, userName);
                if (value is EntityJson.NotConvertible) return EngineText("stagedImport.invalidValue", field.Named(), text);
                values[name] = value;
            }
            return null;
        }
        catch (ExpressionException broken)
        {
            BrokenConditions.Told(broken);
            return BrokenConditions.Text;
        }
    }

    private static ActionOutcome Summary(string posted, int added, int updated, int unchanged, int skipped, List<string> errors)
    {
        var shown = string.Join(" | ", errors.Take(ShownErrors));
        if (errors.Count > 0 && added + updated == 0)
            return ActionOutcome.Refused(posted,
                EngineText("record.noRowCouldImportedRows", shown));
        string Count(int n) => n.ToString(CultureInfo.InvariantCulture);
        var problems = errors.Count == 0 ? TranslatableText.Empty : EngineText("record.rowsWithProblem", shown);
        return ActionOutcome.Done(EngineText("record.importFinishedAddedUpdatedUnchanged", added, updated, unchanged, skipped, problems),
            null,
            new Dictionary<string, string?> { ["added"] = Count(added), ["updated"] = Count(updated), ["unchanged"] = Count(unchanged),
                ["skipped"] = Count(skipped) });
    }
}
