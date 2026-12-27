using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Initialization;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>Undoing a published change set: each definition goes back to the version before it.</summary>
public sealed partial class ChangeSetService
{
    // ------------------------------------------------------------------ undo

    /// <summary>
    /// Publishes again the version each definition of a published set had before it; a definition the set published first is published no more; a model keeps
    /// the fields the set added as retired (hidden) fields, so no column and no data is lost; A type the set changed changes back with its values. Refused when
    /// a definition was published again after the set or has an open draft.
    /// </summary>
    public async Task<ChangeSetOutcome> UndoAsync(int id, string actor, CancellationToken ct = default)
    {
        var set = await ChangeSetTables.GetAsync(db, id, ct);
        if (set is null) return Missing;
        if (set.Status != ChangeSetStatus.Published)
            return ChangeSetOutcome.Refused("Only a published change set can be undone.", "فقط بستهٔ منتشرشده را می‌توان برگرداند.");
        var items = (await ChangeSetTables.ItemsAsync(db, id, ct)).Where(i => i.Status is ChangeSetItemStatus.Published or ChangeSetItemStatus.Retired)
            .OrderByDescending(i => ChangeSetTables.Order(i.Kind)).ToList();
        if (items.Count == 0) return ChangeSetOutcome.Refused("The change set published nothing to undo.", "این بسته چیزی منتشر نکرده که برگردانده شود.");

        var steps = new List<UndoStep>();
        var refusals = new List<ChangeSetText>();
        var ids = await ChangeSetTables.DefinitionsOfAsync(db, items, ct);
        foreach (var item in items)
        {
            var (step, refusal) = await UndoStepAsync(item, ids, ct);
            if (step is not null) steps.Add(step);
            if (refusal is not null) refusals.Add(refusal);
        }
        if (refusals.Count > 0)
            return new ChangeSetOutcome(false, new(string.Join(" ", refusals.Select(r => r.En)), string.Join(" ", refusals.Select(r => r.Fa))));

        var note = $"Undo of change set {id}";
        var failure = await InTransactionAsync(id, actor, async (scope, rolledBack, changed) =>
        {
            scope.Undoing = true;
            foreach (var step in steps)
            {
                var (item, defId, _, previous) = step;
                var mine = previous is null ? null : await definitions.GetVersionAsync(defId, item.Version, ct);
                if (await GoBackAsync(step, actor, note, ct) is { } refused) return refused;
                if (ScopeRefusal(scope) is { } failed) return failed;
                // what the undo changes back (a definition that is published no more has nothing to apply)
                if (mine is { Success: true } && await PublishedAsync(defId, ct) is { } now)
                    changed.AddRange(DefinitionMembers.Changed(item.Kind, item.Key, mine.Value!.PayloadJson, now));
            }
            var modules = steps.Where(s => s.Item.Kind == SlugKinds.Model).Select(s => s.Item.Module).Distinct(StringComparer.Ordinal).ToList();
            if (await ApplySchemaAsync(id, modules, actor, rolledBack, "undone", ct) is { } notApplied) return notApplied;
            return await ChangeSetTables.SetStatusAsync(db, id, [ChangeSetStatus.Published], ChangeSetStatus.Undone, actor, ct) ? null : Moved;
        }, ct);
        return failure ?? ChangeSetOutcome.Done(ChangeSetText.Of("changeSet.undone"));
    }

    /// <summary>The undo of one item, or why it cannot be undone: it is gone, was published again after the set, or has an open draft.</summary>
    private async Task<(UndoStep? Step, ChangeSetText? Refusal)> UndoStepAsync(ChangeSetItem item, Dictionary<(string Kind, string Key), int> ids,
        CancellationToken ct)
    {
        if (!ids.TryGetValue((item.Kind, item.Key), out var defId) || await definitions.GetAsync(defId, ct) is not { Success: true } detail)
            return (null, new($"{item.Reference} no longer exists.", $"{item.Reference} دیگر وجود ندارد."));
        var summary = detail.Value!.Summary;
        if (summary.PublishedVersion != item.Version)
            return (null, ChangeSetText.Of("changeSet.versionMoved", item.Reference, summary.PublishedVersion?.ToString() ?? "-", item.Version));
        if (summary.HasDraft)
            return (null, new($"{item.Reference} has an open draft; "
                + "publish or discard it first.", $"{item.Reference} پیش‌نویس باز دارد؛ نخست آن را منتشر کنید یا کنار بگذارید."));
        var previous = detail.Value.Versions.Where(v => v.Number < item.Version && v.PublishedAtUtc is not null)
            .OrderByDescending(v => v.PublishedAtUtc).ThenByDescending(v => v.Number).Select(v => (int?)v.Number).FirstOrDefault();
        return (new(item, defId, summary.Revision, previous), null);
    }

    /// <summary>One definition goes back to its version before the set, or is published no more when it had none; the refusal, or null.</summary>
    private async Task<ChangeSetOutcome?> GoBackAsync(UndoStep step, string actor, string note, CancellationToken ct)
    {
        var (item, defId, revision, previous) = step;
        if (previous is not { } back)
            return await ChangeSetTables.UnpublishAsync(db, cache, item.Kind, item.Key, actor, ct) ? null
                : ChangeSetOutcome.Refused(
                    $"{item.Reference} could not be taken out of the published set.", $"{item.Reference} از تعریف‌های منتشرشده بیرون برده نشد.");
        if (item.Kind == SlugKinds.Model) return await UndoModelAsync(item, defId, revision, back, actor, note, ct);
        return Refusal(item, await definitions.RollbackAsync(defId, back, revision, actor, ct, note));
    }

    /// <summary>A model goes back to its previous version plus the fields the set added, retired, and the types it changed, changed back; without either it is
    /// a plain rollback.</summary>
    private async Task<ChangeSetOutcome?> UndoModelAsync(ChangeSetItem item, int defId, long revision, int previous, string actor, string note,
        CancellationToken ct)
    {
        var before = await definitions.GetVersionAsync(defId, previous, ct);
        var mine = await definitions.GetVersionAsync(defId, item.Version, ct);
        if (!before.Success || !mine.Success)
            return ChangeSetOutcome.Refused($"{item.Reference}: a version is missing.", $"{item.Reference}: نسخه‌ای پیدا نشد.");
        var merged = RetireNewFields(before.Value!.PayloadJson, mine.Value!.PayloadJson);
        if (merged is null) return Refusal(item, await definitions.RollbackAsync(defId, previous, revision, actor, ct, note));
        var draft = await definitions.CreateDraftAsync(defId, previous, revision, actor, ct);
        if (Refusal(item, draft) is { } notOpened) return notOpened;
        var saved = await definitions.SaveDraftAsync(defId, merged, note, draft.Value!.Info.Revision, actor, ct);
        if (Refusal(item, saved) is { } notSaved) return notSaved;
        return Refusal(item, await definitions.PublishAsync(defId, saved.Value!.Info.Revision, actor, ct));
    }

    /// <summary>
    /// The payload of the previous model with the fields <paramref name="setJson"/> added appended as retired fields (not required, so a hidden field never
    /// blocks a save) and the types it changed as changes back (<see cref="FieldChange.Undo"/>); null when the set did neither. Pure.
    /// </summary>
    public static string? RetireNewFields(string beforeJson, string setJson)
    {
        JsonObject? before, mine;
        try { before = JsonNode.Parse(beforeJson) as JsonObject; mine = JsonNode.Parse(setJson) as JsonObject; }
        catch (JsonException) { return null; }
        if (before is null || mine is null) return null;
        var had = Slug.SlugsIn(before["fields"]).ToHashSet(StringComparer.Ordinal);
        var added = Objects(mine["fields"]).Where(f => Str(f["slug"]) is { } s && !had.Contains(s)).ToList();
        if (!FieldChange.Undo(before, mine) && added.Count == 0) return null;
        if (before["fields"] is not JsonArray fields) { fields = new JsonArray(); before["fields"] = fields; }
        foreach (var field in added)
        {
            var copy = (JsonObject)field.DeepClone();
            copy.Remove("required");
            copy["retired"] = true;
            fields.Add(copy);
        }
        return before.ToJsonString();
    }
}
