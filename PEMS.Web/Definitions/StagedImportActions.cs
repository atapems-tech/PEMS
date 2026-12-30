using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// Staged, reviewable, versioned import of any model from XLSX or CSV.

/// <summary>What the actions of the staged import share: the check of their parameters, the right of their verb on the profile
/// (<see cref="StagedImportGate"/>), and the batch they work on.</summary>
public abstract class StagedImportAction(IServiceScopeFactory scopes, string key, string verb) : DefinitionHandler(key), IActionHandler,
    IAccessGate<ActionInvocation>
{
    protected static TranslatableText NotSetUp => EngineText("stagedImport.importActionNotSetUp");
    protected static TranslatableText NoTypes => EngineText("stagedImport.importRecordTypesNotAvailable");
    protected static TranslatableText NoBatchId => EngineText("stagedImport.batchIdMissingOrInvalid");
    protected static TranslatableText MayNotImport
        => EngineText("stagedImport.youDoNotHavePermission");
    protected static TranslatableText MayNotCommit => EngineText("stagedImport.youDoNotHavePermissionCommit");

    protected IServiceScopeFactory Scopes { get; } = scopes;

    public virtual async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(Scopes);
        return (await OpenAsync(scope.ServiceProvider, invocation, ct)).May;
    }

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters is null) { errors.Required("", "parameters is required."); return; }
        CheckGiven(parameters, errors);
    }

    protected virtual void CheckGiven(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        StagedImportProfile.CheckProfileKey(parameters, errors);
        errors.ExpectRedirect(parameters);
    }

    public abstract Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct);

    /// <summary>The target type and the profile of the invocation, a refusal when either is not available, and whether the user holds the right of the
    /// verb.</summary>
    protected async Task<(RecordModel? Target, JsonObject? Profile, TranslatableText? Refusal, bool May)> OpenAsync(IServiceProvider services,
        ActionInvocation invocation, CancellationToken ct)
    {
        if (invocation.Parameters is not { } p) return (null, null, NotSetUp, true);
        if (await services.GetRequiredService<RecordModelRegistry>().GetAsync(Str(p["model"]), ct) is not { } target) return (null, null, NoTypes, true);
        var (profile, notAvailable) = await StagedImportProfile.OfAsync(services.GetRequiredService<IDefinitionStore>(), p, ct);
        if (notAvailable is not null) return (target, null, notAvailable, true);
        return (target, profile, null, await StagedImportGate.MayAsync(services, target, profile, verb, invocation.Roles, ct));
    }

    protected static async Task<bool> HasTypesAsync(RecordModelRegistry registry, CancellationToken ct, params string[] keys)
    {
        foreach (var needed in keys)
            if (await registry.GetAsync(needed, ct) is null) return false;
        return true;
    }

    /// <summary>The id of the batch as posted under <c>id</c>, or null.</summary>
    protected static int? BatchId(ActionInvocation invocation)
        => int.TryParse(invocation.Values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            && id > 0 ? id : null;

    /// <summary>A stored batch, with the parameters a run uses for it (<see cref="StagedImportProfile.ForBatch"/>).</summary>
    protected sealed record Batch(int Id, RecordModel Target, JsonObject Parameters, string? Status, int Committed)
    {
        public bool Is(string status) => string.Equals(Status, status, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The batch the verb works on, or why it may not: a type or profile that is not available, the right, or a batch that is not there or of another
    /// register or import.</summary>
    protected async Task<(Batch? Batch, TranslatableText? Refusal)> OpenBatchAsync(IServiceProvider services, ActionInvocation invocation, int batchId,
        TranslatableText notAllowed, CancellationToken ct, params string[] types)
    {
        if (!await HasTypesAsync(services.GetRequiredService<RecordModelRegistry>(), ct, types)) return (null, NoTypes);
        var (target, profile, refusal, may) = await OpenAsync(services, invocation, ct);
        if (refusal is not null) return (null, refusal);
        return may ? await BatchAsync(services, invocation.Parameters!, target!, profile, batchId, ct) : (null, notAllowed);
    }

    protected static async Task<(Batch? Batch, TranslatableText? Refusal)> BatchAsync(IServiceProvider services, JsonObject own, RecordModel target,
        JsonObject? profile, int batchId, CancellationToken ct)
    {
        var batches = await StagedImportTable.OfAsync(services.GetRequiredService<RecordModelRegistry>(), StagedImportStageAction.BatchRecordModel, ct);
        string[] read = ["target-record-type", "status", "committed-rows", "profile-key"];
        var rows = await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(),
            $"SELECT {batches.Columns(read)} FROM {batches.Name} WHERE {batches["id"]} = @p0;", [batchId], read, ct);
        if (rows.FirstOrDefault() is not { } row) return (null, EngineText("stagedImport.importBatchNotFound"));
        if (row["target-record-type"] as string != target.Key)
            return (null, EngineText("stagedImport.batchBelongsDifferentRegister"));
        var (parameters, different) = StagedImportProfile.ForBatch(own, profile, row["profile-key"] as string, target.Key);
        return different is not null ? (null, different)
            : (new Batch(batchId, target, parameters!, row["status"] as string, Convert.ToInt32(row["committed-rows"] ?? 0, CultureInfo.InvariantCulture)),
            null);
    }

    /// <summary>Whether the batch has rows that are neither committed nor rejected.</summary>
    internal static async Task<bool> PendingAsync(PEMSDbContext db, StagedImportTable staged, int batchId, CancellationToken ct)
        => Convert.ToInt32(await RecordDb.ScalarAsync(db,
            $"SELECT COUNT(*) FROM {staged.Name} WHERE {staged["batch"]} = @p0 AND {staged["committed-record-id"]} IS NULL AND "
                + $"({staged["decision"]} IS NULL OR {staged["decision"]} <> 'Rejected');",
            [batchId], ct) ?? 0, CultureInfo.InvariantCulture) > 0;

    /// <summary>The status of the batch, read under a lock that the open transaction keeps: a commit, a reject and a discard of one batch wait for each other
    /// and then see what the other did.</summary>
    internal static async Task<string?> HeldStatusAsync(PEMSDbContext db, StagedImportTable batches, int batchId, CancellationToken ct)
        => await RecordDb.ScalarAsync(db,
            $"SELECT {batches["status"]} FROM {batches.Name} WITH (UPDLOCK) WHERE {batches["id"]} = @p0;", [batchId], ct) as string;

    /// <summary>Runs <paramref name="work"/> with the held status (<see cref="HeldStatusAsync"/>) in one transaction.</summary>
    protected static async Task<ActionOutcome> HeldAsync(IServiceProvider services, int batchId, Func<string?, Task<ActionOutcome>> work, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        var batches = await StagedImportTable.OfAsync(services.GetRequiredService<RecordModelRegistry>(), StagedImportStageAction.BatchRecordModel, ct);
        return await RecordTransaction.RunAsync(db, async () => await work(await HeldStatusAsync(db, batches, batchId, ct)), ct);
    }

    protected static async Task CloseAsync(IServiceProvider services, int batchId, string status, string? userName, CancellationToken ct)
    {
        var batches = await StagedImportTable.OfAsync(services.GetRequiredService<RecordModelRegistry>(), StagedImportStageAction.BatchRecordModel, ct);
        await RecordAudit.UpdateAsync(services.GetRequiredService<PEMSDbContext>(), batches.Type,
            $"{batches["status"]} = @p2, {batches.Stamp("@p0")}", $"{batches["id"]} = @p1", [userName, batchId, status],
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["status"] = status }, userName, ct);
    }

    protected static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    protected static ActionOutcome Done(TranslatableText message, JsonObject p, Dictionary<string, string?> returned)
        => ActionOutcome.Done(message, Str(p["redirect"])?.Replace("{id}", returned["id"], StringComparison.Ordinal), returned);
}

/// <summary><c>record.import.commit</c>: explicitly and idempotently commits all <c>Include</c> + <c>Valid</c> rows of a staged import batch into the target
/// <c>model</c>, stamping <c>committedRecordId</c> on each staged row and marking the batch <c>Committed</c>. v2.</summary>
public sealed class StagedImportCommitAction(IServiceScopeFactory scopes) : StagedImportAction(scopes, HandlerKey, StagedImportGate.Commit)
{
    public const string HandlerKey = "record.import.commit";

    protected override void CheckGiven(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        StagedImportProfile.CheckIdentityKey(parameters["identityKey"], errors);
        StagedImportProfile.CheckProfileKey(parameters, errors);
        errors.ExpectRedirect(parameters);
    }

    public override async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (invocation.Parameters is not { } p) return ActionOutcome.Refused(EngineText("stagedImport.commitActionNotSetUp"));
        if (BatchId(invocation) is not { } batchId) return ActionOutcome.Refused(NoBatchId);
        using var scope = ActionScope.Open(Scopes);
        var (batch, refusal) = await OpenBatchAsync(scope.ServiceProvider, invocation, batchId, MayNotCommit, ct, StagedImportStageAction.BatchRecordModel,
            StagedImportStageAction.RowRecordModel);
        if (refusal is not null) return ActionOutcome.Refused(refusal);
        if (batch!.Is("Discarded")) return ActionOutcome.Refused(EngineText("stagedImport.discardedBatchCannotCommitted"));
        if (batch.Is("Committed"))
            return Done(EngineText("stagedImport.batchAlreadyCommittedRowsNo", batch.Committed),
                p, new() { ["id"] = Text(batchId), ["committed"] = "0", ["skipped"] = "0" });

        var selection = StagedImportCommit.Options.From(batch.Parameters).Partial ? StagedImportCommit.Selection.From(invocation.Values) : null;
        var result = await new StagedImportCommitRun(scope.ServiceProvider, batch.Target, batchId, batch.Parameters, invocation, ct).RunAsync(selection);
        if (result.Refusal is { } refused) return ActionOutcome.Refused(refused);

        var message = DefaultTexts.Format("stagedImport.committed", result.Committed, result.Skipped);   // the texts are in default-texts.json
        if (result.Reasons.Count > 0)   // a refused row says why (the first five reasons follow the counts)
        {
            string WithReasons(CultureInfo culture)
                => message.Resolve(culture) + " " + string.Join(" | ", result.Reasons.Take(5).Select(t => t.Resolve(culture)));
            message = Msg(WithReasons(CultureInfo.GetCultureInfo("en")), WithReasons(CultureInfo.GetCultureInfo("fa")));
        }
        return Done(message, p, new()
        {
            ["id"] = Text(batchId), ["committed"] = Text(result.Committed), ["skipped"] = Text(result.Skipped), ["created"] = Text(result.Created),
                ["updated"] = Text(result.Updated),
        });
    }

    /// <summary>Whether a link of a profile applies to this row or block.</summary>
    public static bool LinkApplies(JsonObject link, bool isLast, IReadOnlyDictionary<string, bool> made)
        => !(Str(link["only"]) == "last" && !isLast) && (Str(link["ifMade"]) is not { } needs || made.GetValueOrDefault(needs));
}

/// <summary><c>record.import.discard</c>: marks a staged (not yet committed) import batch as <c>Discarded</c>.</summary>
public sealed class StagedImportDiscardAction(IServiceScopeFactory scopes) : StagedImportAction(scopes, HandlerKey, StagedImportGate.Discard)
{
    public const string HandlerKey = "record.import.discard";

    public override async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (invocation.Parameters is not { } p) return ActionOutcome.Refused(EngineText("stagedImport.discardActionNotSetUp"));
        if (BatchId(invocation) is not { } batchId) return ActionOutcome.Refused(NoBatchId);
        using var scope = ActionScope.Open(Scopes);
        if ((await OpenBatchAsync(scope.ServiceProvider, invocation, batchId, EngineText("stagedImport.youDoNotHavePermissionDiscard"), ct,
            StagedImportStageAction.BatchRecordModel)).Refusal is { } refusal) return ActionOutcome.Refused(refusal);
        return await HeldAsync(scope.ServiceProvider, batchId, async status =>
        {
            if (status is "Committed") return ActionOutcome.Refused(EngineText("stagedImport.committedBatchImmutableCannotDiscarded"));
            if (status is StagedImportCommit.InReview) return ActionOutcome.Refused(EngineText("stagedImport.someRowsBatchCommittedSo"));
            await CloseAsync(scope.ServiceProvider, batchId, "Discarded", invocation.UserName, ct);
            return Done(EngineText("stagedImport.importBatchDiscarded"), p, new() { ["id"] = Text(batchId) });
        }, ct);
    }
}

/// <summary><c>record.import.reject</c>: closes the chosen rows of a batch that are not committed (posted <c>rows</c>, ids separated by commas, or
/// <c>status</c>, a row status text) as <c>Rejected</c>, with who and when. A rejected row is never committed.</summary>
public sealed class StagedImportRejectAction(IServiceScopeFactory scopes) : StagedImportAction(scopes, HandlerKey, StagedImportGate.Reject)
{
    public const string HandlerKey = "record.import.reject";
    public const int MaxRows = 1000;

    public override async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (invocation.Parameters is not { } p) return ActionOutcome.Refused(EngineText("stagedImport.rejectActionNotSetUp"));
        if (BatchId(invocation) is not { } batchId) return ActionOutcome.Refused(NoBatchId);
        if (StagedImportCommit.Selection.From(invocation.Values) is not { } selection)
            return ActionOutcome.Refused(EngineText("stagedImport.chooseRowsReject"));
        if (selection.Ids.Count > MaxRows)
            return ActionOutcome.Refused(EngineText("stagedImport.chooseAtMostRowsOr", MaxRows));

        using var scope = ActionScope.Open(Scopes);
        if ((await OpenBatchAsync(scope.ServiceProvider, invocation, batchId, EngineText("stagedImport.youDoNotHavePermissionReject"), ct,
            StagedImportStageAction.RowRecordModel)).Refusal is { } refusal) return ActionOutcome.Refused(refusal);
        return await HeldAsync(scope.ServiceProvider, batchId, status => status is "Committed" or "Discarded"
            ? Task.FromResult(ActionOutcome.Refused(EngineText("stagedImport.rowsCommittedOrDiscardedBatch")))
            : RejectAsync(scope.ServiceProvider, p, invocation.UserName, batchId, status, selection, ct), ct);
    }

    private static async Task<ActionOutcome> RejectAsync(IServiceProvider services, JsonObject p, string? userName, int batchId, string? status,
        StagedImportCommit.Selection selection, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        var staged = await StagedImportTable.OfAsync(services.GetRequiredService<RecordModelRegistry>(), StagedImportStageAction.RowRecordModel,
            ct);
        var parameters = new List<object?> { userName, batchId };
        var which = selection.Ids.Count > 0 ? $"{staged["id"]} IN ({string.Join(", ", selection.Ids.Select(i => RecordDb.Param(parameters, i)))})"
            : $"{staged["row-status"]} = {RecordDb.Param(parameters, selection.Status)}";
        var count = await RecordDb.ExecuteAsync(db,
            $"UPDATE {staged.Name} SET {staged["decision"]} = 'Rejected', {staged["row-action"]} = 'Reject', {staged["reviewed-by"]} = @p0, "
                + $"{staged["reviewed-at"]} = SYSUTCDATETIME(), {staged.Stamp("@p0")} "
                + $"WHERE {staged["batch"]} = @p1 AND {staged["committed-record-id"]} IS NULL AND {which};", parameters, ct);
        if (status is StagedImportCommit.InReview && !await PendingAsync(db, staged, batchId, ct))
            await CloseAsync(services, batchId, "Committed", userName, ct);
        return Done(EngineText("stagedImport.rowsRejected", count), p, new() { ["id"] = Text(batchId), ["rejected"] = Text(count) });
    }
}

/// <summary>The rights check of the staged import actions, asked by their runs (stage, commit, discard) and by
/// <see cref="IAccessGate{TRequest}.MayAsync"/>.</summary>
public static class StagedImportGate
{
    public const string Stage = "stage", Commit = "commit", Discard = "discard", Reject = "reject", Read = "read";
    public static readonly IReadOnlyCollection<string> Verbs = [Stage, Commit, Discard, Reject, Read];

    public static Task<bool> MayWriteAsync(IServiceProvider services, RecordModel target, IReadOnlyCollection<string> roles, CancellationToken ct)
        => RecordAccess.CanWriteAsync(services, target, target.CreatePermission, roles, ct);

    /// <summary>The right of <paramref name="verb"/>: the profile's permission for it when given, else the target's create right.</summary>
    public static async Task<bool> MayAsync(IServiceProvider services, RecordModel target, JsonObject? profile, string verb, IReadOnlyCollection<string> roles,
        CancellationToken ct)
        => StagedImportRelations.RolesAllow(profile, roles) && (StagedImportProfile.Permission(profile, verb) is { } permission
            ? await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, roles, ct)
            : StagedImportRelations.Roles(profile) is not null || await MayWriteAsync(services, target, roles, ct));   // permissions.roles

    /// <summary>Who reads the batches of a profile and their rows: the holders of the profile's <c>permissions.read</c> when it names one, and always the
    /// holders of the right that stages them (<see cref="Stage"/>). The row grant <see cref="StagedImportReadGrant"/> asks this for every profile, so every
    /// grid, page and API over the staged rows follows it.</summary>
    public static async Task<bool> MayReadAsync(IServiceProvider services, RecordModel target, JsonObject? profile, IReadOnlyCollection<string> roles,
        CancellationToken ct)
        => (StagedImportRelations.RolesAllow(profile, roles) && StagedImportProfile.Permission(profile, Read) is { } permission
            && await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, roles, ct))
            || await MayAsync(services, target, profile, Stage, roles, ct);
}

/// <summary>The row grant <c>staged-import.read</c> of staged-import-batch (its <c>profile-key</c>) and staged-import-row (through its <c>batch</c>).</summary>
public sealed class StagedImportReadGrant : IRowGrantSource
{
    public const string SourceName = "staged-import.read";

    public string Name => SourceName;

    public async Task<IReadOnlyCollection<string>> GrantedAsync(IServiceProvider services, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var registry = services.GetRequiredService<RecordModelRegistry>();
        var granted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var action in await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync("action", "core", ct))
        {
            if (!action.PayloadJson.Contains(StagedImportStageAction.HandlerKey, StringComparison.Ordinal)
                || JsonNode.Parse(action.PayloadJson) is not JsonObject root
                || Str(root["handler"]) != StagedImportStageAction.HandlerKey || root["parameters"] is not JsonObject stage) continue;
            if (await registry.GetAsync(Str(stage["model"]), ct) is not { } target) continue;
            var key = StagedImportProfile.BatchKey(stage, target.Key);
            if (!granted.Contains(key) && await StagedImportGate.MayReadAsync(services, target, stage, roles, ct)) granted.Add(key);
        }
        return granted;
    }
}
