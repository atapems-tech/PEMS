using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Workflow;

namespace PEMS.Web.Definitions;

/// <summary>
/// the workflow of the redesign, the status lifecycle of ONE model (key <c>module.model</c>, one workflow per model):
/// <code>{ "slug": "approval", "model": "order", "legacy": { ... },
///   "statuses": [ { "slug": "draft", "title": { "en", "fa" }, "initial": true }, { "slug": "done", "title": {...}, "final": true } ],
///   "transitions": [ { "slug": "finish", "title": {...}, "from": [ "draft" ], "to": "done", "roles": [ "Shop.Manager" ], "condition": "record.total &gt; 0",
///   "forbidInitiator": true, "start": false,
///                      "effects": [ { "kind": "set-field", "field": "closed-at", "value": "now" }, { "kind": "notify", "roles": [...], "text": {...} },
///                                   { "kind": "create-record", "model": "shop.invoice" } ] } ] }</code>
/// Statuses and transitions are named by slug, each unique within the workflow; a status may be retired, never removed once published. The old workflow
/// document (module, context, stages) stays valid through <see cref="WorkflowDefinitionKind"/>; a payload with <c>statuses</c>, <c>model</c> or <c>slug</c> is
/// this shape.
/// </summary>
public static partial class SlugWorkflowShape
{
    // update-records; B9: clone-record
    public static readonly IReadOnlyList<string> EffectKinds = ["set-field", "create-record", "notify", "update-records", "clone-record",
        "resolve-notifications", .. RecordAllocations.Kinds, RecordPosting.Kind, RecordPersonalRules.Kind];

    /// <summary>The roots a transition condition may read: the record (its fields by slug, <c>record["due-date"]</c>) and the user.</summary>
    public static readonly string[] ConditionRoots = ["record", "user"];

    /// <summary>The roots of a step's deny rules.</summary>
    public static readonly string[] DenyRoots = ["row", "user"];

    /// <summary>The roots the <c>values</c> and <c>set</c> of an effect may read: the record, the user and <c>posted</c>, the values the step's request posted
    /// (text; none = empty).</summary>
    // step (the step, ModelFlows.StepRoot), row (update-records: the matched row)
    public static readonly string[] ValueRoots = ["record", "user", "posted", "step", "row"];

    /// <summary>The roots the condition (<c>when</c>) of an effect other than notify may read.</summary>
    public static readonly string[] WhenRoots = ["record", "user", "posted", "step"];

    // legacy is the map of a flow converted from an old workflow (its content is the cut-over's keyed check)
    private static readonly CatalogInputs Root = CatalogInputs.Of("flow");   // rows // timers
    // responsible (the owner of the status as the old responsibility stage has it; only its candidates act)
    private static readonly CatalogInputs Status = CatalogInputs.Of("flow.status");   // the SLA; B11: vote
    // forbidInitiator (separation of duties, the old ForbidInitiator) and start (the step starts the flow again; its actor becomes the initiator)
    // requirePermission (the old RequiredPermission: m.x.<transition> is checked on a responsible status too)
    // inbox (false keeps the step out of My Work) // lifecycle (flow or legacy) // guards (record rules over the record)
    private static readonly CatalogInputs Transition = CatalogInputs.Of("flow.transition");
    // to, exceptActor, when, title (and link) of notify // values of create-record; B8: update-records; B9: clone-record
    private static readonly CatalogInputs Effect = CatalogInputs.Of("flow.effect");
    /// <summary>The longest SLA of a status, one year in hours.</summary>
    public const int MaxSlaHours = 8760;

    // when (the first entry of a list whose when holds), key (kind responsibility)
    private static readonly CatalogInputs Responsible = CatalogInputs.Of("flow.responsible");

    /// <summary>The kinds of a status's owner, the shapes of the old stage's <c>responsible</c> (<see cref="ShippedResponsible"/>).</summary>
    public static readonly IReadOnlyList<string> ResponsibleKinds = [ShippedResponsible.RequesterManager, ShippedResponsible.RecordField, ResponsibilityKind];

    /// <summary>An owner that names a WorkflowActorResponsibility row (the old stage's responsibilityKey), so an admin changes the routing without a
    /// release.</summary>
    public const string ResponsibilityKind = "responsibility";

    /// <summary>True for a payload of the redesign shape (it names statuses, its model or its own slug) rather than the old workflow document.</summary>
    public static bool IsSlugShape(JsonObject root) => root.ContainsKey("statuses") || root.ContainsKey("model") || root.ContainsKey("slug");

    public static IReadOnlyList<DefinitionFieldError> Validate(JsonObject root)
    {
        var errors = new List<DefinitionFieldError>();
        KindChecks.UnknownProperties(root, "", Root, errors);
        if (!IsSlug(root["slug"]))
            errors.Add(new("/slug", "slug", "Def_Err_Type",
                "slug is the workflow's slug: lowercase letters, digits and single dashes, a letter first, at most 60 characters."));
        if (root["of"] is { } of)   // a flow beside a record (FlowPlace)
        {
            if (root["model"] is not null || !RecordSql.IsTypeKey(Str(of)))
                errors.WrongType("/of", "of is the model (module.model) or record type the flow runs beside, in place of model.");
        }
        else if (!IsSlug(root["model"])) errors.Required("/model", "model is the slug of the one model this workflow belongs to.");
        if (root["legacy"] is { } legacy && legacy is not JsonObject)
            errors.WrongType("/legacy", "legacy is an object: the map of the old workflow this flow replaces.");

        if (root["start"] is { } start && Str(start) != "given")
            errors.WrongType("/start", "start is \"given\": a create that names a status of the flow starts there.");
        var found = new Found();
        if (root["statuses"] is not JsonArray { Count: > 0 } statuses)
            errors.Required("/statuses", "statuses lists the statuses of the model's records (one or more).");
        else
        {
            foreach (var (status, at) in errors.EachObject(statuses, "/statuses", "A status is an object.")) CheckStatus(status, at, found, errors);
            if (statuses.Count(s => On((s as JsonObject)?["initial"])) > 1)
                errors.Add(new("/statuses", "initial", "Def_Err_Type", "One status at most is the initial one (none: the first status)."));
        }
        errors.Expect(root["transitions"], t => t is JsonArray, "/transitions", "transitions is a list.");
        foreach (var (transition, at) in errors.EachObject(root["transitions"], "/transitions", "A transition is an object."))
            CheckTransition(transition, at, found, errors);
        // the skip transition of a responsible status leaves that status (it plays the old stage's Approve when no one is responsible)
        foreach (var (status, _, at) in found.Skips.Where(s => !found.Leave(s.Step, s.Status)))
            UnknownStep(errors, at, $"skip is the slug of a transition that leaves the status '{status}'.");
        if (root["timers"] is { } timers) Timers(timers, found, errors);
        ModelFlowRouting.Check(root, errors);   // facts, route, comment
        ModelFlowRows.Check(root, errors);
        foreach (var (status, _, at) in found.VoteSteps.Where(s => !found.Leave(s.Step, s.Status)))
            UnknownStep(errors, at, $"approve and reject are slugs of transitions that leave the status '{status}'.");
        return errors;
    }

    /// <summary>What the statuses and transitions name, for the checks between them.</summary>
    private sealed class Found
    {
        public HashSet<string> Statuses { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Transitions { get; } = new(StringComparer.Ordinal);
        /// <summary>The statuses with an owner.</summary>
        public HashSet<string> Responsible { get; } = new(StringComparer.Ordinal);
        /// <summary>The statuses each transition leaves.</summary>
        public Dictionary<string, List<string>> Leaves { get; } = new(StringComparer.Ordinal);
        /// <summary>The skip transition each owner names, and (E1-B11) the approve and reject steps of each vote.</summary>
        public List<(string Status, string Step, string At)> Skips { get; } = [];
        /// <inheritdoc cref="Skips"/>
        public List<(string Status, string Step, string At)> VoteSteps { get; } = [];

        /// <summary>Whether the transition <paramref name="step"/> leaves <paramref name="status"/>.</summary>
        public bool Leave(string step, string status) => Leaves.TryGetValue(step, out var from) && from.Contains(status, StringComparer.Ordinal);
    }

    /// <summary>The colours of a status in the picture of its flow.</summary>
    public static readonly IReadOnlyList<string> Tones = ["primary", "info", "success", "warning", "danger", "secondary"];

    private static bool IsHours(JsonNode? node) => WholeNumber(node) is >= 1 and <= MaxSlaHours;

    private static void UnknownStatus(List<DefinitionFieldError> errors, string at, string message)
        => errors.Add(new(at, "unknown-status", "Def_Err_UnknownField", message));

    private static void UnknownStep(List<DefinitionFieldError> errors, string at, string message)
        => errors.Add(new(at, "unknown-transition", "Def_Err_UnknownField", message));

    /// <summary>Each of these properties is true or false when it is there.</summary>
    private static void Flags(JsonObject item, string at, List<DefinitionFieldError> errors, params string[] names)
    {
        foreach (var name in names)
            errors.Expect(item[name], IsYesNo, $"{at}/{name}", name + " is true or false.");
    }

    private static void CheckStatus(JsonObject s, string at, Found found, List<DefinitionFieldError> errors)
    {
        var slug = Str(s["slug"]) ?? "";
        KindChecks.UnknownProperties(s, at, Status, errors);
        Named(s, at, "statuses", found.Statuses, errors);
        if (s["enter"] is { } enter) Effects(enter, at + "/enter", errors);
        Flags(s, at, errors, "initial", "final", "retired", "aside");
        if (s["tone"] is { } tone && !Tones.Contains(Str(tone) ?? ""))
            errors.WrongPattern(at + "/tone", "tone is one of " + string.Join(", ", Tones) + ".");
        // the old stage's TimeoutHours and EscalationRole (escalation is never executed, as in the old engine; the role is data for the inbox)
        if (s["slaHours"] is { } sla && !IsHours(sla)) errors.OutOfRange(at + "/slaHours", $"slaHours is a whole number of hours from 1 to {MaxSlaHours}.");
        errors.Expect(s["escalationRole"], role => Str(role) is { Length: > 0 and <= 256 }, at + "/escalationRole", "escalationRole is a role name.");
        if (s["responsible"] is { } owner)
        {
            found.Responsible.Add(slug);
            if (owner is JsonArray chain)   // an approver chain, the first entry whose when holds owns the status
            {
                if (chain.Count is 0 or > MaxChain) errors.WrongType(at + "/responsible", $"responsible is an owner or a list of 1 to {MaxChain} owners.");
                else for (var c = 0; c < chain.Count; c++) Owner(chain[c] ?? JsonValue.Create(0), $"{at}/responsible/{c}", slug, found.Skips, errors);
            }
            else Owner(owner, at + "/responsible", slug, found.Skips, errors);
        }
        if (s["vote"] is { } vote)
        {
            if (s["responsible"] is not null)
                errors.Add(new(at + "/vote", "responsible", "Def_Err_Type", "A status has either responsible or vote, not both."));
            Vote(vote, at + "/vote", slug, found.VoteSteps, errors);
        }
    }

    private static void CheckTransition(JsonObject t, string at, Found found, List<DefinitionFieldError> errors)
    {
        KindChecks.UnknownProperties(t, at, Transition, errors);
        Named(t, at, "transitions", found.Transitions, errors);
        var from = t["from"] as JsonArray ?? [];
        if (from.Count == 0) errors.Required(at + "/from", "from lists the statuses the transition leaves (one or more).");
        foreach (var status in from)
            if (Str(status) is not { } name || !found.Statuses.Contains(name))
                UnknownStatus(errors, at + "/from", $"'{status}' is not a status of the workflow.");
        var leaving = from.Select(Str).OfType<string>().ToList();
        if (Str(t["slug"]) is { } slug) found.Leaves.TryAdd(slug, leaving);
        // a responsible status has no role gate (the old engine checked none there), and one step serves one kind of status (ruling 8: split it, one per kind)
        // by: "gate" is taken by who passes its gate, whatever the status
        var fromResponsible = ModelFlowRouting.ByGate(t) ? 0 : leaving.Count(found.Responsible.Contains);
        if (fromResponsible > 0 && fromResponsible < leaving.Count)
            errors.Add(new(at + "/from", "mixed-owners", "Def_Err_Type",
                "A transition leaves either responsible statuses or role statuses, not both: split it into one transition per kind (the same slug with a "
                + "suffix)."));
        if (fromResponsible > 0 && t["roles"] is not null)
            errors.Add(new(at + "/roles", "responsible", "Def_Err_Type",
                "A transition that leaves a responsible status names no roles: only the status's candidates take it."));
        if (Str(t["to"]) is not { } to || !found.Statuses.Contains(to)) UnknownStatus(errors, at + "/to", "to is the slug of a status of the workflow.");
        Roles(t["roles"], at + "/roles", errors);
        if (t["condition"] is { } condition) Condition(condition, at + "/condition", errors);
        if (t["effects"] is { } effects) Effects(effects, at + "/effects", errors);
        if (t["gate"] is { } gateNode && !IsSlug(gateNode))   // the name of a gate of the model's access
            errors.InvalidName(at + "/gate", "gate names a row gate of the model (a slug).");
        if (t["deny"] is { } deny)   // the shape of an action's deny rules, over row and user (a step has no posted values yet)
        {
            errors.AddRange(EntityJson.CheckDeny(deny).Concat(FlowStepOverride.Check(deny)).Select(e => e with { Pointer = at + e.Pointer }));
            foreach (var when in FlowUser.Whens(deny).OfType<string>())
                if (!ExpressionCompiler.TryCompile(when, out _, out var bad, DenyRoots))
                    errors.Add(new(at + "/deny", bad!.Code, "Def_Err_Expression", "A deny rule of a step reads row and user: " + bad.Message));
        }
        if (t["authority"] is { } authority) ModelFlowAuthority.Check(authority, at + "/authority", errors);
        if (t["beside"] is { } beside) FlowBeside.Check(beside, at + "/beside", errors);
        if (t["lifecycle"] is { } lifecycle && Str(lifecycle) is not (ModelFlowActors.FlowLifecycle or ModelFlowActors.LegacyLifecycle))
            errors.WrongType(at + "/lifecycle",
                "lifecycle is flow (only a record started in this flow) or legacy (only a record carried over without a start).");
        Flags(t, at, errors, "retired", "forbidInitiator", "start", "requirePermission", "inbox");
        RecordAccess.CheckPermission(t["permission"], at + "/permission", errors);
        errors.Expect(t["action"], act => Str(act) is { Length: > 0 and <= 50 } name
            && name.All(char.IsAsciiLetter), at + "/action", "action is the act the step is, in letters: Approve, Reject, Return, Submit, Cancel.");
    }

    /// <summary>
    /// the owner of a responsible status, in the old stage's shape: <c>{ "kind": "requester-manager", "level": 1, "skip": "approve" }</c> (the initiator's
    /// manager, level 1 to 3) or <c>{ "kind": "record-field", "field": "requested-by", "skip": "approve" }</c> (the user in a user field of the record; the
    /// keyed check checks the field against the model). The shape is the old one's (<see cref="ShippedResponsible.Problem"/>); <c>skip</c> is required.
    /// </summary>
    private static void Owner(JsonNode node, string at, string status, List<(string Status, string Step, string At)> skips, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject r) { errors.WrongType(at, "responsible is an object: { kind, level or field, skip }."); return; }
        KindChecks.UnknownProperties(r, at, Responsible, errors);
        var kind = Str(r["kind"]);
        if (kind is null || !ResponsibleKinds.Contains(kind))
            errors.Add(new(at + "/kind", "unknown-kind", "Def_Err_Type", "kind is one of " + string.Join(", ", ResponsibleKinds) + "."));
        else if (kind == ResponsibilityKind)
        {
            if (Str(r["key"]) is not { Length: > 0 and <= 100 })
                errors.Required(at + "/key", "A responsibility owner names the responsibility key (at most 100 characters).");
        }
        else
        {
            var level = WholeNumber(r["level"]);
            if (r["level"] is not null && level is null) errors.WrongType(at + "/level", "level is a whole number from 1 to 3.");
            else if (new ShippedResponsible { Kind = kind, Level = level, Field = Str(r["field"]) }.Problem() is { } problem)
                errors.Add(new(at + (kind == ShippedResponsible.RequesterManager ? "/level" : "/field"), "invalid", "Def_Err_Type", problem));
        }
        if (r["when"] is { } when) Condition(when, at + "/when", errors);
        if (Str(r["skip"]) is not { Length: > 0 } skip)
            errors.Required(at + "/skip", "skip names the transition taken when no one is responsible here (the old stage's Approve); it leaves this status.");
        else skips.Add((status, skip, at + "/skip"));
    }

    /// <summary>The most owners of an approver chain.</summary>
    public const int MaxChain = 10;

    private static readonly CatalogInputs TimerProperties = CatalogInputs.Of("flow.timer");
    private static readonly CatalogInputs NotifyProperties = CatalogInputs.Of("flow.timer.notify");

    /// <summary>The most timers of a flow.</summary>
    public const int MaxTimers = 20;

    private static readonly CatalogInputs VoteProperties = CatalogInputs.Of("flow.vote");   // perRole, eachVote

    /// <summary>The vote strategies, as the old ApprovalStrategy (all: AllApprovalsRequired, any: FirstResponse, minimum: MinimumCount); Last (the newest vote
    /// decides, and reject may be left out).</summary>
    public static readonly IReadOnlyList<string> VoteStrategies = ["all", "any", "minimum", LastVote];

    private static readonly CatalogInputs EachProperties = CatalogInputs.Of("flow.vote.each");

    /// <summary>Every effect of a flow: those of its transitions and the enter effects of its statuses.</summary>
    public static IEnumerable<JsonObject> EffectsOf(JsonObject root)
        => Objects(root["transitions"]).Select(t => t["effects"]).Concat(Objects(root["statuses"]).Select(s => s["enter"])).SelectMany(list => Objects(list));

    /// <summary>The errors <paramref name="check"/> finds in the enter effects of the statuses, checked as the effects of transitions are.</summary>
    public static IEnumerable<DefinitionFieldError> OfEnter(JsonObject root, Func<JsonObject, IEnumerable<DefinitionFieldError>> check)
    {
        var steps = (root["statuses"] as JsonArray ?? [])
            .Select(s => (JsonNode?)new JsonObject { ["effects"] = (s as JsonObject)?["enter"]?.DeepClone() ?? new JsonArray() });
        return check(new JsonObject { ["transitions"] = new JsonArray(steps.ToArray()) })
            .Select(e => e with { Pointer = e.Pointer.Replace("/transitions/", "/statuses/", StringComparison.Ordinal)
                .Replace("/effects/", "/enter/", StringComparison.Ordinal) });
    }

    /// <summary>The models a workflow's effects create records of.</summary>
    public static IReadOnlyList<DefinitionRef> References(JsonObject root)
        => EffectsOf(root)
            .Where(e => Str(e["kind"]) == "create-record" && Str(e["model"]) is not null)
            .Select(e => new DefinitionRef(SlugKinds.Model, Str(e["model"])!, "workflow-effect")).Distinct().ToList();

    private static void Named(JsonObject item, string at, string what, HashSet<string> seen, List<DefinitionFieldError> errors)
    {
        var slug = Str(item["slug"]);
        if (!Slug.IsValid(slug))
            errors.Add(new(at + "/slug", "slug", "Def_Err_Type",
                "slug is lowercase letters, digits and single dashes, a letter first, at most 60 characters."));
        else if (!seen.Add(slug!)) errors.Duplicate(at + "/slug", $"Two {what} of the workflow have the slug '{slug}'.", "Def_Err_Type");
        if (!KindChecks.IsText(item["title"])) errors.Required(at + "/title", "title is a text in fa and en.");
    }

    private static void Roles(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonArray roles || roles.Count == 0 || roles.Any(r => Str(r) is not { Length: > 0 and <= 256 }))
            errors.WrongType(at, "roles is a list of role names.");
    }

    private static void Condition(JsonNode node, string at, List<DefinitionFieldError> errors)
    {
        if (Str(node) is not { Length: > 0 and <= 2000 } text) { errors.WrongType(at, "condition is an expression of at most 2000 characters."); return; }
        try { ExpressionCompiler.Compile(text, ConditionRoots); }
        catch (ExpressionException e) { errors.Add(new(at, "expression", "Def_Err_Expression",
            "The condition is not a valid expression over record and user: " + e.Message)); }
    }
}
