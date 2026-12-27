using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore.Storage;
using PEMS.Application.Imports;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// One commit of a staged batch: it follows the plan of <see cref="StagedImportCommit.Plan"/> step by step in one transaction. Each row goes through the write
/// pipeline of a form (<see cref="RecordWrites"/>), with the rows its lookups make, its links, its child rows and its posting; a refusal of any part undoes the
/// whole row (or its group, or everything, as the profile says). The staged rows are marked and the parents refreshed once, before the commit step and the
/// update of the batch.
/// </summary>
internal sealed partial class StagedImportCommitRun(IServiceProvider services, RecordType target, int batchId, JsonObject p, ActionInvocation invocation,
    CancellationToken ct)
{
    private static readonly string[] StagedNames = ["id", "rowNumber", "identityKey", "payloadJson", "decision", "classification", "level", "rowStatus",
        "resolvedJson", "replaceExisting", "targetRecordId", "groupKey", "sourceRowNumber"];
    private static string Rows => RecordSql.Quoted(StagedImportStageAction.RowRecordType);

    private readonly PEMSDbContext _db = services.GetRequiredService<PEMSDbContext>();
    private readonly RecordTypeRegistry _registry = services.GetRequiredService<RecordTypeRegistry>();
    private readonly string? _user = invocation.UserName;
    private readonly StagedImportCommit.Options _options = StagedImportCommit.Options.From(p);
    private readonly JsonObject? _lookups = p["lookups"] as JsonObject, _groups = p["groups"] as JsonObject, _post = p["post"] as JsonObject,
        _taken = p["taken"] as JsonObject;
    // rows made (or found) for a row before it is written, their key into one of its fields
    private readonly List<JsonObject> _links = Objects(p["links"]).ToList();
    private readonly string? _splitField = Str((p["split"] as JsonObject)?["field"]);
    private readonly StagedImportRuns.Run? _action = StagedImportRuns.ActionOf(p);   // the rows are posted to an action in place of written to the target
    private readonly bool _uses = StagedImportUse.Uses(p);   // a line is committed against the record that is there
    private readonly StagedImportEntities _entities = new(services.GetRequiredService<PEMSDbContext>(), services.GetRequiredService<EntityCatalog>());
    private readonly StagedImportCommit.Unit _total = new(null);
    private readonly Dictionary<string, int> _usedIds = new(StringComparer.Ordinal);   // the record of each key, the ones this commit makes too

    private Dictionary<int, Row> _rows = [];
    private HashSet<string> _keys = [];   // the identity keys the target holds now
    private IReadOnlyDictionary<string, RecordType> _groupTypes = new Dictionary<string, RecordType>();
    private StagedImportFill.Run? _fill;
    private ModelFlow? _flow;
    private StagedImportCommit.Unit _unit = new(null);
    private int _unitMark;   // the lookup rows made before the open unit: a unit rolled back takes the ones it made out of the caches
    private bool _finished, _done;

    /// <summary>A staged row the plan writes: its id, its identity key, its line in the file and its stored values.</summary>
    private sealed record Row(int Id, string Key, int Line, JsonObject? Payload, string? Resolved, IReadOnlyDictionary<string, object?> Stored)
    {
        public static Row Of(IReadOnlyDictionary<string, object?> r, RecordType target)
            => new(Number(r["id"]), r["identityKey"] as string ?? "", Number(r["sourceRowNumber"] ?? r["rowNumber"]),
            r["payloadJson"] is string json && JsonNode.Parse(json) is JsonObject kept ? target.Renamed(kept) : null, r["resolvedJson"] as string, r);
    }

    private static int Number(object? value) => Convert.ToInt32(value, CultureInfo.InvariantCulture);

    private IDbContextTransaction Transaction => _db.Database.CurrentTransaction!;

    /// <summary>
    /// Commits the planned rows. When it opened the transaction and the commit step found row errors, the transaction is undone first and the errors are then
    /// written on their rows.
    /// </summary>
    public async Task<StagedImportCommit.Result> RunAsync(StagedImportCommit.Selection? selection)
    {
        var owned = _db.Database.CurrentTransaction is null;
        var result = await RecordTransaction.RunAsync(_db, () => FollowAsync(selection), _ => _done, ct);
        if (owned && result.StepErrors.Count > 0)
        {
            await StampErrorsAsync("ValidationErrors", "en", result.StepErrors);
            if (await PersianErrorsAsync()) await StampErrorsAsync("ValidationErrorsFa", "fa", result.StepErrors);
        }
        return result;
    }

    /// <summary>Whether the staged rows keep the errors in Persian too (a customer's own definition may not have the field yet).</summary>
    private async Task<bool> PersianErrorsAsync()
        => (await _registry.GetAsync(StagedImportStageAction.RowRecordType, ct))?.Field("validationErrorsFa") is not null;

    /// <summary>Writes the last error of each row in one language on the row.</summary>
    private Task StampErrorsAsync(string column, string language, IReadOnlyList<ImportStepError> errors)
    {
        string Text(ImportStepError e)
            => (e.Field is null ? "" : (RecordFields.Of(target, e.Field)?.Named(language) ?? e.Field) + ": ") + (language == "fa" ? e.Fa : e.En);
        return StampAsync($"[Level] = 'Error', [{column}] = w.[value]", errors.GroupBy(e => e.StagedRowId, Text).ToDictionary(g => g.Key, g => g.Last()));
    }

    /// <summary>One statement for many staged rows of the batch: <c>w.[value]</c> is the value of each, by its id.</summary>
    private Task StampAsync<T>(string set, IReadOnlyDictionary<int, T> values)
        => RecordDb.ExecuteAsync(_db,
            $"UPDATE r SET {set}, [UpdatedAtUtc] = SYSUTCDATETIME(), [UpdatedBy] = @p1 FROM {Rows} r JOIN OPENJSON(@p0) w ON r.[Id] = CAST(w.[key] AS int) "
                + "WHERE r.[BatchId] = @p2;",
            [JsonSerializer.Serialize(values), _user, batchId], ct);

    private async Task<StagedImportCommit.Result> FollowAsync(StagedImportCommit.Selection? selection)
    {
        // the batch is held first: a second commit of it waits here and then reads that it is done
        if (await RecordDb.ScalarAsync(_db,
            $"SELECT [Status] FROM {RecordSql.Quoted(StagedImportStageAction.BatchRecordType)} WITH (UPDLOCK) WHERE [Id] = @p0;", [batchId],
            ct) is "Committed" or "Discarded")
            return StagedImportCommit.Result.Refused(Msg("This batch was closed by another request in the meantime; "
                + "nothing was written.", "این دسته در همین فاصله با درخواست دیگری بسته شد؛ چیزی ثبت نشد."));
        var staged = await RecordDb.RowsAsync(_db,
            $"SELECT {string.Join(", ", StagedNames.Select(n => "[" + n + "]"))} FROM {Rows} WHERE [BatchId] = @p0 AND [CommittedRecordId] IS NULL ORDER BY "
                + "[RowNumber], [Id];",
            [batchId], StagedNames, ct);
        var plan = StagedImportCommit.Plan(staged.Select(StagedImportCommit.StagedRow.FromStaged).ToList(), _options, selection);
        if (plan.Refusal is { } planRefusal) return StagedImportCommit.Result.Refused(planRefusal);
        var planned = plan.Steps.Select(s => s.RowId).OfType<int>().ToHashSet();
        _rows = staged.Where(r => planned.Contains(Number(r["id"]))).Select(r => Row.Of(r, target)).ToDictionary(r => r.Id);
        if (await PrepareAsync(plan) is { } refusal) return StagedImportCommit.Result.Refused(refusal);

        _unit = _total;
        foreach (var step in plan.Steps)
            if (await StepAsync(step, plan.UndoAllOnRefusal) is { } refused) return refused;
        _done = true;
        return new(_total.Created, _total.Updated, _total.Skipped, _total.Refused, _total.Reasons, null, []);
    }

    /// <summary>The rights of the committer over the planned rows, then what the writes need; a refusal when the commit may not start.</summary>
    private async Task<TranslatableText?> PrepareAsync(StagedImportCommit.Planned plan)
    {
        // the committer writes every field the staged rows fill, so none may be a field the committer may not write
        if (_rows.Values.Any(r => r.Payload is { } payload
            && StagedImportStageAction.Locked(target, payload.Where(x => x.Value is not null).Select(x => (string?)x.Key), invocation.Roles)))
            return StagedImportStageAction.LockedFields;
        // changing existing rows needs the target's edit right, unless the profile names the commit permission (G5)
        if (plan.Steps.Any(s => s.Kind == StagedImportCommit.Steps.Update) && StagedImportProfile.Permission(p, StagedImportGate.Commit) is null
            && !await RecordAccess.CanWriteAsync(services, target, target.EditPermission, invocation.Roles, ct))
            return Msg("You do not have permission to change the existing rows of this register.", "اجازه‌ی تغییر ردیف‌های موجود این فهرست را ندارید.");

        // a commit re-checks the live target, never the staging snapshot (parity 17), keyed the way the stage keyed the staged rows: the stored identity field,
        // else the profile's identityKey
        if (StagedImportStageAction.IdentityField(target) is { } identity)
            _keys = (await RecordDb.RowsAsync(_db, $"SELECT {RecordSql.Column(target, identity)} FROM {RecordSql.Quoted(target.Key)};", [], [identity], ct))
                .Select(r => r[identity] as string).Where(k => !string.IsNullOrEmpty(k)).Select(k => k!).ToHashSet(StringComparer.Ordinal);
        else
        {
            var live = await StagedImportStageAction.ExistingAsync(_db, target, p, new Dictionary<string, object?>(), ct);
            _keys = live.Keys.ToHashSet(StringComparer.Ordinal);
            if (_uses) foreach (var (key, row) in live) _usedIds[key] = row.Id;
        }
        _flow = await ModelFlows.ForAsync(services, target, ct);   // a model with a workflow starts its rows in the initial status, as a form does
        _fill = StagedImportFill.Run.From(p[StagedImportFill.Property], _entities);   // the values a new record takes from the rows it points to
        (_groupTypes, var groupRefusal) = await StagedImportStageAction.GroupTypesAsync(_registry, p, ct);
        return groupRefusal;
    }

    // ---- the steps of the plan

    private async Task<StagedImportCommit.Result?> StepAsync(StagedImportCommit.Step step, bool undoAll)
    {
        switch (step.Kind)
        {
            case StagedImportCommit.Steps.Unit:
                await CloseAsync();
                _unit = new StagedImportCommit.Unit("imp" + step.Unit);
                await Transaction.CreateSavepointAsync(_unit.Savepoint!, ct);
                _unitMark = _entities.Mark;
                return null;
            case StagedImportCommit.Steps.Create or StagedImportCommit.Steps.Update:
                return await RowAsync(step, undoAll) is { } refused ? StagedImportCommit.Result.Refused(refused) : null;
            case StagedImportCommit.Steps.Batch:
                await CloseAsync();
                if (await LinesAsync() is { } notLinked) return StagedImportCommit.Result.Refused(notLinked);
                await FinishAsync();
                await BatchAsync();
                return null;
            default:
                return null;
        }
    }

    /// <summary>Writes one row; its refusal is counted, undoes its group, or (all or nothing) is returned and undoes everything.</summary>
    private async Task<TranslatableText?> RowAsync(StagedImportCommit.Step step, bool undoAll)
    {
        _unit.Rows++;
        if (_unit.Failed) return null;
        var row = _rows[step.RowId!.Value];
        if ((step.Kind == StagedImportCommit.Steps.Create ? await CreateAsync(row, step.ParentRowId)
            : await UpdateAsync(row, RecordLookups.Id(row.Stored["targetRecordId"]))) is not { } reason) return null;
        reason = StagedImportCommit.RowReason(row.Stored, reason);
        if (undoAll) return reason;
        if (_unit.Savepoint is not null) await UndoUnitAsync(reason);
        else
        {
            _unit.Refused++;
            _unit.Reasons.Add(reason);
        }
        return null;
    }

    /// <summary>A group is committed whole or not at all.</summary>
    private async Task UndoUnitAsync(TranslatableText reason)
    {
        await Transaction.RollbackToSavepointAsync(_unit.Savepoint!, ct);
        _entities.Forget(_unitMark);
        _unit.Failed = true;
        _unit.Reason = reason;
    }

    /// <summary>The end of a unit; The rows of a group that wait for the action of the profile are posted to it together, and a refusal undoes the
    /// group.</summary>
    private async Task CloseAsync()
    {
        if (_unit.Waiting.Count > 0 && !_unit.Failed && await ActAsync(_unit.Waiting) is { } refused)
            await UndoUnitAsync(StagedImportCommit.RowReason(_rows[_unit.Waiting[0].StagedId].Stored, refused));
        _total.Close(_unit, _keys);
        _unit = _total;
    }

    /// <summary>The fields that name another line of the file, now that every line is written.</summary>
    private async Task<TranslatableText?> LinesAsync()
    {
        foreach (var (id, field, text) in _total.Lines)
        {
            if (await StagedImportRelations.LineIdAsync(_db, target, _lookups, field, text, ct) is not { } named)
                return Msg($"{field}: '{text}' was not written, so nothing was committed.", $"{field}: «{text}» ثبت نشد؛ پس چیزی ثبت نهایی نشد.");
            if (await RecordFields.RowAsync(_db, target, id, ct) is not { } current) continue;
            if (await RecordWrites.UpdateAsync(services, _db, target, id, current, new(StringComparer.Ordinal) { [field] = named }, _user, ct) is { } refused)
                return StagedImportRuns.Reason(refused);
        }
        return null;
    }

    /// <summary>Once, after the last row: the staged rows get the id of the record they wrote, and the parents of the new and changed rows are
    /// refreshed.</summary>
    private async Task FinishAsync()
    {
        if (_finished) return;
        _finished = true;
        if (_total.Ids.Count > 0) await StampAsync("[CommittedRecordId] = CAST(w.[value] AS int)", _total.Ids);
        if (_total.Written.Count > 0) await RecordRollups.RefreshAsync(services, _db, target, _total.Written, _user, ct);
    }

    /// <summary>The batch with its counts and its audit row; it stays InReview while a partial commit leaves rows that are neither committed nor rejected
    /// (MRS).</summary>
    private async Task BatchAsync()
    {
        var pending = _options.Partial && await StagedImportAction.PendingAsync(_db, batchId, ct);
        var batchType = (await _registry.GetAsync(StagedImportStageAction.BatchRecordType, ct))!;   // the actions refuse without it
        await RecordAudit.UpdateAsync(_db, batchType,
            "[Status] = @p0, [CommittedRows] = ISNULL([CommittedRows], 0) + @p1, [CreatedRows] = ISNULL([CreatedRows], 0) + @p2, [UpdatedRows] = "
                + "ISNULL([UpdatedRows], 0) + @p3, "
            + "[SkippedRows] = ISNULL([SkippedRows], 0) + @p4, [CommittedBy] = @p5, [CommittedAt] = SYSUTCDATETIME(), [UpdatedAtUtc] = SYSUTCDATETIME(), "
                + "[UpdatedBy] = @p5", "[Id] = @p6",
            [pending ? StagedImportCommit.InReview
                : "Committed", _total.Created + _total.Updated, _total.Created, _total.Updated, _total.Skipped + _total.Refused, _user, batchId],
            new[] { "status", "committedRows", "createdRows", "updatedRows", "skippedRows", "committedBy", "committedAt" }.ToDictionary(n => n,
                _ => (object?)RecordAudit.AsStored, StringComparer.Ordinal),
            _user, ct);
    }

    // ---- the values of a row

    private Dictionary<string, object?> Converted(JsonObject values, RecordType type)
    {
        var converted = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, node) in values)
            if (RecordFields.Of(type, name) is { } field
                && (node is null ? null : RecordValues.Convert(field, node.ToString(),
                _user)) is var value and not EntityJson.NotConvertible) converted[field.Name] = value;
        return converted;
    }

    private static string? Text(JsonObject from, string name) => from[name] is JsonValue v && v.GetValueKind() != JsonValueKind.Null ? v.ToString() : null;

    /// <summary>The value of the record about to be written, else the text of the staged line.</summary>
    private static object? Filled(IReadOnlyDictionary<string, object?> row, JsonObject payload, string name)
        => row.GetValueOrDefault(name) is { } own and not "" ? own : Text(payload, name);
}
