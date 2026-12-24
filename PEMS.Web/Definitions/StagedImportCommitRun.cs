using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore.Storage;
using PEMS.Application.Imports;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// One commit of a staged batch (SCRUM-1305): it follows the plan of <see cref="StagedImportCommit.Plan"/> step by step in one transaction. Each row goes through the write pipeline of a form
/// (<see cref="RecordWrites"/>), with the rows its lookups make, its links, its child rows and its posting; a refusal of any part undoes the whole row (or its group, or everything, as the
/// profile says). The staged rows are marked and the parents refreshed once, before the commit step and the update of the batch.
/// </summary>
internal sealed class StagedImportCommitRun(IServiceProvider services, RecordType target, int batchId, JsonObject p, ActionInvocation invocation, CancellationToken ct)
{
    private static readonly string[] StagedNames = ["id", "rowNumber", "identityKey", "payloadJson", "decision", "classification", "level", "rowStatus", "resolvedJson", "replaceExisting", "targetRecordId", "groupKey", "sourceRowNumber"];
    private static string Rows => RecordSql.Quoted(StagedImportStageAction.RowRecordType);

    private readonly PEMSDbContext _db = services.GetRequiredService<PEMSDbContext>();
    private readonly RecordTypeRegistry _registry = services.GetRequiredService<RecordTypeRegistry>();
    private readonly string? _user = invocation.UserName;
    private readonly StagedImportCommit.Options _options = StagedImportCommit.Options.From(p);
    private readonly JsonObject? _lookups = p["lookups"] as JsonObject, _groups = p["groups"] as JsonObject, _post = p["post"] as JsonObject, _taken = p["taken"] as JsonObject;
    private readonly List<JsonObject> _links = Objects(p["links"]);   // SCRUM-1250 (wave 2, MDR): rows made (or found) for a row before it is written, their key into one of its fields
    private readonly string? _splitField = EntityJson.Str((p["split"] as JsonObject)?["field"]);
    private readonly StagedImportRuns.Run? _action = StagedImportRuns.ActionOf(p);   // SCRUM-1350: the rows are posted to an action in place of written to the target
    private readonly bool _uses = StagedImportUse.Uses(p);   // SCRUM-1250 (ERP round 1): a line is committed against the record that is there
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
        public static Row Of(IReadOnlyDictionary<string, object?> r) => new(Number(r["id"]), r["identityKey"] as string ?? "", Number(r["sourceRowNumber"] ?? r["rowNumber"]),
            r["payloadJson"] is string json ? JsonNode.Parse(json) as JsonObject : null, r["resolvedJson"] as string, r);
    }

    private static int Number(object? value) => Convert.ToInt32(value, CultureInfo.InvariantCulture);

    private static List<JsonObject> Objects(JsonNode? list) => (list as JsonArray ?? []).OfType<JsonObject>().ToList();

    private IDbContextTransaction Transaction => _db.Database.CurrentTransaction!;

    /// <summary>
    /// Commits the planned rows. When it opened the transaction and the commit step found row errors, the transaction is undone first and the errors are then written on their rows.
    /// </summary>
    public async Task<StagedImportCommit.Result> RunAsync(StagedImportCommit.Selection? selection)
    {
        var owned = _db.Database.CurrentTransaction is null;
        var result = await RecordTransaction.RunAsync(_db, () => FollowAsync(selection), _ => _done, ct);
        if (owned && result.StepErrors.Count > 0)
            await StampAsync("[Level] = 'Error', [ValidationErrors] = w.[value]",
                result.StepErrors.GroupBy(e => e.StagedRowId, e => (e.Field is null ? "" : e.Field + ": ") + e.En).ToDictionary(g => g.Key, g => g.Last()));
        return result;
    }

    /// <summary>One statement for many staged rows of the batch: <c>w.[value]</c> is the value of each, by its id.</summary>
    private Task StampAsync<T>(string set, IReadOnlyDictionary<int, T> values)
        => RecordDb.ExecuteAsync(_db,
            $"UPDATE r SET {set}, [UpdatedAtUtc] = SYSUTCDATETIME(), [UpdatedBy] = @p1 FROM {Rows} r JOIN OPENJSON(@p0) w ON r.[Id] = CAST(w.[key] AS int) WHERE r.[BatchId] = @p2;",
            [JsonSerializer.Serialize(values), _user, batchId], ct);

    private async Task<StagedImportCommit.Result> FollowAsync(StagedImportCommit.Selection? selection)
    {
        // the batch is held first: a second commit of it waits here and then reads that it is done
        if (await RecordDb.ScalarAsync(_db, $"SELECT [Status] FROM {RecordSql.Quoted(StagedImportStageAction.BatchRecordType)} WITH (UPDLOCK) WHERE [Id] = @p0;", [batchId], ct) is "Committed" or "Discarded")
            return StagedImportCommit.Result.Refused(Msg("This batch was closed by another request in the meantime; nothing was written.", "این دسته در همین فاصله با درخواست دیگری بسته شد؛ چیزی ثبت نشد."));
        var staged = await RecordDb.RowsAsync(_db,
            $"SELECT {string.Join(", ", StagedNames.Select(n => "[" + n + "]"))} FROM {Rows} WHERE [BatchId] = @p0 AND [CommittedRecordId] IS NULL ORDER BY [RowNumber], [Id];",
            [batchId], StagedNames, ct);
        var plan = StagedImportCommit.Plan(staged.Select(StagedImportCommit.StagedRow.FromStaged).ToList(), _options, selection);
        if (plan.Refusal is { } planRefusal) return StagedImportCommit.Result.Refused(planRefusal);
        var planned = plan.Steps.Select(s => s.RowId).OfType<int>().ToHashSet();
        _rows = staged.Where(r => planned.Contains(Number(r["id"]))).Select(Row.Of).ToDictionary(r => r.Id);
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
        // SCRUM-1263: the committer writes every field the staged rows fill, so none may be a field the committer may not write
        if (_rows.Values.Any(r => r.Payload is { } payload && StagedImportStageAction.Locked(target, payload.Where(x => x.Value is not null).Select(x => (string?)x.Key), invocation.Roles)))
            return StagedImportStageAction.LockedFields;
        // SCRUM-1305: changing existing rows needs the target's edit right, unless the profile names the commit permission (G5)
        if (plan.Steps.Any(s => s.Kind == StagedImportCommit.Steps.Update) && StagedImportProfile.Permission(p, StagedImportGate.Commit) is null
            && !await RecordAccess.CanWriteAsync(services, target, target.EditPermission, invocation.Roles, ct))
            return Msg("You do not have permission to change the existing rows of this register.", "اجازه‌ی تغییر ردیف‌های موجود این فهرست را ندارید.");

        // a commit re-checks the live target, never the staging snapshot (parity 17), keyed the way the stage keyed the staged rows: the stored identity field, else the profile's identityKey
        if (StagedImportStageAction.IdentityField(target) is { } identity)
            _keys = (await RecordDb.RowsAsync(_db, $"SELECT {RecordSql.Column(target, identity)} FROM {RecordSql.Quoted(target.Key)};", [], [identity], ct))
                .Select(r => r[identity] as string).Where(k => !string.IsNullOrEmpty(k)).Select(k => k!).ToHashSet(StringComparer.Ordinal);
        else
        {
            var live = await StagedImportStageAction.ExistingAsync(_db, target, p, new Dictionary<string, object?>(), ct);
            _keys = live.Keys.ToHashSet(StringComparer.Ordinal);
            if (_uses) foreach (var (key, row) in live) _usedIds[key] = row.Id;
        }
        _flow = await ModelFlows.ForAsync(services, target, ct);   // SCRUM-1305 (IA6): a model with a workflow starts its rows in the initial status, as a form does
        _fill = StagedImportFill.Run.From(p[StagedImportFill.Property], _entities);   // SCRUM-1350 (ERP round 1): the values a new record takes from the rows it points to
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
            case StagedImportCommit.Steps.Hook:
                await CloseAsync();
                await FinishAsync();
                var (hooked, refusal) = await StagedImportSteps.RunAsync(services, _options.Hook!,
                    new ImportStepCall("commit", target.Key, batchId, _total.Committed, p, _options.Flush, _user, invocation.Roles, invocation.Culture, services), ct);
                if (refusal is not null) return StagedImportCommit.Result.Refused(refusal);
                return hooked!.Errors.Count == 0 ? null : StagedImportCommit.Result.Refused(
                    Msg("The commit step found errors in some rows; nothing was committed.", "گام ثبت نهایی در برخی ردیف‌ها خطا یافت؛ چیزی ثبت نشد."), hooked.Errors);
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
        if ((step.Kind == StagedImportCommit.Steps.Create ? await CreateAsync(row, step.ParentRowId) : await UpdateAsync(row, RecordLookups.Id(row.Stored["targetRecordId"]))) is not { } reason) return null;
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

    /// <summary>The end of a unit; SCRUM-1350: the rows of a group that wait for the action of the profile are posted to it together, and a refusal undoes the group.</summary>
    private async Task CloseAsync()
    {
        if (_unit.Waiting.Count > 0 && !_unit.Failed && await ActAsync(_unit.Waiting) is { } refused)
            await UndoUnitAsync(StagedImportCommit.RowReason(_rows[_unit.Waiting[0].StagedId].Stored, refused));
        _total.Close(_unit, _keys);
        _unit = _total;
    }

    /// <summary>SCRUM-1111: the fields that name another line of the file, now that every line is written.</summary>
    private async Task<TranslatableText?> LinesAsync()
    {
        foreach (var (id, field, text) in _total.Lines)
        {
            if (await StagedImportRelations.LineIdAsync(_db, target, _lookups, field, text, ct) is not { } named)
                return Msg($"{field}: '{text}' was not written, so nothing was committed.", $"{field}: «{text}» ثبت نشد؛ پس چیزی ثبت نهایی نشد.");
            if (await RecordFields.RowAsync(_db, target, id, ct) is not { } current) continue;
            if (await RecordWrites.UpdateAsync(services, _db, target, id, current, new(StringComparer.Ordinal) { [field] = named }, _user, ct) is { } refused) return StagedImportRuns.Reason(refused);
        }
        return null;
    }

    /// <summary>Once, after the last row: the staged rows get the id of the record they wrote, and SCRUM-35 the parents of the new and changed rows are refreshed.</summary>
    private async Task FinishAsync()
    {
        if (_finished) return;
        _finished = true;
        if (_total.Ids.Count > 0) await StampAsync("[CommittedRecordId] = CAST(w.[value] AS int)", _total.Ids);
        if (_total.Written.Count > 0) await RecordRollups.RefreshAsync(services, _db, target, _total.Written, _user, ct);
    }

    /// <summary>The batch with its counts and its audit row; it stays InReview while a partial commit leaves rows that are neither committed nor rejected (MRS).</summary>
    private async Task BatchAsync()
    {
        var pending = _options.Partial && await StagedImportAction.PendingAsync(_db, batchId, ct);
        var batchType = (await _registry.GetAsync(StagedImportStageAction.BatchRecordType, ct))!;   // the actions refuse without it
        await RecordAudit.UpdateAsync(_db, batchType,
            "[Status] = @p0, [CommittedRows] = ISNULL([CommittedRows], 0) + @p1, [CreatedRows] = ISNULL([CreatedRows], 0) + @p2, [UpdatedRows] = ISNULL([UpdatedRows], 0) + @p3, "
            + "[SkippedRows] = ISNULL([SkippedRows], 0) + @p4, [CommittedBy] = @p5, [CommittedAt] = SYSUTCDATETIME(), [UpdatedAtUtc] = SYSUTCDATETIME(), [UpdatedBy] = @p5", "[Id] = @p6",
            [pending ? StagedImportCommit.InReview : "Committed", _total.Created + _total.Updated, _total.Created, _total.Updated, _total.Skipped + _total.Refused, _user, batchId],
            new[] { "status", "committedRows", "createdRows", "updatedRows", "skippedRows", "committedBy", "committedAt" }.ToDictionary(n => n, _ => (object?)RecordAudit.AsStored, StringComparer.Ordinal),
            _user, ct);
    }

    // ---- one row

    private async Task<TranslatableText?> CreateAsync(Row row, int? parentRowId)
    {
        if (row.Key.Length > 0 && _keys.Contains(row.Key))   // written to the target since staging
        {
            if (_usedIds.TryGetValue(row.Key, out var used)) return await UpdateAsync(row, used);   // existing mode use: the line is committed against that record
            _unit.Skipped++;
            return null;
        }
        if (row.Payload is not { } payload)
        {
            _unit.Skipped++;
            return null;
        }
        if (_action is not null)   // SCRUM-1350: the action writes the row; a group waits for its last row
        {
            var waiting = new StagedImportRuns.Waiting(row.Id, row.Key, row.Line, payload);
            if (_unit.Savepoint is null) return await WholeAsync(row, true, () => ActAsync([waiting]));
            _unit.Waiting.Add(waiting);
            return null;
        }
        var values = Converted(payload, target);
        var (creates, lines) = StagedImportRelations.Split(_lookups, StagedImportCommit.StagedRow.CreatesOf(row.Resolved));
        return await WholeAsync(row, creates is not null, async () =>
        {
            if (await EnsureAsync(target, _lookups, creates, values, null) is { } notEnsured) return notEnsured;
            var linked = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (await RowLinksAsync(payload, values, linked) is { } notLinked) return notLinked;
            foreach (var (field, key) in linked) values[field] = key;
            await ParentAsync(row, parentRowId, values);
            await StagedImportUse.TakenAsync(_db, target, _taken, values, n => n == StagedImportUse.StagedId ? row.Id : Filled(values, payload, n), ct);
            if (_fill is not null && await _fill.ApplyAsync(target, values, _user, ct) is { } notFilled) return notFilled;
            // SCRUM-1305 (IA6): the record write pipeline of a form (defaults, compute, required, rules, unique, numbering, history), in this commit's transaction; the rollups once at the end
            if (await RecordWrites.CreateRowAsync(services, _db, target, values, _user, invocation.Roles, null, _flow, StagedImportRuns.RuleSet(p), rollups: false, ct) is { } refused) return StagedImportRuns.Reason(refused);
            var id = Number(values["id"]);
            if (await WriteGroupsAsync(payload, id, values, update: false) is { } notWritten) return notWritten;
            if (await PostAsync(row, payload, id, values) is { } notPosted) return notPosted;
            Written(row, id, values, lines);
            Held(row.Key);
            if (_uses && row.Key.Length > 0) _usedIds[row.Key] = id;
            _unit.Created++;
            _unit.Written.Add(values);
            return null;
        });
    }

    /// <summary>Commits a line against the record <paramref name="recordId"/>: the one of its key the commit found, else the one the stage matched; a record that is gone since staging is skipped.</summary>
    private async Task<TranslatableText?> UpdateAsync(Row row, int? recordId)
    {
        if (recordId is not { } id || await RecordFields.RowAsync(_db, target, id, ct) is not { } current)
        {
            _unit.Skipped++;
            return null;
        }
        // existing mode use: nothing of the record changes and no lookup row is made for it; the line only posts against it
        var changes = _uses ? new Dictionary<string, object?>(StringComparer.Ordinal) : Converted(StagedImportCommit.StagedRow.ChangesOf(row.Resolved), target);
        changes.Remove("id");
        if (StagedImportConfirm.Overtaken(p, row.Stored["replaceExisting"] is true, changes, current))
        {
            _unit.Skipped++;   // SCRUM-1086: the record got another value since the stage, and nobody confirmed to replace it
            return null;
        }
        var (creates, lines) = StagedImportRelations.Split(_lookups, _uses ? null : StagedImportCommit.StagedRow.CreatesOf(row.Resolved));
        var merged = new Dictionary<string, object?>(current, StringComparer.Ordinal);
        foreach (var (name, value) in changes) merged[name] = value;
        return await WholeAsync(row, creates is not null, async () =>
        {
            if (await EnsureAsync(target, _lookups, creates, merged, null) is { } notEnsured) return notEnsured;
            var linked = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (row.Payload is not null && await RowLinksAsync(row.Payload, merged, linked) is { } notLinked) return notLinked;
            foreach (var (field, key) in linked)
                if (!Equals(merged.GetValueOrDefault(field), key)) changes[field] = merged[field] = key;
            foreach (var name in creates?.Keys ?? []) if (merged.TryGetValue(name, out var made)) changes[name] = made;
            // SCRUM-1305 (IA6): the update pipeline of a form (required of the changed fields, compute, rules, unique, rollups), in this commit's transaction
            if (changes.Count > 0 && await RecordWrites.UpdateAsync(services, _db, target, id, current, changes, _user, ct) is { } refused) return StagedImportRuns.Reason(refused);
            if (row.Payload is not null && (await WriteGroupsAsync(row.Payload, id, merged, update: true) ?? await PostAsync(row, row.Payload, id, merged)) is { } notWritten) return notWritten;
            Written(row, id, merged, lines);
            _unit.Updated++;
            return null;
        });
    }

    /// <summary>A row that makes other rows (a lookup's row, links, child rows, a posting) is written after a savepoint, so a refusal of any part undoes the whole row and the rows it made.</summary>
    private async Task<TranslatableText?> WholeAsync(Row row, bool makesRows, Func<Task<TranslatableText?>> write)
    {
        if (!makesRows && _groups is null && _links.Count == 0 && _post is null) return await write();
        var savepoint = "row" + row.Id.ToString(CultureInfo.InvariantCulture);
        var mark = _entities.Mark;
        await Transaction.CreateSavepointAsync(savepoint, ct);
        if (await write() is not { } refused) return null;
        await Transaction.RollbackToSavepointAsync(savepoint, ct);
        _entities.Forget(mark);
        return refused;
    }

    private void Written(Row row, int id, IReadOnlyDictionary<string, object?> values, IReadOnlyDictionary<string, string> lines)
    {
        _unit.Lines.AddRange(lines.Select(l => (id, l.Key, l.Value)));
        _unit.Ids[row.Id] = id;
        _unit.Committed.Add(new ImportStepRow(row.Id, null, row.Line, values, id));
    }

    private void Held(string key)
    {
        if (key.Length == 0) return;
        _keys.Add(key);
        _unit.Keys.Add(key);
    }

    /// <summary>SCRUM-1350: runs the action of the profile for one row or one group; a refusal leaves the undo to the caller.</summary>
    private async Task<TranslatableText?> ActAsync(IReadOnlyList<StagedImportRuns.Waiting> rows)
    {
        var (id, done, refused) = await StagedImportRuns.RunAsync(services, _action!, _options.Mode == StagedImportCommit.Group ? _options.GroupBy : null, rows, invocation, ct);
        if (refused is not null) return refused;
        foreach (var row in rows)
        {
            Written(_rows[row.StagedId], id, Converted(row.Payload, target), new Dictionary<string, string>());
            Held(row.Key);
        }
        _unit.Created += done;
        _unit.Skipped += rows.Count - done;
        return null;
    }

    /// <summary>Two passes (FL): a child gets the new id of its parent, else the existing parent by its code.</summary>
    private async Task ParentAsync(Row row, int? parentRowId, Dictionary<string, object?> values)
    {
        if (_options.ParentKey is not { } link || RecordFields.Of(target, link) is null || StagedImportCommit.StagedRow.FromStaged(row.Stored).ParentKey is not { } code) return;
        if (parentRowId is { } parent && (_unit.Ids.TryGetValue(parent, out var id) || _total.Ids.TryGetValue(parent, out id))) values[link] = id;
        else values[link] = _splitField is null ? null : await RecordDb.ScalarAsync(_db,
            $"SELECT TOP 1 {RecordSql.Sys(target, "id")} FROM {RecordSql.Quoted(target.Key)} WHERE {RecordSql.Column(target, _splitField)} = @p0 ORDER BY {RecordSql.Sys(target, "id")};", [code], ct);
    }

    /// <summary>SCRUM-1250 (ERP round 1): the posting of a committed line (profile post): record = the written or used record, posted = the staged values, the batch and the staged line.</summary>
    private async Task<TranslatableText?> PostAsync(Row row, JsonObject payload, int recordId, IReadOnlyDictionary<string, object?> record)
        => _post is not null && await RecordPosting.RunAsync(services, _db, _post, target, recordId, record, invocation with { Values = StagedImportUse.Posted(payload, batchId, row.Id) }, ct) is { } refused
            ? StagedImportRuns.Reason(refused) : null;

    // ---- the values of a row

    private Dictionary<string, object?> Converted(JsonObject values, RecordType type)
    {
        var converted = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, node) in values)
            if (RecordFields.Of(type, name) is { } field && (node is null ? null : RecordValues.Convert(field, node.ToString(), _user)) is var value and not EntityJson.NotConvertible) converted[field.Name] = value;
        return converted;
    }

    private static string? Text(JsonObject from, string name) => from[name] is JsonValue v && v.GetValueKind() != JsonValueKind.Null ? v.ToString() : null;

    /// <summary>The value of the record about to be written, else the text of the staged line.</summary>
    private static object? Filled(IReadOnlyDictionary<string, object?> row, JsonObject payload, string name) => row.GetValueOrDefault(name) is { } own and not "" ? own : Text(payload, name);

    /// <summary>
    /// SCRUM-1250 (E1-b): the rows the lookups of a row create when they find none; the new keys go into the row's values. A lookup whose new row names another new lookup ({vendor} of a purchase
    /// order) comes after it: the order does not depend on how the definition store keeps the keys.
    /// </summary>
    private async Task<TranslatableText?> EnsureAsync(RecordType type, JsonObject? specs, IReadOnlyDictionary<string, string>? creates, Dictionary<string, object?> values, Func<string, object?>? outer)
    {
        if (creates is not { Count: > 0 } || specs is null) return null;
        foreach (var name in StagedImportEntities.Order(specs, creates.Keys))
        {
            if (specs[name] is not JsonObject spec || !creates.TryGetValue(name, out var text) || type.Field(name) is not { } field) continue;
            var (id, refusal) = await _entities.EnsureAsync(field, spec, text, n => values.TryGetValue(n, out var v) ? v : outer?.Invoke(n), ct);
            if (refusal is not null) return refusal;
            if (id is not null) values[field.Name] = id;
        }
        return null;
    }

    // ---- the child rows and the links of a row

    /// <summary>SCRUM-1250 (E1-a): the child rows of a staged row, written after it: replaced (an update deletes the old ones first), their own lookups created, their links made.</summary>
    private async Task<TranslatableText?> WriteGroupsAsync(JsonObject payload, int parentId, IReadOnlyDictionary<string, object?> parent, bool update)
    {
        foreach (var (name, node) in _groups ?? [])
        {
            if (node is not JsonObject group) continue;
            var blocks = Objects((payload[StagedImportGroups.Marker] as JsonObject)?[name]);
            var refused = group["recordType"] is null ? await WritePlainAsync(group, blocks, parentId, parent)
                : _groupTypes.TryGetValue(name, out var type) && EntityJson.Str(group["link"]) is { } link ? await WriteChildrenAsync(group, blocks, type, link, parentId, parent, update) : null;
            if (refused is not null) return refused;
        }
        return null;
    }

    private async Task<TranslatableText?> WriteChildrenAsync(JsonObject group, List<JsonObject> blocks, RecordType type, string link, int parentId, IReadOnlyDictionary<string, object?> parent, bool update)
    {
        if (update && On(group["replace"]))
            await RecordDb.ExecuteAsync(_db, $"DELETE FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, link)} = @p0;", [parentId], ct);
        var flow = await ModelFlows.ForAsync(services, type, ct);
        object? Outer(string n) => n == "parent.id" ? parentId : parent.GetValueOrDefault(n);
        // SCRUM-1111 (ERP finish B3): the saved child of the line's record is updated, or refuses another one; the unique rules are asked for every written child
        var rules = group["uniqueRows"] is JsonArray unique ? new JsonObject { ["unique"] = unique.DeepClone() } : null;
        var saved = update && group["existing"] is JsonObject existing ? await StagedImportRelations.SavedChildrenAsync(services, _db, type, link, parentId, existing, _user, ct) : [];
        foreach (var block in blocks)
        {
            var values = Converted(block, type);
            values[link] = parentId;
            var creates = (block["$creates"] as JsonObject)?.ToDictionary(x => x.Key, x => EntityJson.Str(x.Value) ?? "", StringComparer.Ordinal);
            if (await EnsureAsync(type, group["lookups"] as JsonObject, creates, values, Outer) is { } notEnsured) return notEnsured;
            if (saved.Count > 0)
            {
                if (await UpdateChildAsync((JsonObject)group["existing"]!, saved, type, values, rules) is { } notUpdated) return notUpdated;
                continue;
            }
            foreach (var (name, given) in group["onCreate"] as JsonObject ?? [])
                if (values.GetValueOrDefault(name) is null or "" && type.Field(name) is { } field
                    && RecordValues.Convert(field, EntityJson.Show(RecordValues.Shown(StagedImportTemplates.Expand(EntityJson.Str(given) ?? given?.ToJsonString() ?? "", Outer))), _user) is var value and not EntityJson.NotConvertible)
                    values[field.Name] = value;
            if (await RecordWrites.CreateRowAsync(services, _db, type, values, _user, invocation.Roles, null, flow, rules, rollups: false, ct) is { } refused) return StagedImportRuns.Reason(refused);
            foreach (var made in Objects(group["links"]))
                if ((await _entities.LinkAsync(made, n => values.TryGetValue(n, out var v) ? v : Outer(n), ct)).Refusal is { } notLinked) return notLinked;
        }
        return null;
    }

    private async Task<TranslatableText?> UpdateChildAsync(JsonObject existing, List<Dictionary<string, object?>> saved, RecordType type, Dictionary<string, object?> values, JsonObject? rules)
    {
        if (saved.Count > 1 || StagedImportRelations.ChildChanges(existing, saved[0], values) is not { } changes)
            return StagedImportRelations.Refused(new JsonArray(new JsonObject { ["when"] = "true", ["message"] = existing["message"]?.DeepClone() }), ("values", values)) ?? Msg("The record already has another row.", "این رکورد ردیف دیگری دارد.");
        return changes.Count > 0 && await RecordWrites.UpdateAsync(services, _db, type, Number(saved[0][RecordSql.SystemName(type, "id")]), saved[0], changes, _user, ct, rules) is { } refused ? StagedImportRuns.Reason(refused) : null;
    }

    /// <summary>What the links of one block or row have made so far: the key of each name, whether it made a new row, and the row each link made for the block before.</summary>
    private sealed record Made(Dictionary<string, int> Keys, Dictionary<string, bool> New, Dictionary<int, int> Before)
    {
        public static Made Start(Dictionary<int, int>? before = null) => new(new(StringComparer.Ordinal), new(StringComparer.Ordinal), before ?? []);
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, MDR): the link <paramref name="at"/> (<c>{ entity, name, only, ifMade, when, unique, values, chain }</c>) of a row or a block: made only when it applies, its key kept
    /// under <c>name</c> for the links after it; <c>chain</c> names the property of the row made before it (by the same link) that takes the new key.
    /// </summary>
    private async Task<TranslatableText?> LinkAsync(JsonObject link, int at, Func<string, object?> token, bool isLast, Made made)
    {
        if (!StagedImportCommitAction.LinkApplies(link, isLast, made.New)) return null;
        var result = await _entities.LinkAsync(link, n => made.Keys.TryGetValue(n, out var key) ? key : token(n), ct);
        if (result.Refusal is not null) return result.Refusal;
        if (result.Id is not { } id) return null;
        if (EntityJson.Str(link["name"]) is { } name)
        {
            made.Keys[name] = id;
            made.New[name] = result.Made;
        }
        if (result.Made && EntityJson.Str(link["chain"]) is { } chain && made.Before.TryGetValue(at, out var earlier)
            && await _entities.SetAsync(EntityJson.Str(link["entity"])!, earlier, chain, id, ct) is { } notChained) return notChained;
        made.Before[at] = id;
        return null;
    }

    /// <summary>A group without a record type: for each block, its links in order (a revision, the transmittal, the workflow rows), the blocks of one row in the order of the file.</summary>
    private async Task<TranslatableText?> WritePlainAsync(JsonObject group, List<JsonObject> blocks, int parentId, IReadOnlyDictionary<string, object?> parent)
    {
        var before = new Dictionary<int, int>();
        var links = Objects(group["links"]);
        // a name of the block (a field or a derived value) that the block has no value for is empty: it never falls through to the field of the row of the same name
        var own = Objects(group["fields"]).Concat(Objects(group["derive"])).Select(x => EntityJson.Str(x["field"])).ToHashSet(StringComparer.Ordinal);
        JsonObject? previous = null;
        foreach (var block in blocks)
        {
            var prior = previous;
            object? Token(string n)
            {
                if (n == "parent.id") return parentId;
                if (n.StartsWith("previous.", StringComparison.Ordinal)) return EntityJson.Str(prior?[n["previous.".Length..]]);
                return Text(block, n) ?? (own.Contains(n) ? null : parent.GetValueOrDefault(n));
            }
            var made = Made.Start(before);
            for (var i = 0; i < links.Count; i++)
                if (await LinkAsync(links[i], i, Token, On(block["$last"]), made) is { } refused) return refused;
            previous = block;
        }
        return null;
    }

    /// <summary>SCRUM-1250 (wave 2, MDR): the links of the profile that come before the row: the requisition a document refers to, made when there is none; the key goes into the field named by <c>into</c>.</summary>
    private async Task<TranslatableText?> RowLinksAsync(JsonObject payload, IReadOnlyDictionary<string, object?> row, Dictionary<string, object?> into)
    {
        var made = Made.Start();
        for (var i = 0; i < _links.Count; i++)
        {
            if (await LinkAsync(_links[i], i, n => Filled(row, payload, n), true, made) is { } refused) return refused;
            if (EntityJson.Str(_links[i]["into"]) is { } field && EntityJson.Str(_links[i]["name"]) is { } name && made.Keys.TryGetValue(name, out var key)) into[field] = key;
        }
        return null;
    }
}
