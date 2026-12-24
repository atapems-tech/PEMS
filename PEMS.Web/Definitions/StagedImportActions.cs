using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using PEMS.Application.Definitions;
using PEMS.Application.Imports;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1197 (Robust DEC, generic engine): staged, reviewable, versioned import of any record-type from XLSX or CSV.
// Every upload is validated by IUploadGuard, stored immutably via IFileStorageService with its SHA-256 checksum,
// staged into mod.staged_import_batch and mod.staged_import_row, reviewed (Include/Exclude), and committed idempotently
// via record.import.commit (or discarded via record.import.discard). Zero module-specific code.

/// <summary>Pure parsing, normalization and identity-key helpers for <see cref="StagedImportStageAction"/> (unit-testable without SQL Server).</summary>
public static class StagedImportParser
{
    private static readonly Regex MultiSpace = new(@"\s+", RegexOptions.Compiled);

    public sealed record RawRow(int RowNumber, IReadOnlyDictionary<string, string> Cells);

    /// <summary>Reads rows from an XLSX stream (ClosedXML) or a UTF-8 CSV stream (RFC 4180). Header row is row 1 (or <paramref name="skipRows"/>).</summary>
    public static List<RawRow> Read(Stream stream, string extension, int skipRows, int maxRows)
    {
        return string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase)
            ? ReadCsv(stream, skipRows, maxRows)
            : ReadXlsx(stream, skipRows, maxRows);
    }

    private static List<RawRow> ReadXlsx(Stream stream, int skipRows, int maxRows)
    {
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheets.First();
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
        var lastCol = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
        if (lastRow == 0 || lastCol == 0) return [];
        if (lastRow - skipRows > maxRows) throw new InvalidOperationException($"maxRows:{maxRows}");

        var headers = new string[lastCol];
        if (skipRows >= 1)
            for (var c = 1; c <= lastCol; c++)
                headers[c - 1] = sheet.Cell(skipRows, c).GetString().Trim();

        var rows = new List<RawRow>();
        for (var r = skipRows + 1; r <= lastRow; r++)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var any = false;
            for (var c = 1; c <= lastCol; c++)
            {
                var val = sheet.Cell(r, c).GetString().Trim();
                if (val.Length > 0) any = true;
                dict[c.ToString(CultureInfo.InvariantCulture)] = val;
                if (headers[c - 1].Length > 0) dict[headers[c - 1]] = val;
            }
            if (any) rows.Add(new RawRow(r, dict));
        }
        return rows;
    }

    private static List<RawRow> ReadCsv(Stream stream, int skipRows, int maxRows)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var all = ParseCsvRows(reader, maxRows + skipRows + 2);
        if (all.Count == 0) return [];
        if (all.Count - skipRows > maxRows) throw new InvalidOperationException($"maxRows:{maxRows}");

        var headers = skipRows >= 1 && skipRows <= all.Count
            ? all[skipRows - 1].Select(h => h.Trim()).ToArray()
            : [];

        var rows = new List<RawRow>();
        for (var i = skipRows; i < all.Count; i++)
        {
            var cols = all[i];
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var any = false;
            for (var c = 0; c < cols.Count; c++)
            {
                var val = cols[c].Trim();
                if (val.Length > 0) any = true;
                dict[(c + 1).ToString(CultureInfo.InvariantCulture)] = val;
                if (c < headers.Length && headers[c].Length > 0) dict[headers[c]] = val;
            }
            if (any) rows.Add(new RawRow(i + 1, dict));
        }
        return rows;
    }

    /// <summary>RFC 4180 CSV parser supporting quoted fields, embedded commas, escaped quotes ("") and CRLF/LF newlines.</summary>
    public static List<List<string>> ParseCsvRows(TextReader reader, int maxLines)
    {
        var rows = new List<List<string>>();
        var current = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        int ch;
        while ((ch = reader.Read()) != -1)
        {
            var c = (char)ch;
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (reader.Peek() == '"') { reader.Read(); field.Append('"'); }
                    else inQuotes = false;
                }
                else field.Append(c);
                continue;
            }
            if (c == '"' && field.Length == 0) { inQuotes = true; continue; }
            if (c == ',') { current.Add(field.ToString()); field.Clear(); continue; }
            if (c == '\r' || c == '\n')
            {
                if (c == '\r' && reader.Peek() == '\n') reader.Read();
                current.Add(field.ToString());
                field.Clear();
                if (current.Count > 1 || current[0].Length > 0) rows.Add(current);
                current = new List<string>();
                if (rows.Count > maxLines) break;
                continue;
            }
            field.Append(c);
        }
        if (field.Length > 0 || current.Count > 0)
        {
            current.Add(field.ToString());
            if (current.Count > 1 || current[0].Length > 0) rows.Add(current);
        }
        return rows;
    }

    /// <summary>
    /// Applies a named normalizer: trim, upper, lower, collapse-spaces, compact, trim-end:{characters}, date, number, capture:{regex} (or comma-separated combination; a capture pattern is the last step,
    /// so it may hold commas).
    /// </summary>
    public static string Normalize(string value, string? spec)
    {
        if (string.IsNullOrEmpty(spec)) return value.Trim();
        var result = value;
        // SCRUM-1250 (ERP round 1): capture:<regex> takes the rest of the spec, the steps before it run first
        var captureAt = spec.IndexOf(StagedImportUse.CapturePrefix, StringComparison.OrdinalIgnoreCase);
        var capture = captureAt >= 0 ? spec[(captureAt + StagedImportUse.CapturePrefix.Length)..] : null;
        if (captureAt >= 0) spec = spec[..captureAt];
        foreach (var step in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            result = step.ToLowerInvariant() switch
            {
                "date" => StagedImportUse.DateText(result),   // SCRUM-1250 (ERP round 1): a date text as ISO (a Jalali year/month/day too)
                "number" => StagedImportUse.NumberText(result),   // a number text without group marks
                "trim" => result.Trim(),
                "upper" => result.ToUpperInvariant(),
                "lower" => result.ToLowerInvariant(),
                "collapse-spaces" => MultiSpace.Replace(result.Trim(), " "),
                "compact" => string.Concat(result.Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '_' or '\u200c'))),   // SCRUM-1350: a word written with or without spaces, dashes or half spaces
                _ when step.StartsWith("trim-end:", StringComparison.OrdinalIgnoreCase) => result.TrimEnd(step["trim-end:".Length..].ToCharArray()),   // SCRUM-1250 (wave 2, E1-a): "trim-end:*" drops a trailing mark
                _ => result,
            };
        }
        return capture is null ? result : StagedImportUse.Capture(result, capture);
    }

    /// <summary>Builds a deterministic normalized identity key from the configured fields.</summary>
    public static string BuildIdentityKey(IReadOnlyDictionary<string, object?> row, IReadOnlyList<string> keyFields)
    {
        if (keyFields.Count == 0) return "";
        return string.Join("|", keyFields.Select(f =>
        {
            var v = row.GetValueOrDefault(f);
            var s = v is null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
            return MultiSpace.Replace(s.Trim(), " ").ToLowerInvariant();
        }));
    }

    /// <summary>Renders a simple <c>{field}</c> preview template over a staged row.</summary>
    public static string FormatTemplate(string? template, IReadOnlyDictionary<string, object?> row)
    {
        if (string.IsNullOrWhiteSpace(template)) return "";
        var text = template;
        foreach (var (k, v) in row)
            text = text.Replace("{" + k + "}", v is null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture) ?? "", StringComparison.Ordinal);
        return text.Trim();
    }
}

/// <summary>
/// <c>record.import.stage</c> (SCRUM-1197): stages an uploaded XLSX or CSV file into <c>staged-import-batch</c> and <c>staged-import-row</c>,
/// preserving the raw file + SHA-256 checksum, validating every row against the target <c>recordType</c>, and classifying duplicates
/// without writing directly into the target register.
/// SCRUM-1305 (E2-A, IA3): v2. The file is read by <see cref="StagedImportReader"/> (sheets, header detection, aliases, dates) and the rows are classified by
/// <see cref="StagedImportClassifier"/> (lookups by text, legacy values, split rows, identity keys, in-file repeats, the existing-row mode, the pipeline's status texts);
/// the named steps of <c>hooks.parse</c> and <c>hooks.validate</c> run between; the stage writes the row and batch fields the review shows. Its parameters are the import
/// profile (<see cref="StagedImportProfile"/>). Without the new properties a profile stages exactly as before (the AVL stage).
/// </summary>
public sealed class StagedImportStageAction(IServiceScopeFactory scopes, IUploadGuard guard) : IActionHandler, IAccessGate<ActionInvocation>
{
    public Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct) => StagedImportGate.MayAsync(scopes, invocation, StagedImportGate.Stage, ct);   // SCRUM-1283; SCRUM-1305: permissions.stage

    public const string HandlerKey = "record.import.stage";
    public const string BatchRecordType = "staged-import-batch";
    public const string RowRecordType = "staged-import-row";
    public const int DefaultMaxRows = 5000;
    public const int AbsoluteMaxRows = 20000;

    private static readonly Regex FolderRegex = new("^[a-z0-9][a-z0-9/_-]{0,60}$", RegexOptions.Compiled);
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:record.import.stage");   // SCRUM-1362: its own inputs and the ones of the profile (import.profile)

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) { errors.Add(new("", "required", "Def_Err_Required", "parameters is required.")); return errors; }
        foreach (var p in parameters) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a setting of {HandlerKey}."));
        RecordFields.CheckKey(parameters, errors);
        if (string.IsNullOrWhiteSpace(EntityJson.Str(parameters["mappingVersion"])))
            errors.Add(new("/mappingVersion", "required", "Def_Err_Required", "mappingVersion is required (e.g. npc-rev-08-v1)."));
        if (parameters["textRows"] is null || parameters["columns"] is not null) StagedImportProfile.CheckColumns(parameters["columns"], errors);   // SCRUM-1086: rows read from a text have no columns; SCRUM-1305: source to field (AVL), or field to aliases or to a 1-based number
        RecordFields.CheckNames(EntityJson.Names(parameters["required"]), "/required", errors);
        StagedImportProfile.CheckIdentityKey(parameters["identityKey"], errors);   // SCRUM-1305: names, { date } or { coalesce }
        if (parameters["contextMap"] is JsonObject cm) RecordFields.CheckNames(cm.Select(c => EntityJson.Str(c.Value) ?? ""), "/contextMap", errors);
        if (parameters["defaults"] is JsonObject df) RecordFields.CheckNames(df.Select(d => d.Key), "/defaults", errors);
        if (parameters["folder"] is { } fl && (EntityJson.Str(fl) is not { } fs || !FolderRegex.IsMatch(fs)))
            errors.Add(new("/folder", "invalid-folder", "Def_Err_Type", "folder must contain lower-case letters, digits, /, _ or -."));
        if (parameters["skipRows"] is { } sr && !(sr is JsonValue sv && sv.TryGetValue<int>(out var skip) && skip is >= 0 and <= 10))
            errors.Add(new("/skipRows", "range", "Def_Err_Range", "skipRows must be between 0 and 10."));
        if (parameters["maxRows"] is { } mr && !(mr is JsonValue mv && mv.TryGetValue<int>(out var max) && max is >= 1 and <= AbsoluteMaxRows))
            errors.Add(new("/maxRows", "range", "Def_Err_Range", $"maxRows must be between 1 and {AbsoluteMaxRows}."));
        if (parameters["redirect"] is { } rd && (EntityJson.Str(rd) is not { } rs || !rs.StartsWith('/') || rs.StartsWith("//")))
            errors.Add(new("/redirect", "invalid-redirect", "Def_Err_Redirect", "redirect must be a local path."));
        StagedImportProfile.Validate(parameters, errors);   // SCRUM-1305: the v2 properties of the profile
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (p is null) return ActionOutcome.Refused(Msg("The import action is not set up.", "کنش ایمپورت درست تنظیم نشده است."));

        var fileField = EntityJson.Str(p["file"]) ?? "file";
        var file = invocation.Files?.FirstOrDefault(f => f.Field == fileField);
        if (file is null || file.Length == 0)
            return ActionOutcome.Refused(fileField, Msg("Choose an .xlsx or .csv file.", "یک فایل اکسل (.xlsx) یا CSV انتخاب کنید."));

        var ext = UploadPolicy.ExtensionOf(file.FileName);
        var textRows = StagedImportTextRows.Spec.From(p);   // SCRUM-1086: a profile that finds its rows in the text of a PDF
        var uploadProfile = textRows is not null ? UploadProfile.Pdf : ext == ".csv" ? UploadProfile.Csv : UploadProfile.Spreadsheet;
        if (textRows is not null && ext != StagedImportTextRows.Extension)
            return ActionOutcome.Refused(fileField, Msg("Choose a PDF file.", "یک فایل PDF انتخاب کنید."));
        if (textRows is null && ext is not (".xlsx" or ".xlsm" or ".csv"))
            return ActionOutcome.Refused(fileField, Msg("Only .xlsx, .xlsm or .csv files are accepted for staged import.", "فقط فایل‌های اکسل (.xlsx) یا CSV برای ایمپورت مرحله‌ای پذیرفته می‌شوند."));

        var check = await guard.CheckAsync(uploadProfile, file.FileName, file.ContentType, file.Length, file.Open, ct);
        if (!check.Ok)
            return ActionOutcome.Refused(fileField, Msg("The uploaded file failed security validation.", "فایل بارگذاری‌شده در بررسی امنیتی رد شد."));

        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        var targetType = await registry.GetAsync(EntityJson.Str(p["recordType"]), ct);
        var batchType = await registry.GetAsync(BatchRecordType, ct);
        var rowType = await registry.GetAsync(RowRecordType, ct);
        if (targetType is null || batchType is null || rowType is null)
            return ActionOutcome.Refused(Msg("Import record types are not available.", "نوع رکوردهای ایمپورت در دسترس نیستند."));

        if (!await StagedImportGate.MayAsync(services, targetType, p, StagedImportGate.Stage, invocation.Roles, ct))   // SCRUM-1283: the gate MayAsync asks; SCRUM-1305: permissions.stage when given
            return ActionOutcome.Refused(Msg("You do not have permission to import into this register.", "اجازه‌ی ایمپورت در این فهرست را ندارید."));
        var options = StagedImportCommit.Options.From(p);
        // SCRUM-1305: a profile that commits at once (commit.auto) needs the commit right as well
        if (options.Auto && !await StagedImportGate.MayAsync(services, targetType, p, StagedImportGate.Commit, invocation.Roles, ct))
            return ActionOutcome.Refused(Msg("You do not have permission to commit this import.", "اجازه‌ی ثبت نهایی این ایمپورت را ندارید."));
        var (groupTypes, groupRefusal) = await GroupTypesAsync(registry, p, ct);   // SCRUM-1250 (wave 2, E1-a): the record types of the repeated column blocks
        if (groupRefusal is not null) return ActionOutcome.Refused(groupRefusal);
        var reading = StagedImportReader.Options.From(p, targetType.Fields.Where(f => f.Type is "date" or "datetime").Select(f => f.Name).Concat(StagedImportRelations.DateCells(p, groupTypes)));
        if (StagedImportUse.SheetFrom(p, invocation.Values) is { } namedSheet) reading = reading with { SheetMode = "named", SheetName = namedSheet };   // SCRUM-1250 (ERP round 1): sheets.nameFrom
        // SCRUM-1263, SCRUM-1260: a column or form value may not fill a field the user may not write (its read and write roles)
        if (Locked(targetType, reading.Columns.Select(c => (string?)c.Field).Concat((p["contextMap"] as JsonObject ?? []).Select(c => EntityJson.Str(c.Value))), invocation.Roles))
            return ActionOutcome.Refused(Msg("You may not fill some of the imported fields.", "اجازه‌ی پر کردن برخی از فیلدهای ایمپورت را ندارید."));

        // Read file bytes once so we can compute SHA-256, store immutably, and parse reliably.
        byte[] bytes;
        await using (var raw = file.Open())
        {
            using var ms = new MemoryStream();
            await raw.CopyToAsync(ms, ct);
            bytes = ms.ToArray();
        }
        var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var safeName = check.FileName ?? UploadPolicy.SafeFileName(file.FileName);
        var folder = EntityJson.Str(p["folder"]) ?? "staged-imports";

        var read = new StagedImportReader.Result([], [], [], null, null);
        if (textRows is null)
            using (var parseStream = new MemoryStream(bytes, writable: false))
                read = StagedImportReader.Read(parseStream, ext, reading);
        if (read.Refused) return ActionOutcome.Refused(fileField, read.Refusal!);

        var sourceRows = read.Rows.Select(r => new StagedImportClassifier.SourceRow(r.Sheet, r.RowNumber, r.Values.ToDictionary(v => v.Key, v => (string?)v.Value, StringComparer.Ordinal), r.Groups)).ToList();
        if (textRows is not null)
        {
            sourceRows = [.. StagedImportTextRows.Rows(textRows, await StagedImportTextRows.TextAsync(services.GetServices<PEMS.Application.AI.Parser.ITextExtractor>(), bytes, ct)).Take(reading.MaxRows)];
            if (sourceRows.Count == 0) return ActionOutcome.Refused(fileField, Msg("Nothing was found in the text of the file.", "چیزی در متن فایل پیدا نشد."));
        }
        var hooks = p["hooks"] as JsonObject;
        var parseErrors = new List<ImportStepError>();
        if (EntityJson.Str(hooks?["parse"]) is { } parseStep)   // SCRUM-1305: a parse step may replace the rows (repeated column blocks into child rows)
        {
            var stepRows = sourceRows.Select((r, i) => new ImportStepRow(i + 1, r.Sheet, r.RowNumber, r.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal))).ToList();
            var (parsed, parseRefusal) = await StagedImportSteps.RunAsync(services, parseStep,
                new ImportStepCall("parse", targetType.Key, 0, stepRows, p, options.Flush, invocation.UserName, invocation.Roles, invocation.Culture, services), ct);
            if (parseRefusal is not null) return ActionOutcome.Refused(fileField, parseRefusal);
            if (parsed!.Rows is { } replaced)
                sourceRows = replaced.Select(r => new StagedImportClassifier.SourceRow(r.Sheet ?? "", r.SourceRowNumber,
                    r.Values.ToDictionary(v => v.Key, v => v.Value is null ? null : EntityJson.Show(v.Value), StringComparer.Ordinal))).ToList();
            parseErrors.AddRange(parsed.Errors);
        }

        if (sourceRows.Count == 0)
            return ActionOutcome.Refused(fileField, Msg("The uploaded file contains no data rows.", "فایل بارگذاری‌شده هیچ ردیف داده‌ای ندارد."));

        var required = targetType.Fields.Where(f => f.Required && f.Numbering is null).Select(f => f.Name)
            .Concat(EntityJson.Names(p["required"])).ToHashSet(StringComparer.Ordinal);
        var contextMap = p["contextMap"] as JsonObject;

        // Validate required context fields from the upload form (e.g. listVersionId).
        var contextValues = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (contextMap is not null)
        {
            foreach (var (formField, targetNode) in contextMap)
            {
                var targetFieldName = EntityJson.Str(targetNode);
                var field = RecordFields.Of(targetType, targetFieldName);
                if (field is null) continue;
                var converted = RecordValues.Convert(field, invocation.Values.GetValueOrDefault(formField), invocation.UserName);
                if (converted is EntityJson.NotConvertible)
                    return ActionOutcome.Refused(formField, Msg("The selected value is not valid.", "مقدار انتخاب‌شده معتبر نیست."));
                if ((converted is null or "") && required.Contains(field.Name))
                    return ActionOutcome.Refused(formField, Msg("This field is required.", "این فیلد الزامی است."));
                contextValues[field.Name] = converted;
            }
        }

        var db = services.GetRequiredService<PEMSDbContext>();
        if (reading.Groups.Any(g => groupTypes.TryGetValue(g.Name, out var groupType) && Locked(groupType, g.Fields.SelectMany(f => f.Also.Append(f.Name)), invocation.Roles)))
            return ActionOutcome.Refused(Msg("You may not fill some of the imported fields.", "اجازه‌ی پر کردن برخی از فیلدهای ایمپورت را ندارید."));
        var (lookups, lookupRefusal) = await LookupsAsync(services, db, registry, targetType, groupTypes, p, contextValues, invocation.Roles, ct);
        if (lookupRefusal is not null) return ActionOutcome.Refused(lookupRefusal);
        var existing = await ExistingAsync(db, targetType, p, contextValues, ct);

        // SCRUM-1350: the keys the lines name by several texts (find), before the rows are classified; then what the checks and the rule set of the profile refuse of the good rows
        var (foundRows, notFound, findRefusal) = await StagedImportRuns.FindAsync(services, p, sourceRows, invocation, ct);
        if (findRefusal is not null) return ActionOutcome.Refused(findRefusal);
        var classified = StagedImportClassifier.Classify(targetType, p, foundRows, new StagedImportClassifier.Data(contextValues, lookups, existing, invocation.UserName, groupTypes)).Rows
            .Select(r => StagedImportRuns.WithFound(WithErrors(r, parseErrors.Where(e => e.SourceRowNumber == r.SourceRowNumber), p), notFound, p)).ToList();
        if (StagedImportRelations.LineErrors(p, classified, existing.Values) is { Count: > 0 } lineErrors)   // SCRUM-1111 (ERP finish B3): the lines that name another line of the file
            classified = classified.Select((r, i) => WithErrors(r, lineErrors.Where(e => e.StagedRowId == i + 1), p)).ToList();
        var (problems, checkRefusal) = await StagedImportRuns.ProblemsAsync(services, db, targetType, p, classified, invocation, ct);
        if (checkRefusal is not null) return ActionOutcome.Refused(checkRefusal);
        if (problems.Count > 0) classified = classified.Select((r, i) => WithErrors(r, problems.Where(e => e.StagedRowId == i + 1), p)).ToList();
        if (EntityJson.Str(hooks?["validate"]) is { } validateStep)   // SCRUM-1305: a validate step's errors make their rows error rows (by the row's 1-based position)
        {
            var stepRows = classified.Select((r, i) => new ImportStepRow(i + 1, r.Sheet, r.SourceRowNumber, r.Values, r.TargetRecordId)).ToList();
            var (validated, validateRefusal) = await StagedImportSteps.RunAsync(services, validateStep,
                new ImportStepCall("validate", targetType.Key, 0, stepRows, p, options.Flush, invocation.UserName, invocation.Roles, invocation.Culture, services), ct);
            if (validateRefusal is not null) return ActionOutcome.Refused(fileField, validateRefusal);
            classified = classified.Select((r, i) => WithErrors(r, validated!.Errors.Where(e => e.StagedRowId == i + 1), p)).ToList();
        }
        // SCRUM-1111 (ERP finish B3): what the commit would refuse or write about the saved child of a line is told now
        var children = await StagedImportChildren.ReadAsync(services, db, p, groupTypes, classified, invocation.UserName, ct);
        if (children is not null)
            classified = classified.Select((r, i) => StagedImportChildren.Written(WithErrors(r, children.Errors.Where(e => e.StagedRowId == i + 1), p), i, children, p)).ToList();

        // Store immutable evidence copy of the uploaded file.
        var storage = services.GetRequiredService<IFileStorageService>();
        string storedKey;
        using (var storeStream = new MemoryStream(bytes, writable: false))
            storedKey = await storage.SaveAsync(folder, safeName, storeStream);

        int? parentId = null;
        if (EntityJson.Str(p["parentField"]) is { } pf && int.TryParse(invocation.Values.GetValueOrDefault(pf), NumberStyles.None, CultureInfo.InvariantCulture, out var parsedParent))
            parentId = parsedParent;

        var counts = StagedImportCommit.Counts.Of(classified);
        var notesField = EntityJson.Str(p["notesField"]) ?? "notes";
        var batchRow = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["profileKey"] = StagedImportProfile.BatchKey(p, targetType.Key),   // SCRUM-1305: the profile (the stage action's own key) when given, else the target as before
            ["targetRecordType"] = targetType.Key,
            ["mappingVersion"] = EntityJson.Str(p["mappingVersion"]) ?? "v1",
            ["parentRecordId"] = parentId,
            ["fileName"] = safeName,
            ["fileKey"] = storedKey,
            ["fileSha256"] = sha256,
            ["fileSizeBytes"] = (int)Math.Min(bytes.Length, int.MaxValue),
            ["status"] = "Staged",
            ["totalRows"] = classified.Count,
            ["validRows"] = counts.Valid,
            ["invalidRows"] = counts.Invalid,
            ["duplicateRows"] = counts.Duplicate,
            ["conflictRows"] = counts.Conflict,
            ["unresolvedRows"] = counts.Unresolved,
            ["committedRows"] = 0,
            ["sheetName"] = Cut(string.Join(", ", read.Sheets.Select(s => s.Name)), 200),
            ["headerWarnings"] = read.Sheets.Any(s => s.UnrecognisedColumns.Count > 0)
                ? string.Join("\n", read.Sheets.Where(s => s.UnrecognisedColumns.Count > 0).Select(s => s.Name + ": " + string.Join(", ", s.UnrecognisedColumns)))
                : null,
            ["notes"] = invocation.Values.GetValueOrDefault(notesField),
        };
        await RecordCreateAction.InsertAsync(db, batchType, batchRow, invocation.UserName, ct);
        var batchId = Convert.ToInt32(batchRow["id"], CultureInfo.InvariantCulture);

        var previewTitleTpl = EntityJson.Str(p["previewTitle"]);
        var previewSubTpl = EntityJson.Str(p["previewSubtitle"]);
        var splitField = EntityJson.Str((p["split"] as JsonObject)?["field"]);
        var english = CultureInfo.GetCultureInfo("en");
        var kept = StagedImportUse.Kept.From(p["cells"] as JsonObject, read);   // SCRUM-1250 (ERP round 1): the filled cells of each line, when the profile keeps them
        var cellsOf = foundRows.GroupBy(r => (r.Sheet, r.RowNumber)).ToDictionary(g => g.Key, g => g.First().Values);   // SCRUM-1350: the texts of the file for {field:text} of a preview
        var tally = StagedImportChildren.TallyOf(p);
        for (var index = 0; index < classified.Count; index++)
        {
            var row = classified[index];
            var texts = cellsOf.GetValueOrDefault((row.Sheet, row.SourceRowNumber));
            var payloadOfRow = StagedImportCommit.PayloadOf(row);
            if (kept?.Of(row.Sheet, row.SourceRowNumber) is { } keptCells) payloadOfRow[StagedImportUse.CellsKey] = keptCells;
            var stagedPayload = JsonSerializer.Serialize(payloadOfRow, PemsJson.Options);
            var stagedRow = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["batchId"] = batchId,
                ["rowNumber"] = row.SourceRowNumber,
                ["identityKey"] = row.IdentityKey,
                ["classification"] = Cut(row.Status, 30),
                ["decision"] = row.Include && textRows is not { Include: false } ? StagedImportCommit.Include : "Exclude",
                ["validationErrors"] = row.ErrorText(english),
                ["payloadJson"] = stagedPayload,
                ["previewTitle"] = StagedImportRuns.Preview(previewTitleTpl, p, row.Values, texts),
                ["previewSubtitle"] = StagedImportRuns.Preview(previewSubTpl, p, row.Values, texts),
                // SCRUM-1305: the v2 row fields (the review shows and filters by them)
                ["level"] = row.Level,
                ["rowStatus"] = Cut(row.Status, 40),
                ["rowAction"] = Cut(row.Action, 30),
                ["sourceRowNumber"] = row.SourceRowNumber,
                ["sheetName"] = Cut(row.Sheet, 100),
                ["targetRecordId"] = row.TargetRecordId,
                ["replaceExisting"] = false,
                ["groupKey"] = options.GroupBy is { } groupBy && row.Values.GetValueOrDefault(groupBy) is { } g ? Cut(EntityJson.Show(RecordValues.Shown(g)), 200)
                    : tally is not null && row.Level != StagedImportClassifier.Levels.Error ? children?.Effects.GetValueOrDefault((index, tally)) : null,
                ["resolvedJson"] = StagedImportCommit.ResolvedJson(row, splitField),
            };
            await RecordCreateAction.InsertAsync(db, rowType, stagedRow, invocation.UserName, ct, audit: false);   // SCRUM-1250: a staged line is a working copy; its batch and the record it writes are audited
        }

        var returned = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["id"] = batchId.ToString(CultureInfo.InvariantCulture),
            ["totalRows"] = classified.Count.ToString(CultureInfo.InvariantCulture),
            ["validRows"] = counts.Valid.ToString(CultureInfo.InvariantCulture),
            ["invalidRows"] = counts.Invalid.ToString(CultureInfo.InvariantCulture),
            ["duplicateRows"] = counts.Duplicate.ToString(CultureInfo.InvariantCulture),
            ["sha256"] = sha256,
        };
        var redirect = EntityJson.Str(p["redirect"]);
        if (redirect is not null)
            foreach (var (k, v) in returned) redirect = redirect.Replace("{" + k + "}", Uri.EscapeDataString(v ?? ""), StringComparison.Ordinal);

        if (options.Auto)   // SCRUM-1305: a direct import (Import Center): the staged rows are committed at once, and the answer counts them (ImportCenterOperations)
        {
            var result = await StagedImportCommitAction.CommitAsync(services, targetType, batchId, p, invocation, null, ct);
            if (result.Refusal is { } refused) return ActionOutcome.Refused(refused);
            return ActionOutcome.Done(StagedImportCommit.DirectMessage(classified, counts, result), redirect, returned);
        }

        var message = DefaultTexts.Format("stagedImport.staged", classified.Count, counts.Valid, counts.Invalid, counts.Duplicate);   // SCRUM-1279: the texts are in default-texts.json
        return ActionOutcome.Done(message, redirect, returned);
    }

    private static string? Cut(string? text, int max) => text is null || text.Length <= max ? text : text[..max];

    /// <summary>SCRUM-1305: a row with step errors becomes an error row (the profile's text for <c>invalid</c>, not included), keeping its other messages.</summary>
    internal static StagedImportClassifier.ClassifiedRow WithErrors(StagedImportClassifier.ClassifiedRow row, IEnumerable<ImportStepError> errors, JsonObject p)
    {
        var added = errors.Select(e => new StagedImportClassifier.Message(e.Field, "step", StagedImportClassifier.Levels.Error, StagedImportSteps.Text(e))).ToList();
        if (added.Count == 0) return row;
        return row with
        {
            Outcome = StagedImportClassifier.Outcomes.Invalid,
            Status = EntityJson.Str((p["statuses"] as JsonObject)?["invalid"]) ?? StagedImportClassifier.Outcomes.Invalid,
            Action = EntityJson.Str((p["actions"] as JsonObject)?["invalid"]) ?? "Reject",
            Level = StagedImportClassifier.Levels.Error,
            Include = false,
            Messages = [.. row.Messages, .. added],
        };
    }

    /// <summary>
    /// SCRUM-1305: the rows each <c>lookups</c> field may resolve to: the active and inactive rows of the record type or model its lookup field points to, read with that type's own
    /// read right (a user who may not read the list cannot import by its text). <c>code</c> (default the field <c>code</c>), <c>name</c> (default the title field), <c>aliases</c>
    /// (a text field, values separated by , ; or a new line) and <c>parent</c> (for <c>within</c>) name its fields.
    /// SCRUM-1250 (wave 2, E1-a, E1-b): a lookup of a group (a repeated column block) is read for the group's record type under the key <c>group.field</c>; a lookup field that points to a platform
    /// entity (<c>entity:Name</c>) is read from the catalog entity with the profile's own permission (<see cref="StagedImportEntities"/>), by the entity properties <c>code</c>, <c>name</c>, <c>aliases</c>,
    /// <c>parent</c> and the <c>scope</c> (entity property to a context field).
    /// </summary>
    internal static async Task<(Dictionary<string, IReadOnlyList<StagedImportClassifier.LookupCandidate>>? Lookups, TranslatableText? Refusal)> LookupsAsync(IServiceProvider services, PEMSDbContext db,
        RecordTypeRegistry registry, RecordType target, IReadOnlyDictionary<string, RecordType> groupTypes, JsonObject p, IReadOnlyDictionary<string, object?> context, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var specs = new List<(string Key, RecordType Type, string Name, JsonObject Spec)>();
        if (p["lookups"] is JsonObject top)
            foreach (var (name, node) in top) if (node is JsonObject spec) specs.Add((name, target, name, spec));
        if (p["groups"] is JsonObject groups)
            foreach (var (groupName, groupNode) in groups)
                if (groupNode?["lookups"] is JsonObject groupLookups && groupTypes.GetValueOrDefault(groupName) is { } groupType)
                    foreach (var (name, node) in groupLookups) if (node is JsonObject spec) specs.Add((groupName + "." + name, groupType, name, spec));
        if (specs.Count == 0) return (null, null);

        var result = new Dictionary<string, IReadOnlyList<StagedImportClassifier.LookupCandidate>>(StringComparer.Ordinal);
        var entities = new StagedImportEntities(db, services.GetRequiredService<EntityCatalog>());
        foreach (var (key, type, name, spec) in specs)
        {
            var field = StagedImportEntities.FieldOf(type, name, spec);   // a lookup the profile names without a field of the target (entity) is read as a platform entity
            if (field is { Type: "lookup", Target: { } entityTarget } && RecordEntityLookups.EntityName(entityTarget) is not null)
            {
                if (entities.Problem(field, spec) is not null || await entities.CandidatesAsync(field, spec, context, ct) is not { } candidates)
                    return (null, Msg($"The list of the field {name} cannot be read for the import.", $"فهرست فیلد {name} برای ایمپورت خوانده نمی‌شود."));
                result[key] = StagedImportUse.Normalised(candidates, spec);
                continue;
            }
            var list = field is { Type: "lookup", Target: { } listKey } ? await registry.GetAsync(listKey, ct) : null;
            if (list is null)
                return (null, Msg($"The list of the field {name} cannot be read for the import.", $"فهرست فیلد {name} برای ایمپورت خوانده نمی‌شود."));
            if (!await RecordAccess.CanReadAsync(services, list, roles, ct))
                return (null, Msg($"You may not read the list of the field {name}.", $"اجازه‌ی خواندن فهرست فیلد {name} را ندارید."));
            string? Named(string specKey, string? fallback) => (EntityJson.Str(spec[specKey]) ?? fallback) is { } fieldName && list.Field(fieldName) is not null ? fieldName : null;
            var code = Named("code", "code");
            var title = Named("name", list.TitleField);
            var aliases = Named("aliases", null);
            var parent = Named("parent", null);
            var idName = RecordSql.SystemName(list, "id");
            var activeName = RecordSql.SystemName(list, "isActive");
            var names = new List<string> { idName, activeName };
            var agree = StagedImportConfirm.AgreeNames(spec);
            if (agree.Any(n => list.Field(n) is null))
                return (null, Msg($"The list of the field {name} cannot be read for the import.", $"فهرست فیلد {name} برای ایمپورت خوانده نمی‌شود."));
            foreach (var n in new[] { code, title, aliases, parent }.Concat(agree)) if (n is not null && !names.Contains(n)) names.Add(n);
            var rows = await RecordDb.RowsAsync(db, $"SELECT {string.Join(", ", names.Select(n => RecordSql.Column(list, n)))} FROM {RecordSql.Quoted(list.Key)};", [], names, ct);
            result[key] = StagedImportUse.Normalised(rows.Select(r => new StagedImportClassifier.LookupCandidate(
                Convert.ToInt32(r[idName], CultureInfo.InvariantCulture),
                code is null ? null : EntityJson.Show(r[code]),
                title is null ? null : EntityJson.Show(r[title]),
                aliases is null ? null : EntityJson.Show(r[aliases]).Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                r[activeName] is not false,
                parent is not null && r[parent] is { } pv ? (int?)Convert.ToInt32(pv, CultureInfo.InvariantCulture) : null,
                Compared: StagedImportConfirm.AgreeValues(agree, r))).ToList(), spec);
        }
        return (result, null);
    }

    /// <summary>SCRUM-1250 (wave 2, E1-a): the record type each group of the profile writes its child rows into (its <c>recordType</c>), or a refusal when one is not available.</summary>
    internal static async Task<(Dictionary<string, RecordType> Types, TranslatableText? Refusal)> GroupTypesAsync(RecordTypeRegistry registry, JsonObject p, CancellationToken ct)
    {
        var types = new Dictionary<string, RecordType>(StringComparer.Ordinal);
        if (p["groups"] is not JsonObject groups) return (types, null);
        foreach (var (name, node) in groups)
        {
            if (node is not JsonObject g || g["recordType"] is null) continue;   // a group without a record type has no type to read
            if (await registry.GetAsync(EntityJson.Str(g["recordType"]), ct) is not { } type)
                return (types, Msg($"The record type of the group {name} is not available.", $"نوع رکورد گروه {name} در دسترس نیست."));
            types[name] = type;
        }
        return (types, null);
    }

    /// <summary>
    /// SCRUM-1305: the target rows that already hold an identity key (scoped by the context values, as before), by that key: the stored identity field when the target keeps one,
    /// else the profile's <c>identityKey</c> worked out the way the classifier keys a staged row (<see cref="StagedImportClassifier.IdentityKeyOf"/>).
    /// </summary>
    internal static async Task<Dictionary<string, StagedImportClassifier.ExistingTarget>> ExistingAsync(PEMSDbContext db, RecordType targetType, JsonObject p, IReadOnlyDictionary<string, object?> scopeValues, CancellationToken ct)
    {
        var result = new Dictionary<string, StagedImportClassifier.ExistingTarget>(StringComparer.Ordinal);
        var matched = StagedImportUse.Matches(p);   // SCRUM-1250 (ERP round 1): existing.match reads every target row, also one without a key or with a key another row holds
        if (p["identityKey"] is not JsonArray { Count: > 0 } && !matched) return result;
        if (StagedImportRuns.ActionOf(p) is not null) return result;   // SCRUM-1350: the action of the commit decides about the stored rows; the key tells a repeat in the file

        var parameters = new List<object?>();
        var filter = new RecordFilter(targetType, parameters);
        foreach (var (k, v) in scopeValues)
            if (v is not null && targetType.Field(k) is not null)
                filter.Add($"{RecordSql.Column(targetType, k)} = {filter.Param(v)}");
        var names = RecordFields.All(targetType);
        var rows = await RecordDb.RowsAsync(db, $"SELECT {string.Join(", ", names.Select(n => RecordSql.Column(targetType, n)))} FROM {RecordSql.Quoted(targetType.Key)}{filter.Sql};", parameters, names, ct);
        var idName = RecordSql.SystemName(targetType, "id");
        var stored = IdentityField(targetType);
        foreach (var r in rows)
        {
            var key = stored is not null ? r.GetValueOrDefault(stored) as string : StagedImportClassifier.IdentityKeyOf(p, r);
            var existingTarget = new StagedImportClassifier.ExistingTarget(Convert.ToInt32(r[idName], CultureInfo.InvariantCulture), r);
            if ((string.IsNullOrEmpty(key) || !result.TryAdd(key, existingTarget)) && matched) result[StagedImportUse.Unkeyed(existingTarget.Id)] = existingTarget;
        }
        return result;
    }

    /// <summary>SCRUM-1260: the field that keeps a row's identity key: <c>identityKey</c> of a record type, <c>identity-key</c> of a model (slugs); null when the target keeps none.</summary>
    public static string? IdentityField(RecordType type) => (type.Field("identityKey") ?? type.Field("identity-key"))?.Name;

    /// <summary>SCRUM-1263: whether one of <paramref name="names"/> is a field the user may not write.</summary>
    public static bool Locked(RecordType type, IEnumerable<string?> names, IReadOnlyCollection<string> roles)
        => names.Any(n => n is not null && type.Field(n) is { } f && !f.CanWrite(roles));

    internal static async Task<HashSet<string>> LoadExistingKeysAsync(PEMSDbContext db, RecordType targetType, IReadOnlyList<string> identityFields, IReadOnlyDictionary<string, object?> scopeValues, CancellationToken ct)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (identityFields.Count == 0) return keys;

        var parameters = new List<object?>();
        var filter = new RecordFilter(targetType, parameters);
        foreach (var (k, v) in scopeValues)
            if (v is not null && targetType.Field(k) is not null)
                filter.Add($"{RecordSql.Column(targetType, k)} = {filter.Param(v)}");

        if (IdentityField(targetType) is { } idName)
        {
            var rows = await RecordDb.RowsAsync(db,
                $"SELECT {RecordSql.Column(targetType, idName)} FROM {RecordSql.Quoted(targetType.Key)}{filter.Sql};",
                parameters, ["identityKey"], ct);
            foreach (var r in rows)
                if (r["identityKey"] is string s && s.Length > 0) keys.Add(s);
            return keys;
        }

        var cols = string.Join(", ", identityFields.Select(f => RecordSql.Column(targetType, f)));
        var rawRows = await RecordDb.RowsAsync(db,
            $"SELECT {cols} FROM {RecordSql.Quoted(targetType.Key)}{filter.Sql};",
            parameters, identityFields, ct);
        foreach (var r in rawRows)
        {
            var k = StagedImportParser.BuildIdentityKey(r, identityFields);
            if (k.Length > 0) keys.Add(k);
        }
        return keys;
    }
}

/// <summary>
/// <c>record.import.commit</c> (SCRUM-1197): explicitly and idempotently commits all <c>Include</c> + <c>Valid</c> rows of a staged import batch
/// into the target <c>recordType</c>, stamping <c>committedRecordId</c> on each staged row and marking the batch <c>Committed</c>.
/// SCRUM-1305 (IA3): v2. With <c>profile</c> it reads the profile from the stage action (an old batch keeps the commit's own parameters); it follows the plan of
/// <see cref="StagedImportCommit.Plan"/> (rows, all-or-nothing or group; parents before children; a partial commit of the chosen rows) in one transaction, with the
/// rollups, the named <c>hooks.commit</c> step and the batch update inside it; updates of existing rows; the batch stays <c>InReview</c> while rows are pending.
/// </summary>
public sealed class StagedImportCommitAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct) => StagedImportGate.MayAsync(scopes, invocation, StagedImportGate.Commit, ct);   // SCRUM-1283; SCRUM-1305: permissions.commit

    public const string HandlerKey = "record.import.commit";
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:record.import.commit");

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) { errors.Add(new("", "required", "Def_Err_Required", "parameters is required.")); return errors; }
        foreach (var p in parameters) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a setting of {HandlerKey}."));
        RecordFields.CheckKey(parameters, errors);
        StagedImportProfile.CheckIdentityKey(parameters["identityKey"], errors);
        StagedImportProfile.CheckProfileKey(parameters, errors);
        if (parameters["redirect"] is { } rd && (EntityJson.Str(rd) is not { } rs || !rs.StartsWith('/') || rs.StartsWith("//")))
            errors.Add(new("/redirect", "invalid-redirect", "Def_Err_Redirect", "redirect must be a local path."));
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (p is null) return ActionOutcome.Refused(Msg("The commit action is not set up.", "کنش ثبت نهایی درست تنظیم نشده است."));

        var batchField = EntityJson.Str(p["batchField"]) ?? "id";
        if (!int.TryParse(invocation.Values.GetValueOrDefault(batchField), NumberStyles.None, CultureInfo.InvariantCulture, out var batchId) || batchId <= 0)
            return ActionOutcome.Refused(Msg("Batch ID is missing or invalid.", "شناسه دسته ایمپورت معتبر نیست."));

        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        var targetType = await registry.GetAsync(EntityJson.Str(p["recordType"]), ct);
        var batchType = await registry.GetAsync(StagedImportStageAction.BatchRecordType, ct);
        var rowType = await registry.GetAsync(StagedImportStageAction.RowRecordType, ct);
        if (targetType is null || batchType is null || rowType is null)
            return ActionOutcome.Refused(Msg("Import record types are not available.", "نوع رکوردهای ایمپورت در دسترس نیستند."));

        var (profile, notAvailable) = await StagedImportProfile.OfAsync(services.GetRequiredService<IDefinitionStore>(), p, ct);   // SCRUM-1305
        if (notAvailable is not null) return ActionOutcome.Refused(notAvailable);
        if (!await StagedImportGate.MayAsync(services, targetType, profile, StagedImportGate.Commit, invocation.Roles, ct))   // SCRUM-1283: the gate MayAsync asks
            return ActionOutcome.Refused(Msg("You do not have permission to commit this import.", "اجازه‌ی ثبت نهایی این ایمپورت را ندارید."));

        var db = services.GetRequiredService<PEMSDbContext>();
        var batchRows = await RecordDb.RowsAsync(db,
            $"SELECT [TargetRecordType], [Status], [CommittedRows], [ProfileKey] FROM {RecordSql.Quoted(StagedImportStageAction.BatchRecordType)} WHERE [Id] = @p0;",
            [batchId], ["targetRecordType", "status", "committedRows", "profileKey"], ct);
        var batch = batchRows.FirstOrDefault();
        if (batch is null)
            return ActionOutcome.Refused(Msg("Import batch was not found.", "دسته‌ی ایمپورت یافت نشد."));
        if (!string.Equals(batch.GetValueOrDefault("targetRecordType") as string, targetType.Key, StringComparison.Ordinal))
            return ActionOutcome.Refused(Msg("This batch belongs to a different register.", "این دسته متعلق به فهرست دیگری است."));
        var (parameters, different) = StagedImportProfile.ForBatch(p, profile, batch.GetValueOrDefault("profileKey") as string, targetType.Key);
        if (different is not null) return ActionOutcome.Refused(different);

        var status = batch.GetValueOrDefault("status") as string;
        if (string.Equals(status, "Discarded", StringComparison.OrdinalIgnoreCase))
            return ActionOutcome.Refused(Msg("A discarded batch cannot be committed.", "دسته‌ی لغوشده قابل ثبت نهایی نیست."));

        if (string.Equals(status, "Committed", StringComparison.OrdinalIgnoreCase))
        {
            var already = Convert.ToInt32(batch.GetValueOrDefault("committedRows") ?? 0, CultureInfo.InvariantCulture);
            return ActionOutcome.Done(
                Msg($"This batch was already committed ({already} rows). No duplicates were created.", $"این دسته قبلاً ثبت نهایی شده است ({already} ردیف)؛ ردیف تکراری ایجاد نشد."),
                FormatRedirect(p, batchId),
                new Dictionary<string, string?> { ["id"] = batchId.ToString(CultureInfo.InvariantCulture), ["committed"] = "0", ["skipped"] = "0" });
        }

        var options = StagedImportCommit.Options.From(parameters);
        var result = await CommitAsync(services, targetType, batchId, parameters!, invocation, options.Partial ? StagedImportCommit.Selection.From(invocation.Values) : null, ct);
        if (result.Refusal is { } refused) return ActionOutcome.Refused(refused);

        var msg = DefaultTexts.Format("stagedImport.committed", result.Committed, result.Skipped);   // SCRUM-1279: the texts are in default-texts.json
        if (result.Reasons.Count > 0)   // SCRUM-1250: a refused row says why (the first five reasons follow the counts)
        {
            var en = CultureInfo.GetCultureInfo("en"); var fa = CultureInfo.GetCultureInfo("fa");
            var shown = result.Reasons.Take(5).ToList();
            msg = TranslatableText.Of(("en", msg.Resolve(en) + " " + string.Join(" | ", shown.Select(t => t.Resolve(en)))), ("fa", msg.Resolve(fa) + " " + string.Join(" | ", shown.Select(t => t.Resolve(fa)))));
        }
        return ActionOutcome.Done(msg, FormatRedirect(p, batchId), new Dictionary<string, string?>
        {
            ["id"] = batchId.ToString(CultureInfo.InvariantCulture),
            ["committed"] = result.Committed.ToString(CultureInfo.InvariantCulture),
            ["skipped"] = result.Skipped.ToString(CultureInfo.InvariantCulture),
            ["created"] = result.Created.ToString(CultureInfo.InvariantCulture),
            ["updated"] = result.Updated.ToString(CultureInfo.InvariantCulture),
        });
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, MDR): whether a link of a profile applies to this row or block: <c>only: "last"</c> only for the last block of its row, and <c>ifMade: name</c> only when the link of that
    /// name made its row (<paramref name="made"/>: link name to whether it made a new row; a name no earlier link gave counts as not made).
    /// </summary>
    public static bool LinkApplies(JsonObject link, bool isLast, IReadOnlyDictionary<string, bool> made)
        => !(EntityJson.Str(link["only"]) == "last" && !isLast) && (EntityJson.Str(link["ifMade"]) is not { } needs || made.GetValueOrDefault(needs));

    private static string? FormatRedirect(JsonObject p, int batchId)
        => EntityJson.Str(p["redirect"])?.Replace("{id}", batchId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    private static readonly string[] StagedNames = ["id", "rowNumber", "identityKey", "payloadJson", "decision", "classification", "level", "rowStatus", "resolvedJson", "replaceExisting", "targetRecordId", "groupKey", "sourceRowNumber"];

    /// <summary>
    /// SCRUM-1305: commits the planned rows of a batch (the run of <c>record.import.commit</c>, and of a stage with <c>commit.auto</c>). When it opened the transaction and the
    /// commit step found row errors, the transaction is undone first and the errors are then written on their rows.
    /// </summary>
    internal static async Task<StagedImportCommit.Result> CommitAsync(IServiceProvider services, RecordType target, int batchId, JsonObject p, ActionInvocation invocation,
        StagedImportCommit.Selection? selection, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        var owned = db.Database.CurrentTransaction is null;
        var result = await TransactAsync(services, db, target, batchId, p, invocation, selection, ct);
        if (owned && result.StepErrors.Count > 0)
            foreach (var e in result.StepErrors)
                await RecordDb.ExecuteAsync(db,
                    $"UPDATE {RecordSql.Quoted(StagedImportStageAction.RowRecordType)} SET [Level] = 'Error', [ValidationErrors] = @p0, [UpdatedAtUtc] = SYSUTCDATETIME(), [UpdatedBy] = @p1 WHERE [Id] = @p2 AND [BatchId] = @p3;",
                    [(e.Field is null ? "" : e.Field + ": ") + e.En, invocation.UserName, e.StagedRowId, batchId], ct);
        return result;
    }

    private static async Task<StagedImportCommit.Result> TransactAsync(IServiceProvider services, PEMSDbContext db, RecordType target, int batchId, JsonObject p, ActionInvocation invocation,
        StagedImportCommit.Selection? selection, CancellationToken ct)
    {
        var user = invocation.UserName;
        var options = StagedImportCommit.Options.From(p);
        var staged = await RecordDb.RowsAsync(db,
            $"SELECT {string.Join(", ", StagedNames.Select(n => "[" + n + "]"))} FROM {RecordSql.Quoted(StagedImportStageAction.RowRecordType)} WHERE [BatchId] = @p0 AND [CommittedRecordId] IS NULL ORDER BY [RowNumber], [Id];",
            [batchId], StagedNames, ct);
        var byId = staged.ToDictionary(r => Convert.ToInt32(r["id"], CultureInfo.InvariantCulture));
        var plan = StagedImportCommit.Plan(staged.Select(StagedImportCommit.StagedRow.FromStaged).ToList(), options, selection);
        if (plan.Refusal is { } planRefusal) return StagedImportCommit.Result.Refused(planRefusal);

        var planned = plan.Steps.Where(s => s.RowId is not null).Select(s => byId[s.RowId!.Value]).ToList();
        // SCRUM-1263: the committer writes every field the staged rows fill, so none may be a field the committer may not write
        if (planned.Any(r => r["payloadJson"] is string pj && JsonNode.Parse(pj) is JsonObject po && StagedImportStageAction.Locked(target, po.Where(x => x.Value is not null).Select(x => (string?)x.Key), invocation.Roles)))
            return StagedImportCommit.Result.Refused(Msg("You may not fill some of the imported fields.", "اجازه‌ی پر کردن برخی از فیلدهای ایمپورت را ندارید."));
        // SCRUM-1305: changing existing rows needs the target's edit right, unless the profile names the commit permission (G5)
        if (plan.Steps.Any(s => s.Kind == StagedImportCommit.Steps.Update) && StagedImportProfile.Permission(p, StagedImportGate.Commit) is null
            && !await RecordAccess.CanWriteAsync(services, target, target.EditPermission, invocation.Roles, ct))
            return StagedImportCommit.Result.Refused(Msg("You do not have permission to change the existing rows of this register.", "اجازه‌ی تغییر ردیف‌های موجود این فهرست را ندارید."));

        // a commit re-checks the live target, never the staging snapshot (parity 17)
        // (keyed the way the stage keyed the staged rows: the stored identity field, else the profile's identityKey, with its { date } and { coalesce } parts)
        var liveRows = StagedImportStageAction.IdentityField(target) is null ? await StagedImportStageAction.ExistingAsync(db, target, p, new Dictionary<string, object?>(), ct) : null;
        var keys = StagedImportStageAction.IdentityField(target) is { } identityName
            ? await StagedImportStageAction.LoadExistingKeysAsync(db, target, [identityName], new Dictionary<string, object?>(), ct)
            : liveRows!.Keys.ToHashSet(StringComparer.Ordinal);
        // SCRUM-1250 (ERP round 1): a profile that uses the existing record (existing mode use): the record of each key, the ones this commit makes too; a posting per line; the value a new row takes
        var uses = StagedImportUse.Uses(p);
        var usedIds = uses && liveRows is not null ? liveRows.ToDictionary(x => x.Key, x => x.Value.Id, StringComparer.Ordinal) : new Dictionary<string, int>(StringComparer.Ordinal);
        var postSpec = p["post"] as JsonObject;
        var takenSpec = p["taken"] as JsonObject;
        var flow = await ModelFlows.ForAsync(services, target, ct);   // SCRUM-1305 (IA6): a model with a workflow starts its rows in the initial status, as a form does
        var splitField = EntityJson.Str((p["split"] as JsonObject)?["field"]);
        // SCRUM-1250 (wave 2, E1-a, E1-b): the rows a lookup creates when it finds none, and the child rows of the profile's groups
        var entities = new StagedImportEntities(db, services.GetRequiredService<EntityCatalog>());
        var fill = StagedImportFill.Run.From(p[StagedImportFill.Property], entities);   // SCRUM-1350 (ERP round 1): the values a new record takes from the rows it points to
        var (groupTypes, groupRefusal) = await StagedImportStageAction.GroupTypesAsync(services.GetRequiredService<RecordTypeRegistry>(), p, ct);
        if (groupRefusal is not null) return StagedImportCommit.Result.Refused(groupRefusal);
        var groupSpecs = p["groups"] as JsonObject;
        var lookupSpecs = p["lookups"] as JsonObject;
        var run = StagedImportRuns.ActionOf(p);   // SCRUM-1350: the rows are posted to an action in place of written to the target
        var rowLinks = p["links"] as JsonArray;   // SCRUM-1250 (wave 2, MDR): rows made (or found) for a row before it is written, their key into one of its fields

        var total = new StagedImportCommit.Unit(null);
        var unit = total;
        var unitMark = 0;   // the lookup rows made before the open unit: a unit rolled back takes the ones it made out of the caches
        var targetIds = new Dictionary<int, int>();   // staged row id to the target row it wrote (a child finds its new parent)
        var rolledUp = false;
        var lineLinks = new List<(int Id, string Field, string Text)>();   // SCRUM-1111 (ERP finish B3): the fields that name another line of the file, set when every line is written
        var commit = false;   // the plan's last step

        return await RecordTransaction.RunAsync(db, async () =>
        {
            var tx = db.Database.CurrentTransaction!;
            foreach (var step in plan.Steps)
            {
                switch (step.Kind)
                {
                    case StagedImportCommit.Steps.Unit:
                        await CloseAsync();
                        unit = new StagedImportCommit.Unit("imp" + step.Unit);
                        await tx.CreateSavepointAsync(unit.Savepoint!, ct);
                        unitMark = entities.Mark;
                        break;
                    case StagedImportCommit.Steps.Create or StagedImportCommit.Steps.Update:
                        unit.Rows++;
                        if (unit.Failed) break;
                        var row = byId[step.RowId!.Value];
                        var reason = step.Kind == StagedImportCommit.Steps.Create ? await CreateAsync(row, step) : await UpdateAsync(row);
                        if (reason is null) break;
                        var numbered = StagedImportCommit.RowReason(row, reason);
                        if (plan.UndoAllOnRefusal) return StagedImportCommit.Result.Refused(numbered);   // all or nothing: the transaction is not committed
                        if (unit.Savepoint is not null)
                        {
                            await tx.RollbackToSavepointAsync(unit.Savepoint, ct);   // a group is committed whole or not at all
                            entities.Forget(unitMark);
                            unit.Failed = true;
                            unit.Reason = numbered;
                        }
                        else
                        {
                            unit.Refused++;
                            unit.Reasons.Add(numbered);
                        }
                        break;
                    case StagedImportCommit.Steps.Hook:
                        await CloseAsync();
                        unit = total;
                        await RollupsAsync();
                        var (hooked, hookRefusal) = await StagedImportSteps.RunAsync(services, options.Hook!,
                            new ImportStepCall("commit", target.Key, batchId, total.Committed, p, options.Flush, user, invocation.Roles, invocation.Culture, services), ct);
                        if (hookRefusal is not null) return StagedImportCommit.Result.Refused(hookRefusal);
                        if (hooked!.Errors.Count > 0)
                            return StagedImportCommit.Result.Refused(Msg("The commit step found errors in some rows; nothing was committed.", "گام ثبت نهایی در برخی ردیف‌ها خطا یافت؛ چیزی ثبت نشد."), hooked.Errors);
                        break;
                    case StagedImportCommit.Steps.Batch:
                        await CloseAsync();
                        unit = total;
                        if (await LinesAsync() is { } notLinkedLine) return StagedImportCommit.Result.Refused(notLinkedLine);
                        await RollupsAsync();
                        // the batch stays InReview while a partial commit leaves rows that are neither committed nor rejected (MRS)
                        var pending = options.Partial
                            ? Convert.ToInt32(await RecordDb.ScalarAsync(db,
                                $"SELECT COUNT(*) FROM {RecordSql.Quoted(StagedImportStageAction.RowRecordType)} WHERE [BatchId] = @p0 AND [CommittedRecordId] IS NULL AND ([Decision] IS NULL OR [Decision] <> 'Rejected');",
                                [batchId], ct) ?? 0, CultureInfo.InvariantCulture)
                            : 0;
                        var batchType = (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(StagedImportStageAction.BatchRecordType, ct))!;   // the actions refuse without it
                        await RecordAudit.UpdateAsync(db, batchType,
                            "[Status] = @p0, [CommittedRows] = ISNULL([CommittedRows], 0) + @p1, [CreatedRows] = ISNULL([CreatedRows], 0) + @p2, [UpdatedRows] = ISNULL([UpdatedRows], 0) + @p3, [SkippedRows] = ISNULL([SkippedRows], 0) + @p4, [CommittedBy] = @p5, [CommittedAt] = SYSUTCDATETIME(), [UpdatedAtUtc] = SYSUTCDATETIME(), [UpdatedBy] = @p5", "[Id] = @p6",
                            [pending > 0 ? StagedImportCommit.InReview : "Committed", total.Created + total.Updated, total.Created, total.Updated, total.Skipped + total.Refused, user, batchId],
                            new[] { "status", "committedRows", "createdRows", "updatedRows", "skippedRows", "committedBy", "committedAt" }.ToDictionary(n => n, _ => (object?)RecordAudit.AsStored, StringComparer.Ordinal),
                            user, ct);   // SCRUM-1250: with its audit row
                        break;
                    case StagedImportCommit.Steps.Commit:
                        commit = true;
                        break;
                }
            }
            return new StagedImportCommit.Result(total.Created, total.Updated, total.Skipped, total.Refused, total.Reasons, null, []);
        }, _ => commit, ct);

        async Task<TranslatableText?> LinesAsync()
        {
            foreach (var (id, field, text) in lineLinks)
            {
                if (await StagedImportRelations.LineIdAsync(db, target, lookupSpecs, field, text, ct) is not { } named)
                    return Msg($"{field}: '{text}' was not written, so nothing was committed.", $"{field}: «{text}» ثبت نشد؛ پس چیزی ثبت نهایی نشد.");
                if (await RecordFields.RowAsync(db, target, id, ct) is not { } current) continue;
                if (await RecordWrites.UpdateAsync(services, db, target, id, current, new Dictionary<string, object?>(StringComparer.Ordinal) { [field] = named }, user, ct) is { } refused) return ReasonOf(refused);
            }
            return null;
        }

        // SCRUM-1350: the end of a unit; the rows of a group that wait for the action of the profile are posted to it together, and a refusal undoes the group
        async Task CloseAsync()
        {
            if (unit.Waiting.Count > 0 && !unit.Failed && await ActAsync(unit.Waiting) is { } refused)
            {
                await db.Database.CurrentTransaction!.RollbackToSavepointAsync(unit.Savepoint!, ct);
                unit.Failed = true;
                unit.Reason = StagedImportCommit.RowReason(byId[unit.Waiting[0].StagedId], refused);
            }
            total.Close(unit, keys, targetIds);
        }

        // SCRUM-1350: runs the action of the profile for one row or one group and marks the staged rows; a refusal leaves the undo to the caller
        async Task<TranslatableText?> ActAsync(IReadOnlyList<StagedImportRuns.Waiting> rows)
        {
            var (id, done, refused) = await StagedImportRuns.RunAsync(services, run!, options.Mode == StagedImportCommit.Group ? options.GroupBy : null, rows, invocation, ct);
            if (refused is not null) return refused;
            foreach (var row in rows)
            {
                await MarkAsync(row.StagedId, id);
                if (row.Key.Length > 0) { keys.Add(row.Key); unit.Keys.Add(row.Key); }
                unit.Ids[row.StagedId] = id;
                unit.Committed.Add(new ImportStepRow(row.StagedId, null, row.RowNumber, Converted(row.Payload), id));
            }
            unit.Created += done;
            unit.Skipped += rows.Count - done;
            return null;
        }

        async Task RollupsAsync()
        {
            if (rolledUp) return;
            rolledUp = true;
            if (total.Written.Count > 0) await RecordRollups.RefreshAsync(services, db, target, total.Written, user, ct);   // SCRUM-35: the parents of the new and changed rows
        }

        Dictionary<string, object?> Converted(JsonObject values, RecordType? type = null)
        {
            var converted = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (name, node) in values)
            {
                var field = RecordFields.Of(type ?? target, name);
                if (field is null) continue;
                var val = node is null ? null : RecordValues.Convert(field, node.ToString(), user);
                if (val is not EntityJson.NotConvertible) converted[field.Name] = val;
            }
            return converted;
        }

        // SCRUM-1305 (IA6): the reason of a refused write: its form error, else its first field error with the field
        static TranslatableText ReasonOf(ActionOutcome refused) => StagedImportRuns.Reason(refused);

        // SCRUM-1250 (E1-b): the rows the lookups of a row create when they find none, by the profile's lookup specs in their order; the new keys go into the row's values
        async Task<TranslatableText?> EnsureAsync(RecordType type, JsonObject? specs, IReadOnlyDictionary<string, string>? creates, Dictionary<string, object?> values, Func<string, object?>? outer)
        {
            if (creates is not { Count: > 0 } || specs is null) return null;
            // a lookup whose new row names another new lookup ({vendor} of a purchase order) comes after it: the order does not depend on how the definition store keeps the keys
            foreach (var fieldName in StagedImportEntities.Order(specs, creates.Keys))
            {
                if (specs[fieldName] is not JsonObject spec || !creates.TryGetValue(fieldName, out var text) || type.Field(fieldName) is not { } field) continue;
                var (id, refusal) = await entities.EnsureAsync(field, spec, text, n => values.TryGetValue(n, out var v) ? v : outer?.Invoke(n), ct);
                if (refusal is not null) return refusal;
                if (id is not null) values[field.Name] = id;
            }
            return null;
        }

        // SCRUM-1250 (E1-a): the child rows of a staged row, written after the row: replaced (an update deletes the old ones first), their own lookups created, their links made
        async Task<TranslatableText?> WriteGroupsAsync(JsonObject payload, int parentId, IReadOnlyDictionary<string, object?> parentRow, bool update)
        {
            if (groupSpecs is null) return null;
            foreach (var (groupName, node) in groupSpecs)
            {
                if (node is JsonObject plain && plain["recordType"] is null)
                {
                    if (await WritePlainGroupAsync(groupName, plain, payload, parentId, parentRow) is { } notWrittenPlain) return notWrittenPlain;
                    continue;
                }
                if (node is not JsonObject g || !groupTypes.TryGetValue(groupName, out var childType) || EntityJson.Str(g["link"]) is not { } link) continue;
                if (update && g["replace"] is JsonValue replace && replace.TryGetValue<bool>(out var replaced) && replaced)
                    await RecordDb.ExecuteAsync(db, $"DELETE FROM {RecordSql.Quoted(childType.Key)} WHERE {RecordSql.Column(childType, link)} = @p0;", [parentId], ct);
                var childFlow = await ModelFlows.ForAsync(services, childType, ct);
                object? Outer(string n) => n == "parent.id" ? parentId : parentRow.GetValueOrDefault(n);
                // SCRUM-1111 (ERP finish B3): the saved child of the line's record is updated, or refuses another one; the unique rules are asked for every written child
                var childRules = g["uniqueRows"] is JsonArray uniqueRows ? new JsonObject { ["unique"] = uniqueRows.DeepClone() } : null;
                var savedChildren = update && g["existing"] is JsonObject keptChild ? await StagedImportRelations.SavedChildrenAsync(services, db, childType, link, parentId, keptChild, user, ct) : [];
                foreach (var item in ((payload[StagedImportGroups.Marker] as JsonObject)?[groupName] as JsonArray ?? []).OfType<JsonObject>())
                {
                    var values = Converted(item, childType);
                    values[link] = parentId;
                    var childCreates = (item["$creates"] as JsonObject)?.ToDictionary(x => x.Key, x => EntityJson.Str(x.Value) ?? "", StringComparer.Ordinal);
                    if (await EnsureAsync(childType, g["lookups"] as JsonObject, childCreates, values, Outer) is { } notEnsured) return notEnsured;
                    if (savedChildren.Count > 0)
                    {
                        var saved = savedChildren[0];
                        if (savedChildren.Count > 1 || StagedImportRelations.ChildChanges((JsonObject)g["existing"]!, saved, values) is not { } childChanges)
                            return StagedImportRelations.Refused(new JsonArray(new JsonObject { ["when"] = "true", ["message"] = g["existing"]!["message"]?.DeepClone() }), ("values", values)) ?? Msg("The record already has another row.", "این رکورد ردیف دیگری دارد.");
                        if (childChanges.Count > 0 && await RecordWrites.UpdateAsync(services, db, childType, Convert.ToInt32(saved[RecordSql.SystemName(childType, "id")], CultureInfo.InvariantCulture), saved, childChanges, user, ct, childRules) is { } childNotUpdated)
                            return ReasonOf(childNotUpdated);
                        continue;
                    }
                    foreach (var (name, value) in g["onCreate"] as JsonObject ?? [])
                        if (values.GetValueOrDefault(name) is null or "" && childType.Field(name) is { } newField
                            && RecordValues.Convert(newField, EntityJson.Show(RecordValues.Shown(StagedImportTemplates.Expand(EntityJson.Str(value) ?? value?.ToJsonString() ?? "", Outer))), user) is var given and not EntityJson.NotConvertible) values[newField.Name] = given;
                    if (await RecordWrites.CreateRowAsync(services, db, childType, values, user, invocation.Roles, null, childFlow, childRules, rollups: false, ct) is { } childRefused) return ReasonOf(childRefused);
                    foreach (var made in (g["links"] as JsonArray ?? []).OfType<JsonObject>())
                        if ((await entities.LinkAsync(made, n => values.TryGetValue(n, out var v) ? v : Outer(n), ct)).Refusal is { } notLinked) return notLinked;
                }
            }
            return null;
        }

        // SCRUM-1250 (wave 2, MDR): one link of a profile (<c>{ entity, name, only, ifMade, when, unique, values, chain }</c>) for a row or a block: made only when it applies, its key kept under <c>name</c>
        // for the links after it, <c>ifMade</c> only when the named link made its row, <c>only: last</c> for the last block of the row; <c>chain</c> names the property of the row made before it (by the same link) that takes the new key
        async Task<TranslatableText?> RunLinkAsync(JsonObject link, int index, Func<string, object?> token, bool isLast, Dictionary<string, int> keys, Dictionary<string, bool> made, Dictionary<int, int> before)
        {
            if (!LinkApplies(link, isLast, made)) return null;
            var result = await entities.LinkAsync(link, n => keys.TryGetValue(n, out var key) ? key : token(n), ct);
            if (result.Refusal is not null) return result.Refusal;
            if (result.Id is not { } id) return null;
            if (EntityJson.Str(link["name"]) is { } name) { keys[name] = id; made[name] = result.Made; }
            if (result.Made && EntityJson.Str(link["chain"]) is { } chain && before.TryGetValue(index, out var earlier))
                if (await entities.SetAsync(EntityJson.Str(link["entity"])!, earlier, chain, id, ct) is { } notChained) return notChained;
            before[index] = id;
            return null;
        }

        // a group without a record type: for each block, its links in order (a revision, the transmittal, the workflow rows), the blocks of one row in the order of the file
        async Task<TranslatableText?> WritePlainGroupAsync(string groupName, JsonObject g, JsonObject payload, int parentId, IReadOnlyDictionary<string, object?> parentRow)
        {
            var before = new Dictionary<int, int>();
            JsonObject? previous = null;
            // a name of the block (a field or a derived value) that the block has no value for is empty: it never falls through to the field of the row of the same name
            var own = ((g["fields"] as JsonArray ?? []).OfType<JsonObject>().Select(x => EntityJson.Str(x["field"]))
                .Concat((g["derive"] as JsonArray ?? []).OfType<JsonObject>().Select(x => EntityJson.Str(x["field"])))).Where(x => x is not null).ToHashSet(StringComparer.Ordinal);
            foreach (var item in ((payload[StagedImportGroups.Marker] as JsonObject)?[groupName] as JsonArray ?? []).OfType<JsonObject>())
            {
                var keys = new Dictionary<string, int>(StringComparer.Ordinal);
                var made = new Dictionary<string, bool>(StringComparer.Ordinal);
                var last = item["$last"] is JsonValue lv && lv.TryGetValue<bool>(out var isLast) && isLast;
                var prior = previous;
                object? Token(string n)
                {
                    if (n == "parent.id") return parentId;
                    if (n.StartsWith("previous.", StringComparison.Ordinal)) return prior is not null && prior[n["previous.".Length..]] is JsonValue pv ? EntityJson.Str(pv) : null;
                    if (item[n] is JsonValue iv && iv.GetValueKind() != System.Text.Json.JsonValueKind.Null) return iv.ToString();
                    return own.Contains(n) ? null : parentRow.GetValueOrDefault(n);
                }
                var links = (g["links"] as JsonArray ?? []).OfType<JsonObject>().ToList();
                for (var i = 0; i < links.Count; i++)
                    if (await RunLinkAsync(links[i], i, Token, last, keys, made, before) is { } refused) return refused;
                previous = item;
            }
            return null;
        }

        // SCRUM-1250 (wave 2, MDR): the links of the profile that come before the row: the requisition a document refers to, made when there is none; the key goes into the field named by <c>into</c>
        async Task<(TranslatableText? Refusal, Dictionary<string, object?> Into)> RowLinksAsync(JsonObject payload, IReadOnlyDictionary<string, object?> row)
        {
            var into = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (rowLinks is null) return (null, into);
            var keys = new Dictionary<string, int>(StringComparer.Ordinal);
            var made = new Dictionary<string, bool>(StringComparer.Ordinal);
            var before = new Dictionary<int, int>();
            object? Token(string n) => row.TryGetValue(n, out var v) && v is not (null or "") ? v : payload[n] is JsonValue pv && pv.GetValueKind() != System.Text.Json.JsonValueKind.Null ? pv.ToString() : null;
            var links = rowLinks.OfType<JsonObject>().ToList();
            for (var i = 0; i < links.Count; i++)
            {
                if (await RunLinkAsync(links[i], i, Token, true, keys, made, before) is { } refused) return (refused, into);
                if (EntityJson.Str(links[i]["into"]) is { } field && EntityJson.Str(links[i]["name"]) is { } name && keys.TryGetValue(name, out var key)) into[field] = key;
            }
            return (null, into);
        }

        // a row that makes other rows (a lookup's row, child rows) is written after a savepoint, so a refusal of any part undoes the whole row and the rows it made
        async Task<TranslatableText?> UndoAsync(string savepoint, int mark, TranslatableText reason)
        {
            await db.Database.CurrentTransaction!.RollbackToSavepointAsync(savepoint, ct);
            entities.Forget(mark);
            return reason;
        }

        // SCRUM-1250 (ERP round 1): the posting of a committed line (profile post): record = the written or used record, posted = the staged values, the batch and the staged line
        async Task<TranslatableText?> PostAsync(JsonObject payload, int recordId, IReadOnlyDictionary<string, object?> record, int stagedId)
            => postSpec is not null && await RecordPosting.RunAsync(services, db, postSpec, target, recordId, record, invocation with { Values = StagedImportUse.Posted(payload, batchId, stagedId) }, ct) is { } refused
                ? ReasonOf(refused) : null;

        Task MarkAsync(int stagedId, int targetId)
            => RecordDb.ExecuteAsync(db,
                $"UPDATE {RecordSql.Quoted(StagedImportStageAction.RowRecordType)} SET [CommittedRecordId] = @p0, [UpdatedAtUtc] = SYSUTCDATETIME(), [UpdatedBy] = @p1 WHERE [Id] = @p2;",
                [targetId, user, stagedId], ct);

        async Task<TranslatableText?> CreateAsync(Dictionary<string, object?> sr, StagedImportCommit.Step at)
        {
            var stagedId = Convert.ToInt32(sr["id"], CultureInfo.InvariantCulture);
            var idKey = sr["identityKey"] as string ?? "";
            if (idKey.Length > 0 && keys.Contains(idKey))   // written to the target since staging
            {
                if (usedIds.TryGetValue(idKey, out var usedId)) return await UpdateAsync(sr, usedId);   // existing mode use: the line is committed against that record
                unit.Skipped++;
                return null;
            }
            if (sr["payloadJson"] is not string json || JsonNode.Parse(json) is not JsonObject payload) { unit.Skipped++; return null; }
            if (run is not null)   // SCRUM-1350: the action writes the row; a group waits for its last row
            {
                var waiting = new StagedImportRuns.Waiting(stagedId, idKey, Convert.ToInt32(sr["sourceRowNumber"] ?? sr["rowNumber"], CultureInfo.InvariantCulture), payload);
                if (unit.Savepoint is not null) { unit.Waiting.Add(waiting); return null; }
                var before = "row" + stagedId.ToString(CultureInfo.InvariantCulture);
                await db.Database.CurrentTransaction!.CreateSavepointAsync(before, ct);
                return await ActAsync([waiting]) is { } notDone ? await UndoAsync(before, entities.Mark, notDone) : null;
            }

            var targetRow = Converted(payload);
            var (creates, lines) = StagedImportRelations.Split(lookupSpecs, StagedImportCommit.StagedRow.CreatesOf(sr["resolvedJson"] as string));
            var savepoint = groupSpecs is not null || creates is not null || rowLinks is not null || postSpec is not null ? "row" + stagedId.ToString(CultureInfo.InvariantCulture) : null;
            var mark = entities.Mark;
            if (savepoint is not null) await db.Database.CurrentTransaction!.CreateSavepointAsync(savepoint, ct);
            if (await EnsureAsync(target, lookupSpecs, creates, targetRow, null) is { } notEnsured) return await UndoAsync(savepoint!, mark, notEnsured);
            var (notLinked, linkedInto) = await RowLinksAsync(payload, targetRow);
            if (notLinked is not null) return await UndoAsync(savepoint!, mark, notLinked);
            foreach (var (intoField, intoKey) in linkedInto) targetRow[intoField] = intoKey;
            // two passes (FL): a child gets the new id of its parent, else the existing parent by its code
            if (options.ParentKey is { } link && RecordFields.Of(target, link) is not null && StagedImportCommit.StagedRow.FromStaged(sr).ParentKey is { } parentCode)
                targetRow[link] = at.ParentRowId is { } parentRow && (unit.Ids.TryGetValue(parentRow, out var pid) || targetIds.TryGetValue(parentRow, out pid))
                    ? (object?)pid
                    : splitField is null ? null : await RecordDb.ScalarAsync(db,
                        $"SELECT TOP 1 {RecordSql.Sys(target, "id")} FROM {RecordSql.Quoted(target.Key)} WHERE {RecordSql.Column(target, splitField)} = @p0 ORDER BY {RecordSql.Sys(target, "id")};", [parentCode], ct);
            await StagedImportUse.TakenAsync(db, target, takenSpec, targetRow,
                n => n == StagedImportUse.StagedId ? stagedId : targetRow.TryGetValue(n, out var own) && own is not (null or "") ? own : payload[n] is JsonValue pv && pv.GetValueKind() != System.Text.Json.JsonValueKind.Null ? pv.ToString() : null, ct);
            if (fill is not null && await fill.ApplyAsync(target, targetRow, user, ct) is { } notFilled) return savepoint is null ? notFilled : await UndoAsync(savepoint, mark, notFilled);
            // SCRUM-1305 (IA6): the record write pipeline of a form (defaults, compute, required, rules, unique, numbering, history), in this commit's transaction; the rollups once at the end
            if (await RecordWrites.CreateRowAsync(services, db, target, targetRow, user, invocation.Roles, null, flow, StagedImportRuns.RuleSet(p), rollups: false, ct) is { } refused)
                return savepoint is null ? ReasonOf(refused) : await UndoAsync(savepoint, mark, ReasonOf(refused));
            var newId = Convert.ToInt32(targetRow["id"], CultureInfo.InvariantCulture);
            if (savepoint is not null && await WriteGroupsAsync(payload, newId, targetRow, update: false) is { } notWritten) return await UndoAsync(savepoint, mark, notWritten);
            if (await PostAsync(payload, newId, targetRow, stagedId) is { } notPosted) return await UndoAsync(savepoint!, mark, notPosted);
            await MarkAsync(stagedId, newId);
            lineLinks.AddRange(lines.Select(l => (newId, l.Key, l.Value)));
            if (idKey.Length > 0) { keys.Add(idKey); unit.Keys.Add(idKey); if (uses) usedIds[idKey] = newId; }
            unit.Ids[stagedId] = newId;
            unit.Created++;
            unit.Written.Add(targetRow);
            unit.Committed.Add(new ImportStepRow(stagedId, null, Convert.ToInt32(sr["sourceRowNumber"] ?? sr["rowNumber"], CultureInfo.InvariantCulture), targetRow, newId));
            return null;
        }

        // the record of a key the commit found (usedId), else the record the stage matched
        async Task<TranslatableText?> UpdateAsync(Dictionary<string, object?> sr, int? usedId = null)
        {
            var stagedId = Convert.ToInt32(sr["id"], CultureInfo.InvariantCulture);
            if ((usedId ?? (sr["targetRecordId"] is { } staged ? Convert.ToInt32(staged, CultureInfo.InvariantCulture) : (int?)null)) is not { } tid || await RecordFields.RowAsync(db, target, tid, ct) is not { } current)
            {
                unit.Skipped++;   // the existing row is gone since staging
                return null;
            }
            var id = tid;
            // existing mode use: nothing of the record changes and no lookup row is made for it; the line only posts against it
            var changes = uses ? new Dictionary<string, object?>(StringComparer.Ordinal) : Converted(StagedImportCommit.StagedRow.ChangesOf(sr["resolvedJson"] as string));
            changes.Remove("id");
            if (StagedImportConfirm.Overtaken(p, sr["replaceExisting"] is true, changes, current))
            {
                unit.Skipped++;   // SCRUM-1086: the record got another value since the stage, and nobody confirmed to replace it
                return null;
            }
            var (creates, lines) = StagedImportRelations.Split(lookupSpecs, uses ? null : StagedImportCommit.StagedRow.CreatesOf(sr["resolvedJson"] as string));
            var savepoint = groupSpecs is not null || creates is not null || rowLinks is not null || postSpec is not null ? "row" + stagedId.ToString(CultureInfo.InvariantCulture) : null;
            var mark = entities.Mark;
            if (savepoint is not null) await db.Database.CurrentTransaction!.CreateSavepointAsync(savepoint, ct);
            var merged = new Dictionary<string, object?>(current, StringComparer.Ordinal);
            foreach (var (k, v) in changes) merged[k] = v;
            if (await EnsureAsync(target, lookupSpecs, creates, merged, null) is { } notEnsured) return await UndoAsync(savepoint!, mark, notEnsured);
            if (rowLinks is not null && sr["payloadJson"] is string linkPayload && JsonNode.Parse(linkPayload) is JsonObject linkRow)
            {
                var (notLinked, linkedInto) = await RowLinksAsync(linkRow, merged);
                if (notLinked is not null) return await UndoAsync(savepoint!, mark, notLinked);
                foreach (var (intoField, intoKey) in linkedInto)
                    if (!Equals(merged.GetValueOrDefault(intoField), intoKey)) { changes[intoField] = intoKey; merged[intoField] = intoKey; }
            }
            foreach (var name in creates?.Keys ?? []) if (merged.TryGetValue(name, out var madeKey)) changes[name] = madeKey;
            // SCRUM-1305 (IA6): the update pipeline of a form (required of the changed fields, compute, rules, unique, rollups), in this commit's transaction
            if (changes.Count > 0 && await RecordWrites.UpdateAsync(services, db, target, id, current, changes, user, ct) is { } refused)
                return savepoint is null ? ReasonOf(refused) : await UndoAsync(savepoint, mark, ReasonOf(refused));
            if (savepoint is not null && sr["payloadJson"] is string updatePayload && JsonNode.Parse(updatePayload) is JsonObject updateRow
                && await WriteGroupsAsync(updateRow, id, merged, update: true) is { } notWritten) return await UndoAsync(savepoint, mark, notWritten);
            if (postSpec is not null && sr["payloadJson"] is string postPayload && JsonNode.Parse(postPayload) is JsonObject postRow
                && await PostAsync(postRow, id, merged, stagedId) is { } notPosted) return await UndoAsync(savepoint!, mark, notPosted);
            await MarkAsync(stagedId, id);
            lineLinks.AddRange(lines.Select(l => (id, l.Key, l.Value)));
            unit.Ids[stagedId] = id;
            unit.Updated++;
            unit.Committed.Add(new ImportStepRow(stagedId, null, Convert.ToInt32(sr["sourceRowNumber"] ?? sr["rowNumber"], CultureInfo.InvariantCulture), merged, id));
            return null;
        }
    }

}

/// <summary>
/// <c>record.import.discard</c> (SCRUM-1197): marks a staged (not yet committed) import batch as <c>Discarded</c>.
/// Committed batches are immutable and cannot be discarded. SCRUM-1305: nor can a batch with partly committed rows (<c>InReview</c>); <c>profile</c> as for the commit.
/// </summary>
public sealed class StagedImportDiscardAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct) => StagedImportGate.MayAsync(scopes, invocation, StagedImportGate.Discard, ct);   // SCRUM-1283; SCRUM-1305: permissions.discard

    public const string HandlerKey = "record.import.discard";
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:record.import.discard");

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) { errors.Add(new("", "required", "Def_Err_Required", "parameters is required.")); return errors; }
        foreach (var p in parameters) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a setting of {HandlerKey}."));
        RecordFields.CheckKey(parameters, errors);
        StagedImportProfile.CheckProfileKey(parameters, errors);
        if (parameters["redirect"] is { } rd && (EntityJson.Str(rd) is not { } rs || !rs.StartsWith('/') || rs.StartsWith("//")))
            errors.Add(new("/redirect", "invalid-redirect", "Def_Err_Redirect", "redirect must be a local path."));
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (p is null) return ActionOutcome.Refused(Msg("The discard action is not set up.", "کنش لغو درست تنظیم نشده است."));

        var batchField = EntityJson.Str(p["batchField"]) ?? "id";
        if (!int.TryParse(invocation.Values.GetValueOrDefault(batchField), NumberStyles.None, CultureInfo.InvariantCulture, out var batchId) || batchId <= 0)
            return ActionOutcome.Refused(Msg("Batch ID is missing or invalid.", "شناسه دسته ایمپورت معتبر نیست."));

        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        var targetType = await registry.GetAsync(EntityJson.Str(p["recordType"]), ct);
        var batchType = await registry.GetAsync(StagedImportStageAction.BatchRecordType, ct);
        if (targetType is null || batchType is null)
            return ActionOutcome.Refused(Msg("Import record types are not available.", "نوع رکوردهای ایمپورت در دسترس نیستند."));

        var (profile, notAvailable) = await StagedImportProfile.OfAsync(services.GetRequiredService<IDefinitionStore>(), p, ct);   // SCRUM-1305
        if (notAvailable is not null) return ActionOutcome.Refused(notAvailable);
        if (!await StagedImportGate.MayAsync(services, targetType, profile, StagedImportGate.Discard, invocation.Roles, ct))   // SCRUM-1283: the gate MayAsync asks
            return ActionOutcome.Refused(Msg("You do not have permission to discard this import.", "اجازه‌ی لغو این ایمپورت را ندارید."));

        var db = services.GetRequiredService<PEMSDbContext>();
        var batchRows = await RecordDb.RowsAsync(db,
            $"SELECT [TargetRecordType], [Status], [CommittedRows], [ProfileKey] FROM {RecordSql.Quoted(StagedImportStageAction.BatchRecordType)} WHERE [Id] = @p0;",
            [batchId], ["targetRecordType", "status", "committedRows", "profileKey"], ct);
        var batch = batchRows.FirstOrDefault();
        if (batch is null)
            return ActionOutcome.Refused(Msg("Import batch was not found.", "دسته‌ی ایمپورت یافت نشد."));
        if (!string.Equals(batch.GetValueOrDefault("targetRecordType") as string, targetType.Key, StringComparison.Ordinal))
            return ActionOutcome.Refused(Msg("This batch belongs to a different register.", "این دسته متعلق به فهرست دیگری است."));
        if (StagedImportProfile.ForBatch(p, profile, batch.GetValueOrDefault("profileKey") as string, targetType.Key).Refusal is { } different)
            return ActionOutcome.Refused(different);
        if (string.Equals(batch.GetValueOrDefault("status") as string, "Committed", StringComparison.OrdinalIgnoreCase))
            return ActionOutcome.Refused(Msg("A committed batch is immutable and cannot be discarded.", "دسته‌ی ثبت‌نهایی‌شده تغییرناپذیر است و قابل لغو نیست."));
        if (string.Equals(batch.GetValueOrDefault("status") as string, StagedImportCommit.InReview, StringComparison.OrdinalIgnoreCase))
            return ActionOutcome.Refused(Msg("Some rows of this batch are committed, so it cannot be discarded. Reject the rows that are left.", "برخی ردیف‌های این دسته ثبت نهایی شده‌اند و دسته قابل لغو نیست. ردیف‌های باقی‌مانده را رد کنید."));

        await RecordAudit.UpdateAsync(db, batchType, "[Status] = 'Discarded', [UpdatedAtUtc] = SYSUTCDATETIME(), [UpdatedBy] = @p0", "[Id] = @p1",
            [invocation.UserName, batchId], new Dictionary<string, object?>(StringComparer.Ordinal) { ["status"] = "Discarded" }, invocation.UserName, ct);

        var redirect = EntityJson.Str(p["redirect"])?.Replace("{id}", batchId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        return ActionOutcome.Done(Msg("Import batch discarded.", "دسته‌ی ایمپورت لغو شد."), redirect, new Dictionary<string, string?> { ["id"] = batchId.ToString(CultureInfo.InvariantCulture) });
    }
}

/// <summary>
/// <c>record.import.reject</c> (SCRUM-1305, IA3; MRS RejectRows and RejectByStatus): closes the chosen rows of a batch that are not committed (posted <c>rows</c>, ids separated by
/// commas, or <c>status</c>, a row status text) as <c>Rejected</c>, with who and when. A rejected row is never committed. A partly committed batch (<c>InReview</c>) with no row
/// left pending becomes <c>Committed</c>. Its right is the profile's <c>permissions.reject</c>, else the target's create right, as for the other verbs.
/// </summary>
public sealed class StagedImportRejectAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct) => StagedImportGate.MayAsync(scopes, invocation, StagedImportGate.Reject, ct);

    public const string HandlerKey = "record.import.reject";
    public const int MaxRows = 1000;
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:record.import.reject");

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) { errors.Add(new("", "required", "Def_Err_Required", "parameters is required.")); return errors; }
        foreach (var p in parameters) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a setting of {HandlerKey}."));
        RecordFields.CheckKey(parameters, errors);
        StagedImportProfile.CheckProfileKey(parameters, errors);
        if (parameters["redirect"] is { } rd && (EntityJson.Str(rd) is not { } rs || !rs.StartsWith('/') || rs.StartsWith("//")))
            errors.Add(new("/redirect", "invalid-redirect", "Def_Err_Redirect", "redirect must be a local path."));
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (p is null) return ActionOutcome.Refused(Msg("The reject action is not set up.", "کنش رد درست تنظیم نشده است."));

        var batchField = EntityJson.Str(p["batchField"]) ?? "id";
        if (!int.TryParse(invocation.Values.GetValueOrDefault(batchField), NumberStyles.None, CultureInfo.InvariantCulture, out var batchId) || batchId <= 0)
            return ActionOutcome.Refused(Msg("Batch ID is missing or invalid.", "شناسه دسته ایمپورت معتبر نیست."));
        var selection = StagedImportCommit.Selection.From(invocation.Values);
        if (selection is null) return ActionOutcome.Refused(Msg("Choose the rows to reject.", "ردیف‌هایی را که رد می‌شوند انتخاب کنید."));
        if (selection.Ids.Count > MaxRows) return ActionOutcome.Refused(Msg($"Choose at most {MaxRows} rows, or reject by status.", $"حداکثر {MaxRows} ردیف انتخاب کنید یا بر اساس وضعیت رد کنید."));

        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        var targetType = await registry.GetAsync(EntityJson.Str(p["recordType"]), ct);
        if (targetType is null || await registry.GetAsync(StagedImportStageAction.RowRecordType, ct) is null)
            return ActionOutcome.Refused(Msg("Import record types are not available.", "نوع رکوردهای ایمپورت در دسترس نیستند."));

        var (profile, notAvailable) = await StagedImportProfile.OfAsync(services.GetRequiredService<IDefinitionStore>(), p, ct);
        if (notAvailable is not null) return ActionOutcome.Refused(notAvailable);
        if (!await StagedImportGate.MayAsync(services, targetType, profile, StagedImportGate.Reject, invocation.Roles, ct))
            return ActionOutcome.Refused(Msg("You do not have permission to reject rows of this import.", "اجازه‌ی رد ردیف‌های این ایمپورت را ندارید."));

        var db = services.GetRequiredService<PEMSDbContext>();
        var batch = (await RecordDb.RowsAsync(db,
            $"SELECT [TargetRecordType], [Status], [ProfileKey] FROM {RecordSql.Quoted(StagedImportStageAction.BatchRecordType)} WHERE [Id] = @p0;",
            [batchId], ["targetRecordType", "status", "profileKey"], ct)).FirstOrDefault();
        if (batch is null)
            return ActionOutcome.Refused(Msg("Import batch was not found.", "دسته‌ی ایمپورت یافت نشد."));
        if (!string.Equals(batch.GetValueOrDefault("targetRecordType") as string, targetType.Key, StringComparison.Ordinal))
            return ActionOutcome.Refused(Msg("This batch belongs to a different register.", "این دسته متعلق به فهرست دیگری است."));
        if (StagedImportProfile.ForBatch(p, profile, batch.GetValueOrDefault("profileKey") as string, targetType.Key).Refusal is { } different)
            return ActionOutcome.Refused(different);
        var status = batch.GetValueOrDefault("status") as string;
        if (status is "Committed" or "Discarded")
            return ActionOutcome.Refused(Msg("Rows of a committed or discarded batch cannot be rejected.", "ردیف‌های دسته‌ی ثبت‌نهایی‌شده یا لغوشده قابل رد نیستند."));

        var rowTable = RecordSql.Quoted(StagedImportStageAction.RowRecordType);
        var parameters = new List<object?> { invocation.UserName, batchId };
        string which;
        if (selection.Ids.Count > 0)
        {
            which = "[Id] IN (" + string.Join(", ", selection.Ids.Select(id => { parameters.Add(id); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); })) + ")";
        }
        else
        {
            parameters.Add(selection.Status);
            which = "[RowStatus] = @p2";
        }
        var count = await RecordDb.ExecuteAsync(db,
            $"UPDATE {rowTable} SET [Decision] = 'Rejected', [RowAction] = 'Reject', [ReviewedBy] = @p0, [ReviewedAt] = SYSUTCDATETIME(), [UpdatedAtUtc] = SYSUTCDATETIME(), [UpdatedBy] = @p0 WHERE [BatchId] = @p1 AND [CommittedRecordId] IS NULL AND {which};",
            parameters, ct);
        if (string.Equals(status, StagedImportCommit.InReview, StringComparison.OrdinalIgnoreCase)
            && Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT COUNT(*) FROM {rowTable} WHERE [BatchId] = @p0 AND [CommittedRecordId] IS NULL AND ([Decision] IS NULL OR [Decision] <> 'Rejected');", [batchId], ct) ?? 0, CultureInfo.InvariantCulture) == 0)
            await RecordAudit.UpdateAsync(db, (await registry.GetAsync(StagedImportStageAction.BatchRecordType, ct))!, "[Status] = 'Committed', [UpdatedAtUtc] = SYSUTCDATETIME(), [UpdatedBy] = @p0", "[Id] = @p1",
                [invocation.UserName, batchId], new Dictionary<string, object?>(StringComparer.Ordinal) { ["status"] = "Committed" }, invocation.UserName, ct);

        var redirect = EntityJson.Str(p["redirect"])?.Replace("{id}", batchId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        return ActionOutcome.Done(Msg($"{count} rows rejected.", $"{count} ردیف رد شد."), redirect, new Dictionary<string, string?>
        {
            ["id"] = batchId.ToString(CultureInfo.InvariantCulture),
            ["rejected"] = count.ToString(CultureInfo.InvariantCulture),
        });
    }
}

/// <summary>
/// SCRUM-1283: the rights check of the staged import actions, asked by their runs (stage, commit, discard) and by <see cref="IAccessGate{TRequest}.MayAsync"/>: the create right of the record type the
/// rows are imported into (its write roles and its create permission). SCRUM-1305 (G5): when the profile names a permission for the verb (<c>permissions.stage</c>, <c>.commit</c>, <c>.discard</c>,
/// <c>.reject</c>), that permission replaces the target's create right, as the old pipelines checked their own View, Create, Approve and Delete permissions. The run and the gate call the same method.
/// </summary>
public static class StagedImportGate
{
    public const string Stage = "stage", Commit = "commit", Discard = "discard", Reject = "reject", Read = "read";
    public static readonly IReadOnlyCollection<string> Verbs = [Stage, Commit, Discard, Reject, Read];

    public static Task<bool> MayWriteAsync(IServiceProvider services, RecordType target, IReadOnlyCollection<string> roles, CancellationToken ct)
        => RecordAccess.CanWriteAsync(services, target, target.CreatePermission, roles, ct);

    /// <summary>SCRUM-1305: the right of <paramref name="verb"/>: the profile's permission for it when given, else the target's create right.</summary>
    public static async Task<bool> MayAsync(IServiceProvider services, RecordType target, JsonObject? profile, string verb, IReadOnlyCollection<string> roles, CancellationToken ct)
        => StagedImportRelations.RolesAllow(profile, roles) && (StagedImportProfile.Permission(profile, verb) is { } permission
            ? await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, roles, ct)
            : StagedImportRelations.Roles(profile) is not null || await MayWriteAsync(services, target, roles, ct));   // SCRUM-1111: permissions.roles

    /// <summary>
    /// SCRUM-1310: who reads the batches of a profile and their rows: the holders of the profile's <c>permissions.read</c> when it names one, and always the holders of the right that
    /// stages them (<see cref="Stage"/>). The row grant <see cref="StagedImportReadGrant"/> asks this for every profile, so every grid, page and API over the staged rows follows it.
    /// </summary>
    public static async Task<bool> MayReadAsync(IServiceProvider services, RecordType target, JsonObject? profile, IReadOnlyCollection<string> roles, CancellationToken ct)
        => (StagedImportRelations.RolesAllow(profile, roles) && StagedImportProfile.Permission(profile, Read) is { } permission && await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, roles, ct))
            || await MayAsync(services, target, profile, Stage, roles, ct);

    /// <summary>True when the parameters name no record type or a profile that is not available (refused for the definition, not the user).</summary>
    public static async Task<bool> MayAsync(IServiceScopeFactory scopes, ActionInvocation invocation, string verb, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var target = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(invocation.Parameters?["recordType"]), ct);
        if (target is null || invocation.Parameters is null) return true;
        JsonObject? profile = invocation.Parameters;
        TranslatableText? notAvailable = null;
        if (verb != Stage) (profile, notAvailable) = await StagedImportProfile.OfAsync(services.GetRequiredService<IDefinitionStore>(), invocation.Parameters, ct);
        return notAvailable is not null || await MayAsync(services, target, profile, verb, invocation.Roles, ct);
    }
}

/// <summary>
/// SCRUM-1310: the row grant <c>staged-import.read</c> of staged-import-batch (its <c>profileKey</c>) and staged-import-row (through its <c>batchId</c>): the <c>profileKey</c> of every
/// published <c>record.import.stage</c> action (<see cref="StagedImportProfile.BatchKey"/>, the key the stage writes on its batch) whose batches the roles may read
/// (<see cref="StagedImportGate.MayReadAsync"/>). A batch of a profile that is no longer published is read by the roles the row access names only.
/// </summary>
public sealed class StagedImportReadGrant : IRowGrantSource
{
    public const string SourceName = "staged-import.read";

    public string Name => SourceName;

    public async Task<IReadOnlyCollection<string>> GrantedAsync(IServiceProvider services, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        var granted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var action in await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync("action", "core", ct))
        {
            if (!action.PayloadJson.Contains(StagedImportStageAction.HandlerKey, StringComparison.Ordinal) || JsonNode.Parse(action.PayloadJson) is not JsonObject root
                || EntityJson.Str(root["handler"]) != StagedImportStageAction.HandlerKey || root["parameters"] is not JsonObject stage) continue;
            if (await registry.GetAsync(EntityJson.Str(stage["recordType"]), ct) is not { } target) continue;
            var key = StagedImportProfile.BatchKey(stage, target.Key);
            if (!granted.Contains(key) && await StagedImportGate.MayReadAsync(services, target, stage, roles, ct)) granted.Add(key);
        }
        return granted;
    }
}

/// <summary>SCRUM-1305: runs a named import step (<see cref="IImportStep"/>) of the scope; a step that is not registered refuses the run.</summary>
internal static class StagedImportSteps
{
    public static async Task<(ImportStepResult? Result, TranslatableText? Refusal)> RunAsync(IServiceProvider services, string name, ImportStepCall call, CancellationToken ct)
    {
        var step = services.GetServices<IImportStep>().FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.Ordinal));
        if (step is null) return (null, TranslatableText.Of(("en", $"The import step {name} is not available."), ("fa", $"گام ایمپورت {name} در دسترس نیست.")));
        var result = await step.RunAsync(call, ct);
        return result.Refused ? (result, TranslatableText.Of(("en", result.RefusedEn ?? result.RefusedFa), ("fa", result.RefusedFa ?? result.RefusedEn))) : (result, null);
    }

    public static TranslatableText Text(ImportStepError e) => TranslatableText.Of(("en", e.En), ("fa", e.Fa));
}

/// <summary>
/// SCRUM-1305 (E2-A, IA3): the import profile, which is the parameters of the <c>record.import.stage</c> action (G2). Its v2 properties are checked here at load, each at its pointer.
/// The other staged-import actions name it with <c>"profile": "&lt;the stage action's key&gt;"</c> and read it from the published stage action (<see cref="OfAsync"/>); a batch staged
/// without a profile (its <c>profileKey</c> is the target type's key, every AVL batch) keeps the action's own parameters (<see cref="ForBatch"/>).
/// </summary>
public static class StagedImportProfile
{
    /// <summary>The v2 properties of the stage action.</summary>
    public static readonly CatalogInputs Properties = CatalogInputs.Of("import.profile");   // SCRUM-1362: declared in the definition catalog

    /// <summary>The parameters an action keeps as its own when it reads a profile: what it works on and where it goes.</summary>
    public static readonly IReadOnlyCollection<string> OwnProperties = ["recordType", "batchField", "redirect", "profile"];

    /// <summary>A profile key or a step name: lowercase slugs, optionally joined by dots (the rule of named functions).</summary>
    public static readonly Regex KeyRule = new(@"^[a-z][a-z0-9]*(-[a-z0-9]+)*(\.[a-z][a-z0-9]*(-[a-z0-9]+)*){0,3}$", RegexOptions.Compiled);

    public static TranslatableText NotAvailable => TranslatableText.Of(("en", "The import profile is not available."), ("fa", "پروفایل ایمپورت در دسترس نیست."));
    public static TranslatableText DifferentImport => TranslatableText.Of(("en", "This batch belongs to a different import."), ("fa", "این دسته متعلق به ایمپورت دیگری است."));

    private static readonly IReadOnlyCollection<string> SheetModes = ["all", "first", "named", "most-rows"];
    private static readonly Regex PropertyName = new("^[A-Za-z][A-Za-z0-9-]{0,63}$", RegexOptions.Compiled);
    private static readonly IReadOnlyCollection<string> MatchWays = ["code", "name", "aliases", "import-aliases", "loose"];
    private static readonly IReadOnlyCollection<string> Hooks = ["parse", "validate", "commit"];

    /// <summary>The <c>profileKey</c> a stage writes on its batch: its <c>profile</c> (its own action key) when given, else the target type's key, as before.</summary>
    public static string BatchKey(JsonObject stage, string targetKey) => EntityJson.Str(stage["profile"]) ?? targetKey;

    /// <summary>The permission the profile names for <paramref name="verb"/> (<c>permissions.{verb}</c>), or null.</summary>
    public static string? Permission(JsonObject? profile, string verb) => EntityJson.Str((profile?["permissions"] as JsonObject)?[verb]) is { Length: > 0 } p ? p : null;

    /// <summary>
    /// The profile an action runs with: its own parameters when it names no <c>profile</c>; else the parameters of the published stage action of that key, which must be a
    /// <c>record.import.stage</c> action for the same <c>recordType</c> (else <see cref="NotAvailable"/>).
    /// </summary>
    public static async Task<(JsonObject? Profile, TranslatableText? Refusal)> OfAsync(IDefinitionStore store, JsonObject own, CancellationToken ct)
    {
        if (EntityJson.Str(own["profile"]) is not { } key) return (own, null);
        var published = await store.GetPublishedAsync("action", key, "core", ct);
        if (published is null || JsonNode.Parse(published.PayloadJson) is not JsonObject root
            || EntityJson.Str(root["handler"]) != StagedImportStageAction.HandlerKey || root["parameters"] is not JsonObject stage
            || !string.Equals(EntityJson.Str(stage["recordType"]), EntityJson.Str(own["recordType"]), StringComparison.Ordinal))
            return (null, NotAvailable);
        return (stage, null);
    }

    /// <summary>
    /// The parameters a run uses for a batch: the action's own when the batch's <c>profileKey</c> is the target type's key (an old batch, or one staged without a profile);
    /// the profile with the action's <see cref="OwnProperties"/> over it when the batch was staged with the profile the action names; else <see cref="DifferentImport"/>.
    /// </summary>
    public static (JsonObject? Parameters, TranslatableText? Refusal) ForBatch(JsonObject own, JsonObject? profile, string? batchProfileKey, string targetKey)
    {
        if (string.Equals(batchProfileKey, targetKey, StringComparison.Ordinal)) return (own, null);
        if (EntityJson.Str(own["profile"]) is not { } key || !string.Equals(batchProfileKey, key, StringComparison.Ordinal) || profile is null) return (null, DifferentImport);
        var merged = (JsonObject)profile.DeepClone();
        foreach (var name in OwnProperties)
            if (own[name] is { } value) merged[name] = value.DeepClone();
        return (merged, null);
    }

    /// <summary><c>profile</c> of the commit, discard, reject, template and errors actions: the key of a stage action.</summary>
    public static void CheckProfileKey(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        if (parameters["profile"] is { } node && (EntityJson.Str(node) is not { } key || !KeyRule.IsMatch(key)))
            errors.Add(new("/profile", "invalid-name", "Def_Err_Key", "profile is the key of the record.import.stage action that holds the import profile."));
    }

    /// <summary><c>columns</c>: source header (or 1-based number) to field (AVL), or field to a list of header aliases, or field to a 1-based column number.</summary>
    public static void CheckColumns(JsonNode? node, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject cols || cols.Count == 0)
        {
            errors.Add(new("/columns", "required", "Def_Err_Required", "columns maps source column header (or 1-based index) to target record field, or a field to its header aliases or 1-based index."));
            return;
        }
        foreach (var (key, value) in cols)
        {
            var at = "/columns/" + key;
            switch (value)
            {
                case JsonValue v when EntityJson.Str(v) is { } field:
                    RecordFields.CheckNames([field], at, errors);
                    break;
                case JsonValue v when v.TryGetValue<int>(out var index):
                    RecordFields.CheckNames([key], at, errors);
                    if (index < 1) errors.Add(new(at, "range", "Def_Err_Range", "A column number starts at 1."));
                    break;
                case JsonArray aliases:
                    RecordFields.CheckNames([key], at, errors);
                    if (aliases.Count == 0 || aliases.Any(a => string.IsNullOrWhiteSpace(EntityJson.Str(a)))) errors.Add(new(at, "wrong-type", "Def_Err_Type", "A field's aliases are a list of header texts."));
                    break;
                default:
                    errors.Add(new(at, "wrong-type", "Def_Err_Type", "A column is a field name, a list of header aliases or a 1-based column number."));
                    break;
            }
        }
    }

    /// <summary><c>identityKey</c>: field names, <c>{ "date": field }</c> (the date only) or <c>{ "coalesce": [fields] }</c> (the first with a value).</summary>
    public static void CheckIdentityKey(JsonNode? node, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonArray parts) { errors.Add(new("/identityKey", "wrong-type", "Def_Err_Type", "identityKey is a list.")); return; }
        for (var i = 0; i < parts.Count; i++)
        {
            var at = $"/identityKey/{i}";
            switch (parts[i])
            {
                case JsonObject o when o.Count == 1 && EntityJson.Str(o["date"]) is { } date:
                    RecordFields.CheckNames([date], at, errors);
                    break;
                case JsonObject o when o.Count == 1 && o["coalesce"] is JsonArray { Count: > 0 } coalesce:
                    RecordFields.CheckNames(EntityJson.Names(coalesce), at, errors);
                    break;
                case JsonValue v when EntityJson.Str(v) is { } name:
                    RecordFields.CheckNames([name], at, errors);
                    break;
                default:
                    errors.Add(new(at, "wrong-type", "Def_Err_Type", "A part of identityKey is a field name, { \"date\": field } or { \"coalesce\": [fields] }."));
                    break;
            }
        }
    }

    /// <summary>The v2 properties of the stage action, each refused at its pointer.</summary>
    public static void Validate(JsonObject p, List<DefinitionFieldError> errors)
    {
        void Bad(string at, string message) => errors.Add(new(at, "wrong-type", "Def_Err_Type", message));
        bool Int(JsonNode? n, int min, int max) => n is JsonValue v && v.TryGetValue<int>(out var i) && i >= min && i <= max;
        bool Bool(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out _);
        bool Texts(JsonNode? n) => n is JsonArray a && a.All(x => !string.IsNullOrWhiteSpace(EntityJson.Str(x)));
        bool TextMap(JsonNode? n) => n is JsonObject o && o.All(x => EntityJson.Str(x.Value) is not null);
        void Names(JsonNode? n, string at) { if (n is not JsonArray) Bad(at, "This is a list of field names."); else RecordFields.CheckNames(EntityJson.Names(n), at, errors); }
        void Name(JsonNode? n, string at) { if (EntityJson.Str(n) is not { } s) Bad(at, "This is a field name."); else RecordFields.CheckNames([s], at, errors); }

        CheckProfileKey(p, errors);
        if (p["sheets"] is { } sheets)
        {
            if (sheets is not JsonObject s || !SheetModes.Contains(EntityJson.Str(s["mode"]) ?? "first")) Bad("/sheets/mode", "sheets.mode is all, first, named or most-rows.");
            else
            {
                if (EntityJson.Str(s["mode"]) == "named" && string.IsNullOrWhiteSpace(EntityJson.Str(s["name"]))) errors.Add(new("/sheets/name", "required", "Def_Err_Required", "A named sheet needs its name."));
                if (s["skip"] is { } skip && !Texts(skip)) Bad("/sheets/skip", "sheets.skip is a list of words.");
                if (s["prefer"] is { } prefer && !Texts(prefer)) Bad("/sheets/prefer", "sheets.prefer is a list of words.");
                foreach (var x in s) if (!CatalogInputs.Of("import.profile.sheets").Contains(x.Key)) errors.Add(new("/sheets/" + x.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{x.Key}' is not a property of sheets."));
            }
        }
        if (p["header"] is { } header)
        {
            if (header is not JsonObject h) Bad("/header", "header is { row } or { detect }, with missing and required.");
            else
            {
                if (h["row"] is { } row && !Int(row, 0, 50)) errors.Add(new("/header/row", "range", "Def_Err_Range", "header.row is between 0 and 50."));
                if (h["detect"] is { } detect)
                {
                    if (detect is not JsonObject d) Bad("/header/detect", "header.detect is { scan, keys, match }.");
                    else
                    {
                        if (d["scan"] is { } scan && !Int(scan, 1, 50)) errors.Add(new("/header/detect/scan", "range", "Def_Err_Range", "header.detect.scan is between 1 and 50."));
                        if (d["keys"] is not JsonArray { Count: > 0 } || !Texts(d["keys"])) errors.Add(new("/header/detect/keys", "required", "Def_Err_Required", "header.detect.keys lists the key words of the header row."));
                        if (d["match"] is { } match && EntityJson.Str(match) is not ("contains" or "equals")) Bad("/header/detect/match", "header.detect.match is contains or equals.");
                    }
                }
                if (h["missing"] is { } missing && EntityJson.Str(missing) is not ("skip-sheet" or "refuse")) Bad("/header/missing", "header.missing is skip-sheet or refuse.");
                if (h["required"] is { } req) Names(req, "/header/required");
            }
        }
        if (p["skipRowWhen"] is { } skipRow) { if (skipRow is not JsonObject sw) Bad("/skipRowWhen", "skipRowWhen is { \"blank\": field } or { \"allBlank\": [fields] }."); else if (sw["allBlank"] is { } allBlank) { if (allBlank is not JsonArray { Count: > 0 } || sw.Count != 1) Bad("/skipRowWhen/allBlank", "allBlank is a list of fields, alone in skipRowWhen."); else RecordFields.CheckNames(EntityJson.Names(allBlank), "/skipRowWhen/allBlank", errors); } else Name(sw["blank"], "/skipRowWhen/blank"); }
        if (p["sheetField"] is { } sheetField) Name(sheetField, "/sheetField");
        if (p["lookups"] is { } lookups)
        {
            if (lookups is not JsonObject lo) Bad("/lookups", "lookups maps a lookup field to { match, missing, within, code, name, aliases, parent }.");
            else
                foreach (var (field, spec) in lo)
                {
                    var at = "/lookups/" + field;
                    RecordFields.CheckNames([field], at, errors);
                    if (spec is not JsonObject l) { Bad(at, "A lookup is { match, missing, within, code, name, aliases, parent }."); continue; }
                    if (l["match"] is { } m && (m is not JsonArray || EntityJson.Names(m).Any(w => !MatchWays.Contains(w)))) Bad(at + "/match", "match lists code, name and aliases.");
                    if (l["missing"] is { } miss && EntityJson.Str(miss) is not ("error" or "warn" or "create" or "ignore" or StagedImportRelations.File)) Bad(at + "/missing", "missing is error, warn, ignore, create or file.");
                    if (l["source"] is { } lsource) Name(lsource, at + "/source");
                    if (EntityJson.Str(l["missing"]) == "create" && l["create"] is not JsonObject { Count: > 0 }) errors.Add(new(at + "/create", "required", "Def_Err_Required", "A lookup that creates a missing row names the properties to set (create.values)."));
                    if (l["whenBlank"] is { } blankText && string.IsNullOrWhiteSpace(EntityJson.Str(blankText))) Bad(at + "/whenBlank", "whenBlank is the text used when the cell is empty.");
                    if (l["else"] is { } elseWay && EntityJson.Str(elseWay) != "first") Bad(at + "/else", "else is first.");
                    if (l["scope"] is { } scope && (scope is not JsonObject so || so.Any(x => EntityJson.Str(x.Value) is null))) Bad(at + "/scope", "scope maps an entity property to a field of the row.");
                    // SCRUM-1250 (E1-b): code, name, aliases and parent of a lookup name a field of the list or, for a platform entity, a property of it (letters, digits, dash)
                    if (l["within"] is { } within) Name(within, at + "/within");
                    if (StagedImportConfirm.Problem(l["agree"]) is { } notAgree) Bad(at + "/agree", notAgree);
                    foreach (var key in new[] { "code", "name", "aliases", "parent" })
                        if (l[key] is { } n && (EntityJson.Str(n) is not { } propertyName || !PropertyName.IsMatch(propertyName))) Bad(at + "/" + key, key + " is a field of the list or a property of the entity.");
                }
        }
        if (p["values"] is { } values && (values is not JsonObject vo || vo.Any(x => !TextMap(x.Value)))) Bad("/values", "values maps a field to { old text: new text }; the old text * stands for every other text.");
        StagedImportGroups.Validate(p["groups"], errors);
        if (p["groups"] is JsonObject groupSpecs)
            foreach (var (groupName, groupNode) in groupSpecs)
            {
                if (groupNode is not JsonObject gs) continue;
                var gat = "/groups/" + groupName;
                var plain = gs["recordType"] is null;   // SCRUM-1250 (wave 2, MDR): a group without a record type is a bag of texts that its derive rules work out and its links write
                if (!plain && string.IsNullOrWhiteSpace(EntityJson.Str(gs["recordType"]))) errors.Add(new(gat + "/recordType", "required", "Def_Err_Required", "A group names the record type its blocks become (recordType), or none and only links."));
                if (plain ? gs["links"] is not JsonArray { Count: > 0 } : string.IsNullOrWhiteSpace(EntityJson.Str(gs["link"]))) errors.Add(new(gat + (plain ? "/links" : "/link"), "required", "Def_Err_Required", plain ? "A group without a record type names the links that write its blocks." : "A group names the field of the child that points to its row (link)."));
                if (gs["derive"] is { } gderive && (gderive is not JsonArray gd || gd.Any(x => x is not JsonObject r || string.IsNullOrWhiteSpace(EntityJson.Str(r["field"]))))) Bad(gat + "/derive", "derive is a list of { field, cases | join | copy | set }.");
                if (gs["replace"] is { } replace && !Bool(replace)) Bad(gat + "/replace", "replace is true or false.");
                if (gs["fromRepeat"] is { } fromRepeat && !Bool(fromRepeat)) Bad(gat + "/fromRepeat", "fromRepeat is true or false.");
                if (gs["lookups"] is { } glookups && glookups is not JsonObject) Bad(gat + "/lookups", "lookups maps a field of the child to its lookup rules.");
                if (gs["links"] is { } links && (links is not JsonArray la || la.Any(x => x is not JsonObject lo || string.IsNullOrWhiteSpace(EntityJson.Str(lo["entity"])) || lo["values"] is not JsonObject))) Bad(gat + "/links", "links is a list of { entity, name, only, ifMade, when, unique, values, chain }.");
                if (gs["lenient"] is { } glenient) Names(glenient, gat + "/lenient");
            }
        if (p["lenient"] is { } lenient) Names(lenient, "/lenient");
        if (p["derive"] is { } derive)
        {
            if (derive is not JsonArray rules) Bad("/derive", "derive is a list of rules.");
            else
                for (var i = 0; i < rules.Count; i++)
                {
                    var dat = $"/derive/{i}";
                    if (rules[i] is not JsonObject rule || EntityJson.Str(rule["field"]) is not { } derived) { Bad(dat, "A derive rule is { field, group, from, pick, order, keep } or { field, from, cases, blank, else } or { field, copy }."); continue; }
                    RecordFields.CheckNames([derived], dat + "/field", errors);
                    var kinds = new[] { "group", "cases", "copy", "set", "fromSheet" }.Count(k => rule[k] is not null);
                    if (kinds != 1) errors.Add(new(dat, "wrong-type", "Def_Err_Type", "A derive rule names exactly one of group, cases, copy, set and fromSheet."));
                    if (rule["whenField"] is { } whenField) Name(whenField, dat + "/whenField");
                    if (rule["pick"] is { } pick && EntityJson.Str(pick) is not ("latest" or "last-filled")) Bad(dat + "/pick", "pick is latest or last-filled.");
                    if (rule["cases"] is { } cases && !TextMap(cases)) Bad(dat + "/cases", "cases maps a text to its result.");
                }
        }
        if (p["split"] is { } split)
        {
            if (split is not JsonObject sp) Bad("/split", "split is { field, separators, parent, link }.");
            else
            {
                Name(sp["field"], "/split/field");
                if (sp["separators"] is { } sep && !Texts(sep)) Bad("/split/separators", "separators is a list of texts.");
                if (sp["parent"] is { } parent && !TextMap(parent)) Bad("/split/parent", "parent maps a field to a template.");
                if (sp["link"] is { } link) Name(link, "/split/link");
            }
        }
        if (p["existing"] is { } existing)
        {
            var mode = existing is JsonObject eo ? EntityJson.Str(eo["mode"]) : EntityJson.Str(existing);
            if (mode is null || !StagedImportClassifier.Modes.All.Contains(mode)) Bad("/existing", "existing is skip, update, fill-blanks, confirm, use or never, or { mode, keepWhenBlank, match }.");
            if (existing is JsonObject e && e["keepWhenBlank"] is { } keep) Names(keep, "/existing/keepWhenBlank");
            if (existing is JsonObject es && es["skipWhen"] is { } skipWhen && (skipWhen is not JsonObject sk || sk.Any(x => x.Value is null))) Bad("/existing/skipWhen", "skipWhen maps a field of the existing row to the value that leaves it as it is.");
        }
        if (p["existingFirst"] is { } ef && !Bool(ef)) Bad("/existingFirst", "existingFirst is true or false.");
        if (p["inFileDuplicate"] is { } dup && EntityJson.Str(dup) is not ("warn" or "error" or StagedImportUse.Mode)) Bad("/inFileDuplicate", "inFileDuplicate is warn, error or use.");
        if (p["conflictOn"] is { } conflictOn) Names(conflictOn, "/conflictOn");
        if (p["commit"] is { } commit)
        {
            if (commit is not JsonObject c) Bad("/commit", "commit is { mode, groupBy, parentKey, partial, auto, flush }.");
            else
            {
                if (c["mode"] is { } cm && !StagedImportCommit.Modes.Contains(EntityJson.Str(cm) ?? "")) Bad("/commit/mode", "commit.mode is rows, all-or-nothing or group.");
                if (EntityJson.Str(c["mode"]) == StagedImportCommit.Group && c["groupBy"] is null) errors.Add(new("/commit/groupBy", "required", "Def_Err_Required", "A group commit names the field it groups by."));
                if (c["groupBy"] is { } groupBy) Name(groupBy, "/commit/groupBy");
                if (c["parentKey"] is { } parentKey) Name(parentKey, "/commit/parentKey");
                if (c["partial"] is { } partial && !Bool(partial)) Bad("/commit/partial", "partial is true or false.");
                if (c["auto"] is { } auto && !Bool(auto)) Bad("/commit/auto", "auto is true or false.");
                if (c["flush"] is { } flush && !Int(flush, 1, 10000)) errors.Add(new("/commit/flush", "range", "Def_Err_Range", "flush is between 1 and 10000 rows."));
                foreach (var x in c) if (!CatalogInputs.Of("import.profile.commit").Contains(x.Key)) errors.Add(new("/commit/" + x.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{x.Key}' is not a property of commit."));
            }
        }
        if (p["hooks"] is { } hooks)
        {
            if (hooks is not JsonObject ho) Bad("/hooks", "hooks is { parse, validate, commit }, each the name of an import step.");
            else
                foreach (var (hook, step) in ho)
                    if (!Hooks.Contains(hook)) errors.Add(new("/hooks/" + hook, "unknown-property", "Def_Err_UnknownProperty", $"'{hook}' is not a hook: parse, validate or commit."));
                    else if (EntityJson.Str(step) is not { } stepName || !KeyRule.IsMatch(stepName)) errors.Add(new("/hooks/" + hook, "invalid-name", "Def_Err_Key", "A hook names an import step (lowercase slugs joined by dots, for example mrs.post-inventory)."));
        }
        if (p["permissions"] is { } permissions)
        {
            if (permissions is not JsonObject po) Bad("/permissions", "permissions is { stage, commit, discard, reject, read }, each a permission name.");
            else
                foreach (var (verb, permission) in po)
                    if (verb == "roles") continue;   // SCRUM-1111: checked by StagedImportRelations.Validate
                    else if (!StagedImportGate.Verbs.Contains(verb)) errors.Add(new("/permissions/" + verb, "unknown-property", "Def_Err_UnknownProperty", $"'{verb}' is not a verb: stage, commit, discard, reject or read."));
                    else if (EntityJson.Str(permission) is not { Length: > 0 } name || name.Any(char.IsWhiteSpace)) Bad("/permissions/" + verb, "A permission is a permission name.");
        }
        if (p["template"] is { } template && (template is not JsonObject t || (t["example"] is { } example && example is not JsonObject) || (t["order"] is { } order && order is not JsonArray))) Bad("/template", "template is { example: { field: value } }.");
        if (p["statuses"] is { } statuses && !TextMap(statuses)) Bad("/statuses", "statuses maps an outcome to its status text.");
        if (p["actions"] is { } actions && !TextMap(actions)) Bad("/actions", "actions maps an outcome to its action text.");
        StagedImportTextRows.Validate(p["textRows"], errors);   // SCRUM-1086
        StagedImportRelations.Validate(p, errors);   // SCRUM-1111 (ERP finish B3): refuse, groups.cells/existing/uniqueRows, permissions.roles, template.references
        StagedImportUse.Validate(p, errors);   // SCRUM-1250 (ERP round 1): existing.match, post, taken, cells, sheets.nameFrom, codeNormalizer
        if (p["invalidFirst"] is { } invalidFirst && !(invalidFirst is JsonValue ifv && ifv.TryGetValue<bool>(out _))) Bad("/invalidFirst", "invalidFirst is true or false.");
        StagedImportRuns.Validate(p, errors);   // SCRUM-1350 (e13): find, rules, check, commit.action
        StagedImportFill.Validate(p, errors);   // SCRUM-1350 (ERP round 1): fill, and parentCode of a lookup
    }
}

/// <summary>
/// SCRUM-1305 (E2-A, IA3): the pure plan of <c>record.import.commit</c>: which staged rows it writes, in which order and units, and what a refusal undoes (parity 16, 18-22).
/// The handler follows the plan step by step in one transaction (<see cref="Steps"/>): begin, the writes (in <c>group</c> mode each group after a savepoint), the commit step,
/// the batch update, commit.
/// </summary>
public static class StagedImportCommit
{
    public const string Rows = "rows", AllOrNothing = "all-or-nothing", Group = "group";
    public static readonly IReadOnlyCollection<string> Modes = [Rows, AllOrNothing, Group];
    public const string Include = "Include", Rejected = "Rejected", InReview = "InReview";

    public static class Steps
    {
        public const string Begin = "begin", Unit = "unit", Create = "create", Update = "update", Hook = "hook", Batch = "batch", Commit = "commit";
    }

    /// <summary>The <c>commit</c> object of the profile, and its <c>hooks.commit</c> step.</summary>
    public sealed record Options(string Mode = Rows, string? GroupBy = null, string? ParentKey = null, bool Partial = false, bool Auto = false, int Flush = 0, string? Hook = null)
    {
        public static Options From(JsonObject? p)
        {
            var c = p?["commit"] as JsonObject;
            static bool On(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;
            return new Options(EntityJson.Str(c?["mode"]) ?? Rows, EntityJson.Str(c?["groupBy"]), EntityJson.Str(c?["parentKey"]), On(c?["partial"]), On(c?["auto"]),
                c?["flush"] is JsonValue fv && fv.TryGetValue<int>(out var flush) ? flush : 0, EntityJson.Str((p?["hooks"] as JsonObject)?["commit"]));
        }
    }

    /// <summary>
    /// A staged row as the plan sees it. <paramref name="Outcome"/> is the classifier's (from <c>resolvedJson</c>); a row staged before v2 has none, and its classification
    /// <c>Valid</c> reads as <c>New</c> (the AVL commit of today).
    /// </summary>
    public sealed record StagedRow(int Id, int RowNumber, string? Decision, string? Level, string Outcome, bool ReplaceExisting = false, int? TargetRecordId = null, string? GroupKey = null,
        string? ParentKey = null, bool IsSplitParent = false, string? SplitKey = null, string? Status = null)
    {
        public static StagedRow FromStaged(IReadOnlyDictionary<string, object?> r)
        {
            static int? Int(object? v) => v is null ? null : Convert.ToInt32(v, CultureInfo.InvariantCulture);
            var resolved = r.GetValueOrDefault("resolvedJson") is string json && JsonNode.Parse(json) is JsonObject o ? o : null;
            var classification = r.GetValueOrDefault("classification") as string;
            var outcome = resolved?[StagedImportUse.Mode] is JsonValue used && used.TryGetValue<bool>(out var isUsed) && isUsed ? StagedImportClassifier.Outcomes.New   // planned as a new row; the commit uses the record of its key when there is one
                : EntityJson.Str(resolved?["outcome"])
                ?? (string.Equals(classification, "Valid", StringComparison.Ordinal) ? StagedImportClassifier.Outcomes.New : classification ?? StagedImportClassifier.Outcomes.Invalid);
            return new StagedRow(Int(r.GetValueOrDefault("id")) ?? 0, Int(r.GetValueOrDefault("rowNumber")) ?? 0, r.GetValueOrDefault("decision") as string, r.GetValueOrDefault("level") as string, outcome,
                r.GetValueOrDefault("replaceExisting") is true, Int(r.GetValueOrDefault("targetRecordId")), r.GetValueOrDefault("groupKey") as string, EntityJson.Str(resolved?["parentKey"]),
                resolved?["splitParent"] is JsonValue sp && sp.TryGetValue<bool>(out var isParent) && isParent, EntityJson.Str(resolved?["splitKey"]), r.GetValueOrDefault("rowStatus") as string ?? classification);
        }

        /// <summary>SCRUM-1250 (E1-b): the lookup texts the commit creates a row for (<c>creates</c> of the staged row's <c>resolvedJson</c>, field to text), or null when there are none.</summary>
        public static IReadOnlyDictionary<string, string>? CreatesOf(string? resolvedJson)
            => resolvedJson is not null && JsonNode.Parse(resolvedJson) is JsonObject o && o["creates"] is JsonObject c && c.Count > 0
                ? c.ToDictionary(x => x.Key, x => EntityJson.Str(x.Value) ?? "", StringComparer.Ordinal) : null;

        /// <summary>The changes an update writes, from the staged row's <c>resolvedJson</c> (field to new value, null clears).</summary>
        public static JsonObject ChangesOf(string? resolvedJson)
            => resolvedJson is not null && JsonNode.Parse(resolvedJson) is JsonObject o && o["changes"] is JsonObject c ? (JsonObject)c.DeepClone() : [];
    }

    /// <summary>The rows a partial commit or a reject takes: posted <c>rows</c> (ids separated by commas) or <c>status</c> (a row status text).</summary>
    public sealed record Selection(IReadOnlyCollection<int> Ids, string? Status)
    {
        public static Selection? From(IReadOnlyDictionary<string, string?> values)
        {
            var ids = (values.GetValueOrDefault("rows") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(part => int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0).Where(number => number > 0).Distinct().ToList();
            var status = values.GetValueOrDefault("status") is { Length: > 0 } st ? st.Trim() : null;
            return ids.Count == 0 && status is null ? null : new Selection(ids, ids.Count > 0 ? null : status);
        }
    }

    /// <summary>One step of the plan: its kind, the staged row it writes, the unit (group) it opens, and the staged parent row whose new id a child takes (null: the existing parent by code).</summary>
    public sealed record Step(string Kind, int? RowId = null, string? Unit = null, int? ParentRowId = null);

    /// <summary>The plan: its steps, whether a refused row undoes everything (all-or-nothing), or why nothing may be committed.</summary>
    public sealed record Planned(IReadOnlyList<Step> Steps, bool UndoAllOnRefusal, TranslatableText? Refusal);

    /// <summary>A row the commit may write: no error, and new, an update, or a different existing value the reviewer chose to replace (EFLA).</summary>
    public static bool Committable(StagedRow r)
        => r.Level != StagedImportClassifier.Levels.Error
           && (r.Outcome is StagedImportClassifier.Outcomes.New or StagedImportClassifier.Outcomes.Update || (r.Outcome == StagedImportClassifier.Outcomes.AlreadyAssigned && r.ReplaceExisting));

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    /// <summary>
    /// The plan of a commit over the batch's rows that are not committed yet:
    /// <list type="bullet">
    /// <item>a partial commit takes the chosen rows (by id or status) and refuses an error row among them (MRS: invalid rows are rejected, never committed);</item>
    /// <item>else the included committable rows; an included error row refuses the commit (EFLA), and so does any error row in <c>all-or-nothing</c> mode (organization);</item>
    /// <item>split parents come before the other rows, then source order; a child names its parent's staged row when that is written too, else it falls back to the existing parent (FL);</item>
    /// <item><c>group</c> mode opens a unit per group key, in first-seen order (strategy assignments).</item>
    /// </list>
    /// </summary>
    public static Planned Plan(IReadOnlyList<StagedRow> rows, Options options, Selection? selection)
    {
        var live = rows.Where(r => r.Decision != Rejected).ToList();
        List<StagedRow> chosen;
        if (options.Partial)
        {
            if (selection is null) return new([], false, Msg("Choose the rows to commit.", "ردیف‌هایی را که ثبت نهایی می‌شوند انتخاب کنید."));
            var picked = live.Where(r => selection.Ids.Contains(r.Id) || (selection.Status is { } s && r.Status == s)).ToList();
            if (picked.Any(r => r.Level == StagedImportClassifier.Levels.Error))
                return new([], false, Msg("Invalid rows cannot be committed; they can only be rejected.", "ردیف‌های Invalid قابل Commit نیستند - فقط قابل Reject هستند."));
            chosen = picked.Where(Committable).ToList();
        }
        else
        {
            if (options.Mode == AllOrNothing && live.Any(r => r.Level == StagedImportClassifier.Levels.Error))
                return new([], true, Msg("The file has rows with errors, so nothing was committed. Fix the file and stage it again.", "فایل ردیف‌های دارای خطا دارد، پس چیزی ثبت نشد. فایل را اصلاح و دوباره بارگذاری کنید."));
            if (live.Any(r => r.Decision == Include && r.Level == StagedImportClassifier.Levels.Error))
                return new([], false, Msg("An included row has errors. Exclude it, or fix the file and stage it again.", "یک ردیف انتخاب‌شده خطا دارد. آن را کنار بگذارید یا فایل را اصلاح و دوباره بارگذاری کنید."));
            chosen = live.Where(r => r.Decision == Include && Committable(r)).ToList();
        }

        var ordered = chosen.OrderBy(r => r.IsSplitParent ? 0 : 1).ThenBy(r => r.RowNumber).ThenBy(r => r.Id).ToList();
        var parents = ordered.Where(r => r.IsSplitParent && r.SplitKey is not null).GroupBy(r => r.SplitKey!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);
        Step Write(StagedRow r) => new(r.Outcome == StagedImportClassifier.Outcomes.New ? Steps.Create : Steps.Update, r.Id, null,
            r.ParentKey is { } pk && parents.TryGetValue(pk, out var parentId) ? parentId : null);

        var steps = new List<Step> { new(Steps.Begin) };
        if (options.Mode == Group)
        {
            var n = 0;
            foreach (var unit in ordered.GroupBy(r => r.GroupKey ?? ""))
            {
                steps.Add(new(Steps.Unit, null, (++n).ToString(CultureInfo.InvariantCulture)));
                steps.AddRange(unit.Select(Write));
            }
        }
        else steps.AddRange(ordered.Select(Write));
        if (options.Hook is not null) steps.Add(new(Steps.Hook));
        steps.Add(new(Steps.Batch));
        steps.Add(new(Steps.Commit));
        return new(steps, options.Mode == AllOrNothing, null);
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, E1-a): what the stage keeps of a classified row's values for the commit: the shown values, and under <see cref="StagedImportGroups.Marker"/> the child rows of its groups
    /// (their shown values, and <c>$creates</c>, the lookup texts the commit creates a row for).
    /// </summary>
    public static Dictionary<string, object?> PayloadOf(StagedImportClassifier.ClassifiedRow row)
    {
        var payload = row.Values.ToDictionary(x => x.Key, x => RecordValues.Shown(x.Value), StringComparer.Ordinal);
        if (row.Groups is { Count: > 0 } groups)
            payload[StagedImportGroups.Marker] = groups.ToDictionary(g => g.Key, g => g.Value.Select(c =>
            {
                var child = c.Values.ToDictionary(x => x.Key, x => RecordValues.Shown(x.Value), StringComparer.Ordinal);
                if (c.Creates.Count > 0) child["$creates"] = c.Creates;
                return child;
            }).ToList(), StringComparer.Ordinal);
        return payload;
    }

    /// <summary>What the stage keeps of a classified row for the commit and the review: the outcome, the changes of an update, the split parent and key, and the messages (fa and en).</summary>
    public static string ResolvedJson(StagedImportClassifier.ClassifiedRow row, string? splitField)
    {
        var o = new JsonObject { ["outcome"] = row.Outcome };
        if (row.Changes is { Count: > 0 } changes)
            o["changes"] = new JsonObject(changes.Select(c => KeyValuePair.Create(c.Key, RecordValues.Shown(c.Value) is { } v ? JsonValue.Create(EntityJson.Show(v)) : (JsonNode?)null)));
        if (row.ParentKey is not null) o["parentKey"] = row.ParentKey;
        if (row.Use) o[StagedImportUse.Mode] = true;   // SCRUM-1250 (ERP round 1): a repeat that is committed against the record the first line made (or makes it when that line was not committed)
        if (row.Creates is { Count: > 0 } creates) o["creates"] = new JsonObject(creates.Select(c => KeyValuePair.Create(c.Key, (JsonNode?)JsonValue.Create(c.Value))));   // SCRUM-1250 (E1-b)
        if (row.IsSplitParent)
        {
            o["splitParent"] = true;
            if (splitField is not null && row.Values.GetValueOrDefault(splitField) is { } key) o["splitKey"] = EntityJson.Show(RecordValues.Shown(key));
        }
        if (row.Messages.Count > 0)
            o["messages"] = new JsonArray(row.Messages.Select(m => (JsonNode)new JsonObject
            {
                ["field"] = m.Field, ["code"] = m.Code, ["level"] = m.Level,
                ["en"] = m.Text.Resolve(CultureInfo.GetCultureInfo("en")), ["fa"] = m.Text.Resolve(CultureInfo.GetCultureInfo("fa")),
            }).ToArray());
        return o.ToJsonString();
    }

    /// <summary>The batch counters of the stage: included, error, repeated or already there, conflicting, unresolved.</summary>
    public sealed record Counts(int Valid, int Invalid, int Duplicate, int Conflict, int Unresolved)
    {
        public static Counts Of(IReadOnlyList<StagedImportClassifier.ClassifiedRow> rows)
        {
            bool Error(StagedImportClassifier.ClassifiedRow r) => r.Level == StagedImportClassifier.Levels.Error;
            return new Counts(
                rows.Count(r => r.Include),
                rows.Count(Error),
                rows.Count(r => !Error(r) && r.Outcome is StagedImportClassifier.Outcomes.DuplicateInFile or StagedImportClassifier.Outcomes.DuplicateExisting or StagedImportClassifier.Outcomes.Existing or StagedImportClassifier.Outcomes.NoChange),
                rows.Count(r => r.Outcome is StagedImportClassifier.Outcomes.Conflict or StagedImportClassifier.Outcomes.AlreadyAssigned),
                rows.Count(r => r.Outcome is StagedImportClassifier.Outcomes.Unresolved or StagedImportClassifier.Outcomes.Ambiguous));
        }
    }

    /// <summary>What a commit did: rows created and updated, rows skipped (already in the target, or gone) and refused (compute or rules), the reasons, or a refusal with the step's row errors.</summary>
    public sealed record Result(int Created, int Updated, int SkippedRows, int RefusedRows, IReadOnlyList<TranslatableText> Reasons, TranslatableText? Refusal, IReadOnlyList<ImportStepError> StepErrors)
    {
        public int Committed => Created + Updated;
        public int Skipped => SkippedRows + RefusedRows;

        public static Result Refused(TranslatableText refusal, IReadOnlyList<ImportStepError>? errors = null) => new(0, 0, 0, 0, [], refusal, errors ?? []);
    }

    /// <summary>A refusal of one staged row, with its row number.</summary>
    public static TranslatableText RowReason(IReadOnlyDictionary<string, object?> stagedRow, TranslatableText reason)
    {
        var n = Convert.ToString(stagedRow.GetValueOrDefault("sourceRowNumber") ?? stagedRow.GetValueOrDefault("rowNumber"), CultureInfo.InvariantCulture);
        return TranslatableText.Of(("en", $"Row {n}: " + reason.Resolve(CultureInfo.GetCultureInfo("en"))), ("fa", $"ردیف {n}: " + reason.Resolve(CultureInfo.GetCultureInfo("fa"))));
    }

    /// <summary>
    /// The answer of a direct import (<c>commit.auto</c>, Import Center), word for word as before: "N added, N duplicates skipped, N invalid skipped", then the first 10 reasons.
    /// </summary>
    public static TranslatableText DirectMessage(IReadOnlyList<StagedImportClassifier.ClassifiedRow> staged, Counts counts, Result result)
    {
        var added = result.Committed;
        var duplicates = counts.Duplicate + result.SkippedRows;
        var invalid = counts.Invalid + result.RefusedRows;
        string Reasons(CultureInfo c)
        {
            var reasons = staged.Where(r => r.Level == StagedImportClassifier.Levels.Error).Select(r => (c.TwoLetterISOLanguageName == "fa" ? "ردیف " : "Row ") + r.SourceRowNumber.ToString(CultureInfo.InvariantCulture) + ": " + r.ErrorText(c))
                .Concat(result.Reasons.Select(t => t.Resolve(c))).Take(10).ToList();
            return reasons.Count > 0 ? " | " + string.Join(" ; ", reasons) : "";
        }
        var en = CultureInfo.GetCultureInfo("en");
        var fa = CultureInfo.GetCultureInfo("fa");
        return TranslatableText.Of(
            ("en", $"Import finished: {added} added, {duplicates} duplicates skipped, {invalid} invalid skipped." + Reasons(en)),
            ("fa", $"ایمپورت تمام شد: {added} اضافه شد، {duplicates} تکراری رد شد، {invalid} نامعتبر رد شد." + Reasons(fa)));
    }

    /// <summary>
    /// What one unit of a commit wrote: all of it in <c>rows</c> and <c>all-or-nothing</c> mode, one group in <c>group</c> mode (undone with its savepoint when a row of it is refused).
    /// </summary>
    internal sealed class Unit(string? savepoint)
    {
        public string? Savepoint { get; } = savepoint;
        public int Rows, Created, Updated, Skipped, Refused;
        public bool Failed;
        public TranslatableText? Reason;
        public List<TranslatableText> Reasons { get; } = [];
        public List<IReadOnlyDictionary<string, object?>> Written { get; } = [];
        public List<ImportStepRow> Committed { get; } = [];
        public List<string> Keys { get; } = [];
        /// <summary>SCRUM-1350: the rows of a group that are posted together to the action of the profile when the group ends.</summary>
        public List<StagedImportRuns.Waiting> Waiting { get; } = [];
        public Dictionary<int, int> Ids { get; } = new();

        /// <summary>Takes a finished group into this (the total): its writes when it succeeded, else all its rows as refused and its keys back out of the live keys.</summary>
        public void Close(Unit group, HashSet<string> liveKeys, Dictionary<int, int> targetIds)
        {
            if (ReferenceEquals(group, this)) return;
            if (group.Failed)
            {
                Refused += group.Rows;
                if (group.Reason is not null) Reasons.Add(group.Reason);
                foreach (var k in group.Keys) liveKeys.Remove(k);
                return;
            }
            Created += group.Created;
            Updated += group.Updated;
            Skipped += group.Skipped;
            Refused += group.Refused;
            Reasons.AddRange(group.Reasons);
            Written.AddRange(group.Written);
            Committed.AddRange(group.Committed);
            foreach (var (staged, target) in group.Ids) targetIds[staged] = target;
        }
    }
}
