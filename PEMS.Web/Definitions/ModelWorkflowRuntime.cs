using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// The runtime of the redesign workflow (SlugWorkflowShape: { slug, model, statuses, transitions }), the status lifecycle of ONE model m.x.

/// <summary>A record in the transaction of a step: its type, id and row (changed as the step goes on), the field of its status, and who takes the
/// step.</summary>
internal sealed record FlowRecord(IServiceProvider Services, PEMSDbContext Db, RecordModel Type, int Id, Dictionary<string, object?> Row,
    RecordField StatusField, ActionInvocation Invocation);

/// <summary>A move of a record in its flow: from <paramref name="Current"/> (as its column holds it: <paramref name="Stored"/>), with the comment, and the
/// employees of the actor and of the initiator.</summary>
internal sealed record FlowMove(FlowRecord On, ModelFlow Flow, string? Stored, string? Current, string? Comment, int? Actor, int? Initiator);

/// <summary>The runtime of a model's workflow (see the file comment).</summary>
public static partial class ModelFlows
{
    /// <summary>One history row; written only when the table exists (it is made at start by the schema applier from the admin module).</summary>
    public const string HistoryInsert = """
        IF OBJECT_ID(N'[admin].[workflow-history]', N'U') IS NOT NULL
        INSERT INTO [admin].[workflow-history] ([module], [model], [record], [transition], [from-status], [to-status], [comment], [role],
        [created-by], [employee], [action]) VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10);
        """;

    /// <summary>The history of one record, newest first: with the actor's employee, and for a carried-over row (<c>legacy</c>) the name of its
    /// action.</summary>
    public const string HistorySelect = """
        SELECT [transition], [from-status], [to-status], [comment], [role], [created-by], [created-at], [employee], [legacy], [action]
        FROM [admin].[workflow-history]
        WHERE [module] = @p0 AND [model] = @p1 AND [record] = @p2 ORDER BY [id] DESC;
        """;

    public const int MaxComment = 4000;

    /// <summary>The most transitions one posted list (<c>a,b,c</c>) names.</summary>
    public const int MaxListed = 30;

    /// <summary>The transitions a posted value names, in order: one slug, or a comma list (trimmed, empty and repeated names dropped, at most
    /// <see cref="MaxListed"/>).</summary>
    public static IReadOnlyList<string> Listed(string? posted)
    {
        if (string.IsNullOrWhiteSpace(posted)) return [];
        if (!posted.Contains(',')) return [posted.Trim()];
        return posted.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).Take(MaxListed)
            .ToList();
    }

    internal static TranslatableText NotSetUpText => EngineText("engine.workflowNotSetUp");

    private static ActionOutcome NotSetUp() => ActionOutcome.Refused(NotSetUpText);
    private static FlowCheck NotSetUpCheck() => new(false, true, NotSetUpText);

    /// <summary>The published flow of <paramref name="type"/> at its address (<see cref="RecordModel.FlowKey"/>); null for a type without a status field or
    /// without a flow.</summary>
    public static async Task<ModelFlow?> ForAsync(IServiceProvider services, RecordModel type, CancellationToken ct)
    {
        if (ModelFlow.StatusField(type) is null || !RecordSql.IsModelKey(type.FlowKey, out _, out _)) return null;
        var published = await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync(SlugKinds.Flow, type.FlowKey, "core", ct);
        var payload = published?.PayloadJson;
        if (ParameterSettings.Asks(payload))
            payload = (await new ParameterSettings(services).WithSettingsAsync(JsonNode.Parse(payload!), ct))!.ToJsonString(PemsJson.Options);
        return ModelFlow.Parse(type.FlowKey, payload);
    }

    /// <summary>One history row, with the employee of the user who wrote it and the act the step was (<see cref="FlowTransition.Action"/>).</summary>
    internal static Task WriteHistoryAsync(PEMSDbContext db, RecordModel type, int id, string? transition, string? from, string to, string? comment,
        string? role, string? userName, int? employee,
        CancellationToken ct, string? action = null)
    {
        RecordSql.IsModelKey(type.FlowKey, out var module, out var model);
        return RecordDb.ExecuteAsync(db, HistoryInsert, [module, model, id, transition, from, to, comment, role, userName, employee, action], ct);
    }

    /// <summary>The part of <see cref="CheckAsync"/> that depends on the user's rights only, no row read: one of the transition's roles (when it names roles),
    /// then the permission <c>m.x.{transition}</c> with the model's write roles. Null when they may; else why not. <see cref="CheckAsync"/> asks it first, and
    /// so does whoever lists who may take a step.</summary>
    public static async Task<TranslatableText?> RefusalAsync(IServiceProvider services, RecordModel type, FlowTransition transition,
        IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (!transition.Holds(roles))
            return EngineText("model.yourRoleMayNotTake");
        // On a responsible status only its candidates act (CheckAsync); the permission is checked there only when the step asks for it
        if (transition.FromResponsible && !transition.RequirePermission) return null;
        // a model and a flow beside a record have no right for each step: the roles above decide, and the right the step names
        if (type.StepsByRole)
            return transition.Permission is not { } named || await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(named, roles, ct) ? null
                : EngineText("model.permissionRequired", named);
        // none when everyone takes steps
        if (!await RecordAccess.CanWriteAsync(services, type, ModelOpenAccess.StepPermission(type, transition.Slug, transition.RequirePermission), roles, ct))
            return EngineText("model.youMayNotTakeStep");
        return null;
    }

    /// <summary>Whether the user may take <paramref name="transition"/> on <paramref name="row"/>.</summary>
    public static async Task<FlowCheck> CheckAsync(IServiceProvider services, RecordModel type, FlowTransition transition,
        IReadOnlyDictionary<string, object?> row, IReadOnlyCollection<string> roles,
        string? userName, CancellationToken ct, FlowParties? parties = null)
    {
        PEMSDbContext Db() => services.GetRequiredService<PEMSDbContext>();
        var recordId = ModelFlowActors.Employee(row.GetValueOrDefault("id"));
        if (transition.Lifecycle is not null && await OtherLifecycleAsync(services, type, transition, row, ct) is { } other) return other;
        if (transition.ByRoute) return new(false, false, RefusalTexts.NotAvailable);
        // A vote's approve or reject is offered to its participants only (no role, no permission; as the old parallel stage's participants), and cast as their
        // vote
        if (transition.ByVote) return await VoteCheckAsync(services, type, transition, row, ModelFlowActors.VoteRoles(roles, parties?.VoteAs), userName, ct);
        // who lacks only the named right sees why
        if (await RefusalAsync(services, type, transition, roles, ct) is { } refused)
            return new(false, transition.Permission is not null && transition.Holds(roles), refused);
        // a named row gate of the model (membership, involvement, role), the one the rows part of a flow asks
        if (transition.Gate is { } gate
            && (recordId is not { } gateId || !await RecordGates.AllowsAsync(services, Db(), type, gate, gateId, roles, userName, ct)))
            return new(false, true, RecordGates.MessageOf(type, gate));
        // a rule alone closes the step when the parties, the condition and the authority would let the user take it
        async Task<FlowCheck> ByRuleAsync(FlowCheck refused) => refused with { ByRule = (parties is null || RefusalOf(transition, parties) is null)
            && await UnmetAsync(services, transition, row, roles, userName, parties?.Actor, ct) is null && await UnauthorizedAsync() is null };
        async Task<FlowCheck?> UnauthorizedAsync()
            => transition.Authority is { } authority ? await ModelFlowAuthority.CheckAsync(services, authority, row, roles, ct) : null;
        if (await DeniedAsync(services, Db(), type, transition, row, recordId, roles, userName, ct) is { } denied) return await ByRuleAsync(denied);
        if (ModelFlowActors.Needs(transition))
        {
            if (parties is null)
            {
                if (recordId is not { } id || await ForAsync(services, type, ct) is not { } flow) return NotSetUpCheck();
                parties = await ModelFlowActors.PartiesAsync(Db(), flow, type, id, userName, ct, transition.FromResponsible);
            }
            if (RefusalOf(transition, parties) is { } sod) return sod;
        }
        if (await UnmetAsync(services, transition, row, roles, userName, parties?.Actor, ct) is { } unmet) return unmet;
        if (await BrokenAsync(services, type, transition, row, recordId, userName, ct) is { } broken) return await ByRuleAsync(broken);
        // the authority of the step, a rule table that names the role the actor must hold for this record
        if (await UnauthorizedAsync() is { } unauthorized) return unauthorized;
        // a step that belongs to an approval beside the record waits for it; the last question, so the reasons above are told first
        if (transition.Beside is not { } beside) return FlowCheck.Yes;
        var waits = recordId is { } besideId ? await beside.RefusalAsync(services, type, besideId, ct) : NotSetUpText;
        return waits is null ? FlowCheck.Yes : new(false, true, waits);
    }

    // the condition reads user.employee and user.discipline too (read only when it names them)
    private static async Task<FlowCheck?> UnmetAsync(IServiceProvider services, FlowTransition transition, IReadOnlyDictionary<string, object?> row,
        IReadOnlyCollection<string> roles, string? userName, int? actor, CancellationToken ct)
    {
        if (transition.Condition is not { Length: > 0 } condition) return null;
        var user = !FlowUser.Needs(condition) ? FlowUser.Of(userName, roles)
            : await FlowUser.OfAsync(services.GetRequiredService<PEMSDbContext>(), userName, roles, ct, actor, FlowUser.NeedsDomain(condition));
        return Unmet(condition, row, user);
    }

    // The guards, record rules over the record with the guards as its rules (RecordRules.CheckAsync); those that hold refuse the step with their messages (all
    // of them)
    private static async Task<FlowCheck?> BrokenAsync(IServiceProvider services, RecordModel type, FlowTransition transition,
        IReadOnlyDictionary<string, object?> row, int? recordId, string? userName, CancellationToken ct)
        => transition.Guards.Count > 0 && await RecordRules.CheckAsync(services, services.GetRequiredService<PEMSDbContext>(),
            type with { Rules = transition.Guards }, row, recordId, userName, ct) is { Count: > 0 } broken
            ? new(false, true, RefusalTexts.Join(broken.Select(RecordRules.MessageOf))) : null;

    // on a responsible status, the no-employee rule, the initiator and the candidates first
    private static FlowCheck? RefusalOf(FlowTransition transition, FlowParties parties)
        => (transition.FromResponsible ? ModelFlowActors.MayAct(transition, parties.Task, parties.Actor, parties.Initiator) : null)
            ?? ModelFlowActors.Refusal(transition, parties);

    // the step's own refusals over the record and the user (organization domain, steps already taken), each with its message
    private static async Task<FlowCheck?> DeniedAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, FlowTransition transition,
        IReadOnlyDictionary<string, object?> row, int? id, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        if (transition.Deny is not { } deny
            || transition.Denied(row, await FlowUser.ForStepAsync(db, type, id, userName, roles, FlowUser.Whens(deny).ToList(), ct)) is not { } denied)
            return null;
        var read = RefusalTexts.DenyRoots(RecordPosting.Shown(row), new Dictionary<string, string?>(), FlowUser.Of(userName, roles));
        return new(false, true, await RefusalTexts.FillAsync(services, type, denied, read, "row", ct));
    }

    /// <summary>Null when the record is of the step's lifecycle (<see cref="FlowTransition.Lifecycle"/>: <c>flow</c> has a start row, <c>legacy</c> has none);
    /// else the step is not offered.</summary>
    private static async Task<FlowCheck?> OtherLifecycleAsync(IServiceProvider services, RecordModel type, FlowTransition transition,
        IReadOnlyDictionary<string, object?> row, CancellationToken ct)
    {
        if (ModelFlowActors.Employee(row.GetValueOrDefault("id")) is not { } recordId || await ForAsync(services, type, ct) is not { } lifecycleFlow)
            return NotSetUpCheck();
        var started = await ModelFlowActors.StartedAsync(services.GetRequiredService<PEMSDbContext>(), lifecycleFlow, type, recordId, ct);
        return ModelFlowActors.OfLifecycle(transition.Lifecycle, started)
            ? null
            : new(false, false, EngineText("model.stepBelongsOtherLifecycleRecord"));
    }

    private static FlowCheck? Unmet(string condition, IReadOnlyDictionary<string, object?> row, FlowUser user)
    {
        try
        {
            var context = new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["record"] = RecordValues.InFlow(row),
                ["user"] = user.Root(),
            }, Clock.Now);
            return ExpressionCompiler.Compile(condition, SlugWorkflowShape.ConditionRoots).EvaluateCondition(context)
                ? null
                : new(false, true, EngineText("model.conditionStepDoesNotHold"));
        }
        catch (ExpressionException broken) { BrokenConditions.Told(broken); return new(false, true, EngineText("model.conditionStepCouldNotWorked")); }
    }

    /// <summary>Takes the transition <paramref name="transitionSlug"/> on the record <paramref name="id"/>: the checks, then in one transaction (the running
    /// one, else its own) the status move, the effects in their order and the history row. <paramref name="transitionSlug"/> may be a list (<c>a,b,c</c>, at
    /// most <see cref="MaxListed"/>): the first that leaves the current status and that the user may take now (the same <see cref="CheckAsync"/>) is
    /// taken.</summary>
    public static async Task<ActionOutcome> MoveAsync(IServiceProvider services, RecordModel type, int id, string? transitionSlug, string? comment,
        ActionInvocation invocation, CancellationToken ct,
        FlowAsk? ask = null)
    {
        var flow = await ForAsync(services, type, ct);
        var field = ModelFlow.StatusField(type);
        if (flow is null || field is null) return NotSetUp();
        var db = services.GetRequiredService<PEMSDbContext>();
        // Ruling 3: a selected candidate of the record's open task passes row access, as the old workflow.execute applied none to the stage's candidates under
        // the permission the step names, the holder finds every record.
        if (await RecordAccess.RowsForAsync(services, type, ask?.Permission, invocation.Roles, ct) is not { } seeing) return ActionOutcome.NotPermitted;
        if (await FlowPlace.RowAsync(db, type, id, ct) is not { } row) return type.NotFound();
        if (!type.StepsByRole && !await RecordRowAccess.CanSeeAsync(db, seeing, id, invocation.Roles, invocation.UserName, ct)
            && !await ModelFlowActors.IsSelectedCandidateAsync(db, type, id, invocation.UserName, ct)) return type.NotFound();
        var stored = row.GetValueOrDefault(field.Name) as string;
        var current = flow.At(type, stored);
        if (ask?.SkipIdle == true && flow.Idle(current)) return ActionOutcome.Done();
        // the action's deny rules over the record as shown, first
        if (ask?.Deny is { } deny
            && await RefusalTexts.DeniedAsync(services, db, type, deny, row, invocation, ct) is { } denied)
            return ActionOutcome.Refused(denied);
        // a record with a scope moves between the status rows of its scope
        if (ModelFlowRows.Of(flow, row) is { } scoped)
            return await ModelFlowRows.MoveAsync(services, db, flow, scoped, type, id, row, transitionSlug, comment, invocation, ct);
        var choice = await ChooseAsync(services, db, flow, type, id, row, current, Listed(transitionSlug), invocation, ct);
        if (choice.Transition is not { } transition)
            return ask?.SkipUnavailable == true ? ActionOutcome.Done(StaysOpen) : ActionOutcome.Refused(choice.Reason!);
        comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (CommentProblem(transition, comment) is { } problem) return ActionOutcome.Refused("comment", problem);

        // A refusal is not committed: the whole step is undone a deny rule a role of the user passes, read before the move changes the row; logged with the
        // move
        var overridden = transition.Deny is { } rules
            ? transition.Overridden(row, await FlowUser.ForStepAsync(db, type, id, invocation.UserName, invocation.Roles, FlowUser.Whens(rules).ToList(), ct))
                : null;
        var move = new FlowMove(new FlowRecord(services, db, type, id, row, field, invocation), flow, stored, current, comment, choice.Actor, choice.Initiator);
        return await RecordTransaction.RunAsync(db, async () =>
        {
            var outcome = transition.ByVote && flow.Status(current)?.Vote is { } vote ? await VoteAsync(move, transition, vote, ct)
                : await TakeAsync(move, transition, ct);
            if (outcome.Ok && overridden is not null) await FlowStepOverride.LogAsync(db, type, id, transition, overridden, comment, invocation, ct);
            return outcome;
        }, ct);
    }

    private static TranslatableText? CommentProblem(FlowTransition transition, string? comment)
        => comment is { Length: > MaxComment } ? EngineText("model.commentAtMostCharacters", MaxComment)
            : PEMS.Application.Common.WorkflowActionRules.ValidateAction(transition.Action, comment) is { } reason ? TranslatableText.Literal(reason)
            : transition.CommentRequired && comment is null ? ModelFlowRouting.CommentNeeded : null;

    /// <summary>The step of <paramref name="listed"/> the user takes now, with the actor's and the initiator's employees; without one, why.</summary>
    private sealed record Choice(FlowTransition? Transition, int? Actor, int? Initiator, TranslatableText? Reason = null);

    private static async Task<Choice> ChooseAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow, RecordModel type, int id,
        Dictionary<string, object?> row, string? current,
        IReadOnlyList<string> listed, ActionInvocation invocation, CancellationToken ct)
    {
        var named = listed.Select(name => flow.Named(current, name)).OfType<FlowTransition>().ToList();
        if (named.Count == 0) return new(null, null, null, await flow.NotAvailableAsync(services, type, current, listed, ct));
        // the actor's employee goes on the history row; the initiator is read only for a step with separation of duties
        var actor = await ModelFlowActors.EmployeeOfAsync(db, invocation.UserName, ct);
        TranslatableText? offered = null;
        foreach (var candidate in named)
        {
            // The initiator is read too when the flow has a responsible status (a requester-manager resolves from it), and the open task for a step that leaves
            // one
            var parties = new FlowParties(actor, null)
            {
                Task = candidate.FromResponsible ? await ModelFlowActors.OpenTaskAsync(db, type, id, ct)
                    : null, VoteAs = invocation.Values.GetValueOrDefault(ModelFlowActors.VoteAs)
            };
            if (ModelFlowActors.Needs(candidate) || flow.Statuses.Any(s => s.Responsible))
                parties = parties.With(await ModelFlowActors.StarterAsync(db, flow, type, id, ct), invocation.UserName);
            var check = await CheckAsync(services, type, candidate, row, invocation.Roles, invocation.UserName, ct, parties);
            if (check.Allowed) return new(candidate, actor, parties.Initiator);
            if (check.Offered || listed.Count == 1) offered ??= check.Reason ?? EngineText("model.youMayNotTakeStep");
        }
        return new(null, actor, null, offered ?? ModelFlowActors.NotACandidate);
    }

    private static TranslatableText StaysOpen => EngineText("model.savedWorkflowTaskStaysOpen");

    private static ActionOutcome DoneAt(int id, string? status)
        => ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["id"] = id.ToString(CultureInfo.InvariantCulture), ["status"] = status });

    /// <summary>The history of one record, newest first: transition, from, to, comment, role, who and when (UTC); empty when the history table is not made
    /// yet.</summary>
    public static async Task<List<Dictionary<string, object?>>> HistoryAsync(PEMSDbContext db, RecordModel type, int id, CancellationToken ct)
    {
        RecordSql.IsModelKey(type.FlowKey, out var module, out var model);
        try { return await RecordDb.RowsAsync(db, HistorySelect, [module, model, id],
            ["transition", "from-status", "to-status", "comment", "role", "created-by", "created-at", "employee", "legacy", "action"], ct); }
        catch (SqlException e) when (ModelFlowActors.NotMadeYet(e.Number)) { return []; }
    }
}
