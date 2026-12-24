using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1290 (E2 IA4a, Robust Flexible DEC: engine): the pure template and error-report builders of the generic staged import (parity item 26).
// Reused: the workbook shape of the earlier service import templates (bold header row, one example row, fitted columns) and error reports
// (Row, Reference, Status, Message; one line per message; rows not accepted or with messages), the `columns` forms of record.import.stage
// and its staged-import-row fields. Extended: the headers come from the import profile (the stage action's parameters), the texts are fa+en
// by culture and a Persian report reads right to left. SCRUM-1305 (IA4b): wired by the record.import.template and .errors handlers below.

/// <summary>Builds the template workbook of an import profile and the error report of its staged rows. Pure: no database, no services.</summary>
public static class StagedImportFiles
{
    /// <summary>One column of the template: its header text, the field it fills, and its 1-based position when the profile fixes one.</summary>
    public sealed record TemplateColumn(string Header, string Field, int? Position);

    /// <summary>
    /// The columns of a profile, in profile order. The two forms of <c>columns</c> are read:
    /// the old one maps a source header (or a 1-based index) to a field (<c>"CompanyName": "companyName"</c>, AVL);
    /// the new one maps a field to its aliases, the first being the header to fill (<c>"code": ["Ticket No", "Code"]</c>), or to a 1-based index.
    /// </summary>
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
                case JsonArray aliases when aliases.Select(a => EntityJson.Str(a)).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a)) is { } first:
                    list.Add(new TemplateColumn(first.Trim(), key, null));
                    break;
            }
        }
        return list;
    }

    /// <summary>
    /// The template workbook of a profile: the headers on the row the profile reads them from (<c>header.row</c>, else <c>skipRows</c>, else 1),
    /// then the <c>template.example</c> row (field to value) when given. A column fixed by position goes to that column; the others fill the
    /// free columns in order (the order of <c>template.order</c> when given, a list of fields or headers). The sheet is named by <c>sheets.name</c>, else "Import". Null when the profile has no usable column.
    /// </summary>
    public static byte[]? Template(JsonObject parameters, IReadOnlyList<StagedImportRelations.Sheet>? references = null)
    {
        var columns = Columns(parameters);
        if (columns.Count == 0) return null;

        var placed = new Dictionary<int, TemplateColumn>();
        foreach (var c in columns.Where(c => c.Position is not null)) placed.TryAdd(c.Position!.Value, c);
        var next = 1;
        // SCRUM-1250 (use train 1): template.order names the fields (or headers) in the order of the template's columns; a stored definition does not keep the order of the keys of columns
        var order = ((parameters["template"] as JsonObject)?["order"] as JsonArray)?.Select(o => EntityJson.Str(o)).Where(o => !string.IsNullOrWhiteSpace(o)).Select(o => o!.Trim()).ToList() ?? [];
        int Rank(TemplateColumn c) { var at = order.FindIndex(o => string.Equals(o, c.Field, StringComparison.Ordinal) || string.Equals(o, c.Header, StringComparison.Ordinal)); return at < 0 ? int.MaxValue : at; }
        foreach (var c in columns.Where(c => c.Position is null).OrderBy(Rank))
        {
            while (placed.ContainsKey(next)) next++;
            placed[next] = c;
        }

        var headerRow = HeaderRow(parameters);
        var example = (parameters["template"] as JsonObject)?["example"] as JsonObject;

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(SheetName(EntityJson.Str((parameters["sheets"] as JsonObject)?["name"])) ?? "Import");
        foreach (var (at, c) in placed)
        {
            ws.Cell(headerRow, at).Value = c.Header;
            if (example?[c.Field] is JsonValue ev && Text(ev) is { } text) ws.Cell(headerRow + 1, at).Value = text;
        }
        ws.Row(headerRow).Style.Font.Bold = true;
        ws.Columns().AdjustToContents();
        foreach (var reference in references ?? [])   // SCRUM-1111 (ERP finish B3): the lists the file may name, for the one who fills it
        {
            var sheet = wb.AddWorksheet(SheetName(reference.Name) ?? "Reference");
            for (var c = 0; c < reference.Headers.Count; c++) sheet.Cell(1, c + 1).Value = reference.Headers[c];
            sheet.Row(1).Style.Font.Bold = true;
            for (var r = 0; r < reference.Rows.Count; r++)
                for (var c = 0; c < reference.Rows[r].Count; c++) sheet.Cell(r + 2, c + 1).Value = reference.Rows[r][c];
        }
        return Save(wb);
    }

    /// <summary>One staged row as the error report shows it. <see cref="Included"/> false means the row is not committed (excluded or rejected).</summary>
    public sealed record ReportRow(int RowNumber, string? Sheet, string? Reference, string Status, bool Included, IReadOnlyList<TranslatableText> Messages)
    {
        /// <summary>The staged-import-row fields <see cref="FromStaged"/> needs; all are on the shipped record type today.</summary>
        public static readonly IReadOnlyList<string> StagedFields = ["rowNumber", "identityKey", "classification", "decision", "validationErrors", "previewTitle"];

        /// <summary>
        /// A row of <c>staged-import-row</c>. The source row number and sheet are read from <c>sourceRowNumber</c> and <c>sheetName</c> when the row
        /// has them (IA3 adds those fields), else <c>rowNumber</c>. The reference is the preview title, else the identity key. The stored
        /// <c>validationErrors</c> ("a; b") give one message each, translated when they are the stage's own texts.
        /// </summary>
        public static ReportRow FromStaged(IReadOnlyDictionary<string, object?> row)
        {
            static string? S(object? v) => v is null ? null : Convert.ToString(v, CultureInfo.InvariantCulture) is { Length: > 0 } s ? s : null;
            var number = S(row.GetValueOrDefault("sourceRowNumber")) ?? S(row.GetValueOrDefault("rowNumber"));
            var messages = (S(row.GetValueOrDefault("validationErrors")) ?? "")
                .Split("; ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(StageMessage).ToList();
            return new ReportRow(
                int.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0,
                S(row.GetValueOrDefault("sheetName")),
                S(row.GetValueOrDefault("previewTitle")) ?? S(row.GetValueOrDefault("identityKey")),
                S(row.GetValueOrDefault("classification")) ?? "",
                string.Equals(S(row.GetValueOrDefault("decision")), "Include", StringComparison.OrdinalIgnoreCase),
                messages);
        }
    }

    /// <summary>
    /// The error-report workbook: every row that is not included or has a message, one line per message (a row without a message gets one line
    /// with an empty message), with the headers, the known status texts and the sheet name in <paramref name="culture"/>. A Persian report reads
    /// right to left. A sheet column is added when any reported row names its sheet.
    /// </summary>
    public static byte[] ErrorReport(IEnumerable<ReportRow> rows, CultureInfo culture)
    {
        var reported = rows.Where(r => !r.Included || r.Messages.Count > 0).ToList();
        var withSheet = reported.Any(r => !string.IsNullOrEmpty(r.Sheet));

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(TranslatableText.Of(("en", "Errors"), ("fa", "خطاها")).Resolve(culture));
        ws.RightToLeft = culture.TextInfo.IsRightToLeft || culture.TwoLetterISOLanguageName is "fa" or "ar";

        var headers = new List<TranslatableText> { TranslatableText.Of(("en", "Row"), ("fa", "ردیف")) };
        if (withSheet) headers.Add(TranslatableText.Of(("en", "Sheet"), ("fa", "برگه")));
        headers.AddRange([TranslatableText.Of(("en", "Reference"), ("fa", "مرجع")), TranslatableText.Of(("en", "Status"), ("fa", "وضعیت")), TranslatableText.Of(("en", "Message"), ("fa", "پیام"))]);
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

    private static readonly Dictionary<string, TranslatableText> Statuses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Valid"] = TranslatableText.Of(("en", "Valid"), ("fa", "معتبر")),
        ["Invalid"] = TranslatableText.Of(("en", "Invalid"), ("fa", "نامعتبر")),
        ["DuplicateInFile"] = TranslatableText.Of(("en", "Duplicate in the file"), ("fa", "تکراری در فایل")),
        ["DuplicateExisting"] = TranslatableText.Of(("en", "Already exists"), ("fa", "از قبل موجود")),
        ["Committed"] = TranslatableText.Of(("en", "Committed"), ("fa", "ثبت‌شده")),
    };

    /// <summary>The fa+en text of a staged row status of the stage action; any other status (a profile's own) is shown as given.</summary>
    public static TranslatableText StatusText(string status) => Statuses.TryGetValue(status, out var t) ? t : TranslatableText.Literal(status);

    private static readonly Regex Required = new(@"^(?<field>[^:]+): required$", RegexOptions.CultureInvariant);
    private static readonly Regex InvalidValue = new(@"^(?<field>[^:]+): invalid value (?<value>'.*')$", RegexOptions.CultureInvariant | RegexOptions.Singleline);

    /// <summary>A stored stage message as fa+en: the stage's own texts ("field: required", "field: invalid value 'x'") are translated, others kept.</summary>
    public static TranslatableText StageMessage(string message)
    {
        if (Required.Match(message) is { Success: true } r)
            return TranslatableText.Of(("en", message), ("fa", r.Groups["field"].Value + ": الزامی است"));
        if (InvalidValue.Match(message) is { Success: true } v)
            return TranslatableText.Of(("en", message), ("fa", v.Groups["field"].Value + ": مقدار نامعتبر " + v.Groups["value"].Value));
        return TranslatableText.Literal(message);
    }

    private static int HeaderRow(JsonObject p)
    {
        if ((p["header"] as JsonObject)?["row"] is JsonValue hr && hr.TryGetValue<int>(out var row) && row >= 1) return row;
        if (p["skipRows"] is JsonValue sr && sr.TryGetValue<int>(out var skip) && skip >= 1) return skip;
        return 1;
    }

    private static string? Text(JsonValue v) =>
        v.TryGetValue<string>(out var s) ? s
        : v.TryGetValue<bool>(out var b) ? (b ? "true" : "false")
        : v.TryGetValue<decimal>(out var d) ? d.ToString(CultureInfo.InvariantCulture)
        : null;

    /// <summary>An Excel sheet name: at most 31 characters, none of <c>[]:*?/\</c>; null when nothing usable is left.</summary>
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

/// <summary>
/// <c>record.import.template</c> (SCRUM-1305, E2-A IA4b): downloads the template workbook of an import profile (<see cref="StagedImportFiles.Template"/>). With <c>profile</c> it reads
/// the stage action of that key (<see cref="StagedImportProfile.OfAsync"/>); without, its own <c>columns</c>, <c>header</c>, <c>skipRows</c>, <c>sheets</c> and <c>template</c> are the profile.
/// The right is the one of staging: the profile's <c>permissions.stage</c>, else the target's create right. The run and the gate call the same check.
/// SCRUM-1250 (use train 1): without <c>recordType</c> and <c>profile</c> it is the template of a workbook import that is not staged (the strategy import): its own columns and example
/// are the template, and the action definition's own permission decides who may download it (an action that declares none serves the template, which holds no data, to every
/// signed-in user, so a definition gives the permission of the import it belongs to). <c>fileName</c> (without extension) names the file; default the profile's name.
/// </summary>
public sealed class StagedImportTemplateAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "record.import.template";
    public const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:record.import.template");
    private static readonly Regex FileName = new("^[A-Za-z0-9._ -]{1,80}$", RegexOptions.Compiled);

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>SCRUM-1250: a template of its own columns with no record type and no profile (the definition's permission decides).</summary>
    private static bool Standalone(JsonObject? p) => p is not null && p["recordType"] is null && p["profile"] is null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) { errors.Add(new("", "required", "Def_Err_Required", "parameters is required.")); return errors; }
        foreach (var p in parameters) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a setting of {HandlerKey}."));
        if (!Standalone(parameters)) RecordFields.CheckKey(parameters, errors);
        StagedImportProfile.CheckProfileKey(parameters, errors);
        FileExportAction.CheckGet(parameters, errors);
        if (parameters["profile"] is null) StagedImportProfile.CheckColumns(parameters["columns"], errors);   // its own columns are the profile
        if (parameters["fileName"] is { } fn && (EntityJson.Str(fn) is not { } name || !FileName.IsMatch(name)))
            errors.Add(new("/fileName", "invalid-name", "Def_Err_Type", "fileName is letters, digits, space . _ - (no extension, no path)."));
        return errors;
    }

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (Standalone(invocation.Parameters)) return true;
        using var scope = ActionScope.Open(scopes);
        return (await StagedImportFileActions.OpenAsync(scope.ServiceProvider, invocation, ct)).May;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (Standalone(p)) return Download(p!, p!, null);
        using var scope = ActionScope.Open(scopes);
        var (target, profile, refusal, may) = await StagedImportFileActions.OpenAsync(scope.ServiceProvider, invocation, ct);
        if (refusal is not null) return ActionOutcome.Refused(refusal);
        if (!may) return ActionOutcome.Refused(StagedImportFileActions.Msg("You do not have permission to import into this register.", "اجازه‌ی ایمپورت در این فهرست را ندارید."));
        var (references, refused) = await StagedImportRelations.ReferencesAsync(scope.ServiceProvider, profile!, invocation, ct);
        return refused is not null ? ActionOutcome.Refused(refused) : Download(p!, profile!, target!.Key, references);
    }

    private static ActionOutcome Download(JsonObject p, JsonObject profile, string? targetKey, IReadOnlyList<StagedImportRelations.Sheet>? references = null)
    {
        if (StagedImportFiles.Template(profile, references) is not { } bytes)
            return ActionOutcome.Refused(StagedImportFileActions.Msg("The import has no columns for a template.", "ایمپورت ستونی برای قالب ندارد."));
        var name = EntityJson.Str(p["fileName"]) is { } fileName ? fileName + ".xlsx" : (EntityJson.Str(p["profile"]) ?? targetKey ?? "import") + "-template.xlsx";
        return ActionOutcome.Download(new FileResult(bytes, name, XlsxType));
    }
}

/// <summary>
/// <c>record.import.errors</c> (SCRUM-1305, E2-A IA4b): downloads the error report of a staged batch (<see cref="StagedImportFiles.ErrorReport"/>) in the user's culture: the rows not
/// committed or with messages. The batch is posted as <c>id</c> (or <c>batchField</c>); it must be of the action's record type and profile, as for the commit. The right is the one of
/// staging (the profile's <c>permissions.stage</c>, else the target's create right) and the read right of staged-import-row.
/// </summary>
public sealed class StagedImportErrorsAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "record.import.errors";
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:record.import.errors");
    private static readonly string[] Fields = [.. StagedImportFiles.ReportRow.StagedFields, "sourceRowNumber", "sheetName"];

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) { errors.Add(new("", "required", "Def_Err_Required", "parameters is required.")); return errors; }
        foreach (var p in parameters) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a setting of {HandlerKey}."));
        RecordFields.CheckKey(parameters, errors);
        StagedImportProfile.CheckProfileKey(parameters, errors);
        FileExportAction.CheckGet(parameters, errors);
        return errors;
    }

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return await MayReadAsync(scope.ServiceProvider, invocation, await StagedImportFileActions.OpenAsync(scope.ServiceProvider, invocation, ct), ct);
    }

    private static async Task<bool> MayReadAsync(IServiceProvider services, ActionInvocation invocation, (RecordType? Target, JsonObject? Profile, TranslatableText? Refusal, bool May) opened, CancellationToken ct)
        => opened.May && (opened.Target is null || await services.GetRequiredService<RecordTypeRegistry>().GetAsync(StagedImportStageAction.RowRecordType, ct) is not { } rowType
            || await RecordAccess.CanReadAsync(services, rowType, invocation.Roles, ct));

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (p is null) return ActionOutcome.Refused(StagedImportFileActions.Msg("The error report action is not set up.", "کنش گزارش خطا درست تنظیم نشده است."));
        if (!int.TryParse(invocation.Values.GetValueOrDefault(EntityJson.Str(p["batchField"]) ?? "id"), NumberStyles.None, CultureInfo.InvariantCulture, out var batchId) || batchId <= 0)
            return ActionOutcome.Refused(StagedImportFileActions.Msg("Batch ID is missing or invalid.", "شناسه دسته ایمپورت معتبر نیست."));

        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var opened = await StagedImportFileActions.OpenAsync(services, invocation, ct);
        if (opened.Refusal is not null) return ActionOutcome.Refused(opened.Refusal);
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(StagedImportStageAction.RowRecordType, ct) is null)
            return ActionOutcome.Refused(StagedImportFileActions.Msg("Import record types are not available.", "نوع رکوردهای ایمپورت در دسترس نیستند."));
        if (!await MayReadAsync(services, invocation, opened, ct))
            return ActionOutcome.Refused(StagedImportFileActions.Msg("You do not have permission to see this import.", "اجازه‌ی دیدن این ایمپورت را ندارید."));

        var db = services.GetRequiredService<PEMSDbContext>();
        var batch = (await RecordDb.RowsAsync(db,
            $"SELECT [TargetRecordType], [ProfileKey] FROM {RecordSql.Quoted(StagedImportStageAction.BatchRecordType)} WHERE [Id] = @p0;",
            [batchId], ["targetRecordType", "profileKey"], ct)).FirstOrDefault();
        if (batch is null)
            return ActionOutcome.Refused(StagedImportFileActions.Msg("Import batch was not found.", "دسته‌ی ایمپورت یافت نشد."));
        if (!string.Equals(batch.GetValueOrDefault("targetRecordType") as string, opened.Target!.Key, StringComparison.Ordinal))
            return ActionOutcome.Refused(StagedImportFileActions.Msg("This batch belongs to a different register.", "این دسته متعلق به فهرست دیگری است."));
        if (StagedImportProfile.ForBatch(p, opened.Profile, batch.GetValueOrDefault("profileKey") as string, opened.Target.Key).Refusal is { } different)
            return ActionOutcome.Refused(different);

        var rows = await RecordDb.RowsAsync(db,
            $"SELECT {string.Join(", ", Fields.Select(f => "[" + f + "]"))} FROM {RecordSql.Quoted(StagedImportStageAction.RowRecordType)} WHERE [BatchId] = @p0 ORDER BY [RowNumber], [Id];",
            [batchId], Fields, ct);
        var bytes = StagedImportFiles.ErrorReport(rows.Select(r => StagedImportFiles.ReportRow.FromStaged(r)), StagedImportFileActions.CultureOf(invocation.Culture));
        return ActionOutcome.Download(new FileResult(bytes, $"import-{batchId.ToString(CultureInfo.InvariantCulture)}-errors.xlsx", StagedImportTemplateAction.XlsxType));
    }
}

/// <summary>SCRUM-1305: what the template and error-report actions share: the target, the profile, and the right of staging (asked by the run and the gate alike).</summary>
internal static class StagedImportFileActions
{
    public static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public static CultureInfo CultureOf(string? culture)
        => string.Equals(culture, "fa", StringComparison.OrdinalIgnoreCase) || (culture?.StartsWith("fa-", StringComparison.OrdinalIgnoreCase) ?? false)
            ? CultureInfo.GetCultureInfo("fa") : CultureInfo.GetCultureInfo("en");

    /// <summary>
    /// The target type and the profile of the invocation, a refusal when either is not available, and whether the user may stage with it. With no record type or parameters
    /// the gate lets the run refuse it (the definition's fault, not the user's).
    /// </summary>
    public static async Task<(RecordType? Target, JsonObject? Profile, TranslatableText? Refusal, bool May)> OpenAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (p is null) return (null, null, Msg("The import action is not set up.", "کنش ایمپورت درست تنظیم نشده است."), true);
        var target = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(p["recordType"]), ct);
        if (target is null) return (null, null, Msg("Import record types are not available.", "نوع رکوردهای ایمپورت در دسترس نیستند."), true);
        var (profile, notAvailable) = await StagedImportProfile.OfAsync(services.GetRequiredService<IDefinitionStore>(), p, ct);
        if (notAvailable is not null) return (target, null, notAvailable, true);
        return (target, profile, null, await StagedImportGate.MayAsync(services, target, profile, StagedImportGate.Stage, invocation.Roles, ct));
    }
}
