using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Initialization;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// the change set, checked as a whole, published in one transaction, undone as a whole. Check: the validation of every draft together (a reference or a
// parent that is in the same set counts), the impact report, preview links and the planned SQL (the applier's dry run). Publish: every draft published, the
// schema of every module the set touches applied, the ledger written with the set and the set marked published, in one database transaction; when any part
// fails nothing is published and the caches drop what they read inside it.
// Undo: the version each definition had before the set is published again; a definition the set published first is published no more; a field the set added to
// a model stays as a retired (hidden) field, so its column and data are kept. Who may do what is the permission of each action definition (Definitions.Edit to
// check and send, Definitions.Approve to publish, undo, export).

/// <summary>Check, send, publish and undo of one change set; see the note at the top of the file. Scoped: it shares the request's database context (and so its
/// transaction).</summary>
public sealed partial class ChangeSetService(IServiceProvider services, PEMSDbContext db, IDefinitionService definitions, IDefinitionImpact impact,
    PEMS.Persistence.Services.DefinitionStore cache,
    ILogger<ChangeSetService> log, IConfiguration? configuration = null) : IDefinitionSetPublisher
{
    private static readonly ChangeSetOutcome Missing = ChangeSetOutcome.Refused("The change set does not exist.", "بستهٔ تغییر وجود ندارد.");
    private static readonly ChangeSetOutcome Nothing = ChangeSetOutcome.Refused("The change set holds no draft: there is nothing to publish.",
        "این بسته پیش‌نویسی ندارد؛ چیزی برای انتشار نیست.");
    private static readonly ChangeSetOutcome Moved = ChangeSetOutcome.Refused("The change set was changed by someone else meanwhile; open it again.",
        "بسته در این فاصله به دست کس دیگری تغییر کرد؛ دوباره بازش کنید.");

    // ------------------------------------------------------------------ send and send back

    /// <summary>A non-admin editor sends an open set that passes the check to the administrators' queue (status ready).</summary>
    public async Task<ChangeSetOutcome> MarkReadyAsync(int id, string actor, CancellationToken ct = default)
    {
        var check = await CheckAsync(id, ct);
        if (check is null) return Missing;
        if (check.Set.Status != ChangeSetStatus.Open)
            return ChangeSetOutcome.Refused("Only an open change set can be sent to be published.", "فقط بستهٔ باز را می‌توان برای انتشار فرستاد.");
        if (check.Drafts.Count == 0) return Nothing;
        if (check.Blocked) return BlockedBy(check);
        return await ChangeSetTables.SetStatusAsync(db, id, [ChangeSetStatus.Open], ChangeSetStatus.Ready, actor, ct)
            ? ChangeSetOutcome.Done("The change set is ready to publish and waits in the administrators' queue.",
                "بسته آمادهٔ انتشار است و در صف مدیران منتظر است.")
            : Moved;
    }

    /// <summary>A ready set goes back to open (its author changes it, or an administrator sends it back).</summary>
    public async Task<ChangeSetOutcome> SendBackAsync(int id, string actor, CancellationToken ct = default)
    {
        if (await ChangeSetTables.GetAsync(db, id, ct) is null) return Missing;
        return await ChangeSetTables.SetStatusAsync(db, id, [ChangeSetStatus.Ready], ChangeSetStatus.Open, actor, ct)
            ? ChangeSetOutcome.Done("The change set is open again.", "بسته دوباره باز است.")
            : ChangeSetOutcome.Refused("Only a change set that is ready to publish can be sent back.", "فقط بستهٔ آمادهٔ انتشار را می‌توان برگرداند.");
    }

    // ------------------------------------------------------------------ publish

    /// <summary>
    /// Publishes every draft of an open or ready set that passes the check, applies the schema of the modules it touches, writes the ledger with the set and
    /// marks it published, in one transaction; when any part fails nothing is published. An administrator may publish a set they edited themselves.
    /// </summary>
    public async Task<ChangeSetOutcome> PublishAsync(int id, string actor, CancellationToken ct = default)
    {
        var check = await CheckAsync(id, ct);
        if (check is null) return Missing;
        if (check.Set.Status is not (ChangeSetStatus.Open or ChangeSetStatus.Ready))
            return ChangeSetOutcome.Refused("Only an open or ready change set can be published.", "فقط بستهٔ باز یا آماده منتشر می‌شود.");
        var drafts = check.Drafts.OrderBy(d => ChangeSetTables.Order(d.Kind)).ToList();
        if (drafts.Count == 0) return Nothing;
        if (check.Blocked) return BlockedBy(check);
        if (await SecondPersonAsync(drafts, actor, ct) is { } waits) return waits;
        var modules = check.Modules;

        var failure = await InTransactionAsync(id, actor, async (scope, rolledBack, changed) =>
        {
            if (await PublishDraftsAsync(drafts, actor, scope, changed, ct) is { } refused) return refused;
            if (await ApplySchemaAsync(id, modules, actor, rolledBack, "published", ct) is { } failed) return failed;
            return await ChangeSetTables.SetStatusAsync(db, id, [ChangeSetStatus.Open, ChangeSetStatus.Ready], ChangeSetStatus.Published, actor, ct) ? null
                : Moved;
        }, ct);
        return failure ?? ChangeSetOutcome.Done(ChangeSetText.Of("changeSet.published", drafts.Count, modules.Count));
    }

    /// <summary>The schema of the modules a set touches, in its transaction; a change that failed refuses the set (<paramref name="rolledBack"/> then notes
    /// what the ledger tells).</summary>
    private async Task<ChangeSetOutcome?> ApplySchemaAsync(int id, IReadOnlyCollection<string> modules, string actor, List<SchemaResult> rolledBack,
        string done, CancellationToken ct)
    {
        var run = await ModelSchemaApplier.ApplyModulesAsync(services, modules, actor, id, ct);
        if (run.Failed)
        {
            rolledBack.AddRange(run.Done);
            var first = run.Done.First(r => r.Result == "failed");
            return ChangeSetOutcome.Refused(ChangeSetText.Of("changeSet.schemaFailed", first.Change.Change, first.Change.Target, first.Error));
        }
        // the next start tries it again
        if (run.Problems.FirstOrDefault(p => !InstallNote.Is(p)) is { } waits) await InstallRecord.ReopenAsync(db, $"change set {id} was {done}: {waits}", ct);
        return null;
    }

    /// <summary>Publishes the open draft of each item in the running transaction, and collects what each of them changes; the first refusal, or null.</summary>
    public async Task<ChangeSetOutcome?> PublishDraftsAsync(IReadOnlyList<ChangeSetItem> drafts, string actor, DefinitionPublishScope scope,
        List<ChangedDefinition> changed, CancellationToken ct = default)
    {
        var ids = await ChangeSetTables.DefinitionsOfAsync(db, drafts, ct);
        scope.Drafts = ids.Values.ToList();   // as the check saw them: a definition may move from one draft of the set to another
        foreach (var d in drafts)
        {
            if (await DraftOfAsync(ids, d, ct) is not { } draft)
                return ChangeSetOutcome.Refused($"{d.Reference}: the draft is gone.", $"{d.Reference}: پیش‌نویس دیگر نیست.");
            changed.AddRange(await ChangedAsync(d, draft.Id, draft.Version.PayloadJson, ct));
            if (Refusal(d, await definitions.PublishAsync(draft.Id, draft.Version.Info.Revision, actor, ct)) is { } refused) return refused;
            if (ScopeRefusal(scope) is { } failed) return failed;
        }
        return null;
    }

    /// <summary>
    /// the two-person rule of the definitions a container holds: a protected form, page, action, permission set and so on that a draft of the set changes is
    /// published by another person than the one who made the draft, as before it moved into its container. The module, model, screen or workflow itself has no
    /// such rule in a change set.
    /// </summary>
    public async Task<ChangeSetOutcome?> SecondPersonAsync(IReadOnlyList<ChangeSetItem> drafts, string actor, CancellationToken ct = default)
    {
        var setting = configuration?["Definitions:ProtectedDefinitions"];
        if (string.IsNullOrWhiteSpace(setting)) return null;
        var ids = await ChangeSetTables.DefinitionsOfAsync(db, drafts, ct);
        foreach (var d in drafts)
            if (ids.TryGetValue((d.Kind, d.Key), out var defId)
                && await TwoPersonPublish.WaitsForAsync(definitions, setting, defId, actor, membersOnly: true, ct) is { } waits)
                return ChangeSetOutcome.Refused(ChangeSetText.Of("changeSet.secondPerson", d.Reference, waits));
        return null;
    }

    // ------------------------------------------------------------------ one definition

    /// <summary>
    /// a module, model, screen or workflow published on its own (the workbench, the REST API) goes through the change set that holds its draft (a draft no set
    /// holds yet joins the publisher's open set first): a set with no other draft is checked and published as a whole; out of an open set with other drafts
    /// this one is taken and published alone, the others stay drafts. When it cannot go alone it goes back to its set, and the answer says why. Null when the
    /// definition is not published through a change set (another kind or app, no draft, or no change set tables yet).
    /// </summary>
    public async Task<ChangeSetOutcome?> PublishDefinitionAsync(int definitionId, string actor, CancellationToken ct = default)
    {
        var detail = await definitions.GetAsync(definitionId, ct);
        if (!detail.Success) return null;
        var summary = detail.Value!.Summary;
        if (summary.AppKey != "core" || !SlugKinds.DefinitionKinds.Contains(summary.Kind, StringComparer.Ordinal) || !await ChangeSetTables.ReadyAsync(db, ct))
            return null;
        var draft = await definitions.GetDraftAsync(definitionId, ct);
        if (!draft.Success) return null;
        var version = draft.Value!;
        var set = await ChangeSetTables.SetOfDraftAsync(db, summary.Kind, summary.Key, version.PayloadJson, version.Info.Number, ct);
        if (set is null)
        {
            var tracked = new DefinitionDraft(summary.Kind, summary.Key, summary.AppKey, version.Info.Number, version.PayloadJson, version.Info.ContentHash,
                version.Info.ChangeSummary, actor);
            if (!await ChangeSetTables.TrackAsync(db, tracked, ct)) return null;   // an old key that is no slug address stays outside the change sets
            set = await ChangeSetTables.SetOfDraftAsync(db, summary.Kind, summary.Key, version.PayloadJson, version.Info.Number, ct);
            if (set is null) return null;
        }
        var drafts = (await ChangeSetTables.ItemsAsync(db, set.Value, ct)).Where(i => i.Status == ChangeSetItemStatus.Draft).ToList();
        if (drafts.Count == 1) return await PublishAsync(set.Value, actor, ct);
        if ((await ChangeSetTables.GetAsync(db, set.Value, ct))?.Status != ChangeSetStatus.Open)
            return ChangeSetOutcome.Refused(ChangeSetText.Of("changeSet.inAnotherSet", set, drafts.Count - 1));
        return await PublishAloneAsync(drafts.First(i => i.Kind == summary.Kind && i.Key == summary.Key), set.Value, drafts.Count - 1, actor, ct);
    }

    private async Task<ChangeSetOutcome> PublishAloneAsync(ChangeSetItem draft, int set, int others, string actor, CancellationToken ct)
    {
        var own = await ChangeSetTables.TakeOutAsync(db, draft, actor, ct);
        var done = false;
        try
        {
            var alone = await PublishAsync(own, actor, ct);
            done = alone.Ok;
            return done ? alone : ChangeSetOutcome.Refused(ChangeSetText.Of("changeSet.notAlone", alone.Message.Text, others, set));
        }
        finally
        {
            if (!done) await ChangeSetTables.PutBackAsync(db, own, set, CancellationToken.None);
        }
    }

    async Task<DefinitionSetPublish?> IDefinitionSetPublisher.PublishDefinitionAsync(int definitionId, string actor, CancellationToken ct)
    {
        var set = await PublishDefinitionAsync(definitionId, actor, ct);
        return set is null ? null : new DefinitionSetPublish(set.Ok, set.Message.En, set.Message.Fa);
    }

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

    /// <summary>What the undo of one definition needs: its row, the revision to act on and the version it had before the set (null: the set published it
    /// first).</summary>
    private sealed record UndoStep(ChangeSetItem Item, int DefId, long Revision, int? Previous);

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
            return (null, new($"{item.Reference} has an open draft; publish or discard it first.",
                $"{item.Reference} پیش‌نویس باز دارد؛ نخست آن را منتشر کنید یا کنار بگذارید."));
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
                : ChangeSetOutcome.Refused($"{item.Reference} could not be taken out of the published set.",
                    $"{item.Reference} از تعریف‌های منتشرشده بیرون برده نشد.");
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

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Runs <paramref name="body"/> in one database transaction (inside the execution strategy) with the publish scope of the set: a refusal or an exception
    /// rolls everything back. Afterwards the definition caches drop what they read inside it; a schema change that was rolled back is written to the ledger as
    /// failed. What the body says it changed is told once to what follows a publish (<see cref="IDefinitionsChanged"/>), after the commit and outside the
    /// scope; not when the set failed.
    /// </summary>
    public async Task<ChangeSetOutcome?> InTransactionAsync(int id, string actor,
        Func<DefinitionPublishScope, List<SchemaResult>, List<ChangedDefinition>, Task<ChangeSetOutcome?>> body,
        CancellationToken ct)
    {
        var rolledBack = new List<SchemaResult>();
        var changed = new List<ChangedDefinition>();
        ChangeSetOutcome? failure = null;
        var joined = db.Database.CurrentTransaction is not null;   // inside a steps action: its transaction is the one, and it rolls back on a refusal
        try
        {
            if (joined)
            {
                using var inner = DefinitionPublishScope.Begin(id);
                failure = await body(inner, rolledBack, changed);
                // the action's transaction is still open: what follows opens its own connection, so it cannot run here; the next start installs again
                if (failure is null && changed.Count > 0)
                {
                    await InstallRecord.ReopenAsync(db, $"change set {id} was published inside a larger action.", ct);
                    log.LogInformation("Change set {Id} is part of a larger action: the next start applies the module data of what it changed.", id);
                }
                return failure;
            }
            var strategy = db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                rolledBack.Clear();
                changed.Clear();
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                using var scope = DefinitionPublishScope.Begin(id);
                failure = await body(scope, rolledBack, changed);
                if (failure is null) { await tx.CommitAsync(ct); return; }
                try { await tx.RollbackAsync(ct); }
                catch (Exception ex) when (ex is InvalidOperationException or System.Data.Common.DbException) { }   // the server rolled it back already
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Change set {Id}: the transaction failed and was rolled back.", id);
            failure = ChangeSetOutcome.Refused("Nothing was changed: the program had an error; its details are in the log.",
                "هیچ چیز تغییر نکرد: در برنامه خطایی رخ داد؛ جزئیات در گزارش برنامه است.");
        }
        finally
        {
            if (!joined) db.ChangeTracker.Clear();
            cache.Forget();   // everything read inside it, also the old keys the containers of the set give
        }
        if (failure is null) await FollowAsync(id, changed, actor);
        if (failure is not null && rolledBack.Count > 0)
        {
            try { await ModelSchemaApplier.WriteFailedAsync(services, rolledBack, actor, id, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex,
                "Change set {Id}: the failed schema changes could not be written to the ledger.", id); }
        }
        if (failure is not null) log.LogWarning("Change set {Id} was not changed: {Reason}", id, failure.Message.En);
        return failure;
    }

    /// <summary>Tells what follows a publish; the set is published whatever happens here, so a request that ended does not stop it and a problem is only
    /// logged.</summary>
    private async Task FollowAsync(int id, IReadOnlyList<ChangedDefinition> changed, string actor)
    {
        if (changed.Count == 0) return;
        foreach (var hook in services.GetServices<IDefinitionsChanged>())
        {
            try { await hook.ChangedAsync(changed, actor, CancellationToken.None); }
            catch (Exception ex)
            {
                log.LogError(ex, "Change set {Id}: what follows its publish failed; the next start applies it.", id);
                await InstallRecord.ReopenAsync(db, $"change set {id} was published: {ex.GetBaseException().Message}", CancellationToken.None);
            }
        }
    }

    /// <summary>What a planned change of the schema does, for the check page.</summary>
    public static ChangeSetText SqlNote(string change) => change switch
    {
        "create-schema" => new("Creates the schema of the module.", "شِمای ماژول را می‌سازد."),
        "create-table" => new("Creates the table of the model.", "جدول مدل را می‌سازد."),
        "add-column" => new("Adds a column (empty for the rows there are).", "ستونی می‌افزاید (برای ردیف‌های موجود خالی)."),
        "add-index" => new("Adds an index.", "نمایه‌ای می‌افزاید."),
        "widen-column" => new("Widens a column; no value is lost.", "ستونی را پهن‌تر می‌کند؛ مقداری از دست نمی‌رود."),
        "drop-index" => new("Takes an index off a column whose type changes; it is made again on the new column.",
            "نمایه را از ستونی که نوعش تغییر می‌کند برمی‌دارد؛ روی ستون تازه دوباره ساخته می‌شود."),
        "rename-column" => new("Keeps the old column with all its values under an archive name.", "ستون پیشین را با همه مقدارهایش با نام بایگانی نگه می‌دارد."),
        "add-default" => new("Gives an old column that must have a value a default, so new rows can be saved.",
            "به ستون پیشینی که باید مقدار داشته باشد مقدار پیش‌فرض می‌دهد تا ردیف‌های تازه ذخیره شوند."),
        "fill-column" => new("Fills the new column with the values that fit the new type; the others stay in the old column.",
            "ستون تازه را با مقدارهایی که در نوع تازه جا می‌شوند پر می‌کند؛ بقیه در ستون پیشین می‌مانند."),
        _ => new(change, change),
    };

    private static ChangeSetOutcome? Refusal<T>(ChangeSetItem item, DefinitionOutcome<T> outcome)
    {
        if (outcome.Success) return null;
        var first = outcome.Errors?.FirstOrDefault();
        var reason = first is null ? outcome.Code ?? "refused" : $"{first.Pointer} {first.Message}".Trim();
        var fa = first?.MessageFa is { } told ? $"{first.Pointer} {told}".Trim() : reason;
        return ChangeSetOutcome.Refused($"{item.Reference}: {reason}; nothing was changed.", $"{item.Reference}: {fa}؛ چیزی تغییر نکرد.");
    }

    private static ChangeSetOutcome? ScopeRefusal(DefinitionPublishScope scope)
        => scope.Problems.Count == 0 ? null : ChangeSetOutcome.Refused($"{scope.Problems[0]}; nothing was changed.", $"{scope.Problems[0]}؛ چیزی تغییر نکرد.");

    private static ChangeSetOutcome BlockedBy(ChangeSetCheck check)
    {
        var blocked = check.Findings.Where(f => f.Severity == ChangeSetSeverities.Blocked).ToList();
        var first = blocked[0];
        return ChangeSetOutcome.Refused(ChangeSetText.Of("changeSet.blocked", blocked.Count, first.Item, first.Message.Text));
    }
}
