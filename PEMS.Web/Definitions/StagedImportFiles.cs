using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>Builds the template workbook of an import profile and the error report of its staged rows. Pure: no database, no services.</summary>
public static class StagedImportFiles
{
    /// <summary>One column of the template: its header text, the field it fills, and its 1-based position when the profile fixes one.</summary>
    public sealed record TemplateColumn(string Header, string Field, int? Position);

    public static IReadOnlyList<TemplateColumn> Columns(JsonObject parameters)
    {
        var list = new List<TemplateColumn>();
        if (parameters["columns"] is not JsonObject columns) return list;
        foreach (var (key, value) in columns)
        {
            switch (value)
            {
                case JsonValue v when v.TryGetValue<string>(out var field) && !string.IsNullOrWhiteSpace(field):
                    list.Add(int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var at) && at >= 1
                        ? new TemplateColumn(field.Trim(), field.Trim(), at)
                        : new TemplateColumn(key.Trim(), field.Trim(), null));
                    break;
                case JsonValue v when v.TryGetValue<int>(out var index) && index >= 1:
                    list.Add(new TemplateColumn(key, key, index));
                    break;
                case JsonArray aliases when aliases.Select(a => Str(a)).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a)) is { } first:
                    list.Add(new TemplateColumn(first.Trim(), key, null));
                    break;
            }
        }
        return list;
    }

    /// <summary>The template workbook of a profile: the headers on the row the profile reads them from (<c>header.row</c>, else 1), then
    /// the <c>template.example</c> row (field to value) when given. The sheet is named by <c>sheets.name</c>, else "Import".</summary>
    public static byte[]? Template(JsonObject parameters, IReadOnlyList<StagedImportRelations.Sheet>? references = null)
    {
        var columns = Columns(parameters);
        if (columns.Count == 0) return null;

        var placed = new Dictionary<int, TemplateColumn>();
        foreach (var c in columns.Where(c => c.Position is not null)) placed.TryAdd(c.Position!.Value, c);
        var next = 1;
        // template.order names the fields (or headers) in the order of the template's columns; a stored definition does not keep the order of the keys of
        // columns
        var order = ((parameters["template"] as JsonObject)?["order"] as JsonArray)?.Select(o => Str(o)).Where(o => !string.IsNullOrWhiteSpace(o))
            .Select(o => o!.Trim()).ToList() ?? [];
        int Rank(TemplateColumn c) { var at = order.FindIndex(o => string.Equals(o, c.Field, StringComparison.Ordinal)
            || string.Equals(o, c.Header, StringComparison.Ordinal)); return at < 0 ? int.MaxValue : at; }
        foreach (var c in columns.Where(c => c.Position is null).OrderBy(Rank))
        {
            while (placed.ContainsKey(next)) next++;
            placed[next] = c;
        }

        var headerRow = HeaderRow(parameters);
        var example = (parameters["template"] as JsonObject)?["example"] as JsonObject;

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(SheetName(Str((parameters["sheets"] as JsonObject)?["name"])) ?? "Import");
        foreach (var (at, c) in placed)
        {
            ws.Cell(headerRow, at).Value = c.Header;
            if (example?[c.Field] is JsonValue ev && Text(ev) is { } text) ws.Cell(headerRow + 1, at).Value = text;
        }
        ws.Row(headerRow).Style.Font.Bold = true;
        ws.Columns().AdjustToContents();
        foreach (var reference in references ?? [])   // the lists the file may name, for the one who fills it
        {
            var sheet = wb.AddWorksheet(SheetName(reference.Name) ?? "Reference");
            for (var c = 0; c < reference.Headers.Count; c++) sheet.Cell(1, c + 1).Value = reference.Headers[c];
            sheet.Row(1).Style.Font.Bold = true;
            for (var r = 0; r < reference.Rows.Count; r++)
                for (var c = 0; c < reference.Rows[r].Count; c++) sheet.Cell(r + 2, c + 1).Value = reference.Rows[r][c];
        }
        return Save(wb);
    }

    /// <summary>One staged row as the error report shows it.</summary>
    public sealed record ReportRow(int RowNumber, string? Sheet, string? Reference, string Status, bool Included, IReadOnlyList<TranslatableText> Messages)
    {
        /// <summary>The staged-import-row fields <see cref="FromStaged"/> needs; all are on the shipped model today.</summary>
        public static readonly IReadOnlyList<string> StagedFields = ["row-number", "identity-key", "classification", "decision", "validation-errors",
            "validation-errors-fa", "preview-title", "resolved-json"];

        /// <summary>A row of <c>staged-import-row</c>. The source row number and sheet are read from <c>source-row-number</c> and <c>sheet-name</c> when the
        /// row has them (IA3 adds those fields), else <c>row-number</c>.</summary>
        public static ReportRow FromStaged(IReadOnlyDictionary<string, object?> row)
        {
            static string? S(object? v) => v is null ? null : Convert.ToString(v, CultureInfo.InvariantCulture) is { Length: > 0 } s ? s : null;
            var number = S(row.GetValueOrDefault("source-row-number")) ?? S(row.GetValueOrDefault("row-number"));
            var (inEnglish, inPersian) = (S(row.GetValueOrDefault("validation-errors")) ?? "", S(row.GetValueOrDefault("validation-errors-fa")) ?? "");
            // a row staged before the line break has "; " between its messages, and so may one message have: then the counts of the two texts differ
            static string[] Parts(string text) => text.Split(text.Contains(StagedImportClassifier.ClassifiedRow.Between, StringComparison.Ordinal)
                ? StagedImportClassifier.ClassifiedRow.Between : "; ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var (english, persian) = (Parts(inEnglish), Parts(inPersian));
            var messages = persian.Length == 0 ? english.Select(en => Msg(en, en)).ToList()
                : persian.Length == english.Length ? english.Zip(persian, (en, fa) => Msg(en, fa)).ToList() : [Msg(inEnglish, inPersian)];
            return new ReportRow(
                int.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0,
                S(row.GetValueOrDefault("sheet-name")),
                S(row.GetValueOrDefault("preview-title")) ?? S(row.GetValueOrDefault("identity-key")),
                StagedImportCommit.StagedRow.FromStaged(row).Outcome,   // what the stage found; the classification is the word the profile gives it
                string.Equals(S(row.GetValueOrDefault("decision")), "Include", StringComparison.OrdinalIgnoreCase),
                messages);
        }
    }

    /// <summary>The error-report workbook: every row that is not included or has a message, one line per message (a row without a message gets one line with an
    /// empty message), with the headers, the known status texts and the sheet name in <paramref name="culture"/>.</summary>
    public static byte[] ErrorReport(IEnumerable<ReportRow> rows, CultureInfo culture)
    {
        var reported = rows.Where(r => !r.Included || r.Messages.Count > 0).ToList();
        var withSheet = reported.Any(r => !string.IsNullOrEmpty(r.Sheet));

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(EngineText("stagedImport.errors").Resolve(culture));
        ws.RightToLeft = culture.TextInfo.IsRightToLeft || culture.TwoLetterISOLanguageName is "fa" or "ar";

        var headers = new List<TranslatableText> { EngineText("stagedImport.row") };
        if (withSheet) headers.Add(EngineText("stagedImport.sheet"));
        headers.AddRange([EngineText("stagedImport.reference"), EngineText("stagedImport.status"),
            EngineText("stagedImport.message")]);
        for (var i = 0; i < headers.Count; i++) ws.Cell(1, i + 1).Value = headers[i].Resolve(culture);
        ws.Row(1).Style.Font.Bold = true;

        var line = 2;
        foreach (var row in reported)
        {
            IReadOnlyList<TranslatableText> messages = row.Messages.Count == 0 ? [TranslatableText.Empty] : row.Messages;
            foreach (var message in messages)
            {
                var col = 1;
                ws.Cell(line, col++).Value = row.RowNumber;
                if (withSheet) ws.Cell(line, col++).Value = row.Sheet ?? "";
                ws.Cell(line, col++).Value = row.Reference ?? "";
                ws.Cell(line, col++).Value = StatusText(row.Status).Resolve(culture);
                ws.Cell(line, col).Value = message.Resolve(culture);
                line++;
            }
        }
        ws.Columns().AdjustToContents();
        return Save(wb);
    }

    private static Dictionary<string, TranslatableText> Statuses => new(StringComparer.OrdinalIgnoreCase)
    {
        [StagedImportClassifier.Outcomes.New] = EngineText("stagedImport.new"),
        [StagedImportClassifier.Outcomes.Invalid] = EngineText("stagedImport.invalid"),
        [StagedImportClassifier.Outcomes.Unresolved] = EngineText("stagedImport.notFound"),
        [StagedImportClassifier.Outcomes.Ambiguous] = EngineText("stagedImport.moreThanOneMatch"),
        [StagedImportClassifier.Outcomes.DuplicateInFile] = EngineText("stagedImport.duplicateFile"),
        [StagedImportClassifier.Outcomes.Contradiction] = EngineText("stagedImport.contradictsAnotherRow"),
        [StagedImportClassifier.Outcomes.DuplicateExisting] = EngineText("stagedImport.alreadyExists"),
        [StagedImportClassifier.Outcomes.Existing] = EngineText("stagedImport.alreadyExists"),
        [StagedImportClassifier.Outcomes.Conflict] = EngineText("stagedImport.differsFromRecord"),
        [StagedImportClassifier.Outcomes.Update] = EngineText("stagedImport.changesRecord"),
        [StagedImportClassifier.Outcomes.NoChange] = EngineText("stagedImport.noChange"),
        [StagedImportClassifier.Outcomes.AlreadyAssigned] = EngineText("stagedImport.hasAnotherValue"),
    };

    /// <summary>The fa+en text of an outcome of the stage (<see cref="StagedImportClassifier.Outcomes"/>); any other word is shown as given.</summary>
    public static TranslatableText StatusText(string status) => Statuses.TryGetValue(status, out var t) ? t : TranslatableText.Literal(status);

    private static int HeaderRow(JsonObject p)
        => WholeNumber((p["header"] as JsonObject)?["row"]) is { } row and >= 1 ? row : 1;

    private static string? Text(JsonValue v) =>
        v.TryGetValue<string>(out var s) ? s
        : v.TryGetValue<bool>(out var b) ? (b ? "true" : "false")
        : v.TryGetValue<decimal>(out var d) ? d.ToString(CultureInfo.InvariantCulture)
        : null;

    private static string? SheetName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var clean = new string(name.Trim().Where(c => c is not ('[' or ']' or ':' or '*' or '?' or '/' or '\\')).ToArray()).Trim('\'').Trim();
        return clean.Length == 0 ? null : clean.Length > 31 ? clean[..31] : clean;
    }

    private static byte[] Save(XLWorkbook wb)
    {
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}

/// <summary><c>record.import.template</c>: downloads the template workbook of an import profile (<see cref="StagedImportFiles.Template"/>). The right is the
/// one of staging: the profile's <c>permissions.stage</c>, else the target's create right.</summary>
public sealed class StagedImportTemplateAction(IServiceScopeFactory scopes) : StagedImportAction(scopes, HandlerKey, StagedImportGate.Stage)
{
    public const string HandlerKey = "record.import.template";
    public const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private static readonly Regex FileName = new("^[A-Za-z0-9._ -]{1,80}$", RegexOptions.Compiled);

    private static bool Standalone(JsonObject? p) => p is not null && p["model"] is null && p["profile"] is null;

    protected override void CheckGiven(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        if (!Standalone(parameters)) RecordFields.CheckKey(parameters, errors);
        StagedImportProfile.CheckProfileKey(parameters, errors);
        if (parameters["profile"] is null) StagedImportProfile.CheckColumns(parameters["columns"], errors);   // its own columns are the profile
        if (parameters["fileName"] is { } fn && (Str(fn) is not { } name || !FileName.IsMatch(name)))
            errors.Add(new("/fileName", "invalid-name", "Def_Err_Type", "fileName is letters, digits, space . _ - (no extension, no path)."));
    }

    public override async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct) => Standalone(invocation.Parameters)
        || await base.MayAsync(invocation, ct);

    public override async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (Standalone(p)) return Download(p!, p!, null);
        using var scope = ActionScope.Open(Scopes);
        var (target, profile, refusal, may) = await OpenAsync(scope.ServiceProvider, invocation, ct);
        if (refusal is not null) return ActionOutcome.Refused(refusal);
        if (!may) return ActionOutcome.Refused(MayNotImport);
        var (references, refused) = await StagedImportRelations.ReferencesAsync(scope.ServiceProvider, profile!, invocation, ct);
        return refused is not null ? ActionOutcome.Refused(refused) : Download(p!, profile!, target!.Key, references);
    }

    private static ActionOutcome Download(JsonObject p, JsonObject profile, string? targetKey, IReadOnlyList<StagedImportRelations.Sheet>? references = null)
    {
        if (StagedImportFiles.Template(profile, references) is not { } bytes)
            return ActionOutcome.Refused(EngineText("stagedImport.importNoColumnsTemplate"));
        var name = Str(p["fileName"]) is { } fileName ? fileName + ".xlsx" : (Str(p["profile"]) ?? targetKey ?? "import") + "-template.xlsx";
        return ActionOutcome.Download(new FileResult(bytes, name, XlsxType));
    }
}

/// <summary><c>record.import.errors</c>: downloads the error report of a staged batch (<see cref="StagedImportFiles.ErrorReport"/>) in the user's culture: the
/// rows not committed or with messages. The right is the one of staging (the profile's <c>permissions.stage</c>, else the target's create right) and the read
/// right of staged-import-row.</summary>
public sealed class StagedImportErrorsAction(IServiceScopeFactory scopes) : StagedImportAction(scopes, HandlerKey, StagedImportGate.Stage)
{
    public const string HandlerKey = "record.import.errors";
    private static readonly string[] Fields = [.. StagedImportFiles.ReportRow.StagedFields, "source-row-number", "sheet-name"];

    protected override void CheckGiven(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        StagedImportProfile.CheckProfileKey(parameters, errors);
    }

    public override async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(Scopes);
        var (target, _, _, may) = await OpenAsync(scope.ServiceProvider, invocation, ct);
        return may && (target is null || await MayReadAsync(scope.ServiceProvider, invocation, ct));
    }

    private static async Task<bool> MayReadAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
        => await services.GetRequiredService<RecordModelRegistry>().GetAsync(StagedImportStageAction.RowRecordModel, ct) is not { } rowType
            || await RecordAccess.CanReadAsync(services, rowType, invocation.Roles, ct);

    public override async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (invocation.Parameters is not { } p)
            return ActionOutcome.Refused(EngineText("stagedImport.errorReportActionNotSet"));
        if (RecordWriteAction.Id(invocation) is not { } batchId) return ActionOutcome.Refused(NoBatchId);

        using var scope = ActionScope.Open(Scopes);
        var services = scope.ServiceProvider;
        var (target, profile, refusal, may) = await OpenAsync(services, invocation, ct);
        if (refusal is not null) return ActionOutcome.Refused(refusal);
        if (!await HasTypesAsync(services.GetRequiredService<RecordModelRegistry>(), ct, StagedImportStageAction.RowRecordModel))
            return ActionOutcome.Refused(NoTypes);
        if (!may || !await MayReadAsync(services, invocation, ct))
            return ActionOutcome.Refused(EngineText("stagedImport.youDoNotHavePermissionSee"));
        if ((await BatchAsync(services, p, target!, profile, batchId, ct)).Refusal is { } notThis) return ActionOutcome.Refused(notThis);

        var staged = await StagedImportTable.OfAsync(services.GetRequiredService<RecordModelRegistry>(), StagedImportStageAction.RowRecordModel, ct);
        var fields = Fields.Where(staged.Has).ToList();
        var rows = await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(),
            $"SELECT {staged.Columns(fields)} FROM {staged.Name} WHERE {staged["batch"]} = @p0 ORDER BY {staged["row-number"]}, {staged["id"]};",
            [batchId], fields, ct);
        var persian = invocation.Culture is { } culture
            && (culture.Equals("fa", StringComparison.OrdinalIgnoreCase) || culture.StartsWith("fa-", StringComparison.OrdinalIgnoreCase));
        var bytes = StagedImportFiles.ErrorReport(rows.Select(StagedImportFiles.ReportRow.FromStaged), CultureInfo.GetCultureInfo(persian ? "fa" : "en"));
        return ActionOutcome.Download(new FileResult(bytes, $"import-{Text(batchId)}-errors.xlsx", StagedImportTemplateAction.XlsxType));
    }
}
