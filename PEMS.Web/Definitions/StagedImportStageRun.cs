using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Imports;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// One stage of a file (SCRUM-1305): its rows are read, classified and checked, then the file is stored and the batch and its rows are written; with <c>commit.auto</c> they are committed at once.
/// Each part answers a refusal, or null to go on; nothing is stored before the last check.
/// </summary>
internal sealed class StagedImportStageRun(IServiceProvider services, ActionInvocation invocation, JsonObject p, string fileField, RecordType target, IReadOnlyDictionary<string, RecordType> groupTypes,
    StagedImportReader.Options reading, StagedImportTextRows.Spec? textRows, CancellationToken ct)
{
    private readonly PEMSDbContext _db = services.GetRequiredService<PEMSDbContext>();
    private readonly RecordTypeRegistry _registry = services.GetRequiredService<RecordTypeRegistry>();
    private readonly StagedImportCommit.Options _options = StagedImportCommit.Options.From(p);
    private readonly Dictionary<string, object?> _context = new(StringComparer.Ordinal);   // the fields the form gives to every row
    private StagedImportReader.Result _read = new([], [], [], null, null);
    private List<StagedImportClassifier.SourceRow> _source = [];
    private IReadOnlyList<ImportStepError> _parseErrors = [];
    private List<StagedImportClassifier.ClassifiedRow> _rows = [];
    private StagedImportChildren.Result? _children;

    public async Task<ActionOutcome> RunAsync(byte[] bytes, string extension, string fileName)
        => await ReadAsync(bytes, extension) ?? ReadContext() ?? await ClassifyAsync() ?? await WriteAsync(bytes, fileName);

    private ActionOutcome? Refused(TranslatableText? refusal) => refusal is null ? null : ActionOutcome.Refused(fileField, refusal);

    private async Task<ActionOutcome?> ReadAsync(byte[] bytes, string extension)
    {
        if (textRows is not null)
        {
            var text = await StagedImportTextRows.TextAsync(services.GetServices<PEMS.Application.AI.Parser.ITextExtractor>(), bytes, ct);
            _source = StagedImportTextRows.Rows(textRows, text).Take(reading.MaxRows).ToList();
            if (_source.Count == 0) return Refused(Msg("Nothing was found in the text of the file.", "چیزی در متن فایل پیدا نشد."));
        }
        else
        {
            using var stream = new MemoryStream(bytes, writable: false);
            _read = StagedImportReader.Read(stream, extension, reading);
            if (_read.Refused) return Refused(_read.Refusal!);
            _source = _read.Rows.Select(r => new StagedImportClassifier.SourceRow(r.Sheet, r.RowNumber, r.Values.ToDictionary(v => v.Key, v => (string?)v.Value, StringComparer.Ordinal), r.Groups)).ToList();
        }
        // SCRUM-1305: a parse step may replace the rows (repeated column blocks into child rows)
        var (parsed, refusal) = await HookAsync("parse", () => _source.Select((r, i) => new ImportStepRow(i + 1, r.Sheet, r.RowNumber, r.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal))));
        if (refusal is not null) return Refused(refusal);
        if (parsed?.Rows is { } replaced)
            _source = replaced.Select(r => new StagedImportClassifier.SourceRow(r.Sheet ?? "", r.SourceRowNumber,
                r.Values.ToDictionary(v => v.Key, v => v.Value is null ? null : EntityJson.Show(v.Value), StringComparer.Ordinal))).ToList();
        _parseErrors = parsed?.Errors ?? [];
        return _source.Count > 0 ? null : Refused(Msg("The uploaded file contains no data rows.", "فایل بارگذاری‌شده هیچ ردیف داده‌ای ندارد."));
    }

    /// <summary>Runs the named step of the profile for a hook; nothing when it has none.</summary>
    private async Task<(ImportStepResult? Result, TranslatableText? Refusal)> HookAsync(string hook, Func<IEnumerable<ImportStepRow>> rows)
        => EntityJson.Str((p["hooks"] as JsonObject)?[hook]) is not { } step ? (null, null)
            : await StagedImportSteps.RunAsync(services, step, new ImportStepCall(hook, target.Key, 0, rows().ToList(), p, _options.Flush, invocation.UserName, invocation.Roles, invocation.Culture, services), ct);

    /// <summary>The fields of the upload form that go into every row (e.g. listVersionId).</summary>
    private ActionOutcome? ReadContext()
    {
        var required = target.Fields.Where(f => f.Required && f.Numbering is null).Select(f => f.Name).Concat(EntityJson.Names(p["required"])).ToHashSet(StringComparer.Ordinal);
        foreach (var (posted, name) in p["contextMap"] as JsonObject ?? [])
        {
            if (RecordFields.Of(target, EntityJson.Str(name)) is not { } field) continue;
            var value = RecordValues.Convert(field, invocation.Values.GetValueOrDefault(posted), invocation.UserName);
            if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(posted, Msg("The selected value is not valid.", "مقدار انتخاب‌شده معتبر نیست."));
            if (value is null or "" && required.Contains(field.Name)) return ActionOutcome.Refused(posted, Msg("This field is required.", "این فیلد الزامی است."));
            _context[field.Name] = value;
        }
        return null;
    }

    private async Task<ActionOutcome?> ClassifyAsync()
    {
        if (reading.Groups.Any(g => groupTypes.TryGetValue(g.Name, out var type) && StagedImportStageAction.Locked(type, g.Fields.SelectMany(f => f.Also.Append(f.Name)), invocation.Roles)))
            return ActionOutcome.Refused(StagedImportStageAction.LockedFields);
        var (lookups, lookupRefusal) = await StagedImportStageAction.LookupsAsync(services, _db, _registry, target, groupTypes, p, _context, invocation.Roles, ct);
        if (lookupRefusal is not null) return ActionOutcome.Refused(lookupRefusal);
        var existing = await StagedImportStageAction.ExistingAsync(_db, target, p, _context, ct);

        // SCRUM-1350: the keys the lines name by several texts (find), before the rows are classified; then what the checks and the rule set of the profile refuse of the good rows
        (_source, var notFound, var findRefusal) = await StagedImportRuns.FindAsync(services, p, _source, invocation, ct);
        if (findRefusal is not null) return ActionOutcome.Refused(findRefusal);
        var parseErrors = _parseErrors.ToLookup(e => e.SourceRowNumber);
        _rows = StagedImportClassifier.Classify(target, p, _source, new StagedImportClassifier.Data(_context, lookups, existing, invocation.UserName, groupTypes)).Rows
            .Select(r => StagedImportRuns.WithFound(StagedImportStageAction.WithErrors(r, parseErrors[r.SourceRowNumber], p), notFound, p)).ToList();
        Mark(StagedImportRelations.LineErrors(p, _rows, existing.Values));   // SCRUM-1111 (ERP finish B3): the lines that name another line of the file
        var (problems, checkRefusal) = await StagedImportRuns.ProblemsAsync(services, _db, target, p, _rows, invocation, ct);
        if (checkRefusal is not null) return ActionOutcome.Refused(checkRefusal);
        Mark(problems);
        // SCRUM-1305: a validate step's errors make their rows error rows
        var (validated, refusal) = await HookAsync("validate", () => _rows.Select((r, i) => new ImportStepRow(i + 1, r.Sheet, r.SourceRowNumber, r.Values, r.TargetRecordId)));
        if (refusal is not null) return Refused(refusal);
        Mark(validated?.Errors ?? []);
        // SCRUM-1111 (ERP finish B3): what the commit would refuse or write about the saved child of a line is told now
        _children = await StagedImportChildren.ReadAsync(services, _db, p, groupTypes, _rows, invocation.UserName, ct);
        if (_children is null) return null;
        Mark(_children.Errors);
        _rows = _rows.Select((r, i) => StagedImportChildren.Written(r, i, _children, p)).ToList();
        return null;
    }

    /// <summary>The rows with errors, by their 1-based position, become error rows.</summary>
    private void Mark(IReadOnlyList<ImportStepError> errors)
    {
        if (errors.Count == 0) return;
        var byRow = errors.ToLookup(e => e.StagedRowId);
        _rows = _rows.Select((r, i) => StagedImportStageAction.WithErrors(r, byRow[i + 1], p)).ToList();
    }

    /// <summary>Stores the uploaded file as it came, writes the batch and its rows, and answers with the counts.</summary>
    private async Task<ActionOutcome> WriteAsync(byte[] bytes, string fileName)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        var fileKey = await services.GetRequiredService<IFileStorageService>().SaveAsync(EntityJson.Str(p["folder"]) ?? "staged-imports", fileName, stream);
        var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var counts = StagedImportCommit.Counts.Of(_rows);
        var unknown = _read.Sheets.Where(s => s.UnrecognisedColumns.Count > 0).Select(s => s.Name + ": " + string.Join(", ", s.UnrecognisedColumns)).ToList();
        var batch = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["profileKey"] = StagedImportProfile.BatchKey(p, target.Key),   // SCRUM-1305: the profile (the stage action's own key) when given, else the target as before
            ["targetRecordType"] = target.Key,
            ["mappingVersion"] = EntityJson.Str(p["mappingVersion"]) ?? "v1",
            ["parentRecordId"] = EntityJson.Str(p["parentField"]) is { } parent && int.TryParse(invocation.Values.GetValueOrDefault(parent), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null,
            ["fileName"] = fileName,
            ["fileKey"] = fileKey,
            ["fileSha256"] = sha256,
            ["fileSizeBytes"] = bytes.Length,
            ["status"] = "Staged",
            ["totalRows"] = _rows.Count,
            ["validRows"] = counts.Valid,
            ["invalidRows"] = counts.Invalid,
            ["duplicateRows"] = counts.Duplicate,
            ["conflictRows"] = counts.Conflict,
            ["unresolvedRows"] = counts.Unresolved,
            ["committedRows"] = 0,
            ["sheetName"] = Cut(string.Join(", ", _read.Sheets.Select(s => s.Name)), 200),
            ["headerWarnings"] = unknown.Count > 0 ? string.Join("\n", unknown) : null,
            ["notes"] = invocation.Values.GetValueOrDefault(EntityJson.Str(p["notesField"]) ?? "notes"),
        };
        await RecordWrites.InsertAsync(_db, (await _registry.GetAsync(StagedImportStageAction.BatchRecordType, ct))!, batch, invocation.UserName, ct);
        var batchId = Convert.ToInt32(batch["id"], CultureInfo.InvariantCulture);
        await RecordWrites.InsertWorkRowsAsync(_db, (await _registry.GetAsync(StagedImportStageAction.RowRecordType, ct))!, StagedRows(batchId), invocation.UserName, ct);

        static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
        var returned = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["id"] = Text(batchId), ["totalRows"] = Text(_rows.Count), ["validRows"] = Text(counts.Valid), ["invalidRows"] = Text(counts.Invalid), ["duplicateRows"] = Text(counts.Duplicate), ["sha256"] = sha256,
        };
        var redirect = EntityJson.Str(p["redirect"]);
        foreach (var (name, value) in returned) redirect = redirect?.Replace("{" + name + "}", Uri.EscapeDataString(value ?? ""), StringComparison.Ordinal);
        if (!_options.Auto) return ActionOutcome.Done(DefaultTexts.Format("stagedImport.staged", _rows.Count, counts.Valid, counts.Invalid, counts.Duplicate), redirect, returned);   // SCRUM-1279: the texts are in default-texts.json
        // SCRUM-1305: a direct import (Import Center): the staged rows are committed at once, and the answer counts them (ImportCenterOperations)
        var result = await new StagedImportCommitRun(services, target, batchId, p, invocation, ct).RunAsync(null);
        return result.Refusal is { } refused ? ActionOutcome.Refused(refused) : ActionOutcome.Done(StagedImportCommit.DirectMessage(_rows, counts, result), redirect, returned);
    }

    private static string? Cut(string? text, int max) => text is null || text.Length <= max ? text : text[..max];

    private List<Dictionary<string, object?>> StagedRows(int batchId)
    {
        var splitField = EntityJson.Str((p["split"] as JsonObject)?["field"]);
        var english = CultureInfo.GetCultureInfo("en");
        var kept = StagedImportUse.Kept.From(p["cells"] as JsonObject, _read);   // SCRUM-1250 (ERP round 1): the filled cells of each line, when the profile keeps them
        var textsOf = _source.GroupBy(r => (r.Sheet, r.RowNumber)).ToDictionary(g => g.Key, g => g.First().Values);   // SCRUM-1350: the texts of the file for {field:text} of a preview
        var tally = StagedImportChildren.TallyOf(p);
        return _rows.Select((row, index) =>
        {
            var texts = textsOf.GetValueOrDefault((row.Sheet, row.SourceRowNumber));
            var payload = StagedImportCommit.PayloadOf(row);
            if (kept?.Of(row.Sheet, row.SourceRowNumber) is { } cells) payload[StagedImportUse.CellsKey] = cells;
            return new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["batchId"] = batchId,
                ["rowNumber"] = row.SourceRowNumber,
                ["identityKey"] = row.IdentityKey,
                ["classification"] = Cut(row.Status, 30),
                ["decision"] = row.Include && textRows is not { Include: false } ? StagedImportCommit.Include : "Exclude",
                ["validationErrors"] = row.ErrorText(english),
                ["payloadJson"] = JsonSerializer.Serialize(payload, PemsJson.Options),
                ["previewTitle"] = StagedImportRuns.Preview(EntityJson.Str(p["previewTitle"]), p, row.Values, texts),
                ["previewSubtitle"] = StagedImportRuns.Preview(EntityJson.Str(p["previewSubtitle"]), p, row.Values, texts),
                // SCRUM-1305: the v2 row fields (the review shows and filters by them)
                ["level"] = row.Level,
                ["rowStatus"] = Cut(row.Status, 40),
                ["rowAction"] = Cut(row.Action, 30),
                ["sourceRowNumber"] = row.SourceRowNumber,
                ["sheetName"] = Cut(row.Sheet, 100),
                ["targetRecordId"] = row.TargetRecordId,
                ["replaceExisting"] = false,
                ["groupKey"] = _options.GroupBy is { } groupBy && row.Values.GetValueOrDefault(groupBy) is { } group ? Cut(EntityJson.Show(RecordValues.Shown(group)), 200)
                    : tally is not null && row.Level != StagedImportClassifier.Levels.Error ? _children?.Effects.GetValueOrDefault((index, tally)) : null,
                ["resolvedJson"] = StagedImportCommit.ResolvedJson(row, splitField),
            };
        }).ToList();
    }
}
