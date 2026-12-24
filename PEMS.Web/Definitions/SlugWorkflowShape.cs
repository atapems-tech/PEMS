using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1255, SCRUM-1259 (W2-B of SCRUM-1250, design §3.1, §3.4d): the workflow of the redesign, the status lifecycle of ONE model (key <c>module.model</c>, one workflow per model):
/// <code>{ "slug": "approval", "model": "order", "legacy": { ... },
///   "statuses": [ { "slug": "draft", "title": { "en", "fa" }, "initial": true }, { "slug": "done", "title": {...}, "final": true } ],
///   "transitions": [ { "slug": "finish", "title": {...}, "from": [ "draft" ], "to": "done", "roles": [ "Shop.Manager" ], "condition": "record.total &gt; 0", "forbidInitiator": true, "start": false,
///                      "effects": [ { "kind": "set-field", "field": "closed-at", "value": "now" }, { "kind": "notify", "roles": [...], "text": {...} },
///                                   { "kind": "create-record", "model": "shop.invoice" }, { "kind": "call", "function": "shop.close-order" } ] } ] }</code>
/// Statuses and transitions are named by slug, each unique within the workflow; a status may be retired, never removed once published. The old workflow document (module, context, stages)
/// stays valid through <see cref="WorkflowDefinitionKind"/>; a payload with <c>statuses</c>, <c>model</c> or <c>slug</c> is this shape.
/// </summary>
public static class SlugWorkflowShape
{
    public static readonly IReadOnlyList<string> EffectKinds = ["set-field", "create-record", "notify", "call", "update-records", "clone-record", "resolve-notifications", .. RecordAllocations.Kinds, RecordPosting.Kind, RecordPersonalRules.Kind];   // SCRUM-1304 B8: update-records; B9: clone-record

    /// <summary>The roots a transition condition may read: the record (its fields by slug, <c>record["due-date"]</c>) and the user.</summary>
    public static readonly string[] ConditionRoots = ["record", "user"];

    /// <summary>SCRUM-1350: the roots of a step's deny rules.</summary>
    public static readonly string[] DenyRoots = ["row", "user"];

    /// <summary>SCRUM-1250 (wave 2d): the roots the <c>values</c> and <c>set</c> of an effect may read: the record, the user and <c>posted</c>, the values the step's request posted (text; none = empty).</summary>
    public static readonly string[] ValueRoots = ["record", "user", "posted", "step", "row"];   // SCRUM-1250 (ERP round 1): step (the step, ModelFlows.StepRoot), row (update-records: the matched row)

    /// <summary>SCRUM-1080: the roots the condition (<c>when</c>) of an effect other than notify may read.</summary>
    public static readonly string[] WhenRoots = ["record", "user", "posted", "step"];

    // SCRUM-1287: legacy is the map of a flow converted from an old workflow (its content is the cut-over's keyed check)
    private static readonly CatalogInputs Root = CatalogInputs.Of("flow");   // SCRUM-1250 (wave 2, P17): rows   // SCRUM-1304 B12: timers
    // SCRUM-1304 (E1-B2): responsible (the owner of the status as the old responsibility stage has it; only its candidates act)
    private static readonly CatalogInputs Status = CatalogInputs.Of("flow.status");   // SCRUM-1304 B3: the SLA; B11: vote
    // SCRUM-1287: forbidInitiator (separation of duties, the old ForbidInitiator) and start (the step starts the flow again; its actor becomes the initiator)
    // SCRUM-1304: requirePermission (the old RequiredPermission: m.x.<transition> is checked on a responsible status too)
    private static readonly CatalogInputs Transition = CatalogInputs.Of("flow.transition");   // SCRUM-1250 (E4): inbox (false keeps the step out of My Work)   // SCRUM-1323 (G-2LEG): lifecycle (flow or legacy)   // SCRUM-1304 B5: guards (record rules over the record); B6: check (a named function that allows the step)
    private static readonly CatalogInputs Effect = CatalogInputs.Of("flow.effect");   // SCRUM-1250 (wave 2, P21): to, exceptActor, when, title (and link) of notify   // SCRUM-1304 B4: values of create-record; B8: update-records; B9: clone-record
    /// <summary>SCRUM-1304 (E1-B3): the longest SLA of a status, one year in hours.</summary>
    public const int MaxSlaHours = 8760;

    // SCRUM-1304 (E1-B10): when (the first entry of a list whose when holds), key (kind responsibility), function (kind function)
    private static readonly CatalogInputs Responsible = CatalogInputs.Of("flow.responsible");

    /// <summary>SCRUM-1304: the kinds of a status's owner, the shapes of the old stage's <c>responsible</c> (<see cref="PEMS.Persistence.Workflow.ShippedResponsible"/>).</summary>
    public static readonly IReadOnlyList<string> ResponsibleKinds = [PEMS.Persistence.Workflow.ShippedResponsible.RequesterManager, PEMS.Persistence.Workflow.ShippedResponsible.RecordField,
        ResponsibilityKind, FunctionKind];   // SCRUM-1304 (E1-B10)

    /// <summary>SCRUM-1304 (E1-B10): an owner that names a WorkflowActorResponsibility row (the old stage's responsibilityKey), so an admin changes the routing without a release.</summary>
    public const string ResponsibilityKind = "responsibility";

    /// <summary>SCRUM-1304 (E1-B10): an owner that is a named function returning the candidates (<c>NamedFunctionResult.Actors</c>).</summary>
    public const string FunctionKind = "function";

    private static readonly Regex FunctionName = new(@"^[a-z][a-z0-9]*(-[a-z0-9]+)*(\.[a-z][a-z0-9]*(-[a-z0-9]+)*){0,3}$", RegexOptions.Compiled);

    /// <summary>True for a payload of the redesign shape (it names statuses, its model or its own slug) rather than the old workflow document.</summary>
    public static bool IsSlugShape(JsonObject root) => root.ContainsKey("statuses") || root.ContainsKey("model") || root.ContainsKey("slug");

    public static IReadOnlyList<DefinitionFieldError> Validate(JsonObject root)
    {
        var errors = new List<DefinitionFieldError>();
        KindChecks.UnknownProperties(root, "", Root, errors);
        if (!Slug.IsValid(KindChecks.Str(root["slug"]))) errors.Add(new("/slug", "slug", "Def_Err_Type", "slug is the workflow's slug: lowercase letters, digits and single dashes, a letter first, at most 60 characters."));
        if (!Slug.IsValid(KindChecks.Str(root["model"]))) errors.Add(new("/model", "required", "Def_Err_Required", "model is the slug of the one model this workflow belongs to."));
        if (root["legacy"] is { } legacy && legacy is not JsonObject) errors.Add(new("/legacy", "wrong-type", "Def_Err_Type", "legacy is an object: the map of the old workflow this flow replaces."));

        if (root["start"] is { } start && KindChecks.Str(start) != "given") errors.Add(new("/start", "wrong-type", "Def_Err_Type", "start is \"given\": a create that names a status of the flow starts there."));   // SCRUM-1080
        var statuses = new HashSet<string>(StringComparer.Ordinal);
        var responsible = new HashSet<string>(StringComparer.Ordinal);                         // SCRUM-1304: the responsible statuses
        var skips = new List<(string Status, string Skip, string At)>();                       // and the skip transition each names
        var voteSteps = new List<(string Status, string Step, string At)>();                   // SCRUM-1304 (E1-B11): the approve and reject steps of each vote
        if (root["statuses"] is not JsonArray statusList || statusList.Count == 0) errors.Add(new("/statuses", "required", "Def_Err_Required", "statuses lists the statuses of the model's records (one or more)."));
        else
        {
            var initial = 0;
            for (var i = 0; i < statusList.Count; i++)
            {
                var at = $"/statuses/{i}";
                if (statusList[i] is not JsonObject s) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A status is an object.")); continue; }
                KindChecks.UnknownProperties(s, at, Status, errors);
                Named(s, at, "statuses", statuses, errors);
                if (s["enter"] is { } enter) Effects(enter, at + "/enter", errors);   // SCRUM-1069
                foreach (var flag in new[] { "initial", "final", "retired", "aside" })
                    if (s[flag] is { } v && !(v is JsonValue b && b.TryGetValue<bool>(out _))) errors.Add(new(at + "/" + flag, "wrong-type", "Def_Err_Type", flag + " is true or false."));
                if (s["initial"] is JsonValue iv && iv.TryGetValue<bool>(out var isInitial) && isInitial) initial++;
                // SCRUM-1304 (E1-B3): the old stage's TimeoutHours and EscalationRole (escalation is never executed, as in the old engine; the role is data for the inbox)
                if (s["slaHours"] is { } sla && !(sla is JsonValue sv && sv.TryGetValue<int>(out var hours) && hours is >= 1 and <= MaxSlaHours))
                    errors.Add(new(at + "/slaHours", "range", "Def_Err_Range", $"slaHours is a whole number of hours from 1 to {MaxSlaHours}."));
                if (s["escalationRole"] is { } escalation && KindChecks.Str(escalation) is not { Length: > 0 and <= 256 })
                    errors.Add(new(at + "/escalationRole", "wrong-type", "Def_Err_Type", "escalationRole is a role name."));
                if (s["responsible"] is { } owner)
                {
                    var slug = KindChecks.Str(s["slug"]) ?? "";
                    responsible.Add(slug);
                    if (owner is JsonArray chain)   // SCRUM-1304 (E1-B10): an approver chain, the first entry whose when holds owns the status
                    {
                        if (chain.Count is 0 or > MaxChain) errors.Add(new(at + "/responsible", "wrong-type", "Def_Err_Type", $"responsible is an owner or a list of 1 to {MaxChain} owners."));
                        else for (var c = 0; c < chain.Count; c++) Owner(chain[c] ?? JsonValue.Create(0), $"{at}/responsible/{c}", slug, skips, errors);
                    }
                    else Owner(owner, at + "/responsible", slug, skips, errors);
                }
                if (s["vote"] is { } vote)   // SCRUM-1304 (E1-B11)
                {
                    if (s["responsible"] is not null) errors.Add(new(at + "/vote", "responsible", "Def_Err_Type", "A status has either responsible or vote, not both."));
                    Vote(vote, at + "/vote", KindChecks.Str(s["slug"]) ?? "", voteSteps, errors);
                }
            }
            if (initial > 1) errors.Add(new("/statuses", "initial", "Def_Err_Type", "One status at most is the initial one (none: the first status)."));
        }

        var transitions = new HashSet<string>(StringComparer.Ordinal);
        var leaves = new Dictionary<string, List<string>>(StringComparer.Ordinal);               // SCRUM-1304: transition slug to the statuses it leaves
        if (root["transitions"] is { } transitionsNode)
        {
            if (transitionsNode is not JsonArray transitionList) errors.Add(new("/transitions", "wrong-type", "Def_Err_Type", "transitions is a list."));
            else
                for (var i = 0; i < transitionList.Count; i++)
                {
                    var at = $"/transitions/{i}";
                    if (transitionList[i] is not JsonObject t) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A transition is an object.")); continue; }
                    KindChecks.UnknownProperties(t, at, Transition, errors);
                    Named(t, at, "transitions", transitions, errors);
                    var from = t["from"] as JsonArray;
                    if (from is null || from.Count == 0) errors.Add(new(at + "/from", "required", "Def_Err_Required", "from lists the statuses the transition leaves (one or more)."));
                    else foreach (var f in from)
                            if (KindChecks.Str(f) is not { } name || !statuses.Contains(name)) errors.Add(new(at + "/from", "unknown-status", "Def_Err_UnknownField", $"'{f}' is not a status of the workflow."));
                    var leaving = (from ?? []).Select(KindChecks.Str).OfType<string>().ToList();
                    if (KindChecks.Str(t["slug"]) is { } tslug) leaves.TryAdd(tslug, leaving);
                    // SCRUM-1304: a responsible status has no role gate (the old engine checked none there), and one step serves one kind of status (ruling 8: split it, one per kind)
                    var fromResponsible = ModelFlowRouting.ByGate(t) ? 0 : leaving.Count(responsible.Contains);   // SCRUM-1069: by: "gate" is taken by who passes its gate, whatever the status
                    if (fromResponsible > 0 && fromResponsible < leaving.Count)
                        errors.Add(new(at + "/from", "mixed-owners", "Def_Err_Type", "A transition leaves either responsible statuses or role statuses, not both: split it into one transition per kind (the same slug with a suffix)."));
                    if (fromResponsible > 0 && t["roles"] is not null)
                        errors.Add(new(at + "/roles", "responsible", "Def_Err_Type", "A transition that leaves a responsible status names no roles: only the status's candidates take it."));
                    if (KindChecks.Str(t["to"]) is not { } to || !statuses.Contains(to)) errors.Add(new(at + "/to", "unknown-status", "Def_Err_UnknownField", "to is the slug of a status of the workflow."));
                    Roles(t["roles"], at + "/roles", errors);
                    if (t["condition"] is { } condition) Condition(condition, at + "/condition", errors);
                    if (t["effects"] is { } effects) Effects(effects, at + "/effects", errors);
                    if (t["check"] is { } check && !(KindChecks.Str(check) is { } fn && FunctionName.IsMatch(fn)))   // SCRUM-1304 (E1-B6): the name pattern of call
                        errors.Add(new(at + "/check", "invalid-name", "Def_Err_Key", "check names a function (lowercase slugs joined by dots, for example permits.check-approver-authority)."));
                    if (t["gate"] is { } gateNode && !Slug.IsValid(KindChecks.Str(gateNode)))   // SCRUM-1250 (G2): the name of a gate of the model's access
                        errors.Add(new(at + "/gate", "invalid-name", "Def_Err_Key", "gate names a row gate of the model (a slug)."));
                    if (t["deny"] is { } deny)   // SCRUM-1350: the shape of an action's deny rules, over row and user (a step has no posted values yet)
                    {
                        errors.AddRange(EntityJson.CheckDeny(deny).Concat(FlowStepOverride.Check(deny)).Select(e => e with { Pointer = at + e.Pointer }));
                        foreach (var when in FlowUser.Whens(deny).OfType<string>())
                            if (!ExpressionCompiler.TryCompile(when, out _, out var bad, DenyRoots)) errors.Add(new(at + "/deny", bad!.Code, "Def_Err_Expression", "A deny rule of a step reads row and user: " + bad.Message));
                    }
                    if (t["authority"] is { } authority) ModelFlowAuthority.Check(authority, at + "/authority", errors);   // SCRUM-1250 (ERP round 1)
                    if (t["lifecycle"] is { } lifecycle && KindChecks.Str(lifecycle) is not (ModelFlowActors.FlowLifecycle or ModelFlowActors.LegacyLifecycle))   // SCRUM-1323 (G-2LEG)
                        errors.Add(new(at + "/lifecycle", "wrong-type", "Def_Err_Type", "lifecycle is flow (only a record started in this flow) or legacy (only a record carried over without a start)."));
                    foreach (var flag in new[] { "retired", "forbidInitiator", "start", "requirePermission", "inbox" })
                        if (t[flag] is { } v && !(v is JsonValue b && b.TryGetValue<bool>(out _))) errors.Add(new(at + "/" + flag, "wrong-type", "Def_Err_Type", flag + " is true or false."));
                }
        }
        // SCRUM-1304: the skip transition of a responsible status leaves that status (it plays the old stage's Approve when no one is responsible)
        foreach (var (status, skip, at) in skips)
            if (!leaves.TryGetValue(skip, out var from) || !from.Contains(status, StringComparer.Ordinal))
                errors.Add(new(at, "unknown-transition", "Def_Err_UnknownField", $"skip is the slug of a transition that leaves the status '{status}'."));
        if (root["timers"] is { } timers) Timers(timers, statuses, leaves, errors);   // SCRUM-1304 (E1-B12)
        ModelFlowRouting.Check(root, errors);   // SCRUM-1069: facts, route, comment
        ModelFlowRows.Check(root, errors);   // SCRUM-1250 (wave 2, P17)
        foreach (var (status, step, at) in voteSteps)   // SCRUM-1304 (E1-B11)
            if (!leaves.TryGetValue(step, out var from) || !from.Contains(status, StringComparer.Ordinal))
                errors.Add(new(at, "unknown-transition", "Def_Err_UnknownField", $"approve and reject are slugs of transitions that leave the status '{status}'."));
        return errors;
    }

    /// <summary>
    /// SCRUM-1304 (E1-B2): the owner of a responsible status, in the old stage's shape: <c>{ "kind": "requester-manager", "level": 1, "skip": "approve" }</c> (the initiator's manager, level 1 to 3)
    /// or <c>{ "kind": "record-field", "field": "requested-by", "skip": "approve" }</c> (the user in a user field of the record; the keyed check checks the field against the model).
    /// The shape is the old one's (<see cref="PEMS.Persistence.Workflow.ShippedResponsible.Problem"/>); <c>skip</c> is required.
    /// </summary>
    private static void Owner(JsonNode node, string at, string status, List<(string Status, string Skip, string At)> skips, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject r) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "responsible is an object: { kind, level or field, skip }.")); return; }
        KindChecks.UnknownProperties(r, at, Responsible, errors);
        var kind = KindChecks.Str(r["kind"]);
        if (kind is null || !ResponsibleKinds.Contains(kind)) errors.Add(new(at + "/kind", "unknown-kind", "Def_Err_Type", "kind is one of " + string.Join(", ", ResponsibleKinds) + "."));
        else if (kind == ResponsibilityKind)
        {
            if (KindChecks.Str(r["key"]) is not { Length: > 0 and <= 100 }) errors.Add(new(at + "/key", "required", "Def_Err_Required", "A responsibility owner names the responsibility key (at most 100 characters)."));
        }
        else if (kind == FunctionKind)
        {
            if (!(KindChecks.Str(r["function"]) is { } fn && FunctionName.IsMatch(fn))) errors.Add(new(at + "/function", "required", "Def_Err_Required", "A function owner names the function (lowercase slugs joined by dots)."));
        }
        else
        {
            int? level = r["level"] is JsonValue lv && lv.TryGetValue<int>(out var l) ? l : null;
            if (r["level"] is not null && level is null) errors.Add(new(at + "/level", "wrong-type", "Def_Err_Type", "level is a whole number from 1 to 3."));
            else if (new PEMS.Persistence.Workflow.ShippedResponsible { Kind = kind, Level = level, Field = KindChecks.Str(r["field"]) }.Problem() is { } problem)
                errors.Add(new(at + (kind == PEMS.Persistence.Workflow.ShippedResponsible.RequesterManager ? "/level" : "/field"), "invalid", "Def_Err_Type", problem));
        }
        if (r["when"] is { } when) Condition(when, at + "/when", errors);   // SCRUM-1304 (E1-B10)
        if (KindChecks.Str(r["skip"]) is not { Length: > 0 } skip)
            errors.Add(new(at + "/skip", "required", "Def_Err_Required", "skip names the transition taken when no one is responsible here (the old stage's Approve); it leaves this status."));
        else skips.Add((status, skip, at + "/skip"));
    }

    /// <summary>SCRUM-1304 (E1-B10): the most owners of an approver chain.</summary>
    public const int MaxChain = 10;

    private static readonly CatalogInputs TimerProperties = CatalogInputs.Of("flow.timer");
    private static readonly CatalogInputs NotifyProperties = CatalogInputs.Of("flow.timer.notify");

    /// <summary>SCRUM-1304 (E1-B12): the most timers of a flow.</summary>
    public const int MaxTimers = 20;

    /// <summary>
    /// SCRUM-1304 (E1-B12): the timers of a flow: after <c>afterHours</c> in <c>status</c> (and again every <c>repeatHours</c>), either <c>notify</c> roles or take <c>transition</c> (a step
    /// leaving the status) as the system, never both.
    /// </summary>
    private static void Timers(JsonNode node, HashSet<string> statuses, Dictionary<string, List<string>> leaves, List<DefinitionFieldError> errors)
    {
        if (node is not JsonArray timers || timers.Count is 0 or > MaxTimers) { errors.Add(new("/timers", "wrong-type", "Def_Err_Type", $"timers is a list of 1 to {MaxTimers} {{ status, afterHours, repeatHours, notify or transition }}.")); return; }
        for (var i = 0; i < timers.Count; i++)
        {
            var at = $"/timers/{i}";
            if (timers[i] is not JsonObject timer) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A timer is { status, afterHours, repeatHours, notify or transition }.")); continue; }
            KindChecks.UnknownProperties(timer, at, TimerProperties, errors);
            if (timer["where"] is { } rows)   // SCRUM-1080: a timer over rows
            {
                if (!RecordFilter.IsWhere(rows) || rows is JsonObject { Count: 0 }) errors.Add(new(at + "/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
                foreach (var name in new[] { "status", "afterHours", "repeatHours", "notify" })
                    if (timer[name] is not null) errors.Add(new($"{at}/{name}", "overlap", "Def_Err_Overlap", "A timer with a where has an age and a transition only."));
                if (timer["age"] is not JsonObject age || age.Any(p => !CatalogInputs.Of("flow.timer.age").Contains(p.Key)) || KindChecks.Str(age["setting"]) is not { Length: > 0 and <= 100 } || KindChecks.Str(age["unit"]) is not ("years" or "months" or "days"))
                    errors.Add(new(at + "/age", "required", "Def_Err_Required", "age is { setting, unit }: an app setting with a whole number, and years, months or days."));
                if (KindChecks.Str(timer["transition"]) is not { } move || !leaves.ContainsKey(move)) errors.Add(new(at + "/transition", "unknown-transition", "Def_Err_UnknownField", "transition is the slug of a transition of the flow."));
                continue;
            }
            if (timer["age"] is not null) errors.Add(new(at + "/age", "required", "Def_Err_Required", "age belongs to a timer with a where."));
            var status = KindChecks.Str(timer["status"]);
            if (status is null || !statuses.Contains(status)) errors.Add(new(at + "/status", "unknown-status", "Def_Err_UnknownField", "status is the slug of a status of the workflow."));
            foreach (var name in new[] { "afterHours", "repeatHours" })
                if ((name == "afterHours" || timer[name] is not null) && !(timer[name] is JsonValue h && h.TryGetValue<int>(out var hours) && hours is >= 1 and <= MaxSlaHours))
                    errors.Add(new($"{at}/{name}", "range", "Def_Err_Range", $"{name} is a whole number of hours from 1 to {MaxSlaHours}."));
            var hasNotify = timer["notify"] is not null;
            var hasTransition = timer["transition"] is not null;
            if (hasNotify == hasTransition) errors.Add(new(at + (hasNotify ? "/transition" : "/notify"), "required", "Def_Err_Required", "A timer has either notify or transition, not both."));
            if (timer["notify"] is { } notify)
            {
                if (notify is not JsonObject n) { errors.Add(new(at + "/notify", "wrong-type", "Def_Err_Type", "notify is { roles, text }.")); continue; }
                KindChecks.UnknownProperties(n, at + "/notify", NotifyProperties, errors);
                if (n["roles"] is null) errors.Add(new(at + "/notify/roles", "required", "Def_Err_Required", "notify names the roles it tells."));
                else Roles(n["roles"]!, at + "/notify/roles", errors);
                if (n["text"] is { } text && !KindChecks.IsText(text)) errors.Add(new(at + "/notify/text", "wrong-type", "Def_Err_Type", "text is a text in fa and en."));
            }
            if (hasTransition && status is not null && !(KindChecks.Str(timer["transition"]) is { } step && leaves.TryGetValue(step, out var from) && from.Contains(status, StringComparer.Ordinal)))
                errors.Add(new(at + "/transition", "unknown-transition", "Def_Err_UnknownField", $"transition is the slug of a transition that leaves the status '{status}'."));
        }
    }

    private static readonly CatalogInputs VoteProperties = CatalogInputs.Of("flow.vote");   // SCRUM-1250: perRole, eachVote

    /// <summary>SCRUM-1304 (E1-B11): the vote strategies, as the old ApprovalStrategy (all: AllApprovalsRequired, any: FirstResponse, minimum: MinimumCount).</summary>
    public static readonly IReadOnlyList<string> VoteStrategies = ["all", "any", "minimum"];

    /// <summary>
    /// SCRUM-1304 (E1-B11): a status's parallel vote: its participants (roles, a field of user names, or a function returning employees), its strategy and minimum, and the steps taken when the
    /// votes approve or reject.
    /// </summary>
    private static void Vote(JsonNode node, string at, string status, List<(string Status, string Step, string At)> steps, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject v) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "vote is { participants, strategy, minimum, approve, reject }.")); return; }
        KindChecks.UnknownProperties(v, at, VoteProperties, errors);
        int? roles = null;
        if (v["participants"] is not JsonObject p || p["each"] is null && p.Count != 1) errors.Add(new(at + "/participants", "required", "Def_Err_Required", "participants is one of { roles }, { field }, { function } or { each, voters }."));
        else if (p["each"] is not null) VoteEach(p, at + "/participants", errors);   // SCRUM-1250 (G1, P18)
        else if (p["roles"] is { } r) { Roles(r, at + "/participants/roles", errors); roles = (r as JsonArray)?.Count; }
        else if (p["field"] is { } f) { if (!Slug.IsValid(KindChecks.Str(f))) errors.Add(new(at + "/participants/field", "invalid-name", "Def_Err_Key", "field is the slug of a field of user names.")); }
        else if (!(KindChecks.Str(p["function"]) is { } fn && FunctionName.IsMatch(fn))) errors.Add(new(at + "/participants", "required", "Def_Err_Required", "participants is one of { roles }, { field } or { function }."));
        var strategy = KindChecks.Str(v["strategy"]);
        if (strategy is null || !VoteStrategies.Contains(strategy)) errors.Add(new(at + "/strategy", "unknown-kind", "Def_Err_Type", "strategy is one of " + string.Join(", ", VoteStrategies) + "."));
        int? minimum = v["minimum"] is JsonValue mv && mv.TryGetValue<int>(out var m) ? m : null;
        if (strategy == "minimum" && minimum is not (>= 1 and <= 100)) errors.Add(new(at + "/minimum", "range", "Def_Err_Range", "minimum is a whole number from 1 to 100."));
        else if (minimum is { } min && roles is { } count && min > count) errors.Add(new(at + "/minimum", "range", "Def_Err_Range", "minimum is at most the number of participants."));
        if (v["empty"] is { } empty && KindChecks.Str(empty) is not ("approve" or "refuse")) errors.Add(new(at + "/empty", "wrong-type", "Def_Err_Type", "empty is approve (a vote with no participant takes its approve step at once) or refuse."));   // SCRUM-1250 (G1)
        if (v["choices"] is { } choices && !(choices is JsonArray { Count: >= 2 and <= 3 } list && list.Select(KindChecks.Str).All(c => c is "approve" or "comment" or "reject") && list.Select(KindChecks.Str).Distinct().Count() == list.Count
                && list.Select(KindChecks.Str).Contains("approve") && list.Select(KindChecks.Str).Contains("reject")))
            errors.Add(new(at + "/choices", "wrong-type", "Def_Err_Type", "choices lists the decisions a voter may record: approve and reject, and optionally comment (a response that does not reject)."));
        foreach (var flag in new[] { "perRole", "eachVote" })   // SCRUM-1250 (MOC fix round)
            if (v[flag] is { } given && !(given is JsonValue fv && fv.TryGetValue<bool>(out _))) errors.Add(new($"{at}/{flag}", "wrong-type", "Def_Err_Type", $"{flag} is true or false."));
        foreach (var name in new[] { "approve", "reject" })
            if (KindChecks.Str(v[name]) is { Length: > 0 } step) steps.Add((status, step, $"{at}/{name}"));
            else errors.Add(new($"{at}/{name}", "required", "Def_Err_Required", $"{name} names the transition taken when the votes {name}."));
    }

    private static readonly CatalogInputs EachProperties = CatalogInputs.Of("flow.vote.each");

    private static bool PropertyName(string? n) => n is { Length: > 0 and <= 64 } && char.IsAsciiLetter(n[0]) && n.All(char.IsAsciiLetterOrDigit);

    /// <summary>SCRUM-1250 (G1, P18): <c>participants: { each, voters: { entity, match, active }, title: { entity, label }, legacyRole }</c>, one voter group per value of the record's list field.</summary>
    private static void VoteEach(JsonObject p, string at, List<DefinitionFieldError> errors)
    {
        KindChecks.UnknownProperties(p, at, EachProperties, errors);
        if (!Slug.IsValid(KindChecks.Str(p["each"]))) errors.Add(new(at + "/each", "invalid-name", "Def_Err_Key", "each is the slug of a field of the record: a link list or a comma list of values."));
        if (p["voters"] is not JsonObject voters || !PropertyName(KindChecks.Str(voters["entity"])) || !PropertyName(KindChecks.Str(voters["match"])) || (voters["active"] is { } a && !PropertyName(KindChecks.Str(a)))
            || voters.Any(x => !CatalogInputs.Of("flow.vote.voters").Contains(x.Key)))
            errors.Add(new(at + "/voters", "required", "Def_Err_Required", "voters is { entity, match, active? }: an employee of the entity whose match property equals the value may vote (and whose active property is true)."));
        if (p["title"] is { } title && (title is not JsonObject t || !PropertyName(KindChecks.Str(t["entity"])) || !PropertyName(KindChecks.Str(t["label"]))))
            errors.Add(new(at + "/title", "wrong-type", "Def_Err_Type", "title is { entity, label }: the label property of the entity row whose key is the value."));
        if (p["legacyRole"] is { } legacy && !(KindChecks.Str(legacy) is { Length: > 0 and <= 200 } role && role.Contains("{value}", StringComparison.Ordinal)))
            errors.Add(new(at + "/legacyRole", "wrong-type", "Def_Err_Type", "legacyRole is the old line's role name with {value} for the value, for example Discipline:{value}."));
    }

    /// <summary>Every effect of a flow: those of its transitions and (SCRUM-1069) the enter effects of its statuses.</summary>
    public static IEnumerable<JsonObject> EffectsOf(JsonObject root)
        => (root["transitions"] as JsonArray ?? []).OfType<JsonObject>().Select(t => t["effects"]).Concat((root["statuses"] as JsonArray ?? []).OfType<JsonObject>().Select(s => s["enter"]))
            .SelectMany(list => (list as JsonArray ?? []).OfType<JsonObject>());

    /// <summary>SCRUM-1069: the errors <paramref name="check"/> finds in the enter effects of the statuses, checked as the effects of transitions are.</summary>
    public static IEnumerable<DefinitionFieldError> OfEnter(JsonObject root, Func<JsonObject, IEnumerable<DefinitionFieldError>> check)
        => check(new JsonObject { ["transitions"] = new JsonArray((root["statuses"] as JsonArray ?? []).Select(s => (JsonNode?)new JsonObject { ["effects"] = (s as JsonObject)?["enter"]?.DeepClone() ?? new JsonArray() }).ToArray()) })
            .Select(e => e with { Pointer = e.Pointer.Replace("/transitions/", "/statuses/", StringComparison.Ordinal).Replace("/effects/", "/enter/", StringComparison.Ordinal) });

    /// <summary>The models a workflow's effects create records of.</summary>
    public static IReadOnlyList<DefinitionRef> References(JsonObject root)
        => EffectsOf(root)
            .Where(e => KindChecks.Str(e["kind"]) == "create-record" && KindChecks.Str(e["model"]) is not null)
            .Select(e => new DefinitionRef(SlugKinds.Model, KindChecks.Str(e["model"])!, "workflow-effect")).Distinct().ToList();

    private static void Named(JsonObject item, string at, string what, HashSet<string> seen, List<DefinitionFieldError> errors)
    {
        var slug = KindChecks.Str(item["slug"]);
        if (!Slug.IsValid(slug)) errors.Add(new(at + "/slug", "slug", "Def_Err_Type", "slug is lowercase letters, digits and single dashes, a letter first, at most 60 characters."));
        else if (!seen.Add(slug!)) errors.Add(new(at + "/slug", "duplicate", "Def_Err_Type", $"Two {what} of the workflow have the slug '{slug}'."));
        if (!KindChecks.IsText(item["title"])) errors.Add(new(at + "/title", "required", "Def_Err_Required", "title is a text in fa and en."));
    }

    private static void Roles(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonArray roles || roles.Count == 0 || roles.Any(r => KindChecks.Str(r) is not { Length: > 0 and <= 256 })) errors.Add(new(at, "wrong-type", "Def_Err_Type", "roles is a list of role names."));
    }

    private static void Condition(JsonNode node, string at, List<DefinitionFieldError> errors)
    {
        if (KindChecks.Str(node) is not { Length: > 0 and <= 2000 } text) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "condition is an expression of at most 2000 characters.")); return; }
        try { ExpressionCompiler.Compile(text, ConditionRoots); }
        catch (ExpressionException e) { errors.Add(new(at, "expression", "Def_Err_Expression", "The condition is not a valid expression over record and user: " + e.Message)); }
    }

    /// <summary>SCRUM-1304 (E1-B4): the <c>values</c> of create-record, the target's field slug to an expression over record and user (the fields are checked against the target by the keyed check).</summary>
    private static void Values(JsonNode node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject values || values.Count == 0) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "An object: a field of the written record to an expression over record and user.")); return; }
        foreach (var (slug, value) in values)
        {
            if (!Slug.IsValid(slug)) { errors.Add(new($"{at}/{slug}", "invalid-name", "Def_Err_Key", "A value names a field of the new record by its slug.")); continue; }
            if (KindChecks.Str(value) is not { Length: > 0 and <= 2000 } text) { errors.Add(new($"{at}/{slug}", "wrong-type", "Def_Err_Type", "A value is an expression of at most 2000 characters.")); continue; }
            if (text.StartsWith(ModelFlows.PostedPrefix, StringComparison.Ordinal)) { if (text.Length == ModelFlows.PostedPrefix.Length || !text[ModelFlows.PostedPrefix.Length..].All(char.IsAsciiLetterOrDigit)) errors.Add(new($"{at}/{slug}", "invalid-name", "Def_Err_Key", "param: names a value the step's request posts.")); continue; }   // SCRUM-1250 (wave 2b)
            try { ExpressionCompiler.Compile(text, ValueRoots); }   // SCRUM-1250 (wave 2d): posted too
            catch (ExpressionException ex) { errors.Add(new($"{at}/{slug}", "expression", "Def_Err_Expression", "The value is not a valid expression over record, user and posted: " + ex.Message)); }
        }
    }

    /// <summary>
    /// SCRUM-1304 (E1-B8): update-records, the rows of a model matched to this record (<c>match</c>: their field to a field of this record, <c>where</c>: fixed values, <c>exceptSelf</c>), each
    /// either changed by <c>set</c> (their field to an expression over record and user) or moved by its own flow's <c>transition</c>, never both.
    /// </summary>
    private static void UpdateRecords(JsonObject effect, string e, List<DefinitionFieldError> errors)
    {
        if (!Slug.TryParseKey(SlugKinds.Model, KindChecks.Str(effect["model"]), out _, out _, out _)) errors.Add(new(e + "/model", "required", "Def_Err_Required", "An update-records effect names the model as module.model (slugs)."));
        if (effect["match"] is { } match && (match is not JsonObject m || m.Any(p => !Slug.IsValid(p.Key) || !Slug.IsValid(KindChecks.Str(p.Value)?.StartsWith(ModelFlows.PostedPrefix, StringComparison.Ordinal) == true ? KindChecks.Str(p.Value)![ModelFlows.PostedPrefix.Length..] : KindChecks.Str(p.Value)))))
            errors.Add(new(e + "/match", "wrong-type", "Def_Err_Type", "match is an object: a field of the matched model to a field of this record, both slugs; or to param:name, a value the step's request posts."));   // SCRUM-1250 (G4)
        if (effect["where"] is { } where && !RecordFilter.IsWhere(where)) errors.Add(new(e + "/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
        if (effect["exceptSelf"] is { } self && !(self is JsonValue b && b.TryGetValue<bool>(out _))) errors.Add(new(e + "/exceptSelf", "wrong-type", "Def_Err_Type", "exceptSelf is true or false."));
        if (effect["first"] is { } first)   // SCRUM-1250 (wave 2d): only the first matched row, in an order
        {
            if (first is not JsonObject firstOrder || firstOrder.Any(p => !CatalogInputs.Of("flow.effect.first").Contains(p.Key)) || !Slug.IsValid(KindChecks.Str(firstOrder["order"])) || (firstOrder["desc"] is { } down && !(down is JsonValue dv && dv.TryGetValue<bool>(out _))))
                errors.Add(new(e + "/first", "wrong-type", "Def_Err_Type", "first is { order: a field of the matched model, desc: true or false }: only the first matched row is changed."));
        }
        var hasSet = effect["set"] is not null;
        var hasTransition = effect["transition"] is not null;
        if (hasSet == hasTransition) errors.Add(new(e + (hasSet ? "/transition" : "/set"), "required", "Def_Err_Required", "An update-records effect has either set or transition, not both."));
        if (hasSet) Values(effect["set"]!, e + "/set", errors);
        if (hasTransition && !Slug.IsValid(KindChecks.Str(effect["transition"]))) errors.Add(new(e + "/transition", "invalid-name", "Def_Err_Key", "transition is the slug of a step of the matched model's workflow."));
    }

    /// <summary>SCRUM-1304 (E1-B9): clone-record, a copy of this record (<c>set</c> over the source, <c>link</c> back to it) with the child rows of <c>children</c> under the copy.</summary>
    private static void CloneRecord(JsonObject effect, string e, List<DefinitionFieldError> errors)
    {
        if (effect["link"] is { } link && !Slug.IsValid(KindChecks.Str(link))) errors.Add(new(e + "/link", "invalid-name", "Def_Err_Key", "link is the slug of this model's lookup to itself."));
        if (effect["set"] is { } set) Values(set, e + "/set", errors);
        if (effect["children"] is not { } node) return;
        if (node is not JsonArray children || children.Count is 0 or > 5) { errors.Add(new(e + "/children", "wrong-type", "Def_Err_Type", "children is a list of 1 to 5 { model, parent }.")); return; }
        for (var c = 0; c < children.Count; c++)
            if (children[c] is not JsonObject child || !Slug.TryParseKey(SlugKinds.Model, KindChecks.Str(child["model"]), out _, out _, out _) || !Slug.IsValid(KindChecks.Str(child["parent"])))
                errors.Add(new($"{e}/children/{c}", "wrong-type", "Def_Err_Type", "A child is { model, parent, skip? }: the model as module.model, its lookup to this model and the fields a copy leaves empty."));
            else if (child["skip"] is { } skip && !(skip is JsonArray skipList && skipList.All(n => Slug.IsValid(KindChecks.Str(n)))))
                errors.Add(new($"{e}/children/{c}/skip", "wrong-type", "Def_Err_Type", "skip is a list of field slugs of the child model."));
    }

    /// <summary>
    /// SCRUM-1304 (E1-B10): the start problem of each responsibility owner whose key is not a responsibility (<paramref name="known"/>: the keys of the WorkflowActorResponsibility rows).
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> UnknownResponsibilities(JsonObject root, IReadOnlySet<string> known)
    {
        var errors = new List<DefinitionFieldError>();
        var statuses = root["statuses"] as JsonArray ?? [];
        for (var i = 0; i < statuses.Count; i++)
            foreach (var (owner, at) in Owners(statuses[i] as JsonObject, $"/statuses/{i}/responsible"))
                if (KindChecks.Str(owner["kind"]) == ResponsibilityKind && KindChecks.Str(owner["key"]) is { } key && !known.Contains(key))
                    errors.Add(new(at + "/key", "unknown-responsibility", "Def_Err_UnknownField", $"The responsibility '{key}' does not exist."));
        return errors;
    }

    /// <summary>
    /// SCRUM-1304 (E1-B9): clone-record against the models: <c>link</c> is a lookup of this model to itself, <c>set</c> names its fields (never the status), and each child's <c>parent</c> is a
    /// lookup of that model to this one (<paramref name="models"/>: the models by key; a child model not in it does not exist).
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> CloneAgainstModels(JsonObject root, RecordType model, IReadOnlyDictionary<string, RecordType> models)
    {
        var errors = new List<DefinitionFieldError>();
        var transitions = root["transitions"] as JsonArray ?? [];
        for (var t = 0; t < transitions.Count; t++)
        {
            var effects = (transitions[t] as JsonObject)?["effects"] as JsonArray ?? [];
            for (var i = 0; i < effects.Count; i++)
            {
                if (effects[i] is not JsonObject effect || KindChecks.Str(effect["kind"]) != "clone-record") continue;
                var at = $"/transitions/{t}/effects/{i}";
                if (KindChecks.Str(effect["link"]) is { } link && !(model.Field(link) is { Type: "lookup" } self && self.Target == model.Key))
                    errors.Add(new(at + "/link", "not-self-lookup", "Def_Err_UnknownField", "link is a lookup of this model to itself."));
                var status = ModelFlow.StatusField(model)?.Name;
                foreach (var (slug, _) in effect["set"] as JsonObject ?? [])
                    if (slug == status || model.Field(slug) is null) errors.Add(new($"{at}/set/{slug}", "unknown-field", "Def_Err_UnknownField", "set names a field of this model that is not its status."));
                var children = effect["children"] as JsonArray ?? [];
                for (var c = 0; c < children.Count; c++)
                    if (children[c] is JsonObject child && KindChecks.Str(child["model"]) is { } key
                        && (!models.TryGetValue(key, out var childModel) || childModel.Field(KindChecks.Str(child["parent"]) ?? "") is not { Type: "lookup" } parent || parent.Target != model.Key))
                        errors.Add(new($"{at}/children/{c}", "unknown-field", "Def_Err_UnknownField", $"{key} is a model with a lookup to this model named parent."));
                    else if (children[c] is JsonObject skipped && KindChecks.Str(skipped["model"]) is { } skippedKey && models.TryGetValue(skippedKey, out var skippedModel))
                        foreach (var name in skipped["skip"] as JsonArray ?? [])
                            if (skippedModel.Field(KindChecks.Str(name) ?? "") is null) errors.Add(new($"{at}/children/{c}/skip", "unknown-field", "Def_Err_UnknownField", $"'{KindChecks.Str(name)}' is not a field of {skippedKey}."));
            }
        }
        return errors;
    }

    /// <summary>
    /// SCRUM-1304 (E1-B8): update-records against the models (<paramref name="models"/>, as they will be published): the model exists, <c>set</c> and <c>match</c> name its fields and never its
    /// status (a status changes through its own flow's transition), and <c>match</c> names fields of <paramref name="source"/>.
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> UpdateRecordsAgainstModels(JsonObject root, RecordType source, IReadOnlyDictionary<string, RecordType> models)
    {
        var errors = new List<DefinitionFieldError>();
        var transitions = root["transitions"] as JsonArray ?? [];
        for (var t = 0; t < transitions.Count; t++)
        {
            var effects = (transitions[t] as JsonObject)?["effects"] as JsonArray ?? [];
            for (var i = 0; i < effects.Count; i++)
            {
                if (effects[i] is not JsonObject effect || KindChecks.Str(effect["kind"]) != "update-records" || KindChecks.Str(effect["model"]) is not { } key) continue;
                var at = $"/transitions/{t}/effects/{i}";
                if (!models.TryGetValue(key, out var target)) { errors.Add(new(at + "/model", "unknown-model", "Def_Err_UnknownField", $"The model {key} does not exist.")); continue; }
                var status = ModelFlow.StatusField(target)?.Name;
                foreach (var (slug, _) in effect["set"] as JsonObject ?? [])
                    if (slug == status) errors.Add(new($"{at}/set/{slug}", "status-field", "Def_Err_Type", "set never names the status; a status changes through the step of its own workflow (transition)."));
                    else if (target.Field(slug) is null) errors.Add(new($"{at}/set/{slug}", "unknown-field", "Def_Err_UnknownField", $"'{slug}' is not a field of {key}."));
                foreach (var (theirs, mine) in effect["match"] as JsonObject ?? [])
                    if (RecordFields.Of(target, theirs) is null || (KindChecks.Str(mine)?.StartsWith(ModelFlows.PostedPrefix, StringComparison.Ordinal) != true && RecordFields.Of(source, KindChecks.Str(mine)) is null))
                        errors.Add(new($"{at}/match/{theirs}", "unknown-field", "Def_Err_UnknownField", $"match names a field of {key} and a field of this model."));
            }
        }
        return errors;
    }

    /// <summary>
    /// SCRUM-1304 (E1-B4): the <c>values</c> of each create-record effect name fields of its target model (<paramref name="targets"/>: the models by key, as they will be published; a target
    /// not in it is not checked here).
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> ValuesAgainstTargets(JsonObject root, IReadOnlyDictionary<string, RecordType> targets)
    {
        var errors = new List<DefinitionFieldError>();
        var transitions = root["transitions"] as JsonArray ?? [];
        for (var t = 0; t < transitions.Count; t++)
        {
            var effects = (transitions[t] as JsonObject)?["effects"] as JsonArray ?? [];
            for (var i = 0; i < effects.Count; i++)
                if (effects[i] is JsonObject { } effect && KindChecks.Str(effect["kind"]) == "create-record" && effect["values"] is JsonObject values
                    && KindChecks.Str(effect["model"]) is { } key && targets.TryGetValue(key, out var target))
                    foreach (var (slug, _) in values.Where(v => target.Field(v.Key) is null))
                        errors.Add(new($"/transitions/{t}/effects/{i}/values/{slug}", "unknown-field", "Def_Err_UnknownField", $"'{slug}' is not a field of {key}."));
        }
        return errors;
    }

    private static void Effects(JsonNode node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonArray effects) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "effects is a list.")); return; }
        for (var i = 0; i < effects.Count; i++)
        {
            var e = $"{at}/{i}";
            if (effects[i] is not JsonObject effect) { errors.Add(new(e, "wrong-type", "Def_Err_Type", "An effect is an object.")); continue; }
            KindChecks.UnknownProperties(effect, e, Effect, errors);
            if (effect["when"] is { } only && KindChecks.Str(effect["kind"]) != "notify")   // SCRUM-1080
            {
                if (KindChecks.Str(only) is not { Length: > 0 and <= 2000 } condition) errors.Add(new(e + "/when", "wrong-type", "Def_Err_Type", "when is an expression over record, user, posted and step."));
                else if (!ExpressionCompiler.TryCompile(condition, out _, out var problem, WhenRoots)) errors.Add(new(e + "/when", problem!.Code, "Def_Err_Expression", problem.Message));
            }
            switch (KindChecks.Str(effect["kind"]))
            {
                case "set-field":
                    if (!Slug.IsValid(KindChecks.Str(effect["field"]))) errors.Add(new(e + "/field", "required", "Def_Err_Required", "A set-field effect names the field of the model by its slug."));
                    if (effect["value"] is { } value && KindChecks.Str(value) is not { Length: <= 2000 }) errors.Add(new(e + "/value", "wrong-type", "Def_Err_Type", "value is a text of at most 2000 characters."));
                    break;
                case "create-record":
                    if (!Slug.TryParseKey(SlugKinds.Model, KindChecks.Str(effect["model"]), out _, out _, out _)) errors.Add(new(e + "/model", "required", "Def_Err_Required", "A create-record effect names the model as module.model (slugs)."));
                    if (effect["values"] is { } values) Values(values, e + "/values", errors);
                    if (effect["key"] is { } key && !(key is JsonArray { Count: > 0 and <= 5 } keys && keys.All(k => Slug.IsValid(KindChecks.Str(k)) && effect["values"] is JsonObject given && given.ContainsKey(KindChecks.Str(k)!))))
                        errors.Add(new(e + "/key", "wrong-type", "Def_Err_Type", "key is a list of 1 to 5 fields this effect gives a value to."));   // SCRUM-1069
                    if (effect["onExisting"] is { } existing && (KindChecks.Str(existing) != "keep" || effect["key"] is null)) errors.Add(new(e + "/onExisting", "wrong-type", "Def_Err_Type", "onExisting is \"keep\", with a key: a row of the same key stays as it is."));   // SCRUM-1080
                    if (effect["after"] is { } after)   // SCRUM-1080
                    {
                        var found = new List<DefinitionFieldError>();
                        RecordEffects.Check(new JsonObject { ["after"] = after.DeepClone() }, found);
                        errors.AddRange(found.Select(x => x with { Pointer = e + x.Pointer }));
                    }
                    if (effect["each"] is { } each)   // SCRUM-1080
                    {
                        if (each is not JsonObject source || source.Any(p => p.Key is not ("model" or "match" or "where"))) errors.Add(new(e + "/each", "wrong-type", "Def_Err_Type", "each is { model, match, where }: one new record for each matched row."));
                        else UpdateRecords(new JsonObject { ["model"] = source["model"]?.DeepClone(), ["match"] = source["match"]?.DeepClone(), ["where"] = source["where"]?.DeepClone(), ["transition"] = "each" }, e + "/each", errors);
                    }
                    if (effect["lookups"] is { } lookups && !(lookups is JsonArray lookupList && lookupList.Count is > 0 and <= 5 && lookupList.All(l => l is JsonObject lo && Slug.IsValid(KindChecks.Str(lo["field"])) && RecordLookups.IsName(KindChecks.Str(lo["name"])) && KindChecks.Str(lo["label"]) is { Length: > 0 })))
                        errors.Add(new(e + "/lookups", "wrong-type", "Def_Err_Type", "lookups is a list of 1 to 5 { name, field, label }: a name this record's values may read as record.name, the label of the row its lookup field points to."));   // SCRUM-1250 (wave 2d)
                    break;
                case "update-records":
                    UpdateRecords(effect, e, errors);
                    break;
                case "clone-record":
                    CloneRecord(effect, e, errors);
                    break;
                case "notify":
                    Roles(effect["roles"], e + "/roles", errors);
                    if (effect["roles"] is null && effect["to"] is null) errors.Add(new(e + "/roles", "required", "Def_Err_Required", "A notify effect names the roles it tells."));
                    RecordNotify.Check(effect, e, errors);   // SCRUM-1250 (wave 2, P21)
                    if (effect["text"] is { } text && !KindChecks.IsText(text)) errors.Add(new(e + "/text", "wrong-type", "Def_Err_Type", "text is a text in fa and en."));
                    break;
                case "resolve-notifications":   // SCRUM-1250 (Tasks): marks the notifications linked to the record (these related types) as resolved
                    if (!RecordNotify.CheckTypes(effect["types"])) errors.Add(new(e + "/types", "required", "Def_Err_Required", "types is a list of 1 to 5 related types of notifications."));
                    break;
                case RecordPosting.Kind:   // SCRUM-1250 (ERP round 1): a quantity posting, { kind: "post", post: { refuse, each, legs } }
                    RecordPosting.Check(effect[RecordPosting.Kind], e + "/" + RecordPosting.Kind, errors, action: false);
                    break;
                case RecordPersonalRules.Kind:   // SCRUM-1080
                    RecordPersonalRules.Check(effect, e, errors, (then, thenAt) => Effects(then, thenAt, errors));
                    break;
                case "call":
                    if (KindChecks.Str(effect["function"]) is not { } fn || !FunctionName.IsMatch(fn)) errors.Add(new(e + "/function", "required", "Def_Err_Required", "A call effect names the function (lowercase slugs joined by dots, for example shop.close-order)."));
                    break;
                case "allocate" or "consume" or "release" or "settle":   // SCRUM-1250 (ERP round 1)
                    RecordAllocations.Validate(effect, e, errors);
                    break;
                default:
                    errors.Add(new(e + "/kind", "unknown-kind", "Def_Err_Type", "kind is one of " + string.Join(", ", EffectKinds) + "."));
                    break;
            }
        }
    }

    /// <summary>
    /// SCRUM-1304: the checks of a model flow against its model, which <see cref="Validate"/> cannot make without it (run by <see cref="ModelFlowKeyedCheck"/>): a record-field owner names a
    /// <c>user</c> field of the model; B5: each transition's <c>guards</c> are record rules of the model (<see cref="RecordRules.Validate"/>, its pointers rebased from <c>/rules</c> to
    /// <c>/transitions/t/guards</c>, code and message unchanged).
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> AgainstModel(JsonObject root, RecordType model)
    {
        var errors = new List<DefinitionFieldError>();
        var transitions = root["transitions"] as JsonArray ?? [];
        for (var t = 0; t < transitions.Count; t++)
        {
            if (transitions[t] is not JsonObject transition || transition["guards"] is not { } guards) continue;
            var found = new List<DefinitionFieldError>();
            RecordRules.Validate(guards, model, found);
            // SCRUM-1350: a guard is always asked, so it belongs to no rule set
            for (var g = 0; g < ((guards as JsonArray)?.Count ?? 0); g++)
                if (guards[g] is JsonObject guard && guard[RecordRules.SetProperty] is not null) found.Add(new($"/rules/{g}/{RecordRules.SetProperty}", "not-allowed", "Def_Err_Type", "A guard of a step belongs to no rule set."));
            errors.AddRange(found.Select(e => e with { Pointer = Rebased(e.Pointer, t) }));
        }
        var statuses = root["statuses"] as JsonArray ?? [];
        for (var t = 0; t < transitions.Count; t++)   // SCRUM-1250 (G2): a gate of a step is a gate of the model
            if (transitions[t] is JsonObject gated && KindChecks.Str(gated["gate"]) is { } gateName && model.Gates?.Gates.ContainsKey(gateName) != true)
                errors.Add(new($"/transitions/{t}/gate", "unknown-gate", "Def_Err_UnknownField", $"'{gateName}' is not a gate of the model {model.Key}."));
        for (var i = 0; i < statuses.Count; i++)   // SCRUM-1250 (G1): the list field of each-participants is a field of the model
            if ((statuses[i] as JsonObject)?["vote"]?["participants"]?["each"] is { } eachNode && KindChecks.Str(eachNode) is { } eachField && model.Field(eachField) is null)
                errors.Add(new($"/statuses/{i}/vote/participants/each", "unknown-field", "Def_Err_UnknownField", $"'{eachField}' is not a field of the model {model.Key}."));
        for (var i = 0; i < statuses.Count; i++)
            foreach (var (owner, at) in Owners(statuses[i] as JsonObject, $"/statuses/{i}/responsible"))
                if (KindChecks.Str(owner["kind"]) == PEMS.Persistence.Workflow.ShippedResponsible.RecordField && KindChecks.Str(owner["field"]) is { } field && model.Field(field) is not { Type: "user" })
                    errors.Add(new(at + "/field", "unknown-field", "Def_Err_UnknownField", $"'{field}' is not a user field of the model {model.Key}."));
        return errors;
    }

    /// <summary>SCRUM-1304 (E1-B5): a pointer of <see cref="RecordRules.Validate"/> on transition <paramref name="t"/>: <c>/rules</c> becomes <c>/transitions/t/guards</c>.</summary>
    public static string Rebased(string pointer, int t)
        => pointer.StartsWith("/rules", StringComparison.Ordinal) ? $"/transitions/{t}/guards" + pointer["/rules".Length..] : pointer;

    /// <summary>
    /// SCRUM-1304 (E1-B5): the start check of each transition's guards, <see cref="RecordRules.Problems"/> over the model with the guards as its rules (a count, settings or lookup naming a model or
    /// a field that does not exist), each prefixed with the transition's slug.
    /// </summary>
    public static IEnumerable<(int Transition, string Problem)> GuardProblems(ModelFlow flow, RecordType model, IReadOnlyDictionary<string, RecordType> types)
    {
        for (var t = 0; t < flow.Transitions.Count; t++)
            if (flow.Transitions[t].Guards is { Count: > 0 } guards)
                foreach (var problem in RecordRules.Problems(model with { Rules = guards }, types).Where(p => !p.Contains("of the computed field", StringComparison.Ordinal)))
                    yield return (t, $"transition {flow.Transitions[t].Slug}: {problem}");
    }

    /// <summary>The owner entries of one status with their pointers: the one object, or each entry of a list.</summary>
    private static IEnumerable<(JsonObject Owner, string At)> Owners(JsonObject? status, string at) => status?["responsible"] switch
    {
        JsonObject one => [(one, at)],
        JsonArray list => list.Select((e, j) => (e as JsonObject, $"{at}/{j}")).Where(e => e.Item1 is not null).Select(e => (e.Item1!, e.Item2)),
        _ => [],
    };
}

/// <summary>
/// SCRUM-1304 (E1-B2): the keyed check of a model flow (kind workflow, key <c>m.x</c>): <see cref="SlugWorkflowShape.AgainstModel"/> over the model as it will be published (its open draft, else
/// its published version, as <c>ScreenFieldsCheck</c> reads it). The old workflow document and a flow whose model does not exist yet are left to the other checks.
/// </summary>
public sealed class ModelFlowKeyedCheck(PEMSDbContext db, IServiceProvider services) : IDefinitionKeyedCheck
{
    public string Kind => SlugKinds.Workflow;

    public async Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(payloadJson) as JsonObject; } catch (JsonException) { return []; }
        if (root is null || !SlugWorkflowShape.IsSlugShape(root) || !RecordSql.IsModelKey(key, out _, out _)) return [];
        var app = string.IsNullOrWhiteSpace(appKey) ? "core" : appKey.Trim();
        if (await ModelAsync(app, key, ct) is not { } model) return [];
        var errors = SlugWorkflowShape.AgainstModel(root, model).ToList();
        // SCRUM-1304 (E1-B4): the values of create-record name fields of the target
        var targets = new Dictionary<string, RecordType>(StringComparer.Ordinal);
        foreach (var target in SlugWorkflowShape.EffectsOf(root)
                     .Where(e => KindChecks.Str(e["kind"]) is "create-record" or "update-records").Select(e => KindChecks.Str(e["model"]))
                     .Concat(/* SCRUM-1304 (E1-B9) */ SlugWorkflowShape.EffectsOf(root)
                         .SelectMany(e => (e["children"] as JsonArray ?? []).OfType<JsonObject>()).Select(c => KindChecks.Str(c["model"])))
                     .OfType<string>().Distinct(StringComparer.Ordinal))
            if ((target == model.Key ? model : await ModelAsync(app, target, ct)) is { } found) targets[target] = found;
        errors.AddRange(SlugWorkflowShape.ValuesAgainstTargets(root, targets));
        errors.AddRange(SlugWorkflowShape.OfEnter(root, r => [.. SlugWorkflowShape.ValuesAgainstTargets(r, targets), .. SlugWorkflowShape.UpdateRecordsAgainstModels(r, model, targets)]));   // SCRUM-1069
        errors.AddRange(SlugWorkflowShape.UpdateRecordsAgainstModels(root, model, targets));   // SCRUM-1304 (E1-B8)
        errors.AddRange(SlugWorkflowShape.CloneAgainstModels(root, model, targets));           // SCRUM-1304 (E1-B9)
        // SCRUM-1304 (E1-B10): a responsibility owner names a responsibility row
        var keys = (root["statuses"] as JsonArray ?? []).OfType<JsonObject>().SelectMany(s => s["responsible"] is JsonArray list ? list.OfType<JsonObject>() : s["responsible"] is JsonObject one ? new[] { one } : Array.Empty<JsonObject>())
            .Where(o => KindChecks.Str(o["kind"]) == SlugWorkflowShape.ResponsibilityKind).Select(o => KindChecks.Str(o["key"])).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        if (keys.Count > 0)
        {
            var known = await db.WorkflowActorResponsibilities.AsNoTracking().Where(r => keys.Contains(r.ResponsibilityKey)).Select(r => r.ResponsibilityKey).ToListAsync(ct);
            errors.AddRange(SlugWorkflowShape.UnknownResponsibilities(root, known.ToHashSet(StringComparer.Ordinal)));
        }
        // SCRUM-1304 (E1-B5): the guards' start check, over the models and record types they name (a model as it will be published, a record type as published)
        if (ModelFlow.Parse(key, payloadJson) is { } flow && flow.Transitions.Any(t => t.Guards.Count > 0))
        {
            var types = new Dictionary<string, RecordType>(StringComparer.Ordinal) { [model.Key] = model };
            var named = flow.Transitions.SelectMany(t => t.Guards).SelectMany(g => g.Counts.Select(c => c.RecordType).Append(g.Settings ?? ""))
                .Concat(flow.Transitions.SelectMany(t => t.Guards).SelectMany(g => g.Lookups.Values).Select(f => model.Field(f)?.Target ?? ""));
            foreach (var other in named.Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).Where(n => !types.ContainsKey(n)))
                if (((RecordSql.IsModelKey(other, out _, out _) ? await ModelAsync(app, other, ct) : null) ?? await services.GetRequiredService<RecordTypeRegistry>().GetAsync(other, ct)) is { } found)
                    types[other] = found;
            foreach (var (index, problem) in SlugWorkflowShape.GuardProblems(flow, model, types))
                errors.Add(new($"/transitions/{index}/guards", "start-problem", "Def_Err_UnknownField", problem));
        }
        return errors;
    }

    /// <summary>The model <paramref name="key"/> (<c>m.x</c>) as it will be published: its open draft, else its published version; null when there is none.</summary>
    public async Task<RecordType?> ModelAsync(string appKey, string key, CancellationToken ct)
    {
        if (!RecordSql.IsModelKey(key, out var module, out var model)) return null;
        var found = await db.Definitions.AsNoTracking()
            .Where(d => d.Kind == SlugKinds.Model && d.Key == key && d.AppKey == appKey)
            .Select(d => new
            {
                Draft = d.Versions.Where(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated).Select(v => v.PayloadJson).FirstOrDefault(),
                Published = d.PublishedVersion != null ? d.PublishedVersion.PayloadJson : null,
            })
            .FirstOrDefaultAsync(ct);
        // SCRUM-1315: a stored model container gives its model
        return (found?.Draft ?? found?.Published) is { } stored && DefinitionSections.FlatOf(SlugKinds.Model, key, stored) is { } payload ? ModelRecords.Parse(module, model, payload) : null;
    }
}
