using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore.Storage;
using PEMS.Application.Imports;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>Writing one staged row: a new record, a changed one, an action, and the parent it belongs to.</summary>
internal sealed partial class StagedImportCommitRun
{
    // ---- one row

    private async Task<TranslatableText?> CreateAsync(Row row, int? parentRowId)
    {
        if (row.Key.Length > 0 && _keys.Contains(row.Key))   // written to the target since staging
        {
            // existing mode use: the line is committed against that record
            if (_usedIds.TryGetValue(row.Key, out var used)) return await UpdateAsync(row, used);
            _unit.Skipped++;
            return null;
        }
        if (row.Payload is not { } payload)
        {
            _unit.Skipped++;
            return null;
        }
        if (_action is not null)   // the action writes the row; a group waits for its last row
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
            // the record write pipeline of a form (defaults, compute, required, rules, unique, numbering, history), in this commit's transaction; the rollups
            // once at the end
            if (await RecordWrites.CreateRowAsync(services, _db, target, values, _user, invocation.Roles, null, _flow, StagedImportRuns.RuleSet(p),
                rollups: false, ct) is { } refused) return StagedImportRuns.Reason(refused);
            var id = Number(values["id"]);
            if (await WriteGroupsAsync(payload, id, values, update: false) is { } notWritten) return notWritten;
            if (await PostAsync(row, payload, id, values) is { } notPosted) return notPosted;
            Written(row, id, lines);
            Held(row.Key);
            if (_uses && row.Key.Length > 0) _usedIds[row.Key] = id;
            _unit.Created++;
            _unit.Written.Add(values);
            return null;
        });
    }

    /// <summary>Commits a line against the record <paramref name="recordId"/>: the one of its key the commit found, else the one the stage matched; a record
    /// that is gone since staging is skipped.</summary>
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
        if (StagedImportConfirm.Overtaken(p, row.Stored["replace-existing"] is true, changes, current))
        {
            _unit.Skipped++;   // the record got another value since the stage, and nobody confirmed to replace it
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
            // the update pipeline of a form (required of the changed fields, compute, rules, unique, rollups), in this commit's transaction
            if (changes.Count > 0 && await RecordWrites.UpdateAsync(services, _db, target, id, current, changes, _user, ct) is { } refused)
                return StagedImportRuns.Reason(refused);
            if (row.Payload is not null && (await WriteGroupsAsync(row.Payload, id, merged, update: true)
                ?? await PostAsync(row, row.Payload, id, merged)) is { } notWritten) return notWritten;
            Written(row, id, lines);
            _unit.Updated++;
            return null;
        });
    }

    /// <summary>A row that makes other rows (a lookup's row, links, child rows, a posting) is written after a savepoint, so a refusal of any part undoes the
    /// whole row and the rows it made.</summary>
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

    private void Written(Row row, int id, IReadOnlyDictionary<string, string> lines)
    {
        _unit.Lines.AddRange(lines.Select(l => (id, l.Key, l.Value)));
        _unit.Ids[row.Id] = id;
    }

    private void Held(string key)
    {
        if (key.Length == 0) return;
        _keys.Add(key);
        _unit.Keys.Add(key);
    }

    /// <summary>Runs the action of the profile for one row or one group; a refusal leaves the undo to the caller.</summary>
    private async Task<TranslatableText?> ActAsync(IReadOnlyList<StagedImportRuns.Waiting> rows)
    {
        var (id, done, refused) = await StagedImportRuns.RunAsync(services, _action!, _options.Mode == StagedImportCommit.Group ? _options.GroupBy
            : null, rows, invocation, ct);
        if (refused is not null) return refused;
        foreach (var row in rows)
        {
            Written(_rows[row.StagedId], id, new Dictionary<string, string>());
            Held(row.Key);
        }
        _unit.Created += done;
        _unit.Skipped += rows.Count - done;
        return null;
    }

    /// <summary>Two passes (FL): a child gets the new id of its parent, else the existing parent by its code.</summary>
    private async Task ParentAsync(Row row, int? parentRowId, Dictionary<string, object?> values)
    {
        if (_options.ParentKey is not { } link || RecordFields.Of(target, link) is null
            || StagedImportCommit.StagedRow.FromStaged(row.Stored).ParentKey is not { } code) return;
        if (parentRowId is { } parent && (_unit.Ids.TryGetValue(parent, out var id) || _total.Ids.TryGetValue(parent, out id))) values[link] = id;
        else values[link] = _splitField is null ? null : await RecordDb.ScalarAsync(_db,
            $"SELECT TOP 1 {RecordSql.Column(target, "id")} FROM {RecordSql.Quoted(target.Key)} WHERE {RecordSql.Column(target, _splitField)} = @p0 ORDER BY "
                + $"{RecordSql.Column(target, "id")};", [code], ct);
    }

    /// <summary>The posting of a committed line (profile post): record = the written or used record, posted = the staged values, the batch and the staged
    /// line.</summary>
    private async Task<TranslatableText?> PostAsync(Row row, JsonObject payload, int recordId, IReadOnlyDictionary<string, object?> record)
        => _post is not null && await RecordPosting.RunAsync(services, _db, _post, target, recordId, record,
            invocation with { Values = StagedImportUse.Posted(payload, batchId, row.Id) }, ct) is { } refused
            ? StagedImportRuns.Reason(refused) : null;
}
