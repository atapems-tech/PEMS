using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Web.Models;

namespace PEMS.Web.Definitions;

/// <summary>
/// What an action asks of <see cref="ModelFlows.MoveAsync"/> besides the step: its deny rules (<c>[{ when, message }]</c> over <c>row</c>, <c>values</c> and
/// <c>user</c>), checked on the record as it is shown before a step is chosen; the permission it reads every row under; <c>"idle": "skip"</c>, a record whose
/// flow does not run is left as it is, and <c>"unavailable": "skip"</c>, a step the user may not take is left out and the message says that the task stays
/// open.
/// </summary>
public sealed record FlowAsk(JsonNode? Deny, string? Permission, bool SkipIdle, bool SkipUnavailable)
{
    public static FlowAsk Of(JsonObject? p) => new(p?["deny"], Str(p?[RecordAccess.Permission]), Str(p?["idle"]) == "skip", Str(p?["unavailable"]) == "skip");
}

/// <summary>
/// <c>workflow.transition</c> takes a transition of a model's workflow. Parameters: <c>recordType</c> (the model <c>m.x</c>). Values: <c>id</c> (or
/// <c>instanceId</c>, as the <c>workflow-action-bar</c> posts it), <c>transition</c> (or <c>actionType</c>), <c>comment</c>. The checks and the move are
/// <see cref="ModelFlows.MoveAsync"/>. Derived for every model with a workflow as the action <c>m.x.transition</c>; the API posts it as <c>POST
/// /api/m/x/{id}/{transition}</c>.
/// <c>transition</c> may be a comma list, of which the first the user may take now is taken (<see cref="ModelFlows.MoveAsync"/>); the parameter <c>deny</c>
/// (<c>[{ "when": "row.status == 'closed'", "message": { "en", "fa" } }]</c>, over <c>row</c>, <c>values</c> and <c>user</c> with <c>user.employee</c> and
/// <c>user.discipline</c>) refuses before a step is chosen, with its own message. <c>recordType</c> may be a record type, and <c>flow</c> a flow beside the
/// record (<see cref="FlowPlace"/>); the step may be named by its act (<c>Approve</c>), the record by <c>recordId</c>; the value <c>participants</c> names who
/// votes in the status entered; <c>idle</c>, <c>unavailable</c>: <see cref="FlowAsk"/>; <c>actAs</c>: <see cref="ActAs"/>; the value <c>voteAs</c> names the
/// role whose vote is cast (<see cref="ModelFlowActors.VoteAs"/>).
/// </summary>
public sealed class WorkflowTransitionAction(IServiceScopeFactory scopes) : DefinitionHandler("workflow.transition"), IActionHandler,
    IAccessGate<ActionInvocation>
{
    /// <summary>
    /// the rights part of the run's check (<see cref="ModelFlows.RefusalAsync"/>) for the posted transition; true when no transition of the model's flow is
    /// named (the run refuses that for another reason). True for a list too: the run checks each listed step with the same check, and refuses one the user may
    /// take none of with the old engine's text.
    /// </summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var slug = Asked(invocation);
        if (ModelFlows.Listed(slug).Count > 1) return true;
        using var scope = ActionScope.Open(scopes);
        var type = await NamedAsync(scope.ServiceProvider, invocation, ct);
        if (type is null || await ModelFlows.ForAsync(scope.ServiceProvider, type, ct) is not { } flow) return true;
        // no step named yet (the page posts it): the action is open to a user who may take at least one step of the flow, not to everyone
        if (string.IsNullOrEmpty(slug))
        {
            foreach (var any in flow.Transitions)
                if (await ModelFlows.RefusalAsync(scope.ServiceProvider, type, any, invocation.Roles, ct) is null) return true;
            return flow.Transitions.Count == 0;
        }
        var transition = flow.Transitions.FirstOrDefault(x => string.Equals(x.Slug, slug, StringComparison.Ordinal));
        return transition is null || await ModelFlows.RefusalAsync(scope.ServiceProvider, type, transition, invocation.Roles, ct) is null;
    }

    private static Task<RecordType?> NamedAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
        => FlowPlace.NamedAsync(services, Str(invocation.Parameters?["recordType"]), Str(invocation.Parameters?[FlowStep.Flow]), ct);

    /// <summary>The step the request names.</summary>
    private static string? Asked(ActionInvocation invocation)
        => (invocation.Values.GetValueOrDefault("transition") is { Length: > 0 } transition ? transition
            : invocation.Values.GetValueOrDefault("actionType"))?.Trim();

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = EntityJson.CheckDeny(parameters?["deny"]).ToList();
        RecordFields.CheckKey(parameters, errors);
        FlowStep.CheckFlow(parameters, errors);
        foreach (var name in new[] { "idle", "unavailable" })
            if (parameters?[name] is { } skip && Str(skip) != "skip") errors.WrongType("/" + name, name + " is \"skip\".");
        if (parameters?[ActAs] is { } actAs
            && !(Str(actAs) is { Length: > 0 and <= 100 } template
            && (template.Contains("{employee}", StringComparison.Ordinal) || template.Contains("{discipline}", StringComparison.Ordinal))))
            errors.WrongType("/" + ActAs, "actAs is a participant name with {employee} or {discipline} of the signed-in user.");
        if (parameters?["version"] is { } version && !RecordSql.IsName(Str(version)))
            errors.WrongType("/version", "version is the name of the posted row version.");
        if (parameters?["stale"] is { } stale) DataSourceDefinitionKind.CheckLabel(stale, "/stale", errors);
        RecordAccess.CheckPermission(parameters?[RecordAccess.Permission], "/permission", errors);
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var values = invocation.Values;
        if (!int.TryParse(new[] { "id", "recordId", "instanceId" }.Select(name => values.GetValueOrDefault(name)).FirstOrDefault(v => !string.IsNullOrEmpty(v)),
            NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            return ActionOutcome.Refused(RefusalTexts.Missing);
        var transition = Asked(invocation);
        if (string.IsNullOrEmpty(transition)) transition = values.GetValueOrDefault("to")?.Trim();   // the status row a record with a scope moves to
        using var scope = ActionScope.Open(scopes);
        var type = await NamedAsync(scope.ServiceProvider, invocation, ct);
        if (type is null) return ActionOutcome.NotSetUp;
        // "version" = the posted name of the row version the page was built on, "stale" = the refusal text; a changed row is refused before the move
        if (Str(invocation.Parameters?["version"]) is { Length: > 0 } versionName && values.GetValueOrDefault(versionName) is { Length: > 0 } postedVersion)
        {
            var stale = invocation.Parameters?["stale"] is JsonObject staleText && staleText.Deserialize<TranslatableText>(PemsJson.Options) is { } own ? own
                : RefusalTexts.Stale;
            var column = ModelViews.VersionColumnOf(type);
            var bytes = RecordWrites.Version(postedVersion);
            var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
            if (bytes is null || column is null
                || Convert.ToInt32(await RecordDb.ScalarAsync(db,
                    $"SELECT COUNT(*) FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, "id")} = @p0 AND {column} = @p1;", [id, bytes], ct),
                    CultureInfo.InvariantCulture) == 0)
                return ActionOutcome.Refused(stale);
        }
        return await ModelFlows.MoveAsync(scope.ServiceProvider, type, id, transition, values.GetValueOrDefault("comment"),
            await AsAsync(scope.ServiceProvider, invocation, ct), ct, FlowAsk.Of(invocation.Parameters));
    }

    /// <summary>The parameter that names a participant the user stands for besides their roles, by a fact of their own: <c>"actAs":
    /// "Unit:{discipline}"</c>.</summary>
    public const string ActAs = "actAs";

    /// <summary>The participant name of an <see cref="ActAs"/> template for this user; null when the user lacks a fact it names. Pure.</summary>
    public static string? Participant(string template, FlowUser user)
    {
        if (template.Contains("{employee}", StringComparison.Ordinal) && user.Employee is null || template.Contains("{discipline}", StringComparison.Ordinal)
            && user.Discipline is null) return null;
        return template.Replace("{employee}", user.Employee?.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{discipline}", user.Discipline?.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private static async Task<ActionInvocation> AsAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
        => Str(invocation.Parameters?[ActAs]) is { } template
            && Participant(template, await FlowUser.OfAsync(services.GetRequiredService<PEMSDbContext>(), invocation.UserName, invocation.Roles,
                ct)) is { } participant
            ? invocation with { Roles = [.. invocation.Roles, participant] } : invocation;
}

/// <summary>
/// the workflow of one model record for its detail screen, in the rows the <c>entity-workflow</c> component reads (their parts):
/// <c>{ "kind": "grid", "provider": "model-workflow", "parameters": { "recordType": "m.x" } }</c>, read as <c>/d/m.x.workflow?f.id=..&amp;f.part=..</c>. Parts:
/// <c>instance</c> (instanceId is the record id, status, stage); <c>stage</c> (each live status: done when the record has been there, current, else upcoming);
/// <c>action</c> (each transition that leaves the current status and that the user's roles and the permission <c>m.x.{transition}</c> allow; one whose
/// condition does not hold is shown disabled with the reason); <c>history</c> (title, detail from → to, actor, comment, when, tone). Derived for every model
/// with a workflow as the data source <c>m.x.workflow</c>.
/// </summary>
public sealed class ModelWorkflowProvider(IServiceScopeFactory scopes) : DefinitionHandler("model-workflow"), IGridDataProvider, IAccessGate<GridDataRequest>
{
    /// <summary>The read of the record type, as the run checks it once a record is named.</summary>
    public Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    /// <summary>The values <c>f.part</c> may take besides <c>votes</c>.</summary>
    public static readonly IReadOnlySet<string> Parts = new HashSet<string>(StringComparer.Ordinal) { "instance", "stages", "actions", "history" };

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        FlowStep.CheckFlow(parameters, errors);
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        string? Filter(string name) => request.Grid.Filters.FirstOrDefault(f => name.Equals(f.Field, StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
        if (!int.TryParse(Filter("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return ([], 0);
        var part = Filter("part") is { Length: > 0 } p ? p : null;
        if (part is not null && part != "votes" && !Parts.Contains(part)) throw new GridQueryException("part is instance, stages, actions, history or votes.");
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var (gated, may) = await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct);   // the gate MayAsync asks
        if (gated is null) throw new GridQueryException("unknown model");
        if (!may) throw new UnauthorizedAccessException();
        if (await FlowPlace.NamedAsync(services, gated, request.Parameters.GetValueOrDefault(FlowStep.Flow), ct) is not { } type) return ([], 0);
        var flow = await ModelFlows.ForAsync(services, type, ct);
        var field = ModelFlow.StatusField(type);
        if (flow is null || field is null) return ([], 0);
        var db = services.GetRequiredService<PEMSDbContext>();
        if (await FlowPlace.RowAsync(db, type, id, ct) is not { } row
            || (!await RecordRowAccess.CanSeeAsync(db, type, id, request.Roles, request.UserName, ct)
                && !await ModelFlowActors.IsSelectedCandidateAsync(db, type, id, request.UserName, ct)))
            return ([], 0);

        if (part == "votes") { var lines = await ModelFlowActors.VoteLinesAsync(db, flow, type, id, ct); return (lines, lines.Count); }   // the review list
        // a record with a scope shows the statuses and the steps of its scope; a step needs the rows' gate only
        var storedStatus = row.GetValueOrDefault(field.Name);
        var gateOpen = true;
        if (ModelFlowRows.Of(flow, row) is { } scoped)
        {
            if (await ModelFlowRows.ResolveAsync(services, db, flow, scoped, row, ct) is not { } resolved) return ([], 0);
            flow = resolved.Flow;
            storedStatus = ModelFlowRows.Current(flow, scoped, row);
            gateOpen = Str(scoped["gate"]) is not { } gate || await RecordGates.AllowsAsync(services, db, type, gate, id, request.Roles, request.UserName, ct);
        }
        var history = part is null or "stages" or "history" ? await ModelFlows.HistoryAsync(db, type, id, ct) : [];
        var checks = part is null or "actions" ? await ChecksAsync(services, db, flow, type, flow.Current(storedStatus), row, id, gateOpen, request, ct) : [];
        var actors = part is null or "history" ? await NamesOfAsync(db, history, ct) : new(StringComparer.OrdinalIgnoreCase);
        // the entries of the open tasks of the current status, for its SLA
        var current = flow.Status(flow.Current(storedStatus));
        var entries = part is null or "stages" or "instance" && current?.SlaHours is not null
            ? await ModelFlowActors.OpenEntriesAsync(db, type, id, current.Slug, ct) : [];
        // two lifecycles: the statuses of the record's own; the current stage names the permissions its steps wait for, the instance the version of the flow
        var started = !flow.Transitions.Any(t => t.Lifecycle is not null) || await ModelFlowActors.StartedAsync(db, flow, type, id, ct);
        var shown = flow.Transitions.Any(t => t.Lifecycle is not null) && part is null or "stages" ? flow.StatusesOf(started) : null;
        var published = part is null or "instance"
            ? await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync(SlugKinds.Workflow, type.FlowKey, "core", ct) : null;
        var waiting = current is null ? [] : WaitingFor(type, flow, current.Slug);
        var info = new FlowInfo(TextOf(published?.TitleJson, request.Culture), published?.VersionNumber, waiting, shown) { Started = started };
        var rows = Rows(flow, id, storedStatus, request.Culture, part, checks, history, actors, entries, info: info);
        return (rows, rows.Count);
    }

    /// <summary>The steps that leave the status, each with whether the user may take it.</summary>
    private static async Task<List<(FlowTransition Transition, FlowCheck Check)>> ChecksAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow,
        RecordType type, string? status, Dictionary<string, object?> row, int id, bool gateOpen, GridDataRequest request, CancellationToken ct)
    {
        var checks = new List<(FlowTransition Transition, FlowCheck Check)>();
        var leaving = flow.Leaving(status);
        // the employees of the actor and the initiator, read once (and only when a step has separation of duties)
        var parties = leaving.Any(ModelFlowActors.Needs)
            ? await ModelFlowActors.PartiesAsync(db, flow, type, id, request.UserName, ct, leaving.Any(t => t.FromResponsible))
            : new FlowParties(null, null);
        foreach (var t in leaving)
            checks.Add((t, flow.Resolved ? gateOpen ? FlowCheck.Yes : new FlowCheck(false, false, null)
                : await ModelFlows.CheckAsync(services, type, t, row, request.Roles, request.UserName, ct, parties)));
        return checks;
    }

    /// <summary>The full names of the users who wrote the lines of a history.</summary>
    private static async Task<Dictionary<string, string>> NamesOfAsync(PEMSDbContext db, List<Dictionary<string, object?>> history, CancellationToken ct)
    {
        var actors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var names = history.Select(h => h.GetValueOrDefault("created-by") as string).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0) return actors;
        foreach (var u in await db.Users.AsNoTracking().Where(u => names.Contains(u.UserName!)).Select(u => new { u.UserName, u.FullName }).ToListAsync(ct))
            if (u.UserName is not null && !string.IsNullOrWhiteSpace(u.FullName)) actors[u.UserName] = u.FullName.Trim();
        return actors;
    }

    /// <summary>What the rows say beside the flow's own parts: its published name and version, whom the current stage waits for, and the statuses shown (null:
    /// all).</summary>
    public sealed record FlowInfo(string? Name, int? Version, IReadOnlyList<string> WaitingFor, IReadOnlySet<string>? Shown)
    {
        /// <summary>False for a record that runs without the flow (its second lifecycle), which waits for nobody by design.</summary>
        public bool Started { get; init; } = true;
    }

    private static string? TextOf(string? json, string culture)
        => string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json)?.Deserialize<TranslatableText>(PemsJson.Options)?.Resolve(ShownIn(culture));

    /// <summary>The language of the reader's culture: Persian or English.</summary>
    private static string LanguageOf(string culture) => culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase) ? "fa" : "en";

    private static CultureInfo ShownIn(string culture) => CultureInfo.GetCultureInfo(LanguageOf(culture));

    /// <summary>The roles, else the permission of the gate, of the steps out of <paramref name="status"/> that make a row in the inbox (the forward steps),
    /// each once.</summary>
    public static IReadOnlyList<string> WaitingFor(RecordType type, ModelFlow flow, string status)
        => flow.Leaving(status).Where(t => t.Inbox)
            .SelectMany(t => t.Roles.Count > 0 ? t.Roles : type.Gates?.Gates.GetValueOrDefault(t.Gate ?? "")?.Permission is { } p ? [p]
            : (IReadOnlyList<string>)[])
            .Distinct(StringComparer.Ordinal).ToList();

    /// <summary>What is wrong with the place of a record in its flow: nobody may take the next step, or the stage is past its time. None at the end of the
    /// flow.</summary>
    public static IEnumerable<TranslatableText> Warnings(FlowStatus? current, FlowInfo? info, IReadOnlyList<DateTime> openEntries, DateTime now)
    {
        if (current is not { Final: false }) yield break;
        if (info is { Started: true, WaitingFor.Count: 0 })
            yield return EngineText("model.currentStageNoPendingParticipant");
        if (ModelFlow.Overdue(ModelFlow.Due(current, openEntries), now))
            yield return EngineText("model.currentStagePastItsTime");
    }

    /// <summary>The rows of one record's workflow for one part (all parts when null). Pure, so it is tested without a database.</summary>
    /// <param name="openEntries">when the record entered its current status (the open tasks' entered-at, UTC), for the SLA of the current stage.</param>
    /// <param name="now">The time the SLA is judged at (UTC); now when not given.</param>
    public static List<object> Rows(ModelFlow flow, int id, object? stored, string culture, string? part,
        IReadOnlyList<(FlowTransition Transition, FlowCheck Check)> checks,
        IReadOnlyList<Dictionary<string, object?>> history, IReadOnlyDictionary<string, string>? actors = null, IReadOnlyList<DateTime>? openEntries = null,
            DateTime? now = null,
        FlowInfo? info = null)
    {
        var current = flow.Current(stored);
        var rows = new List<object>();
        if (part is null or "instance") rows.Add(InstanceRow(flow, id, current, culture, openEntries ?? [], now, info));
        if (part is null or "stages") rows.AddRange(StageRows(flow, id, current, culture, history, openEntries ?? [], now, info));
        if (part is null or "actions") rows.AddRange(checks.Where(c => c.Check.Offered).Select(c => ActionRow(flow, id, c.Transition, c.Check, culture)));
        if (part is null or "history") rows.AddRange(history.Select(h => HistoryRow(flow, id, h, culture, actors)));
        return rows;
    }

    private static string? TitleOf(ModelFlow flow, object? slug, string culture) => slug is string s ? flow.Status(s)?.Title(culture) ?? s : null;

    private static Dictionary<string, object?> InstanceRow(ModelFlow flow, int id, string? current, string culture, IReadOnlyList<DateTime> openEntries,
        DateTime? now, FlowInfo? info)
        => new()
        {
            ["part"] = "instance", ["instanceId"] = id, ["status"] = current, ["stage"] = TitleOf(flow, current, culture),
            ["workflow"] = info?.Name, ["version"] = info?.Version, ["waitingFor"] = string.Join(", ", info?.WaitingFor ?? []),
            ["warnings"] = string.Join(" | ", Warnings(flow.Status(current), info, openEntries, now ?? Clock.UtcNow).Select(w => w.Resolve(ShownIn(culture)))),
        };

    /// <summary>
    /// The statuses of the flow in their order, without the ones that say nothing of this record: retired, aside or of its other lifecycle, and never
    /// visited.
    /// </summary>
    private static IEnumerable<Dictionary<string, object?>> StageRows(ModelFlow flow, int id, string? current, string culture,
        IReadOnlyList<Dictionary<string, object?>> history, IReadOnlyList<DateTime> openEntries, DateTime? now, FlowInfo? info)
    {
        var visited = history.SelectMany(h => new[] { h.GetValueOrDefault("from-status") as string, h.GetValueOrDefault("to-status") as string })
            .OfType<string>().ToHashSet(StringComparer.Ordinal);
        var order = 0;
        foreach (var s in flow.Statuses)
        {
            order++;
            if (s.Slug != current && !visited.Contains(s.Slug) && (s.Retired || s.Aside || info?.Shown is { } shown && !shown.Contains(s.Slug))) continue;
            // the SLA of the stage, its due and overdue on the current one
            var due = s.Slug == current ? ModelFlow.Due(s, openEntries) : null;
            yield return new()
            {
                ["part"] = "stage", ["instanceId"] = id, ["key"] = s.Slug, ["label"] = s.Title(culture),
                ["state"] = s.Slug == current ? "current" : visited.Contains(s.Slug) ? "done" : "upcoming", ["order"] = order,
                ["slaHours"] = s.SlaHours, ["escalationRole"] = s.EscalationRole,
                ["due"] = due is { } d ? DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture) : null,
                ["overdue"] = ModelFlow.Overdue(due, now ?? Clock.UtcNow),
                ["waitingFor"] = s.Slug == current ? string.Join(", ", info?.WaitingFor ?? []) : "",
            };
        }
    }

    private static Dictionary<string, object?> ActionRow(ModelFlow flow, int id, FlowTransition t, FlowCheck check, string culture)
        => new()
        {
            ["part"] = "action", ["instanceId"] = id, ["actionType"] = t.Slug, ["label"] = t.Title(culture),
            ["tone"] = t.Action is { } act ? WorkflowComponents.Tone(act) : flow.Status(t.To) is { Final: true } ? "success" : "primary",
            ["allowed"] = check.Allowed, ["deniedReason"] = check.Allowed ? null : check.Reason?.Resolve(ShownIn(culture)),
            ["target"] = TitleOf(flow, t.To, culture),
            ["requireComment"] = t.CommentRequired || WorkflowActionRules.ActionRequiresReason(t.Action),
            ["confirm"] = WorkflowComponents.Question(t.Action)?.Resolve(ShownIn(culture)),
        };

    private static Dictionary<string, object?> HistoryRow(ModelFlow flow, int id, Dictionary<string, object?> h, string culture,
        IReadOnlyDictionary<string, string>? actors)
    {
        var slug = h.GetValueOrDefault("transition") as string;
        var transition = slug is null ? null : flow.Transitions.FirstOrDefault(x => x.Slug == slug);
        var from = TitleOf(flow, h.GetValueOrDefault("from-status"), culture);
        var to = TitleOf(flow, h.GetValueOrDefault("to-status"), culture);
        var by = h.GetValueOrDefault("created-by") as string;
        // a row carried over from the old engine that matches no transition keeps its old action name (Return, AutoSkip, ...); it is no start.
        // So does a step that names its act; both are titled and toned by it
        var act = slug is null ? h.GetValueOrDefault("legacy") is true ? h.GetValueOrDefault("action") as string ?? "" : null
            : transition?.Action is { } own ? h.GetValueOrDefault("action") as string ?? own : null;
        var (title, tone) = act is not null ? WorkflowComponents.Taken(act, LanguageOf(culture) == "fa")
            : slug is null ? (DefaultTexts.In(DefaultTexts.Text("workflow.started"), LanguageOf(culture)), "info")
            : (transition?.Title(culture) ?? slug, flow.Status(h.GetValueOrDefault("to-status") as string) is { Final: true } ? "success" : "neutral");
        return new()
        {
            ["part"] = "history", ["instanceId"] = id,
            ["title"] = title,
            ["detail"] = from is null ? to : to is null ? from : from + " → " + to,
            ["actor"] = by is not null && actors is not null && actors.TryGetValue(by, out var name) && name.Length > 0 ? name : by,
            ["comment"] = h.GetValueOrDefault("comment") as string,
            ["when"] = h.GetValueOrDefault("created-at") is DateTime at
                ? DateTime.SpecifyKind(at, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture) : null,
            ["tone"] = tone,
        };
    }
}
