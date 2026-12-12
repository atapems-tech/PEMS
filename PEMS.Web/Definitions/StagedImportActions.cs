using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using PEMS.Application.Definitions;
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

    /// <summary>Applies a named normalizer: trim, upper, lower, collapse-spaces (or comma-separated combination).</summary>
    public static string Normalize(string value, string? spec)
    {
        if (string.IsNullOrEmpty(spec)) return value.Trim();
        var result = value;
        foreach (var step in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            result = step.ToLowerInvariant() switch
            {
                "trim" => result.Trim(),
                "upper" => result.ToUpperInvariant(),
                "lower" => result.ToLowerInvariant(),
                "collapse-spaces" => MultiSpace.Replace(result.Trim(), " "),
                _ => result,
            };
        }
        return result;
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
/// </summary>
public sealed class StagedImportStageAction(IServiceScopeFactory scopes, IUploadGuard guard) : IActionHandler, IAccessGate<ActionInvocation>
{
    public Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct) => StagedImportGate.MayAsync(scopes, invocation, ct);   // SCRUM-1283

    public const string HandlerKey = "record.import.stage";
    public const string BatchRecordType = "staged-import-batch";
    public const string RowRecordType = "staged-import-row";
    public const int DefaultMaxRows = 5000;
    public const int AbsoluteMaxRows = 20000;

    private static readonly Regex FolderRegex = new("^[a-z0-9][a-z0-9/_-]{0,60}$", RegexOptions.Compiled);
    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal)
    {
        "recordType", "mappingVersion", "columns", "required", "normalizers", "identityKey",
        "contextMap", "parentField", "defaults", "previewTitle", "previewSubtitle",
        "file", "folder", "skipRows", "maxRows", "redirect", "notesField",
    };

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
        if (parameters["columns"] is not JsonObject cols || cols.Count == 0)
            errors.Add(new("/columns", "required", "Def_Err_Required", "columns maps source column header (or 1-based index) to target record field."));
        else
            RecordFields.CheckNames(cols.Select(c => EntityJson.Str(c.Value) ?? ""), "/columns", errors);
        RecordFields.CheckNames(EntityJson.Names(parameters["required"]), "/required", errors);
        RecordFields.CheckNames(EntityJson.Names(parameters["identityKey"]), "/identityKey", errors);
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
        var profile = ext == ".csv" ? UploadProfile.Csv : UploadProfile.Spreadsheet;
        if (ext is not (".xlsx" or ".xlsm" or ".csv"))
            return ActionOutcome.Refused(fileField, Msg("Only .xlsx, .xlsm or .csv files are accepted for staged import.", "فقط فایل‌های اکسل (.xlsx) یا CSV برای ایمپورت مرحله‌ای پذیرفته می‌شوند."));

        var check = await guard.CheckAsync(profile, file.FileName, file.ContentType, file.Length, file.Open, ct);
        if (!check.Ok)
            return ActionOutcome.Refused(fileField, Msg("The uploaded file failed security validation.", "فایل بارگذاری‌شده در بررسی امنیتی رد شد."));

        using var scope = ActionScope.Open(scopes);
        var registry = scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>();
        var targetType = await registry.GetAsync(EntityJson.Str(p["recordType"]), ct);
        var batchType = await registry.GetAsync(BatchRecordType, ct);
        var rowType = await registry.GetAsync(RowRecordType, ct);
        if (targetType is null || batchType is null || rowType is null)
            return ActionOutcome.Refused(Msg("Import record types are not available.", "نوع رکوردهای ایمپورت در دسترس نیستند."));

        if (!await StagedImportGate.MayWriteAsync(scope.ServiceProvider, targetType, invocation.Roles, ct))   // SCRUM-1283: the gate MayAsync asks
            return ActionOutcome.Refused(Msg("You do not have permission to import into this register.", "اجازه‌ی ایمپورت در این فهرست را ندارید."));
        // SCRUM-1263, SCRUM-1260: a column or form value may not fill a field the user may not write (its read and write roles)
        if (Locked(targetType, (p["columns"] as JsonObject ?? []).Select(c => EntityJson.Str(c.Value)).Concat((p["contextMap"] as JsonObject ?? []).Select(c => EntityJson.Str(c.Value))), invocation.Roles))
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

        var skipRows = p["skipRows"] is JsonValue sv && sv.TryGetValue<int>(out var s) ? s : 1;
        var maxRows = p["maxRows"] is JsonValue mv && mv.TryGetValue<int>(out var m) ? m : DefaultMaxRows;

        List<StagedImportParser.RawRow> rawRows;
        try
        {
            using var parseStream = new MemoryStream(bytes, writable: false);
            rawRows = StagedImportParser.Read(parseStream, ext, skipRows, maxRows);
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("maxRows:", StringComparison.Ordinal))
        {
            return ActionOutcome.Refused(fileField, Msg($"The file exceeds the maximum of {maxRows} rows.", $"تعداد ردیف‌های فایل از سقف {maxRows} بیشتر است."));
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IOException or FormatException)
        {
            return ActionOutcome.Refused(fileField, Msg("The file could not be read as XLSX or CSV.", "فایل به‌عنوان اکسل یا CSV خوانده نشد."));
        }

        if (rawRows.Count == 0)
            return ActionOutcome.Refused(fileField, Msg("The uploaded file contains no data rows.", "فایل بارگذاری‌شده هیچ ردیف داده‌ای ندارد."));

        // Store immutable evidence copy of the uploaded file.
        var storage = scope.ServiceProvider.GetRequiredService<IFileStorageService>();
        string storedKey;
        using (var storeStream = new MemoryStream(bytes, writable: false))
            storedKey = await storage.SaveAsync(folder, safeName, storeStream);

        var columns = (p["columns"] as JsonObject)!;
        var normalizers = p["normalizers"] as JsonObject;
        var required = targetType.Fields.Where(f => f.Required && f.Numbering is null).Select(f => f.Name)
            .Concat(EntityJson.Names(p["required"])).ToHashSet(StringComparer.Ordinal);
        var identityFields = EntityJson.Names(p["identityKey"]);
        var contextMap = p["contextMap"] as JsonObject;
        var defaults = p["defaults"] as JsonObject;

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

        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();

        // Preload existing identity keys in the target table (scoped by context values if present).
        var existingKeys = await LoadExistingKeysAsync(db, targetType, identityFields, contextValues, ct);

        int? parentId = null;
        if (EntityJson.Str(p["parentField"]) is { } pf && int.TryParse(invocation.Values.GetValueOrDefault(pf), NumberStyles.None, CultureInfo.InvariantCulture, out var parsedParent))
            parentId = parsedParent;

        var notesField = EntityJson.Str(p["notesField"]) ?? "notes";
        var batchRow = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["profileKey"] = targetType.Key,
            ["targetRecordType"] = targetType.Key,
            ["mappingVersion"] = EntityJson.Str(p["mappingVersion"]) ?? "v1",
            ["parentRecordId"] = parentId,
            ["fileName"] = safeName,
            ["fileKey"] = storedKey,
            ["fileSha256"] = sha256,
            ["fileSizeBytes"] = (int)Math.Min(bytes.Length, int.MaxValue),
            ["status"] = "Staged",
            ["totalRows"] = rawRows.Count,
            ["validRows"] = 0,
            ["invalidRows"] = 0,
            ["duplicateRows"] = 0,
            ["committedRows"] = 0,
            ["notes"] = invocation.Values.GetValueOrDefault(notesField),
        };
        await RecordCreateAction.InsertAsync(db, batchType, batchRow, invocation.UserName, ct);
        var batchId = Convert.ToInt32(batchRow["id"], CultureInfo.InvariantCulture);

        var seenInFile = new HashSet<string>(StringComparer.Ordinal);
        int validCount = 0, invalidCount = 0, duplicateCount = 0;
        var previewTitleTpl = EntityJson.Str(p["previewTitle"]);
        var previewSubTpl = EntityJson.Str(p["previewSubtitle"]);

        foreach (var raw in rawRows)
        {
            var mapped = new Dictionary<string, object?>(StringComparer.Ordinal);
            var rowErrors = new List<string>();

            foreach (var (k, v) in contextValues) mapped[k] = v;

            foreach (var (sourceCol, targetNode) in columns)
            {
                var targetFieldName = EntityJson.Str(targetNode);
                var field = RecordFields.Of(targetType, targetFieldName);
                if (field is null) continue;
                raw.Cells.TryGetValue(sourceCol, out var cellText);
                var normalized = StagedImportParser.Normalize(cellText ?? "", EntityJson.Str(normalizers?[field.Name]));
                if (normalized.Length == 0) { mapped[field.Name] = null; continue; }
                var converted = RecordValues.Convert(field, normalized, invocation.UserName);
                if (converted is EntityJson.NotConvertible)
                    rowErrors.Add($"{field.Name}: invalid value '{normalized}'");
                else
                    mapped[field.Name] = converted;
            }

            if (defaults is not null)
                foreach (var (name, v) in defaults)
                    if (mapped.GetValueOrDefault(name) is null or "" && RecordFields.Of(targetType, name) is { } df)
                        mapped[name] = RecordValues.Default(df, v, invocation.UserName) is EntityJson.NotConvertible ? null : RecordValues.Default(df, v, invocation.UserName);

            foreach (var f in targetType.Fields.Where(f => f.Default is not null))
                if (mapped.GetValueOrDefault(f.Name) is null or "")
                {
                    var dv = RecordValues.Default(f, f.Default, invocation.UserName);
                    if (dv is not EntityJson.NotConvertible) mapped[f.Name] = dv;
                }

            foreach (var req in required)
                if (mapped.GetValueOrDefault(req) is null or "")
                    rowErrors.Add($"{req}: required");

            var idKey = StagedImportParser.BuildIdentityKey(mapped, identityFields);
            if (IdentityField(targetType) is { } idName && !string.IsNullOrEmpty(idKey))
                mapped[idName] = idKey;

            string classification;
            if (rowErrors.Count > 0)
            {
                classification = "Invalid";
                invalidCount++;
            }
            else if (!string.IsNullOrEmpty(idKey) && !seenInFile.Add(idKey))
            {
                classification = "DuplicateInFile";
                duplicateCount++;
            }
            else if (!string.IsNullOrEmpty(idKey) && existingKeys.Contains(idKey))
            {
                classification = "DuplicateExisting";
                duplicateCount++;
            }
            else
            {
                classification = "Valid";
                validCount++;
            }

            var stagedPayload = JsonSerializer.Serialize(mapped.ToDictionary(x => x.Key, x => RecordValues.Shown(x.Value), StringComparer.Ordinal), PemsJson.Options);
            var stagedRow = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["batchId"] = batchId,
                ["rowNumber"] = raw.RowNumber,
                ["identityKey"] = idKey,
                ["classification"] = classification,
                ["decision"] = classification == "Valid" ? "Include" : "Exclude",
                ["validationErrors"] = rowErrors.Count == 0 ? null : string.Join("; ", rowErrors),
                ["payloadJson"] = stagedPayload,
                ["previewTitle"] = StagedImportParser.FormatTemplate(previewTitleTpl, mapped),
                ["previewSubtitle"] = StagedImportParser.FormatTemplate(previewSubTpl, mapped),
            };
            await RecordCreateAction.InsertAsync(db, rowType, stagedRow, invocation.UserName, ct);
        }

        // Update summary counters on the batch row.
        await RecordDb.ExecuteAsync(db,
            $"UPDATE {RecordSql.Quoted(BatchRecordType)} SET [ValidRows] = @p0, [InvalidRows] = @p1, [DuplicateRows] = @p2, [ModifiedAtUtc] = SYSUTCDATETIME(), [ModifiedBy] = @p3 WHERE [Id] = @p4;",
            [validCount, invalidCount, duplicateCount, invocation.UserName, batchId], ct);

        var returned = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["id"] = batchId.ToString(CultureInfo.InvariantCulture),
            ["totalRows"] = rawRows.Count.ToString(CultureInfo.InvariantCulture),
            ["validRows"] = validCount.ToString(CultureInfo.InvariantCulture),
            ["invalidRows"] = invalidCount.ToString(CultureInfo.InvariantCulture),
            ["duplicateRows"] = duplicateCount.ToString(CultureInfo.InvariantCulture),
            ["sha256"] = sha256,
        };
        var redirect = EntityJson.Str(p["redirect"]);
        if (redirect is not null)
            foreach (var (k, v) in returned) redirect = redirect.Replace("{" + k + "}", Uri.EscapeDataString(v ?? ""), StringComparison.Ordinal);

        var message = DefaultTexts.Format("stagedImport.staged", rawRows.Count, validCount, invalidCount, duplicateCount);   // SCRUM-1279: the texts are in default-texts.json
        return ActionOutcome.Done(message, redirect, returned);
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
/// </summary>
public sealed class StagedImportCommitAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct) => StagedImportGate.MayAsync(scopes, invocation, ct);   // SCRUM-1283

    public const string HandlerKey = "record.import.commit";
    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "recordType", "batchField", "identityKey", "redirect" };

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) { errors.Add(new("", "required", "Def_Err_Required", "parameters is required.")); return errors; }
        foreach (var p in parameters) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a setting of {HandlerKey}."));
        RecordFields.CheckKey(parameters, errors);
        RecordFields.CheckNames(EntityJson.Names(parameters["identityKey"]), "/identityKey", errors);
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
        var registry = scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>();
        var targetType = await registry.GetAsync(EntityJson.Str(p["recordType"]), ct);
        var batchType = await registry.GetAsync(StagedImportStageAction.BatchRecordType, ct);
        var rowType = await registry.GetAsync(StagedImportStageAction.RowRecordType, ct);
        if (targetType is null || batchType is null || rowType is null)
            return ActionOutcome.Refused(Msg("Import record types are not available.", "نوع رکوردهای ایمپورت در دسترس نیستند."));

        if (!await StagedImportGate.MayWriteAsync(scope.ServiceProvider, targetType, invocation.Roles, ct))   // SCRUM-1283: the gate MayAsync asks
            return ActionOutcome.Refused(Msg("You do not have permission to commit this import.", "اجازه‌ی ثبت نهایی این ایمپورت را ندارید."));

        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var batchRows = await RecordDb.RowsAsync(db,
            $"SELECT [TargetRecordType], [Status], [CommittedRows] FROM {RecordSql.Quoted(StagedImportStageAction.BatchRecordType)} WHERE [Id] = @p0;",
            [batchId], ["targetRecordType", "status", "committedRows"], ct);
        var batch = batchRows.FirstOrDefault();
        if (batch is null)
            return ActionOutcome.Refused(Msg("Import batch was not found.", "دسته‌ی ایمپورت یافت نشد."));
        if (!string.Equals(batch.GetValueOrDefault("targetRecordType") as string, targetType.Key, StringComparison.Ordinal))
            return ActionOutcome.Refused(Msg("This batch belongs to a different register.", "این دسته متعلق به فهرست دیگری است."));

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

        var stagedRows = await RecordDb.RowsAsync(db,
            $"SELECT [Id], [IdentityKey], [PayloadJson] FROM {RecordSql.Quoted(StagedImportStageAction.RowRecordType)} WHERE [BatchId] = @p0 AND [Decision] = 'Include' AND [Classification] = 'Valid' AND [CommittedRecordId] IS NULL ORDER BY [RowNumber];",
            [batchId], ["id", "identityKey", "payloadJson"], ct);

        var identityFields = EntityJson.Names(p["identityKey"]);
        // SCRUM-1263: the committer writes every field the staged rows fill, so none may be a field the committer may not write
        if (stagedRows.Any(r => r["payloadJson"] is string pj && JsonNode.Parse(pj) is JsonObject po && StagedImportStageAction.Locked(targetType, po.Where(x => x.Value is not null).Select(x => (string?)x.Key), invocation.Roles)))
            return ActionOutcome.Refused(Msg("You may not fill some of the imported fields.", "اجازه‌ی پر کردن برخی از فیلدهای ایمپورت را ندارید."));
        var existingKeys = StagedImportStageAction.IdentityField(targetType) is { } identityName
            ? await StagedImportStageAction.LoadExistingKeysAsync(db, targetType, [identityName], new Dictionary<string, object?>(), ct)
            : await StagedImportStageAction.LoadExistingKeysAsync(db, targetType, identityFields, new Dictionary<string, object?>(), ct);

        int committed = 0, skipped = 0;
        var insertedRows = new List<Dictionary<string, object?>>();

        foreach (var sr in stagedRows)
        {
            var stagedId = Convert.ToInt32(sr["id"], CultureInfo.InvariantCulture);
            var idKey = sr["identityKey"] as string ?? "";
            if (idKey.Length > 0 && !existingKeys.Add(idKey))
            {
                skipped++;
                continue;
            }

            if (sr["payloadJson"] is not string json || JsonNode.Parse(json) is not JsonObject payload)
            {
                skipped++;
                continue;
            }

            var targetRow = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (name, node) in payload)
            {
                var field = RecordFields.Of(targetType, name);
                if (field is null) continue;
                var val = RecordValues.Convert(field, node?.ToString(), invocation.UserName);
                if (val is not EntityJson.NotConvertible) targetRow[field.Name] = val;
            }

            var settingsKeys = targetType.Fields.Select(f => f.Compute is null ? null : f.ComputeSettings).OfType<string>().ToList();
            var settings = settingsKeys.Count == 0 ? null : await RecordRules.SettingsAsync(scope.ServiceProvider, db, settingsKeys, ct);
            if (RecordComputed.Apply(targetType, targetRow, invocation.UserName, DateTime.Today, settings) is not null)
            {
                skipped++;
                continue;
            }
            if (await RecordRules.CheckAsync(scope.ServiceProvider, db, targetType, targetRow, null, invocation.UserName, ct) is not null)
            {
                skipped++;
                continue;
            }

            await RecordCreateAction.InsertAsync(db, targetType, targetRow, invocation.UserName, ct);
            var newId = Convert.ToInt32(targetRow["id"], CultureInfo.InvariantCulture);
            await RecordDb.ExecuteAsync(db,
                $"UPDATE {RecordSql.Quoted(StagedImportStageAction.RowRecordType)} SET [CommittedRecordId] = @p0, [ModifiedAtUtc] = SYSUTCDATETIME(), [ModifiedBy] = @p1 WHERE [Id] = @p2;",
                [newId, invocation.UserName, stagedId], ct);
            insertedRows.Add(targetRow);
            committed++;
        }

        if (insertedRows.Count > 0)
            await RecordRollups.RefreshAsync(scope.ServiceProvider, db, targetType, insertedRows, invocation.UserName, ct);

        await RecordDb.ExecuteAsync(db,
            $"UPDATE {RecordSql.Quoted(StagedImportStageAction.BatchRecordType)} SET [Status] = 'Committed', [CommittedRows] = @p0, [CommittedBy] = @p1, [CommittedAt] = SYSUTCDATETIME(), [ModifiedAtUtc] = SYSUTCDATETIME(), [ModifiedBy] = @p1 WHERE [Id] = @p2;",
            [committed, invocation.UserName, batchId], ct);

        var msg = DefaultTexts.Format("stagedImport.committed", committed, skipped);   // SCRUM-1279: the texts are in default-texts.json
        return ActionOutcome.Done(msg, FormatRedirect(p, batchId), new Dictionary<string, string?>
        {
            ["id"] = batchId.ToString(CultureInfo.InvariantCulture),
            ["committed"] = committed.ToString(CultureInfo.InvariantCulture),
            ["skipped"] = skipped.ToString(CultureInfo.InvariantCulture),
        });
    }

    private static string? FormatRedirect(JsonObject p, int batchId)
        => EntityJson.Str(p["redirect"])?.Replace("{id}", batchId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
}

/// <summary>
/// <c>record.import.discard</c> (SCRUM-1197): marks a staged (not yet committed) import batch as <c>Discarded</c>.
/// Committed batches are immutable and cannot be discarded.
/// </summary>
public sealed class StagedImportDiscardAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct) => StagedImportGate.MayAsync(scopes, invocation, ct);   // SCRUM-1283

    public const string HandlerKey = "record.import.discard";
    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "recordType", "batchField", "redirect" };

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) { errors.Add(new("", "required", "Def_Err_Required", "parameters is required.")); return errors; }
        foreach (var p in parameters) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a setting of {HandlerKey}."));
        RecordFields.CheckKey(parameters, errors);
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
        var registry = scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>();
        var targetType = await registry.GetAsync(EntityJson.Str(p["recordType"]), ct);
        var batchType = await registry.GetAsync(StagedImportStageAction.BatchRecordType, ct);
        if (targetType is null || batchType is null)
            return ActionOutcome.Refused(Msg("Import record types are not available.", "نوع رکوردهای ایمپورت در دسترس نیستند."));

        if (!await StagedImportGate.MayWriteAsync(scope.ServiceProvider, targetType, invocation.Roles, ct))   // SCRUM-1283: the gate MayAsync asks
            return ActionOutcome.Refused(Msg("You do not have permission to discard this import.", "اجازه‌ی لغو این ایمپورت را ندارید."));

        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var batchRows = await RecordDb.RowsAsync(db,
            $"SELECT [TargetRecordType], [Status], [CommittedRows] FROM {RecordSql.Quoted(StagedImportStageAction.BatchRecordType)} WHERE [Id] = @p0;",
            [batchId], ["targetRecordType", "status", "committedRows"], ct);
        var batch = batchRows.FirstOrDefault();
        if (batch is null)
            return ActionOutcome.Refused(Msg("Import batch was not found.", "دسته‌ی ایمپورت یافت نشد."));
        if (!string.Equals(batch.GetValueOrDefault("targetRecordType") as string, targetType.Key, StringComparison.Ordinal))
            return ActionOutcome.Refused(Msg("This batch belongs to a different register.", "این دسته متعلق به فهرست دیگری است."));
        if (string.Equals(batch.GetValueOrDefault("status") as string, "Committed", StringComparison.OrdinalIgnoreCase))
            return ActionOutcome.Refused(Msg("A committed batch is immutable and cannot be discarded.", "دسته‌ی ثبت‌نهایی‌شده تغییرناپذیر است و قابل لغو نیست."));

        await RecordDb.ExecuteAsync(db,
            $"UPDATE {RecordSql.Quoted(StagedImportStageAction.BatchRecordType)} SET [Status] = 'Discarded', [ModifiedAtUtc] = SYSUTCDATETIME(), [ModifiedBy] = @p0 WHERE [Id] = @p1;",
            [invocation.UserName, batchId], ct);

        var redirect = EntityJson.Str(p["redirect"])?.Replace("{id}", batchId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        return ActionOutcome.Done(Msg("Import batch discarded.", "دسته‌ی ایمپورت لغو شد."), redirect, new Dictionary<string, string?> { ["id"] = batchId.ToString(CultureInfo.InvariantCulture) });
    }
}

/// <summary>
/// SCRUM-1283: the rights check of the staged import actions, asked by their runs (stage, commit, discard) and by <see cref="IAccessGate{TRequest}.MayAsync"/>: the create right of the record type the
/// rows are imported into (its write roles and its create permission).
/// </summary>
public static class StagedImportGate
{
    public static Task<bool> MayWriteAsync(IServiceProvider services, RecordType target, IReadOnlyCollection<string> roles, CancellationToken ct)
        => RecordAccess.CanWriteAsync(services, target, target.CreatePermission, roles, ct);

    /// <summary>True when the parameters name no record type (refused for the definition, not the user).</summary>
    public static async Task<bool> MayAsync(IServiceScopeFactory scopes, ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var target = await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(invocation.Parameters?["recordType"]), ct);
        return target is null || await MayWriteAsync(scope.ServiceProvider, target, invocation.Roles, ct);
    }
}
