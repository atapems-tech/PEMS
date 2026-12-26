using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Workflow;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1255, SCRUM-1259 (W2-B of SCRUM-1250, design §3.1, §3.4d): the workflow of the redesign, the status lifecycle of ONE model (key <c>module.model</c>, one workflow per model):
/// <code>{ "slug": "approval", "model": "order", "legacy": { ... },
///   "statuses": [ { "slug": "draft", "title": { "en", "fa" }, "initial": true }, { "slug": "done", "title": {...}, "final": true } ],
///   "transitions": [ { "slug": "finish", "title": {...}, "from": [ "draft" ], "to": "done", "roles": [ "Shop.Manager" ], "condition": "record.total &gt; 0", "forbidInitiator": true, "start": false,
///                      "effects": [ { "kind": "set-field", "field": "closed-at", "value": "now" }, { "kind": "notify", "roles": [...], "text": {...} },
///                                   { "kind": "create-record", "model": "shop.invoice" } ] } ] }</code>
/// Statuses and transitions are named by slug, each unique within the workflow; a status may be retired, never removed once published. The old workflow document (module, context, stages)
/// stays valid through <see cref="WorkflowDefinitionKind"/>; a payload with <c>statuses</c>, <c>model</c> or <c>slug</c> is this shape.
/// </summary>
public static partial class SlugWorkflowShape
{
    public static readonly IReadOnlyList<string> EffectKinds = ["set-field", "create-record", "notify", "update-records", "clone-record", "resolve-notifications", .. RecordAllocations.Kinds, RecordPosting.Kind, RecordPersonalRules.Kind];   // SCRUM-1304 B8: update-records; B9: clone-record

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
    private static readonly CatalogInputs Transition = CatalogInputs.Of("flow.transition");   // SCRUM-1250 (E4): inbox (false keeps the step out of My Work)   // SCRUM-1323 (G-2LEG): lifecycle (flow or legacy)   // SCRUM-1304 B5: guards (record rules over the record)
    private static readonly CatalogInputs Effect = CatalogInputs.Of("flow.effect");   // SCRUM-1250 (wave 2, P21): to, exceptActor, when, title (and link) of notify   // SCRUM-1304 B4: values of create-record; B8: update-records; B9: clone-record
    /// <summary>SCRUM-1304 (E1-B3): the longest SLA of a status, one year in hours.</summary>
    public const int MaxSlaHours = 8760;

    // SCRUM-1304 (E1-B10): when (the first entry of a list whose when holds), key (kind responsibility)
    private static readonly CatalogInputs Responsible = CatalogInputs.Of("flow.responsible");

    /// <summary>SCRUM-1304: the kinds of a status's owner, the shapes of the old stage's <c>responsible</c> (<see cref="ShippedResponsible"/>).</summary>
    public static readonly IReadOnlyList<string> ResponsibleKinds = [ShippedResponsible.RequesterManager, ShippedResponsible.RecordField, ResponsibilityKind];   // SCRUM-1304 (E1-B10)

    /// <summary>SCRUM-1304 (E1-B10): an owner that names a WorkflowActorResponsibility row (the old stage's responsibilityKey), so an admin changes the routing without a release.</summary>
    public const string ResponsibilityKind = "responsibility";

    /// <summary>True for a payload of the redesign shape (it names statuses, its model or its own slug) rather than the old workflow document.</summary>
    public static bool IsSlugShape(JsonObject root) => root.ContainsKey("statuses") || root.ContainsKey("model") || root.ContainsKey("slug");

    public static IReadOnlyList<DefinitionFieldError> Validate(JsonObject root)
    {
        var errors = new List<DefinitionFieldError>();
        KindChecks.UnknownProperties(root, "", Root, errors);
        if (!Slug.IsValid(KindChecks.Str(root["slug"]))) errors.Add(new("/slug", "slug", "Def_Err_Type", "slug is the workflow's slug: lowercase letters, digits and single dashes, a letter first, at most 60 characters."));
        if (root["of"] is { } of)   // SCRUM-1399: a flow beside a record (FlowPlace)
        {
            if (root["model"] is not null || !RecordSql.IsTypeKey(KindChecks.Str(of))) errors.WrongType("/of", "of is the model (module.model) or record type the flow runs beside, in place of model.");
        }
        else if (!Slug.IsValid(KindChecks.Str(root["model"]))) errors.Required("/model", "model is the slug of the one model this workflow belongs to.");
        if (root["legacy"] is { } legacy && legacy is not JsonObject) errors.WrongType("/legacy", "legacy is an object: the map of the old workflow this flow replaces.");

        if (root["start"] is { } start && KindChecks.Str(start) != "given") errors.WrongType("/start", "start is \"given\": a create that names a status of the flow starts there.");   // SCRUM-1080
        var found = new Found();
        if (root["statuses"] is not JsonArray { Count: > 0 } statuses) errors.Required("/statuses", "statuses lists the statuses of the model's records (one or more).");
        else
        {
            for (var i = 0; i < statuses.Count; i++)
                if (statuses[i] is JsonObject status) CheckStatus(status, $"/statuses/{i}", found, errors);
                else errors.WrongType($"/statuses/{i}", "A status is an object.");
            if (statuses.Count(s => On((s as JsonObject)?["initial"])) > 1) errors.Add(new("/statuses", "initial", "Def_Err_Type", "One status at most is the initial one (none: the first status)."));
        }
        if (root["transitions"] is not null and not JsonArray) errors.WrongType("/transitions", "transitions is a list.");
        var transitions = root["transitions"] as JsonArray ?? [];
        for (var i = 0; i < transitions.Count; i++)
            if (transitions[i] is JsonObject transition) CheckTransition(transition, $"/transitions/{i}", found, errors);
            else errors.WrongType($"/transitions/{i}", "A transition is an object.");
        // SCRUM-1304: the skip transition of a responsible status leaves that status (it plays the old stage's Approve when no one is responsible)
        foreach (var (status, skip, at) in found.Skips.Where(s => !found.Leave(s.Step, s.Status)))
            errors.Add(new(at, "unknown-transition", "Def_Err_UnknownField", $"skip is the slug of a transition that leaves the status '{status}'."));
        if (root["timers"] is { } timers) Timers(timers, found, errors);   // SCRUM-1304 (E1-B12)
        ModelFlowRouting.Check(root, errors);   // SCRUM-1069: facts, route, comment
        ModelFlowRows.Check(root, errors);   // SCRUM-1250 (wave 2, P17)
        foreach (var (status, step, at) in found.VoteSteps.Where(s => !found.Leave(s.Step, s.Status)))   // SCRUM-1304 (E1-B11)
            errors.Add(new(at, "unknown-transition", "Def_Err_UnknownField", $"approve and reject are slugs of transitions that leave the status '{status}'."));
        return errors;
    }

    /// <summary>What the statuses and transitions name, for the checks between them.</summary>
    private sealed class Found
    {
        public HashSet<string> Statuses { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Transitions { get; } = new(StringComparer.Ordinal);
        /// <summary>SCRUM-1304: the statuses with an owner.</summary>
        public HashSet<string> Responsible { get; } = new(StringComparer.Ordinal);
        /// <summary>SCRUM-1304: the statuses each transition leaves.</summary>
        public Dictionary<string, List<string>> Leaves { get; } = new(StringComparer.Ordinal);
        /// <summary>The skip transition each owner names, and (E1-B11) the approve and reject steps of each vote.</summary>
        public List<(string Status, string Step, string At)> Skips { get; } = [];
        /// <inheritdoc cref="Skips"/>
        public List<(string Status, string Step, string At)> VoteSteps { get; } = [];

        /// <summary>Whether the transition <paramref name="step"/> leaves <paramref name="status"/>.</summary>
        public bool Leave(string step, string status) => Leaves.TryGetValue(step, out var from) && from.Contains(status, StringComparer.Ordinal);
    }

    /// <summary>SCRUM-1419: the colours of a status in the picture of its flow.</summary>
    public static readonly IReadOnlyList<string> Tones = ["primary", "info", "success", "warning", "danger", "secondary"];

    private static bool IsHours(JsonNode? node) => WholeNumber(node) is >= 1 and <= MaxSlaHours;

    /// <summary>Each of these properties is true or false when it is there.</summary>
    private static void Flags(JsonObject item, string at, List<DefinitionFieldError> errors, params string[] names)
    {
        foreach (var name in names)
            errors.Expect(item[name], IsYesNo, $"{at}/{name}", name + " is true or false.");
    }

    private static void CheckStatus(JsonObject s, string at, Found found, List<DefinitionFieldError> errors)
    {
        var slug = KindChecks.Str(s["slug"]) ?? "";
        KindChecks.UnknownProperties(s, at, Status, errors);
        Named(s, at, "statuses", found.Statuses, errors);
        if (s["enter"] is { } enter) Effects(enter, at + "/enter", errors);   // SCRUM-1069
        Flags(s, at, errors, "initial", "final", "retired", "aside");
        if (s["tone"] is { } tone && !Tones.Contains(KindChecks.Str(tone) ?? ""))   // SCRUM-1419
            errors.WrongPattern(at + "/tone", "tone is one of " + string.Join(", ", Tones) + ".");
        // SCRUM-1304 (E1-B3): the old stage's TimeoutHours and EscalationRole (escalation is never executed, as in the old engine; the role is data for the inbox)
        if (s["slaHours"] is { } sla && !IsHours(sla))
            errors.OutOfRange(at + "/slaHours", $"slaHours is a whole number of hours from 1 to {MaxSlaHours}.");
        if (s["escalationRole"] is { } escalation && KindChecks.Str(escalation) is not { Length: > 0 and <= 256 })
            errors.WrongType(at + "/escalationRole", "escalationRole is a role name.");
        if (s["responsible"] is { } owner)
        {
            found.Responsible.Add(slug);
            if (owner is JsonArray chain)   // SCRUM-1304 (E1-B10): an approver chain, the first entry whose when holds owns the status
            {
                if (chain.Count is 0 or > MaxChain) errors.WrongType(at + "/responsible", $"responsible is an owner or a list of 1 to {MaxChain} owners.");
                else for (var c = 0; c < chain.Count; c++) Owner(chain[c] ?? JsonValue.Create(0), $"{at}/responsible/{c}", slug, found.Skips, errors);
            }
            else Owner(owner, at + "/responsible", slug, found.Skips, errors);
        }
        if (s["vote"] is { } vote)   // SCRUM-1304 (E1-B11)
        {
            if (s["responsible"] is not null) errors.Add(new(at + "/vote", "responsible", "Def_Err_Type", "A status has either responsible or vote, not both."));
            Vote(vote, at + "/vote", slug, found.VoteSteps, errors);
        }
    }

    private static void CheckTransition(JsonObject t, string at, Found found, List<DefinitionFieldError> errors)
    {
        KindChecks.UnknownProperties(t, at, Transition, errors);
        Named(t, at, "transitions", found.Transitions, errors);
        var from = t["from"] as JsonArray;
        if (from is null || from.Count == 0) errors.Required(at + "/from", "from lists the statuses the transition leaves (one or more).");
        else
            foreach (var f in from)
                if (KindChecks.Str(f) is not { } name || !found.Statuses.Contains(name)) errors.Add(new(at + "/from", "unknown-status", "Def_Err_UnknownField", $"'{f}' is not a status of the workflow."));
        var leaving = (from ?? []).Select(KindChecks.Str).OfType<string>().ToList();
        if (KindChecks.Str(t["slug"]) is { } slug) found.Leaves.TryAdd(slug, leaving);
        // SCRUM-1304: a responsible status has no role gate (the old engine checked none there), and one step serves one kind of status (ruling 8: split it, one per kind)
        var fromResponsible = ModelFlowRouting.ByGate(t) ? 0 : leaving.Count(found.Responsible.Contains);   // SCRUM-1069: by: "gate" is taken by who passes its gate, whatever the status
        if (fromResponsible > 0 && fromResponsible < leaving.Count)
            errors.Add(new(at + "/from", "mixed-owners", "Def_Err_Type", "A transition leaves either responsible statuses or role statuses, not both: split it into one transition per kind (the same slug with a suffix)."));
        if (fromResponsible > 0 && t["roles"] is not null)
            errors.Add(new(at + "/roles", "responsible", "Def_Err_Type", "A transition that leaves a responsible status names no roles: only the status's candidates take it."));
        if (KindChecks.Str(t["to"]) is not { } to || !found.Statuses.Contains(to)) errors.Add(new(at + "/to", "unknown-status", "Def_Err_UnknownField", "to is the slug of a status of the workflow."));
        Roles(t["roles"], at + "/roles", errors);
        if (t["condition"] is { } condition) Condition(condition, at + "/condition", errors);
        if (t["effects"] is { } effects) Effects(effects, at + "/effects", errors);
        if (t["gate"] is { } gateNode && !Slug.IsValid(KindChecks.Str(gateNode)))   // SCRUM-1250 (G2): the name of a gate of the model's access
            errors.InvalidName(at + "/gate", "gate names a row gate of the model (a slug).");
        if (t["deny"] is { } deny)   // SCRUM-1350: the shape of an action's deny rules, over row and user (a step has no posted values yet)
        {
            errors.AddRange(EntityJson.CheckDeny(deny).Concat(FlowStepOverride.Check(deny)).Select(e => e with { Pointer = at + e.Pointer }));
            foreach (var when in FlowUser.Whens(deny).OfType<string>())
                if (!ExpressionCompiler.TryCompile(when, out _, out var bad, DenyRoots)) errors.Add(new(at + "/deny", bad!.Code, "Def_Err_Expression", "A deny rule of a step reads row and user: " + bad.Message));
        }
        if (t["authority"] is { } authority) ModelFlowAuthority.Check(authority, at + "/authority", errors);   // SCRUM-1250 (ERP round 1)
        if (t["beside"] is { } beside) FlowBeside.Check(beside, at + "/beside", errors);   // SCRUM-1399
        if (t["lifecycle"] is { } lifecycle && KindChecks.Str(lifecycle) is not (ModelFlowActors.FlowLifecycle or ModelFlowActors.LegacyLifecycle))   // SCRUM-1323 (G-2LEG)
            errors.WrongType(at + "/lifecycle", "lifecycle is flow (only a record started in this flow) or legacy (only a record carried over without a start).");
        Flags(t, at, errors, "retired", "forbidInitiator", "start", "requirePermission", "inbox");
        RecordAccess.CheckPermission(t["permission"], at + "/permission", errors);   // SCRUM-1399
        if (t["action"] is { } act && !(KindChecks.Str(act) is { Length: > 0 and <= 50 } named && named.All(char.IsAsciiLetter)))
            errors.WrongType(at + "/action", "action is the act the step is, in letters: Approve, Reject, Return, Submit, Cancel.");
    }

    /// <summary>
    /// SCRUM-1304 (E1-B2): the owner of a responsible status, in the old stage's shape: <c>{ "kind": "requester-manager", "level": 1, "skip": "approve" }</c> (the initiator's manager, level 1 to 3)
    /// or <c>{ "kind": "record-field", "field": "requested-by", "skip": "approve" }</c> (the user in a user field of the record; the keyed check checks the field against the model).
    /// The shape is the old one's (<see cref="ShippedResponsible.Problem"/>); <c>skip</c> is required.
    /// </summary>
    private static void Owner(JsonNode node, string at, string status, List<(string Status, string Step, string At)> skips, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject r) { errors.WrongType(at, "responsible is an object: { kind, level or field, skip }."); return; }
        KindChecks.UnknownProperties(r, at, Responsible, errors);
        var kind = KindChecks.Str(r["kind"]);
        if (kind is null || !ResponsibleKinds.Contains(kind)) errors.Add(new(at + "/kind", "unknown-kind", "Def_Err_Type", "kind is one of " + string.Join(", ", ResponsibleKinds) + "."));
        else if (kind == ResponsibilityKind)
        {
            if (KindChecks.Str(r["key"]) is not { Length: > 0 and <= 100 }) errors.Required(at + "/key", "A responsibility owner names the responsibility key (at most 100 characters).");
        }
        else
        {
            var level = WholeNumber(r["level"]);
            if (r["level"] is not null && level is null) errors.WrongType(at + "/level", "level is a whole number from 1 to 3.");
            else if (new ShippedResponsible { Kind = kind, Level = level, Field = KindChecks.Str(r["field"]) }.Problem() is { } problem)
                errors.Add(new(at + (kind == ShippedResponsible.RequesterManager ? "/level" : "/field"), "invalid", "Def_Err_Type", problem));
        }
        if (r["when"] is { } when) Condition(when, at + "/when", errors);   // SCRUM-1304 (E1-B10)
        if (KindChecks.Str(r["skip"]) is not { Length: > 0 } skip)
            errors.Required(at + "/skip", "skip names the transition taken when no one is responsible here (the old stage's Approve); it leaves this status.");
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
    private static void Timers(JsonNode node, Found found, List<DefinitionFieldError> errors)
    {
        if (node is not JsonArray timers || timers.Count is 0 or > MaxTimers) { errors.WrongType("/timers", $"timers is a list of 1 to {MaxTimers} {{ status, afterHours, repeatHours, notify or transition }}."); return; }
        for (var i = 0; i < timers.Count; i++)
        {
            var at = $"/timers/{i}";
            if (timers[i] is not JsonObject timer) { errors.WrongType(at, "A timer is { status, afterHours, repeatHours, notify or transition }."); continue; }
            KindChecks.UnknownProperties(timer, at, TimerProperties, errors);
            if (timer["where"] is { } rows)   // SCRUM-1080: a timer over rows
            {
                if (!RecordFilter.IsWhere(rows) || rows is JsonObject { Count: 0 }) errors.WrongType(at + "/where", RecordFilter.WhereShape);
                foreach (var name in new[] { "status", "afterHours", "repeatHours", "notify" })
                    if (timer[name] is not null) errors.Overlap($"{at}/{name}", "A timer with a where has an age and a transition only.");
                if (timer["age"] is not JsonObject age || age.Any(p => !CatalogInputs.Of("flow.timer.age").Contains(p.Key))
                    || KindChecks.Str(age["setting"]) is not { Length: > 0 and <= 100 } || KindChecks.Str(age["unit"]) is not ("years" or "months" or "days"))
                    errors.Required(at + "/age", "age is { setting, unit }: an app setting with a whole number, and years, months or days.");
                if (KindChecks.Str(timer["transition"]) is not { } move || !found.Leaves.ContainsKey(move)) errors.Add(new(at + "/transition", "unknown-transition", "Def_Err_UnknownField", "transition is the slug of a transition of the flow."));
                continue;
            }
            if (timer["age"] is not null) errors.Required(at + "/age", "age belongs to a timer with a where.");
            var status = KindChecks.Str(timer["status"]);
            if (status is null || !found.Statuses.Contains(status)) errors.Add(new(at + "/status", "unknown-status", "Def_Err_UnknownField", "status is the slug of a status of the workflow."));
            foreach (var name in new[] { "afterHours", "repeatHours" })
                if ((name == "afterHours" || timer[name] is not null) && !IsHours(timer[name]))
                    errors.OutOfRange($"{at}/{name}", $"{name} is a whole number of hours from 1 to {MaxSlaHours}.");
            var hasNotify = timer["notify"] is not null;
            var hasTransition = timer["transition"] is not null;
            if (hasNotify == hasTransition) errors.Required(at + (hasNotify ? "/transition" : "/notify"), "A timer has either notify or transition, not both.");
            if (timer["notify"] is { } notify)
            {
                if (notify is not JsonObject n) { errors.WrongType(at + "/notify", "notify is { roles, text }."); continue; }
                KindChecks.UnknownProperties(n, at + "/notify", NotifyProperties, errors);
                if (n["roles"] is null) errors.Required(at + "/notify/roles", "notify names the roles it tells.");
                else Roles(n["roles"]!, at + "/notify/roles", errors);
                if (n["text"] is { } text && !KindChecks.IsText(text)) errors.WrongType(at + "/notify/text", "text is a text in fa and en.");
            }
            if (hasTransition && status is not null && !(KindChecks.Str(timer["transition"]) is { } step && found.Leave(step, status)))
                errors.Add(new(at + "/transition", "unknown-transition", "Def_Err_UnknownField", $"transition is the slug of a transition that leaves the status '{status}'."));
        }
    }

    private static readonly CatalogInputs VoteProperties = CatalogInputs.Of("flow.vote");   // SCRUM-1250: perRole, eachVote

    /// <summary>SCRUM-1304 (E1-B11): the vote strategies, as the old ApprovalStrategy (all: AllApprovalsRequired, any: FirstResponse, minimum: MinimumCount); SCRUM-1399: last (the newest vote decides, and reject may be left out).</summary>
    public static readonly IReadOnlyList<string> VoteStrategies = ["all", "any", "minimum", LastVote];

    /// <summary>The strategy of a stage that is not parallel: the first vote that is cast is its outcome.</summary>
    public const string LastVote = "last";

    /// <summary>
    /// SCRUM-1304 (E1-B11): a status's parallel vote: its participants (roles or a field of user names), its strategy and minimum, and the steps taken when the
    /// votes approve or reject.
    /// </summary>
    private static void Vote(JsonNode node, string at, string status, List<(string Status, string Step, string At)> steps, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject v) { errors.WrongType(at, "vote is { participants, strategy, minimum, approve, reject }."); return; }
        KindChecks.UnknownProperties(v, at, VoteProperties, errors);
        int? roles = null;
        if (v["participants"] is not JsonObject p || p["each"] is null && p.Count != (p["given"] is not null && p["roles"] is not null ? 2 : 1)) errors.Required(at + "/participants", "participants is one of { roles }, { field }, { each, voters } or { given } (with the roles that vote when none are given).");
        else if (p["each"] is not null) VoteEach(p, at + "/participants", errors);   // SCRUM-1250 (G1, P18)
        else if (p["roles"] is { } r) { Roles(r, at + "/participants/roles", errors); roles = (r as JsonArray)?.Count; }
        else if (On(p["given"])) { }   // SCRUM-1399: named by the step that enters the status
        else if (!Slug.IsValid(KindChecks.Str(p["field"]))) errors.InvalidName(at + "/participants/field", "field is the slug of a field of user names.");
        var strategy = KindChecks.Str(v["strategy"]);
        if (strategy is null || !VoteStrategies.Contains(strategy)) errors.Add(new(at + "/strategy", "unknown-kind", "Def_Err_Type", "strategy is one of " + string.Join(", ", VoteStrategies) + "."));
        var minimum = WholeNumber(v["minimum"]);
        if (strategy == "minimum" && minimum is not (>= 1 and <= 100)) errors.OutOfRange(at + "/minimum", "minimum is a whole number from 1 to 100.");
        else if (minimum is { } min && roles is { } count && min > count) errors.OutOfRange(at + "/minimum", "minimum is at most the number of participants.");
        if (v["empty"] is { } empty && KindChecks.Str(empty) is not ("approve" or "refuse")) errors.WrongType(at + "/empty", "empty is approve (a vote with no participant takes its approve step at once) or refuse.");   // SCRUM-1250 (G1)
        var choices = (v["choices"] as JsonArray ?? []).Select(KindChecks.Str).ToList();
        if (v["choices"] is not null && !(choices.All(c => c is "approve" or "comment" or "reject") && choices.Distinct().Count() == choices.Count && choices.Contains("approve") && choices.Contains("reject")))
            errors.WrongType(at + "/choices", "choices lists the decisions a voter may record: approve and reject, and optionally comment (a response that does not reject).");
        Flags(v, at, errors, "perRole", "eachVote");   // SCRUM-1250 (MOC fix round)
        foreach (var name in new[] { "approve", "reject" })
            if (KindChecks.Str(v[name]) is { Length: > 0 } step) steps.Add((status, step, $"{at}/{name}"));
            else if (name == "approve" || strategy != LastVote) errors.Required($"{at}/{name}", $"{name} names the transition taken when the votes {name}.");
    }

    private static readonly CatalogInputs EachProperties = CatalogInputs.Of("flow.vote.each");

    /// <summary>SCRUM-1250 (G1, P18): <c>participants: { each, voters: { entity, match, active }, title: { entity, label }, legacyRole }</c>, one voter group per value of the record's list field.</summary>
    private static void VoteEach(JsonObject p, string at, List<DefinitionFieldError> errors)
    {
        KindChecks.UnknownProperties(p, at, EachProperties, errors);
        if (!Slug.IsValid(KindChecks.Str(p["each"]))) errors.InvalidName(at + "/each", "each is the slug of a field of the record: a link list or a comma list of values.");
        if (p["voters"] is not JsonObject voters || !IsPropertyName(KindChecks.Str(voters["entity"])) || !IsPropertyName(KindChecks.Str(voters["match"])) || (voters["active"] is { } a && !IsPropertyName(KindChecks.Str(a)))
            || voters.Any(x => !CatalogInputs.Of("flow.vote.voters").Contains(x.Key)))
            errors.Required(at + "/voters", "voters is { entity, match, active? }: an employee of the entity whose match property equals the value may vote (and whose active property is true).");
        if (p["title"] is { } title && (title is not JsonObject t || !IsPropertyName(KindChecks.Str(t["entity"])) || !IsPropertyName(KindChecks.Str(t["label"]))))
            errors.WrongType(at + "/title", "title is { entity, label }: the label property of the entity row whose key is the value.");
        if (p["legacyRole"] is { } legacy && !(KindChecks.Str(legacy) is { Length: > 0 and <= 200 } role && role.Contains("{value}", StringComparison.Ordinal)))
            errors.WrongType(at + "/legacyRole", "legacyRole is the old line's role name with {value} for the value, for example Discipline:{value}.");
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
        if (!KindChecks.IsText(item["title"])) errors.Required(at + "/title", "title is a text in fa and en.");
    }

    private static void Roles(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonArray roles || roles.Count == 0 || roles.Any(r => KindChecks.Str(r) is not { Length: > 0 and <= 256 })) errors.WrongType(at, "roles is a list of role names.");
    }

    private static void Condition(JsonNode node, string at, List<DefinitionFieldError> errors)
    {
        if (KindChecks.Str(node) is not { Length: > 0 and <= 2000 } text) { errors.WrongType(at, "condition is an expression of at most 2000 characters."); return; }
        try { ExpressionCompiler.Compile(text, ConditionRoots); }
        catch (ExpressionException e) { errors.Add(new(at, "expression", "Def_Err_Expression", "The condition is not a valid expression over record and user: " + e.Message)); }
    }
}
