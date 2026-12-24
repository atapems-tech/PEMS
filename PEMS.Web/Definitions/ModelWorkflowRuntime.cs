using System.Data.Common;
using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1264 (G1 of SCRUM-1250, design §3.1, §3.4d, §3.5): the runtime of the redesign workflow (SlugWorkflowShape: { slug, model, statuses, transitions }), the status lifecycle of ONE model m.x.
// The workflow drives the model's status field (its field of type status; the one with the slug "status" when there are several) in [m].[x]:
// - a new record starts in the initial status (record.create, record.createFrom and the create-record effect), and the start is written to the history;
// - a transition moves the record when its from names the current status, its target is a live status, the user holds one of its roles (when it names roles) and the permission m.x.<transition>,
//   and its condition (over record and user) holds; the status change and the effects (set-field, create-record, notify, call a named function), in their order, run in one transaction with the
//   history row; any refusal undoes all of it;
// - a retired status or transition is never offered or taken again; the status changes only through the transitions (record.update refuses a write of the status field).
// History is one row per move in [admin].[workflow-history] (a model of the admin module, made by the general schema applier like the ledger), the same facts RecordWorkflow keeps in the
// WorkflowPlatform history: the transition (the action), from, to, comment, the role it was taken in, who and when. Today's record types keep RecordWorkflow (workflow.start/execute) as they are.

/// <summary>SCRUM-1264: the runtime of a model's workflow (see the file comment).</summary>
public static partial class ModelFlows
{
    /// <summary>The history table: a model of the admin module (<c>model/core/admin.workflow-history.json</c>).</summary>
    public const string HistoryTable = "[admin].[workflow-history]";

    /// <summary>One history row; written only when the table exists (it is made at start by the schema applier from the admin module).</summary>
    public const string HistoryInsert = """
        IF OBJECT_ID(N'[admin].[workflow-history]', N'U') IS NOT NULL
        INSERT INTO [admin].[workflow-history] ([module], [model], [record], [transition], [from-status], [to-status], [comment], [role], [created-by], [employee]) VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9);
        """;

    /// <summary>The history of one record, newest first (SCRUM-1287: with the actor's employee, and the legacy mark and old action name of a row carried over from the old engine).</summary>
    public const string HistorySelect = """
        SELECT [transition], [from-status], [to-status], [comment], [role], [created-by], [created-at], [employee], [legacy], [action] FROM [admin].[workflow-history]
        WHERE [module] = @p0 AND [model] = @p1 AND [record] = @p2 ORDER BY [id] DESC;
        """;

    public const int MaxComment = 4000;   // SCRUM-1250 (E4): the old engine's comment length

    /// <summary>SCRUM-1250 (E4): the most transitions one posted list (<c>a,b,c</c>) names.</summary>
    public const int MaxListed = 30;

    /// <summary>SCRUM-1250 (E4): the transitions a posted value names, in order: one slug, or a comma list (trimmed, empty and repeated names dropped, at most <see cref="MaxListed"/>).</summary>
    public static IReadOnlyList<string> Listed(string? posted)
    {
        if (string.IsNullOrWhiteSpace(posted)) return [];
        if (!posted.Contains(',')) return [posted.Trim()];
        return posted.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).Take(MaxListed).ToList();
    }

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    internal static readonly TranslatableText NotSetUpText = TranslatableText.Of(("en", "The workflow is not set up."), ("fa", "گردش‌کار درست تنظیم نشده است."));

    private static ActionOutcome NotSetUp() => ActionOutcome.Refused(NotSetUpText);
    private static FlowCheck NotSetUpCheck() => new(false, true, NotSetUpText);

    /// <summary>The registered function of that name, or null.</summary>
    internal static INamedFunction? Function(IServiceProvider services, string? name) => services.GetServices<INamedFunction>().FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.Ordinal));

    /// <summary>Why a function refused, in both languages.</summary>
    private static TranslatableText ReasonOf(NamedFunctionResult result) => Msg(result.ReasonEn ?? result.ReasonFa ?? "The step was refused.", result.ReasonFa ?? result.ReasonEn ?? "گام پذیرفته نشد.");

    /// <summary>The workflow that drives <paramref name="type"/>: its published redesign workflow <c>m.x</c>, when the model has a status field; null for a record type or a model without one.</summary>
    public static async Task<ModelFlow?> ForAsync(IServiceProvider services, RecordType type, CancellationToken ct)
    {
        if (!type.IsModel || ModelFlow.StatusField(type) is null) return null;
        var published = await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync(SlugKinds.Workflow, type.Key, "core", ct);
        return ModelFlow.Parse(type.Key, published?.PayloadJson);
    }

    /// <summary>A new record starts in the initial status, whatever was posted for the status field (unless the flow keeps a given start, <see cref="ModelFlow.StartGiven"/>).</summary>
    public static void SetInitial(ModelFlow flow, RecordType type, Dictionary<string, object?> row)
    {
        if (ModelFlow.StatusField(type) is { } field && StartOf(flow, row.GetValueOrDefault(field.Name)) is { } start) row[field.Name] = start.Slug;
    }

    /// <summary>SCRUM-1080: the status a new record starts in: the given one when the flow keeps it and knows it, else the initial one.</summary>
    public static FlowStatus? StartOf(ModelFlow flow, object? given)
        => flow.StartGiven && flow.Status(given as string) is { Retired: false } status ? status : flow.Initial;

    /// <summary>
    /// The start of a new record <paramref name="row"/> (its <c>id</c> given) in the history (no transition, from nothing to the initial status); SCRUM-1287: its employee is the flow's initiator.
    /// SCRUM-1304: then the record enters the initial status (<see cref="EnterAsync"/>); a refusal (a Failed resolution) is returned and the caller undoes the create.
    /// </summary>
    public static async Task<ActionOutcome?> StartedAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow, RecordType type, Dictionary<string, object?> row, ActionInvocation invocation,
        CancellationToken ct)
    {
        if (StartOf(flow, ModelFlow.StatusField(type) is { } startField ? row.GetValueOrDefault(startField.Name) : null) is not { } initial) return null;
        var id = Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);
        var initiator = await ModelFlowActors.EmployeeOfAsync(db, invocation.UserName, ct);
        // SCRUM-1250 (wave 2, P17): a record with a scope starts in the status row its create picked; it gets no task
        if (ModelFlowRows.Of(flow, row) is { } rows)
        {
            if (RecordLookups.Id(row.GetValueOrDefault(EntityJson.Str(rows["field"]) ?? "")) is { } first)
                await WriteHistoryAsync(db, type, id, null, null, ModelFlowRows.StatusSlug(first), null, null, invocation.UserName, initiator, ct);
            return null;
        }
        await WriteHistoryAsync(db, type, id, null, null, initial.Slug, null, null, invocation.UserName, initiator, ct);
        return await EnterAsync(services, db, flow, type, row, null, initial.Slug, initiator, invocation, ct);
    }

    /// <summary>
    /// SCRUM-1304: the record <paramref name="row"/> enters <paramref name="status"/>, leaving <paramref name="left"/> (null on create), with <paramref name="initiator"/> the flow initiator's
    /// employee (<see cref="ModelFlowActors.EnterAsync"/>): the task of the status left is closed, the new status gets its task, and a responsible status its candidates or its skip.
    /// Runs in the caller's transaction; a refusal means the caller undoes everything.
    /// </summary>
    public static async Task<ActionOutcome?> EnterAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow, RecordType type, Dictionary<string, object?> row, string? left, string status,
        int? initiator, ActionInvocation invocation, CancellationToken ct, FlowTransition? by = null, int? also = null)
        => await ModelFlowActors.EnterAsync(flow, left, status, new FlowEntry(services, db, type, row, ModelFlow.StatusField(type)!, initiator, invocation) { Flow = flow, Also = also }, ct)
            ?? await ModelFlowRouting.SettledAsync(services, db, flow, type, row, left, by, invocation, ct);   // SCRUM-1069: the enter effects of the status it settled in

    /// <summary>One history row; SCRUM-1287: with the employee of the user who wrote it (as the old WorkflowHistory.UserId holds it).</summary>
    internal static Task WriteHistoryAsync(PEMSDbContext db, RecordType type, int id, string? transition, string? from, string to, string? comment, string? role, string? userName, int? employee,
        CancellationToken ct)
    {
        RecordSql.IsModelKey(type.Key, out var module, out var model);
        return RecordDb.ExecuteAsync(db, HistoryInsert, [module, model, id, transition, from, to, comment, role, userName, employee], ct);
    }

    /// <summary>
    /// SCRUM-1283: the part of <see cref="CheckAsync"/> that depends on the user's rights only, no row read: one of the transition's roles (when it names roles), then the permission
    /// <c>m.x.{transition}</c> with the model's write roles. Null when they may; else why not. <see cref="CheckAsync"/> asks it first, and so does whoever lists who may take a step.
    /// </summary>
    public static async Task<TranslatableText?> RefusalAsync(IServiceProvider services, RecordType type, FlowTransition transition, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (transition.Roles.Count > 0 && !transition.Roles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase)))
            return Msg("Your role may not take this step.", "نقش شما اجازه‌ی این گام را ندارد.");
        // SCRUM-1304: on a responsible status only its candidates act (CheckAsync); the permission is checked there only when the step asks for it (the old RequiredPermission)
        if (transition.FromResponsible && !transition.RequirePermission) return null;
        if (!await RecordAccess.CanWriteAsync(services, type, ModelOpenAccess.StepPermission(type, transition.Slug, transition.RequirePermission), roles, ct))   // SCRUM-1250 (E6): none when everyone takes steps
            return Msg("You may not take this step.", "اجازه‌ی این گام را ندارید.");
        return null;
    }

    /// <summary>
    /// Whether the user may take <paramref name="transition"/> on <paramref name="row"/>: one of its roles (when it names roles) and the permission <c>m.x.{transition}</c> (else it is not offered), then
    /// SCRUM-1287 separation of duties (<see cref="ModelFlowActors.Refusal"/>), then its condition over record and user (else it is offered but not allowed, with the reason).
    /// <paramref name="parties"/> are the actor's and the initiator's employees; when not given and the step needs them, they are read for the record <c>row["id"]</c>.
    /// </summary>
    public static async Task<FlowCheck> CheckAsync(IServiceProvider services, RecordType type, FlowTransition transition, IReadOnlyDictionary<string, object?> row, IReadOnlyCollection<string> roles,
        string? userName, CancellationToken ct, FlowParties? parties = null)
    {
        PEMSDbContext Db() => services.GetRequiredService<PEMSDbContext>();
        var recordId = ModelFlowActors.Employee(row.GetValueOrDefault("id"));
        // SCRUM-1323 (G-2LEG): a step of the other lifecycle of the record is not offered at all (as the old service refused it before any other check)
        if (transition.Lifecycle is not null && await OtherLifecycleAsync(services, type, transition, row, ct) is { } other) return other;
        if (transition.ByRoute) return new(false, false, RefusalTexts.NotAvailable);   // SCRUM-1069
        // SCRUM-1304 (E1-B11): a vote's approve or reject is offered to its participants only (no role, no permission; as the old parallel stage's participants), and cast as their vote
        if (transition.ByVote) return await VoteCheckAsync(services, type, transition, row, roles, userName, ct);
        if (await RefusalAsync(services, type, transition, roles, ct) is { } refused) return new(false, false, refused);
        // SCRUM-1250 (G2): a named row gate of the model (membership, involvement, role), the one the rows part of a flow asks
        if (transition.Gate is { } gate && (recordId is not { } gateId
            || !await RecordGates.AllowsAsync(services, Db(), type, gate, gateId, roles, userName, ct)))
            return new(false, true, RecordGates.MessageOf(type, gate));
        // SCRUM-1350: the step's own refusals over the record and the user (organization domain, steps already taken), each with its message
        if (transition.Deny is { } deny
            && transition.Denied(row, await FlowUser.ForStepAsync(Db(), type, recordId, userName, roles,
                FlowUser.Whens(deny).ToList(), ct)) is { } denied)
            return new(false, true, await RefusalTexts.FillAsync(services, type, denied, RefusalTexts.DenyRoots(RecordPosting.Shown(row), new Dictionary<string, string?>(), FlowUser.Of(userName, roles)), "row", ct));   // SCRUM-1383
        if (ModelFlowActors.Needs(transition))
        {
            if (parties is null)
            {
                if (recordId is not { } id || await ForAsync(services, type, ct) is not { } flow) return NotSetUpCheck();
                parties = await ModelFlowActors.PartiesAsync(Db(), flow, type, id, userName, ct, transition.FromResponsible);
            }
            // SCRUM-1304: on a responsible status, the no-employee rule, the initiator and the candidates first (the old order, WorkflowRuntimeService.cs:359-366)
            if (transition.FromResponsible && ModelFlowActors.MayAct(transition, parties.Task, parties.Actor, parties.Initiator) is { } candidate) return candidate;
            if (ModelFlowActors.Refusal(transition, parties) is { } sod) return sod;
        }
        // SCRUM-1250 (E5): the condition reads user.employee and user.discipline too (read only when it names them)
        if (transition.Condition is { Length: > 0 } condition
            && Unmet(condition, row, FlowUser.Needs(condition) ? await FlowUser.OfAsync(Db(), userName, roles, ct, parties?.Actor, FlowUser.NeedsDomain(condition)) : FlowUser.Of(userName, roles)) is { } unmet)
            return unmet;
        // SCRUM-1304 (E1-B5): the guards, record rules over the record with the guards as its rules (RecordRules.CheckAsync); those that hold refuse the step with their messages (SCRUM-1383: all of them)
        if (transition.Guards.Count > 0
            && await RecordRules.CheckAsync(services, Db(), type with { Rules = transition.Guards }, row, recordId, userName, ct) is { Count: > 0 } broken)
            return new(false, true, RefusalTexts.Join(broken.Select(RecordRules.MessageOf)));
        // SCRUM-1250 (ERP round 1): the authority of the step, a rule table that names the role the actor must hold for this record
        if (transition.Authority is { } authority && await ModelFlowAuthority.CheckAsync(services, authority, row, roles, ct) is { } unauthorized) return unauthorized;
        // SCRUM-1304 (E1-B6): the named check last, the same for the screen and the move (MoveAsync runs this check before the move)
        if (transition.CheckFunction is { } name) return await CheckedAsync(services, type, transition, row, roles, userName, name, ct);
        return FlowCheck.Yes;
    }

    /// <summary>
    /// SCRUM-1304 (E1-B6): runs the named function <paramref name="name"/> as the check of <paramref name="transition"/>: not registered is not set up; a refusal disables the step with its reason;
    /// a function that fails refuses with the generic reason (fail closed).
    /// </summary>
    private static async Task<FlowCheck> CheckedAsync(IServiceProvider services, RecordType type, FlowTransition transition, IReadOnlyDictionary<string, object?> row, IReadOnlyCollection<string> roles,
        string? userName, string name, CancellationToken ct)
    {
        if (Function(services, name) is not { } function) return NotSetUpCheck();
        var from = ModelFlow.StatusField(type) is { } field ? row.GetValueOrDefault(field.Name) as string : null;
        NamedFunctionResult result;
        try
        {
            result = await function.RunAsync(new NamedFunctionCall(type.Key, ModelFlowActors.Employee(row.GetValueOrDefault("id")) ?? 0, new Dictionary<string, object?>(row, StringComparer.Ordinal),
                transition.Slug, from, transition.To, userName, roles, services) { Check = true }, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            services.GetService<ILoggerFactory>()?.CreateLogger("PEMS.Web.Definitions.ModelFlows").LogError(e, "The check {Function} of the step {Transition} failed; the step is refused.", name, transition.Slug);
            return new(false, true, Msg("The step was refused.", "گام پذیرفته نشد."));
        }
        return result.Ok ? FlowCheck.Yes : new(false, true, ReasonOf(result));
    }

    /// <summary>
    /// SCRUM-1323 (G-2LEG): null when the record is of the step's lifecycle (<see cref="FlowTransition.Lifecycle"/>: <c>flow</c> has a start row, <c>legacy</c> has none); else the step is not
    /// offered. A record with no id or a flow that is not published is not set up (fail closed).
    /// </summary>
    private static async Task<FlowCheck?> OtherLifecycleAsync(IServiceProvider services, RecordType type, FlowTransition transition, IReadOnlyDictionary<string, object?> row, CancellationToken ct)
    {
        if (ModelFlowActors.Employee(row.GetValueOrDefault("id")) is not { } recordId || await ForAsync(services, type, ct) is not { } lifecycleFlow) return NotSetUpCheck();
        var started = await ModelFlowActors.StartedAsync(services.GetRequiredService<PEMSDbContext>(), lifecycleFlow, type, recordId, ct);
        return ModelFlowActors.OfLifecycle(transition.Lifecycle, started)
            ? null
            : new(false, false, Msg("This step belongs to the other lifecycle of the record.", "این گام به چرخه‌ی دیگرِ این رکورد تعلق دارد."));
    }

    /// <summary>SCRUM-1304 (E1-B11): allowed when the user has a pending vote on the open task of the status the step leaves; otherwise not offered.</summary>
    private static async Task<FlowCheck> VoteCheckAsync(IServiceProvider services, RecordType type, FlowTransition transition, IReadOnlyDictionary<string, object?> row,
        IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        if (ModelFlowActors.Employee(row.GetValueOrDefault("id")) is not { } id || ModelFlow.StatusField(type) is not { } field || row.GetValueOrDefault(field.Name) is not string status)
            return new(false, false, ModelFlowActors.NoVote);
        var slots = await ModelFlowActors.SlotsAsync(db, type, id, status, ct);
        var employee = await ModelFlowActors.EmployeeOfAsync(db, userName, ct);
        var each = (await ForAsync(services, type, ct))?.Status(status)?.Vote?.Each;   // SCRUM-1250 (G1)
        var member = each is null ? null : await ModelFlowActors.MemberAsync(db, each, employee, ct);
        return ModelFlowActors.Slot(slots, userName, roles, employee, transition.PerRoleVote, member) is null ? new(false, false, ModelFlowActors.NoVote) : FlowCheck.Yes;
    }

    /// <summary>The refusal of a transition's condition over record and user, or null when it holds.</summary>
    private static FlowCheck? Unmet(string condition, IReadOnlyDictionary<string, object?> row, FlowUser user)
    {
        try
        {
            var context = new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["record"] = row.ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal),
                ["user"] = user.Root(),
            }, DateTime.Now);
            return ExpressionCompiler.Compile(condition, SlugWorkflowShape.ConditionRoots).EvaluateCondition(context)
                ? null
                : new(false, true, Msg("The condition of this step does not hold yet.", "شرط این گام هنوز برقرار نیست."));
        }
        catch (ExpressionException) { return new(false, true, Msg("The condition of this step could not be worked out.", "شرط این گام قابل محاسبه نبود.")); }
    }

    /// <summary>
    /// Takes the transition <paramref name="transitionSlug"/> on the record <paramref name="id"/>: the checks, then in one transaction (the running one, else its own) the status move, the effects in
    /// their order and the history row. Returns the new status as <c>status</c> and the record as <c>id</c>.
    /// SCRUM-1250 (E4): <paramref name="transitionSlug"/> may be a list (<c>a,b,c</c>, at most <see cref="MaxListed"/>): the first that leaves the current status and that the user may take now (the
    /// same <see cref="CheckAsync"/>) is taken; when none may, the reason of the first one offered (its condition, guard or check), else the old engine's refusal
    /// (<see cref="ModelFlowActors.NotACandidate"/>). <paramref name="deny"/> are the action's deny rules (<c>[{ when, message }]</c> over <c>row</c>, <c>values</c> and <c>user</c>), checked on
    /// the record as it is shown before a step is chosen; the first that holds refuses with its message.
    /// </summary>
    public static async Task<ActionOutcome> MoveAsync(IServiceProvider services, RecordType type, int id, string? transitionSlug, string? comment, ActionInvocation invocation, CancellationToken ct,
        JsonNode? deny = null, string? permission = null)
    {
        var flow = await ForAsync(services, type, ct);
        var field = ModelFlow.StatusField(type);
        if (flow is null || field is null) return NotSetUp();
        var db = services.GetRequiredService<PEMSDbContext>();
        // ruling 3 (SCRUM-1304): a selected candidate of the record's open task passes row access, as the old workflow.execute applied none to the stage's candidates
        // SCRUM-1364: under the permission the step names, the holder finds every record; the step's own roles, gate and guards still decide
        if (await RecordAccess.RowsForAsync(services, type, permission, invocation.Roles, ct) is not { } seeing) return ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."));   // SCRUM-1250 (wave 2b): a row access rule that reads the user's grant or another model's row access (from) needs the type bound to the user
        if (await RecordFields.RowAsync(db, type, id, ct) is not { } row
            || (!await RecordRowAccess.CanSeeAsync(db, seeing, id, invocation.Roles, invocation.UserName, ct) && !await ModelFlowActors.IsSelectedCandidateAsync(db, type, id, invocation.UserName, ct)))
            return type.NotFound();
        var stored = row.GetValueOrDefault(field.Name) as string;
        var current = flow.Current(stored);
        // SCRUM-1250 (E4): the action's deny rules over the record as shown, first
        if (deny is not null
            && await RefusalTexts.DeniedAsync(services, db, type, deny, row, invocation, ct) is { } denied)
            return ActionOutcome.Refused(denied);
        // SCRUM-1250 (wave 2, P17): a record with a scope moves between the status rows of its scope
        if (ModelFlowRows.Of(flow, row) is { } scoped) return await ModelFlowRows.MoveAsync(services, db, flow, scoped, type, id, row, transitionSlug, comment, invocation, ct);
        var listed = Listed(transitionSlug);
        // SCRUM-1287: the actor's employee goes on the history row; the initiator is read only for a step with separation of duties
        int? actor = null, initiator = null;
        FlowTransition? transition = null;
        TranslatableText? firstReason = null;
        var actorRead = false;
        foreach (var name in listed)
        {
            if (flow.Leaving(current, name) is not { } candidate) continue;
            if (!actorRead) { actor = await ModelFlowActors.EmployeeOfAsync(db, invocation.UserName, ct); actorRead = true; }
            // SCRUM-1304: the initiator is read too when the flow has a responsible status (a requester-manager resolves from it), and the open task for a step that leaves one
            var candidateInitiator = ModelFlowActors.Needs(candidate) || flow.Statuses.Any(s => s.Responsible) ? await ModelFlowActors.InitiatorAsync(db, flow, type, id, ct) : null;
            var parties = new FlowParties(actor, candidateInitiator) { Task = candidate.FromResponsible ? await ModelFlowActors.OpenTaskAsync(db, type, id, ct) : null };
            var check = await CheckAsync(services, type, candidate, row, invocation.Roles, invocation.UserName, ct, parties);
            if (check.Allowed) { transition = candidate; initiator = candidateInitiator; break; }
            var reason = check.Reason ?? Msg("You may not take this step.", "اجازه‌ی این گام را ندارید.");
            if (listed.Count == 1) return ActionOutcome.Refused(reason);
            if (check.Offered) firstReason ??= reason;
        }
        if (transition is null)
            return listed.Count <= 1
                ? ActionOutcome.Refused(await flow.NotAvailableAsync(services, type, current, listed, ct))
                : ActionOutcome.Refused(firstReason ?? (listed.Any(name => flow.Leaving(current, name) is not null) ? ModelFlowActors.NotACandidate : await flow.NotAvailableAsync(services, type, current, listed, ct)));
        comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (comment is { Length: > MaxComment }) return ActionOutcome.Refused("comment", Msg($"The comment has at most {MaxComment} characters.", $"توضیح حداکثر {MaxComment} نویسه است."));

        if (transition.CommentRequired && comment is null) return ActionOutcome.Refused("comment", ModelFlowRouting.CommentNeeded);   // SCRUM-1069

        // a refusal is not committed: the whole step is undone
        // SCRUM-1350: a deny rule a role of the user passes, read before the move changes the row; logged with the move
        var overridden = transition.Deny is { } rules
            ? transition.Overridden(row, await FlowUser.ForStepAsync(db, type, id, invocation.UserName, invocation.Roles, FlowUser.Whens(rules).ToList(), ct)) : null;
        return await RecordTransaction.RunAsync(db, async () =>
        {
            var outcome = transition.ByVote && flow.Status(current)?.Vote is { } vote
                ? await VoteAsync(services, db, flow, type, id, row, field, stored, current, transition, vote, comment, actor, initiator, invocation, ct)
                : await TakeAsync(services, db, flow, type, id, row, field, stored, current, transition, comment, actor, initiator, invocation, ct);
            if (outcome.Ok && overridden is not null) await FlowStepOverride.LogAsync(db, type, id, transition, overridden, comment, invocation, ct);
            return outcome;
        }, ct);
    }

    /// <summary>
    /// SCRUM-1304 (E1-B12): takes <paramref name="transitionSlug"/> on the record as the system (a timer): no role, permission or candidate check, the move, effects, history and entry in one
    /// transaction, from the status the record is in. Not taken (refused) when the record is gone or the step does not leave its status any more.
    /// </summary>
    public static async Task<ActionOutcome> TakeAsSystemAsync(IServiceProvider services, RecordType type, int id, string transitionSlug, CancellationToken ct)
    {
        if (await ForAsync(services, type, ct) is not { } flow || ModelFlow.StatusField(type) is not { } field) return NotSetUp();
        var db = services.GetRequiredService<PEMSDbContext>();
        if (await RecordFields.RowAsync(db, type, id, ct) is not { } row) return type.NotFound();
        var stored = row.GetValueOrDefault(field.Name) as string;
        var current = flow.Current(stored);
        if (flow.Leaving(current, transitionSlug) is not { } transition)
            return ActionOutcome.Refused(RefusalTexts.NotAvailable);
        var initiator = flow.Statuses.Any(s => s.Responsible) ? await ModelFlowActors.InitiatorAsync(db, flow, type, id, ct) : null;
        return await RecordTransaction.RunAsync(db, () => TakeAsync(services, db, flow, type, id, row, field, stored, current, transition, null, null, initiator,
            new ActionInvocation(new Dictionary<string, string?>(), "fa", [], ModelFlowTimers.SystemUser), ct), ct);
    }

    /// <summary>
    /// SCRUM-1304 (E1-B11): casts the user's vote (Approve for the vote's approve step, Reject for its reject step) and, when the votes decide (ApprovalOutcome.Decide, the old rule), takes the
    /// step they decide in the same transaction; while they wait, the record stays where it is.
    /// </summary>
    private static async Task<ActionOutcome> VoteAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow, RecordType type, int id, Dictionary<string, object?> row, RecordField field,
        string? stored, string? current, FlowTransition transition, FlowVote vote, string? comment, int? actor, int? initiator, ActionInvocation invocation, CancellationToken ct)
    {
        var slots = await ModelFlowActors.SlotsAsync(db, type, id, current ?? "", ct);
        var member = vote.Each is null ? null : await ModelFlowActors.MemberAsync(db, vote.Each, actor, ct);
        if (ModelFlowActors.Slot(slots, invocation.UserName, invocation.Roles, actor, vote.PerRole, member) is not { } slot) return ActionOutcome.Refused(ModelFlowActors.NoVote);
        var decision = transition.Slug == vote.Approve ? "Approve" : "Reject";
        if (vote.Choices is { } choices)   // SCRUM-1250 (G1): the posted decision is one of the choices; a comment is a response that does not reject (the approve step records it as Comment)
        {
            var asked = invocation.Values.GetValueOrDefault("decision")?.Trim().ToLowerInvariant();
            if (asked is { Length: > 0 } && (!choices.Contains(asked) || (asked == "reject") != (decision == "Reject")))
                return ActionOutcome.Refused("decision", Msg("The decision is not one of the choices of this vote.", "تصمیم یکی از گزینه‌های این رأی‌گیری نیست."));
            if (asked == "comment") decision = "Comment";
        }
        if (await RecordDb.ExecuteAsync(db, ModelFlowActors.VoteCast, [slot.Id, decision, comment, invocation.UserName], ct) == 0) return ActionOutcome.Refused(ModelFlowActors.NoVote);
        if (vote.EachVote)   // SCRUM-1250 (MOC fix round): the step's effects with this vote (the deciding vote does not run them twice)
            foreach (var effect in transition.Effects)
                if (await RunEffectAsync(services, db, type, id, row, field, transition, current, effect, invocation, ct) is { } refused) return refused;
        var next = ModelFlowActors.Next(vote, await ModelFlowActors.SlotsAsync(db, type, id, current ?? "", ct));
        if (next is null || flow.Leaving(current, next) is not { } decided)
            return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["id"] = id.ToString(CultureInfo.InvariantCulture), ["status"] = stored });
        return await TakeAsync(services, db, flow, type, id, row, field, stored, current, decided, comment, actor, initiator, invocation, ct, effects: !(vote.EachVote && decided.Slug == transition.Slug));
    }

    /// <summary>
    /// The move itself, in the caller's transaction: the status, the computed fields and rollups, the effects in their order, the history row and the entry into the new status. A refusal
    /// leaves the transaction for the caller to undo.
    /// </summary>
    private static async Task<ActionOutcome> TakeAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow, RecordType type, int id, Dictionary<string, object?> row, RecordField field,
        string? stored, string? current, FlowTransition transition, string? comment, int? actor, int? initiator, ActionInvocation invocation, CancellationToken ct, bool effects = true)
    {
        // SCRUM-1069: the whole route first; a step may end in its route's "otherwise" instead
        if (transition.Route is not null)
        {
            var (chosen, unrouted) = await ModelFlowRouting.ChooseAsync(services, db, flow, type, id, row, transition, new FlowEntry(services, db, type, row, field, initiator, invocation) { Flow = flow }, invocation, ct);
            if (unrouted is not null) return unrouted;
            transition = chosen;
        }
        // the move, only from the status that was read (a second click or another user in between changes nothing)
        // SCRUM-1323 (G-WA): the status column as the table stores it (an adopted entity's own values), and only the stamp columns the table has
        var (statusColumn, storedTo) = ModelAdoptions.WriteColumn(type, field.Name, transition.To);
        var parameters = new List<object?> { storedTo, PEMS.Application.Common.ActorName.Resolve(invocation.UserName), id };
        var still = stored is null ? $"{RecordSql.Column(type, field.Name)} IS NULL" : $"{RecordSql.Column(type, field.Name)} = @p3";
        if (stored is not null) parameters.Add(stored);
        var moved = await RecordAudit.UpdateAsync(db, type, $"{statusColumn} = @p0{ModelAdoptions.Stamp(type, "@p1")}", $"{RecordSql.Sys(type, "id")} = @p2 AND {still}", parameters,   // SCRUM-1250: with its audit row
            new Dictionary<string, object?>(StringComparer.Ordinal) { [field.Name] = transition.To }, invocation.UserName, ct);
        if (moved == 0) return ActionOutcome.Refused(Msg("The record was changed meanwhile; reload and try again.", "رکورد هم‌زمان تغییر کرد؛ دوباره بارگذاری کنید و دوباره تلاش کنید."));
        var before = new Dictionary<string, object?>(row, StringComparer.Ordinal);
        row[field.Name] = transition.To;
        // SCRUM-1304 (E1-B4): the computed fields and the parents' rollups follow the move (RecordWrites, no save rule, as a move never ran them)
        if (await RecordWrites.AfterStatusMoveAsync(services, db, type, before, row, invocation.UserName, ct) is { } uncomputable) return uncomputable;

        foreach (var effect in effects ? transition.Effects : Array.Empty<FlowEffect>())
            if (await RunEffectAsync(services, db, type, id, row, field, transition, current, effect, invocation, ct) is { } refused) return refused;   // the transaction is undone (own is disposed uncommitted)

        var role = transition.Roles.FirstOrDefault(r => invocation.Roles.Contains(r, StringComparer.OrdinalIgnoreCase));
        var landed = row.GetValueOrDefault(field.Name) as string ?? transition.To;   // SCRUM-1250 (ERP round 1): a settle effect may land the record in another status than the step's target
        await WriteHistoryAsync(db, type, id, transition.Slug, current, landed, comment, role, invocation.UserName, actor, ct);
        // SCRUM-1304: the task of the status left is closed and the status entered gets its own (its candidates, or its skips); a Failed resolution undoes the whole move
        if (await EnterAsync(services, db, flow, type, row, current, landed, initiator, invocation, ct, transition) is { } unentered) return unentered;
        return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["id"] = id.ToString(CultureInfo.InvariantCulture), ["status"] = row.GetValueOrDefault(field.Name) as string ?? transition.To });
    }

    /// <summary>The history of one record, newest first: transition, from, to, comment, role, who and when (UTC); empty when the history table is not made yet.</summary>
    public static async Task<List<Dictionary<string, object?>>> HistoryAsync(PEMSDbContext db, RecordType type, int id, CancellationToken ct)
    {
        RecordSql.IsModelKey(type.Key, out var module, out var model);
        try { return await RecordDb.RowsAsync(db, HistorySelect, [module, model, id], ["transition", "from-status", "to-status", "comment", "role", "created-by", "created-at", "employee", "legacy", "action"], ct); }
        catch (DbException) { return []; }
    }
}
