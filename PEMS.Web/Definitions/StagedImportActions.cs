using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Imports;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1197 (Robust DEC, generic engine): staged, reviewable, versioned import of any record-type from XLSX or CSV.
// Every upload is validated by IUploadGuard, stored immutably via IFileStorageService with its SHA-256 checksum,
// staged into mod.staged_import_batch and mod.staged_import_row, reviewed (Include/Exclude), and committed idempotently
// via record.import.commit (or discarded via record.import.discard). Zero module-specific code.

/// <summary>
/// SCRUM-1379: what the actions of the staged import share: the check of their parameters, the right of their verb on the profile (<see cref="StagedImportGate"/>), and the batch they work on.
/// </summary>
public abstract class StagedImportAction(IServiceScopeFactory scopes, string key, string verb) : IActionHandler, IAccessGate<ActionInvocation>
{
    private readonly CatalogInputs _allowed = CatalogInputs.Of("action:" + key);

    protected static TranslatableText NotSetUp => Msg("The import action is not set up.", "کنش ایمپورت درست تنظیم نشده است.");
    protected static TranslatableText NoTypes => Msg("Import record types are not available.", "نوع رکوردهای ایمپورت در دسترس نیستند.");
    protected static TranslatableText NoBatchId => Msg("Batch ID is missing or invalid.", "شناسه دسته ایمپورت معتبر نیست.");
    protected static TranslatableText MayNotImport => Msg("You do not have permission to import into this register.", "اجازه‌ی ایمپورت در این فهرست را ندارید.");
    protected static TranslatableText MayNotCommit => Msg("You do not have permission to commit this import.", "اجازه‌ی ثبت نهایی این ایمپورت را ندارید.");

    protected IServiceScopeFactory Scopes { get; } = scopes;
    public string Key { get; } = key;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>SCRUM-1283: the right the run asks. With no record type, no parameters or a profile that is not available the gate lets the run refuse it (the definition's fault, not the user's).</summary>
    public virtual async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(Scopes);
        return (await OpenAsync(scope.ServiceProvider, invocation, ct)).May;
    }

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null)
        {
            errors.Required("", "parameters is required.");
            return errors;
        }
        foreach (var name in _allowed.Unknown(parameters)) errors.Unknown("/" + name, $"'{name}' is not a setting of {Key}.");
        Check(parameters, errors);
        return errors;
    }

    protected abstract void Check(JsonObject parameters, List<DefinitionFieldError> errors);

    public abstract Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct);

    /// <summary>The target type and the profile of the invocation, a refusal when either is not available, and whether the user holds the right of the verb.</summary>
    protected async Task<(RecordType? Target, JsonObject? Profile, TranslatableText? Refusal, bool May)> OpenAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        if (invocation.Parameters is not { } p) return (null, null, NotSetUp, true);
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(p["recordType"]), ct) is not { } target) return (null, null, NoTypes, true);
        var (profile, notAvailable) = await StagedImportProfile.OfAsync(services.GetRequiredService<IDefinitionStore>(), p, ct);
        if (notAvailable is not null) return (target, null, notAvailable, true);
        return (target, profile, null, await StagedImportGate.MayAsync(services, target, profile, verb, invocation.Roles, ct));
    }

    protected static async Task<bool> HasTypesAsync(RecordTypeRegistry registry, CancellationToken ct, params string[] keys)
    {
        foreach (var needed in keys)
            if (await registry.GetAsync(needed, ct) is null) return false;
        return true;
    }

    /// <summary>The id of the batch as posted under <c>batchField</c> (default <c>id</c>), or null.</summary>
    protected static int? BatchId(ActionInvocation invocation, JsonObject p)
        => int.TryParse(invocation.Values.GetValueOrDefault(EntityJson.Str(p["batchField"]) ?? "id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    /// <summary>A stored batch, with the parameters a run uses for it (<see cref="StagedImportProfile.ForBatch"/>).</summary>
    protected sealed record Batch(int Id, RecordType Target, JsonObject Parameters, string? Status, int Committed)
    {
        public bool Is(string status) => string.Equals(Status, status, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The batch the verb works on, or why it may not: a type or profile that is not available, the right, or a batch that is not there or of another register or import.</summary>
    protected async Task<(Batch? Batch, TranslatableText? Refusal)> OpenBatchAsync(IServiceProvider services, ActionInvocation invocation, int batchId, TranslatableText notAllowed, CancellationToken ct, params string[] types)
    {
        if (!await HasTypesAsync(services.GetRequiredService<RecordTypeRegistry>(), ct, types)) return (null, NoTypes);
        var (target, profile, refusal, may) = await OpenAsync(services, invocation, ct);
        if (refusal is not null) return (null, refusal);
        return may ? await BatchAsync(services, invocation.Parameters!, target!, profile, batchId, ct) : (null, notAllowed);
    }

    protected static async Task<(Batch? Batch, TranslatableText? Refusal)> BatchAsync(IServiceProvider services, JsonObject own, RecordType target, JsonObject? profile, int batchId, CancellationToken ct)
    {
        var rows = await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(),
            $"SELECT [TargetRecordType], [Status], [CommittedRows], [ProfileKey] FROM {RecordSql.Quoted(StagedImportStageAction.BatchRecordType)} WHERE [Id] = @p0;",
            [batchId], ["targetRecordType", "status", "committedRows", "profileKey"], ct);
        if (rows.FirstOrDefault() is not { } row) return (null, Msg("Import batch was not found.", "دسته‌ی ایمپورت یافت نشد."));
        if (row["targetRecordType"] as string != target.Key) return (null, Msg("This batch belongs to a different register.", "این دسته متعلق به فهرست دیگری است."));
        var (parameters, different) = StagedImportProfile.ForBatch(own, profile, row["profileKey"] as string, target.Key);
        return different is not null ? (null, different) : (new Batch(batchId, target, parameters!, row["status"] as string, Convert.ToInt32(row["committedRows"] ?? 0, CultureInfo.InvariantCulture)), null);
    }

    /// <summary>Whether the batch has rows that are neither committed nor rejected.</summary>
    internal static async Task<bool> PendingAsync(PEMSDbContext db, int batchId, CancellationToken ct)
        => Convert.ToInt32(await RecordDb.ScalarAsync(db,
            $"SELECT COUNT(*) FROM {RecordSql.Quoted(StagedImportStageAction.RowRecordType)} WHERE [BatchId] = @p0 AND [CommittedRecordId] IS NULL AND ([Decision] IS NULL OR [Decision] <> 'Rejected');",
            [batchId], ct) ?? 0, CultureInfo.InvariantCulture) > 0;

    /// <summary>Closes a batch with its audit row.</summary>
    protected static async Task CloseAsync(IServiceProvider services, int batchId, string status, string? userName, CancellationToken ct)
        => await RecordAudit.UpdateAsync(services.GetRequiredService<PEMSDbContext>(), (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(StagedImportStageAction.BatchRecordType, ct))!,
            "[Status] = @p2, [UpdatedAtUtc] = SYSUTCDATETIME(), [UpdatedBy] = @p0", "[Id] = @p1", [userName, batchId, status], new Dictionary<string, object?>(StringComparer.Ordinal) { ["status"] = status }, userName, ct);

    protected static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    protected static ActionOutcome Done(TranslatableText message, JsonObject p, Dictionary<string, string?> returned)
        => ActionOutcome.Done(message, EntityJson.Str(p["redirect"])?.Replace("{id}", returned["id"], StringComparison.Ordinal), returned);
}

/// <summary>
/// <c>record.import.commit</c> (SCRUM-1197): explicitly and idempotently commits all <c>Include</c> + <c>Valid</c> rows of a staged import batch
/// into the target <c>recordType</c>, stamping <c>committedRecordId</c> on each staged row and marking the batch <c>Committed</c>.
/// SCRUM-1305 (IA3): v2. With <c>profile</c> it reads the profile from the stage action (an old batch keeps the commit's own parameters); it follows the plan of
/// <see cref="StagedImportCommit.Plan"/> (rows, all-or-nothing or group; parents before children; a partial commit of the chosen rows) in one transaction, with the
/// rollups, the named <c>hooks.commit</c> step and the batch update inside it; updates of existing rows; the batch stays <c>InReview</c> while rows are pending.
/// </summary>
public sealed class StagedImportCommitAction(IServiceScopeFactory scopes) : StagedImportAction(scopes, HandlerKey, StagedImportGate.Commit)
{
    public const string HandlerKey = "record.import.commit";

    protected override void Check(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        StagedImportProfile.CheckIdentityKey(parameters["identityKey"], errors);
        StagedImportProfile.CheckProfileKey(parameters, errors);
        errors.ExpectRedirect(parameters);
    }

    public override async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (invocation.Parameters is not { } p) return ActionOutcome.Refused(Msg("The commit action is not set up.", "کنش ثبت نهایی درست تنظیم نشده است."));
        if (BatchId(invocation, p) is not { } batchId) return ActionOutcome.Refused(NoBatchId);
        using var scope = ActionScope.Open(Scopes);
        var (batch, refusal) = await OpenBatchAsync(scope.ServiceProvider, invocation, batchId, MayNotCommit, ct, StagedImportStageAction.BatchRecordType, StagedImportStageAction.RowRecordType);
        if (refusal is not null) return ActionOutcome.Refused(refusal);
        if (batch!.Is("Discarded")) return ActionOutcome.Refused(Msg("A discarded batch cannot be committed.", "دسته‌ی لغوشده قابل ثبت نهایی نیست."));
        if (batch.Is("Committed"))
            return Done(Msg($"This batch was already committed ({batch.Committed} rows). No duplicates were created.", $"این دسته قبلاً ثبت نهایی شده است ({batch.Committed} ردیف)؛ ردیف تکراری ایجاد نشد."),
                p, new() { ["id"] = Text(batchId), ["committed"] = "0", ["skipped"] = "0" });

        var selection = StagedImportCommit.Options.From(batch.Parameters).Partial ? StagedImportCommit.Selection.From(invocation.Values) : null;
        var result = await new StagedImportCommitRun(scope.ServiceProvider, batch.Target, batchId, batch.Parameters, invocation, ct).RunAsync(selection);
        if (result.Refusal is { } refused) return ActionOutcome.Refused(refused);

        var message = DefaultTexts.Format("stagedImport.committed", result.Committed, result.Skipped);   // SCRUM-1279: the texts are in default-texts.json
        if (result.Reasons.Count > 0)   // SCRUM-1250: a refused row says why (the first five reasons follow the counts)
        {
            string WithReasons(CultureInfo culture) => message.Resolve(culture) + " " + string.Join(" | ", result.Reasons.Take(5).Select(t => t.Resolve(culture)));
            message = Msg(WithReasons(CultureInfo.GetCultureInfo("en")), WithReasons(CultureInfo.GetCultureInfo("fa")));
        }
        return Done(message, p, new()
        {
            ["id"] = Text(batchId), ["committed"] = Text(result.Committed), ["skipped"] = Text(result.Skipped), ["created"] = Text(result.Created), ["updated"] = Text(result.Updated),
        });
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, MDR): whether a link of a profile applies to this row or block: <c>only: "last"</c> only for the last block of its row, and <c>ifMade: name</c> only when the link of that
    /// name made its row (<paramref name="made"/>: link name to whether it made a new row; a name no earlier link gave counts as not made).
    /// </summary>
    public static bool LinkApplies(JsonObject link, bool isLast, IReadOnlyDictionary<string, bool> made)
        => !(EntityJson.Str(link["only"]) == "last" && !isLast) && (EntityJson.Str(link["ifMade"]) is not { } needs || made.GetValueOrDefault(needs));
}

/// <summary>
/// <c>record.import.discard</c> (SCRUM-1197): marks a staged (not yet committed) import batch as <c>Discarded</c>.
/// Committed batches are immutable and cannot be discarded. SCRUM-1305: nor can a batch with partly committed rows (<c>InReview</c>); <c>profile</c> as for the commit.
/// </summary>
public sealed class StagedImportDiscardAction(IServiceScopeFactory scopes) : StagedImportAction(scopes, HandlerKey, StagedImportGate.Discard)
{
    public const string HandlerKey = "record.import.discard";

    protected override void Check(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        StagedImportProfile.CheckProfileKey(parameters, errors);
        errors.ExpectRedirect(parameters);
    }

    public override async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (invocation.Parameters is not { } p) return ActionOutcome.Refused(Msg("The discard action is not set up.", "کنش لغو درست تنظیم نشده است."));
        if (BatchId(invocation, p) is not { } batchId) return ActionOutcome.Refused(NoBatchId);
        using var scope = ActionScope.Open(Scopes);
        var (batch, refusal) = await OpenBatchAsync(scope.ServiceProvider, invocation, batchId, Msg("You do not have permission to discard this import.", "اجازه‌ی لغو این ایمپورت را ندارید."), ct, StagedImportStageAction.BatchRecordType);
        if (refusal is not null) return ActionOutcome.Refused(refusal);
        if (batch!.Is("Committed")) return ActionOutcome.Refused(Msg("A committed batch is immutable and cannot be discarded.", "دسته‌ی ثبت‌نهایی‌شده تغییرناپذیر است و قابل لغو نیست."));
        if (batch.Is(StagedImportCommit.InReview))
            return ActionOutcome.Refused(Msg("Some rows of this batch are committed, so it cannot be discarded. Reject the rows that are left.", "برخی ردیف‌های این دسته ثبت نهایی شده‌اند و دسته قابل لغو نیست. ردیف‌های باقی‌مانده را رد کنید."));

        await CloseAsync(scope.ServiceProvider, batchId, "Discarded", invocation.UserName, ct);
        return Done(Msg("Import batch discarded.", "دسته‌ی ایمپورت لغو شد."), p, new() { ["id"] = Text(batchId) });
    }
}

/// <summary>
/// <c>record.import.reject</c> (SCRUM-1305, IA3; MRS RejectRows and RejectByStatus): closes the chosen rows of a batch that are not committed (posted <c>rows</c>, ids separated by
/// commas, or <c>status</c>, a row status text) as <c>Rejected</c>, with who and when. A rejected row is never committed. A partly committed batch (<c>InReview</c>) with no row
/// left pending becomes <c>Committed</c>. Its right is the profile's <c>permissions.reject</c>, else the target's create right, as for the other verbs.
/// </summary>
public sealed class StagedImportRejectAction(IServiceScopeFactory scopes) : StagedImportAction(scopes, HandlerKey, StagedImportGate.Reject)
{
    public const string HandlerKey = "record.import.reject";
    public const int MaxRows = 1000;

    protected override void Check(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        StagedImportProfile.CheckProfileKey(parameters, errors);
        errors.ExpectRedirect(parameters);
    }

    public override async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (invocation.Parameters is not { } p) return ActionOutcome.Refused(Msg("The reject action is not set up.", "کنش رد درست تنظیم نشده است."));
        if (BatchId(invocation, p) is not { } batchId) return ActionOutcome.Refused(NoBatchId);
        if (StagedImportCommit.Selection.From(invocation.Values) is not { } selection) return ActionOutcome.Refused(Msg("Choose the rows to reject.", "ردیف‌هایی را که رد می‌شوند انتخاب کنید."));
        if (selection.Ids.Count > MaxRows) return ActionOutcome.Refused(Msg($"Choose at most {MaxRows} rows, or reject by status.", $"حداکثر {MaxRows} ردیف انتخاب کنید یا بر اساس وضعیت رد کنید."));

        using var scope = ActionScope.Open(Scopes);
        var (batch, refusal) = await OpenBatchAsync(scope.ServiceProvider, invocation, batchId, Msg("You do not have permission to reject rows of this import.", "اجازه‌ی رد ردیف‌های این ایمپورت را ندارید."), ct, StagedImportStageAction.RowRecordType);
        if (refusal is not null) return ActionOutcome.Refused(refusal);
        if (batch!.Status is "Committed" or "Discarded")
            return ActionOutcome.Refused(Msg("Rows of a committed or discarded batch cannot be rejected.", "ردیف‌های دسته‌ی ثبت‌نهایی‌شده یا لغوشده قابل رد نیستند."));

        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var byId = selection.Ids.Count > 0;
        var parameters = new List<object?> { invocation.UserName, batchId };
        parameters.AddRange(byId ? selection.Ids.Cast<object?>() : [selection.Status]);
        var which = byId ? $"[Id] IN ({string.Join(", ", Enumerable.Range(2, selection.Ids.Count).Select(i => "@p" + Text(i)))})" : "[RowStatus] = @p2";
        var count = await RecordDb.ExecuteAsync(db,
            $"UPDATE {RecordSql.Quoted(StagedImportStageAction.RowRecordType)} SET [Decision] = 'Rejected', [RowAction] = 'Reject', [ReviewedBy] = @p0, [ReviewedAt] = SYSUTCDATETIME(), [UpdatedAtUtc] = SYSUTCDATETIME(), [UpdatedBy] = @p0 "
            + $"WHERE [BatchId] = @p1 AND [CommittedRecordId] IS NULL AND {which};", parameters, ct);
        if (batch.Is(StagedImportCommit.InReview) && !await PendingAsync(db, batchId, ct)) await CloseAsync(scope.ServiceProvider, batchId, "Committed", invocation.UserName, ct);
        return Done(Msg($"{count} rows rejected.", $"{count} ردیف رد شد."), p, new() { ["id"] = Text(batchId), ["rejected"] = Text(count) });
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
        if (step is null) return (null, Msg($"The import step {name} is not available.", $"گام ایمپورت {name} در دسترس نیست."));
        var result = await step.RunAsync(call, ct);
        return result.Refused ? (result, TranslatableText.Of(("en", result.RefusedEn ?? result.RefusedFa), ("fa", result.RefusedFa ?? result.RefusedEn))) : (result, null);
    }

    public static TranslatableText Text(ImportStepError e) => Msg(e.En, e.Fa);
}
