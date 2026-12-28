using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Initialization;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// The change set, checked as a whole, published in one transaction, undone as a whole.

/// <summary>Check, send, publish and undo of one change set; see the note at the top of the file.</summary>
public sealed partial class ChangeSetService(IServiceProvider services, PEMSDbContext db, IDefinitionService definitions, IDefinitionImpact impact,
    PEMS.Persistence.Services.DefinitionStore cache,
    ILogger<ChangeSetService> log, IConfiguration? configuration = null) : IDefinitionSetPublisher
{
    private static ChangeSetOutcome Missing => ChangeSetOutcome.Refused(EngineText("changeSet.changeSetDoesNotExist"));
    private static ChangeSetOutcome Nothing => ChangeSetOutcome.Refused(EngineText("changeSet.changeSetHoldsNoDraft"));
    private static ChangeSetOutcome Moved => ChangeSetOutcome.Refused(EngineText("changeSet.changeSetChangedBySomeone"));

    // ------------------------------------------------------------------ send and send back

    /// <summary>A non-admin editor sends an open set that passes the check to the administrators' queue (status ready).</summary>
    public async Task<ChangeSetOutcome> MarkReadyAsync(int id, string actor, CancellationToken ct = default)
    {
        var check = await CheckAsync(id, ct);
        if (check is null) return Missing;
        if (check.Set.Status != ChangeSetStatus.Open)
            return ChangeSetOutcome.Refused(EngineText("changeSet.onlyOpenChangeSetCan"));
        if (check.Drafts.Count == 0) return Nothing;
        if (check.Blocked) return BlockedBy(check);
        return await ChangeSetTables.SetStatusAsync(db, id, [ChangeSetStatus.Open], ChangeSetStatus.Ready, actor, ct)
            ? ChangeSetOutcome.Done(EngineText("changeSet.changeSetReadyPublishWaits"))
            : Moved;
    }

    /// <summary>A ready set goes back to open (its author changes it, or an administrator sends it back).</summary>
    public async Task<ChangeSetOutcome> SendBackAsync(int id, string actor, CancellationToken ct = default)
    {
        if (await ChangeSetTables.GetAsync(db, id, ct) is null) return Missing;
        return await ChangeSetTables.SetStatusAsync(db, id, [ChangeSetStatus.Ready], ChangeSetStatus.Open, actor, ct)
            ? ChangeSetOutcome.Done(EngineText("changeSet.changeSetOpenAgain"))
            : ChangeSetOutcome.Refused(EngineText("changeSet.onlyChangeSetReadyPublish"));
    }

    // ------------------------------------------------------------------ publish

    /// <summary>Publishes every draft of an open or ready set that passes the check, applies the schema of the modules it touches, writes the ledger with the
    /// set and marks it published, in one transaction.</summary>
    public async Task<ChangeSetOutcome> PublishAsync(int id, string actor, CancellationToken ct = default)
    {
        var check = await CheckAsync(id, ct);
        if (check is null) return Missing;
        if (check.Set.Status is not (ChangeSetStatus.Open or ChangeSetStatus.Ready))
            return ChangeSetOutcome.Refused(EngineText("changeSet.onlyOpenOrReadyChangeSet"));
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
                return ChangeSetOutcome.Refused(EngineText("changeSet.draftGone", d.Reference));
            changed.AddRange(await ChangedAsync(d, draft.Id, draft.Version.PayloadJson, ct));
            if (Refusal(d, await definitions.PublishAsync(draft.Id, draft.Version.Info.Revision, actor, ct)) is { } refused) return refused;
            if (ScopeRefusal(scope) is { } failed) return failed;
        }
        return null;
    }

    /// <summary>The two-person rule of the definitions a container holds.</summary>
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

    /// <summary>A module, model, screen or workflow published on its own (the workbench, the REST API) goes through the change set that holds its draft (a
    /// draft no set holds yet joins the publisher's open set first).</summary>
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

    /// <summary>What the undo of one definition needs: its row, the revision to act on and the version it had before the set (null: the set published it
    /// first).</summary>
    private sealed record UndoStep(ChangeSetItem Item, int DefId, long Revision, int? Previous);

    // ------------------------------------------------------------------ helpers

    /// <summary>Runs <paramref name="body"/> in one database transaction (inside the execution strategy) with the publish scope of the set: a refusal or an
    /// exception rolls everything back.</summary>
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
            if (joined) return failure = await JoinAsync(id, body, rolledBack, changed, ct);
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
            failure = ChangeSetOutcome.Refused(EngineText("changeSet.nothingChangedProgramHadError"));
        }
        finally
        {
            if (!joined) db.ChangeTracker.Clear();
            cache.Forget();   // everything read inside it, also the old keys the containers of the set give
        }
        if (failure is null) await FollowAsync(id, changed, actor);
        else if (rolledBack.Count > 0) await WriteFailedAsync(id, rolledBack, actor, ct);
        if (failure is not null) log.LogWarning("Change set {Id} was not changed: {Reason}", id, failure.Message.En);
        return failure;
    }

    // inside a larger action, whose transaction is still open: what follows a publish opens its own connection, so it cannot run here; the next start
    // installs again
    private async Task<ChangeSetOutcome?> JoinAsync(int id,
        Func<DefinitionPublishScope, List<SchemaResult>, List<ChangedDefinition>, Task<ChangeSetOutcome?>> body, List<SchemaResult> rolledBack,
        List<ChangedDefinition> changed, CancellationToken ct)
    {
        using var scope = DefinitionPublishScope.Begin(id);
        var failure = await body(scope, rolledBack, changed);
        if (failure is null && changed.Count > 0)
        {
            await InstallRecord.ReopenAsync(db, $"change set {id} was published inside a larger action.", ct);
            log.LogInformation("Change set {Id} is part of a larger action: the next start applies the module data of what it changed.", id);
        }
        return failure;
    }

    private async Task WriteFailedAsync(int id, List<SchemaResult> rolledBack, string actor, CancellationToken ct)
    {
        try { await ModelSchemaApplier.WriteFailedAsync(services, rolledBack, actor, id, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Change set {Id}: the failed schema changes could not be written to the ledger.", id);
        }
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
    public static ChangeSetText SqlNote(string change)
        => DefaultTexts.Find("changeSet.sql." + change) is { } text ? ChangeSetText.From(text) : new(change, change);

    private static ChangeSetOutcome? Refusal<T>(ChangeSetItem item, DefinitionOutcome<T> outcome)
    {
        if (outcome.Success) return null;
        var first = outcome.Errors?.FirstOrDefault();
        var reason = first is null ? outcome.Code ?? "refused" : $"{first.Pointer} {first.Message}".Trim();
        var fa = first?.MessageFa is { } told ? $"{first.Pointer} {told}".Trim() : reason;
        return ChangeSetOutcome.Refused(EngineText("changeSet.nothingChanged", item.Reference, Msg(reason, fa)));
    }

    private static ChangeSetOutcome? ScopeRefusal(DefinitionPublishScope scope)
        => scope.Problems.Count == 0 ? null : ChangeSetOutcome.Refused(EngineText("changeSet.nothingChanged2", scope.Problems[0]));

    private static ChangeSetOutcome BlockedBy(ChangeSetCheck check)
    {
        var blocked = check.Findings.Where(f => f.Severity == ChangeSetSeverities.Blocked).ToList();
        var first = blocked[0];
        return ChangeSetOutcome.Refused(ChangeSetText.Of("changeSet.blocked", blocked.Count, first.Item, first.Message.Text));
    }
}
