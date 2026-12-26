using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>One status of a model workflow.</summary>
public sealed record FlowStatus(string Slug, string? En, string? Fa, bool Initial, bool Final, bool Retired)
{
    /// <summary>SCRUM-1287: a responsible status (it has a <c>responsible</c> block): the initiator may not act on it (the old engine's implicit separation of duties). B2 validates the block.</summary>
    public bool Responsible { get; init; }

    /// <summary>SCRUM-1304: the owners of a responsible status (one, or a list whose first matching entry wins); empty for a role status.</summary>
    public IReadOnlyList<FlowResponsible> Actors { get; init; } = [];

    /// <summary>SCRUM-1069: the effects that run when a record settles in the status (<see cref="ModelFlowRouting"/>).</summary>
    public IReadOnlyList<FlowEffect> Enter { get; init; } = [];

    /// <summary>SCRUM-1304 (E1-B11): the parallel vote of this status; null for none.</summary>
    public FlowVote? Vote { get; init; }

    /// <summary>SCRUM-1304 (E1-B3): the hours a record may stay here (the old stage's TimeoutHours); null for none.</summary>
    public int? SlaHours { get; init; }

    /// <summary>SCRUM-1304 (E1-B3): the role told when the SLA is passed, data for the inbox only (the old engine never executed escalation).</summary>
    public string? EscalationRole { get; init; }

    /// <summary>SCRUM-1350: a status beside the main line (<c>"aside": true</c>, such as a cancellation): among the stages of a record only when the record is or was in it.</summary>
    public bool Aside { get; init; }

    public string Title(string? culture) => ModelFlow.TitleOf(En, Fa, culture) ?? Slug;
}

/// <summary>SCRUM-1304 (E1-B11): a status's parallel vote: participants (roles or a field of user names), strategy (all, any, minimum), and the steps the votes take.</summary>
public sealed record FlowVote(string Strategy, int? Minimum, string Approve, string Reject, IReadOnlyList<string> Roles, string? Field)
{
    /// <summary>SCRUM-1250 (G1, P18): one voter group per value of a field of the record (<see cref="FlowVoteEach"/>); null for the other participant kinds.</summary>
    public FlowVoteEach? Each { get; init; }

    /// <summary>SCRUM-1250 (G1): the decisions a voter may record (approve, comment, reject); null: approve and reject. A comment counts as a response that does not reject.</summary>
    public IReadOnlyList<string>? Choices { get; init; }

    /// <summary>SCRUM-1250 (G1): <c>empty: approve</c>: a vote with no participant takes its approve step at once (the old non-mandatory parallel stage with no participant was skipped); else it refuses.</summary>
    public bool EmptyApproves { get; init; }

    /// <summary>SCRUM-1250 (MOC fix round): <c>perRole</c>: a user who holds several participant roles casts one vote for each (the old parallel stage's line per role), not one in all.</summary>
    public bool PerRole { get; init; }

    /// <summary>SCRUM-1250 (MOC fix round): <c>eachVote</c>: the effects of the approve or reject step run with every vote cast for it (as the old services wrote on each click), not once when decided.</summary>
    public bool EachVote { get; init; }

    /// <summary>SCRUM-1399: <c>participants: { "given": true }</c>: the step that enters the status names them (its value <c>participants</c>).</summary>
    public bool Given { get; init; }
}

/// <summary>SCRUM-1250 (G1, P18): <c>participants: { each, voters: { entity, match, active }, title: { entity, label }, legacyRole }</c>: <see cref="Field"/> the record's list field, one voter group per value;
/// an employee of <see cref="Entity"/> whose <see cref="Match"/> property equals the value (and whose <see cref="Active"/> property is true) may cast it; the title of a value is the <see cref="TitleLabel"/> property
/// of the <see cref="TitleEntity"/> row with that key; <see cref="LegacyRole"/> is the old line's role with <c>{value}</c>, so the cut-over maps running lines.</summary>
public sealed record FlowVoteEach(string Field, string Entity, string Match, string? Active, string? TitleEntity, string? TitleLabel, string? LegacyRole)
{
    public const string Prefix = "each:";
}

/// <summary>SCRUM-1304 (E1-B12): a timer of a flow: after <see cref="AfterHours"/> in <see cref="Status"/> (again every <see cref="RepeatHours"/>), notify the roles or take the transition.</summary>
public sealed record FlowTimer(string Status, int AfterHours, int? RepeatHours, IReadOnlyList<string> Roles, JsonObject? Text, string? Transition)
{
    /// <summary>SCRUM-1080: a timer over rows instead of a status: the rows of this where take the transition (<c>param:cutoff</c>: the day of <see cref="AgeSetting"/>).</summary>
    public JsonObject? Where { get; init; }

    /// <summary>SCRUM-1080: the app setting with the age, a whole number of <see cref="AgeUnit"/>; missing or 0 turns the timer off.</summary>
    public string? AgeSetting { get; init; }
    public string AgeUnit { get; init; } = "days";
}

/// <summary>
/// SCRUM-1304: the owner of a responsible status, the old stage's shape: requester-manager (level), record-field (field). <see cref="Skip"/> is the transition taken when the resolution is Skipped.
/// </summary>
public sealed record FlowResponsible(string Kind, int? Level, string? Field, string? Skip)
{
    /// <summary>SCRUM-1304 (E1-B10): the condition over record and user under which this entry of a list owns the status (the first that holds wins); null always holds.</summary>
    public string? When { get; init; }

    /// <summary>SCRUM-1304 (E1-B10): kind responsibility, the key of the WorkflowActorResponsibility row.</summary>
    public string? Responsibility { get; init; }

    /// <summary>
    /// The responsibility key the resolver reads, <see cref="PEMS.Persistence.Workflow.ShippedResponsible.Key"/>; SCRUM-1304 (E1-B10): a
    /// responsibility owner's own key.
    /// </summary>
    public string Key => Kind == SlugWorkflowShape.ResponsibilityKind ? Responsibility ?? "" : new PEMS.Persistence.Workflow.ShippedResponsible { Kind = Kind, Level = Level, Field = Field }.Key;
}

/// <summary>One effect of a transition: set-field (field, value), create-record (model, field: the new record's lookup back to this one) or notify (roles, text).</summary>
public sealed record FlowEffect(string Kind, string? Field, JsonNode? Value, string? Model, IReadOnlyList<string> Roles, JsonObject? Text)
{
    /// <summary>SCRUM-1250 (wave 2, P21): the effect as written, when a notify uses the inputs of <see cref="RecordNotify"/> (to, exceptActor, when, title, link); null for the old roles effect.</summary>
    public JsonObject? Notify { get; init; }

    /// <summary>SCRUM-1080: the condition of an effect other than notify over record, user, posted and step; an effect whose condition does not hold is left out. Null: it always runs.</summary>
    public string? When { get; init; }

    /// <summary>SCRUM-1080: create-record, <c>onExisting: "keep"</c>: a row with the same link and <see cref="Key"/> stays as it is.</summary>
    public bool KeepExisting { get; init; }

    /// <summary>SCRUM-1080: create-record, <c>each: { model, match, where }</c>: one new record for each matched row, which the values read as <c>row</c>; null = one record.</summary>
    public JsonObject? Each { get; init; }

    /// <summary>SCRUM-1080: create-record, <c>after</c>: the effects after the new row (as those of record.create), over that row.</summary>
    public JsonObject? After { get; init; }

    /// <summary>SCRUM-1080: personal-rules, the effect as written (<see cref="RecordPersonalRules"/>).</summary>
    public JsonObject? Rules { get; init; }

    /// <summary>SCRUM-1304 (E1-B4): create-record's values, a field of the new record to an expression over record and user; null for none.</summary>
    public JsonObject? Values { get; init; }

    /// <summary>SCRUM-1304 (E1-B8): update-records, the matched model's field to a field of this record.</summary>
    public JsonObject? Match { get; init; }

    /// <summary>SCRUM-1304 (E1-B8): update-records, fixed values of the matched rows (as a count's where).</summary>
    public JsonObject? Where { get; init; }

    /// <summary>SCRUM-1304 (E1-B8): update-records leaves this record out when the model is its own.</summary>
    public bool ExceptSelf { get; init; }

    /// <summary>SCRUM-1304 (E1-B8): update-records, the matched model's field to an expression over record and user.</summary>
    public JsonObject? Set { get; init; }

    /// <summary>SCRUM-1304 (E1-B8): update-records, the step of the matched model's own workflow taken on each row.</summary>
    public string? Transition { get; init; }

    /// <summary>SCRUM-1250 (wave 2d): update-records, only the first matched row in this order (<c>first: { order, desc }</c>), e.g. the latest revision of a record's submissions; null for every matched row.</summary>
    public JsonObject? First { get; init; }

    /// <summary>SCRUM-1250 (wave 2d): create-record, the labels of rows this record's lookups point to (<c>lookups: [ { name, field, label } ]</c>), readable in <c>values</c> as <c>record.name</c>; null for none.</summary>
    public JsonArray? Lookups { get; init; }

    /// <summary>SCRUM-1069: create-record, the fields that identify the row besides the link to this record: a row of the same link and values is written instead of a second one.</summary>
    public IReadOnlyList<string> Key { get; init; } = [];

    /// <summary>SCRUM-1250 (ERP round 1): post, the quantity posting of <see cref="RecordPosting"/> as written; null for every other effect.</summary>
    public JsonObject? Post { get; init; }

    /// <summary>SCRUM-1304 (E1-B9): clone-record, the copy's lookup back to this record (a lookup of the model to itself); null for none.</summary>
    public string? Link { get; init; }

    /// <summary>SCRUM-1250 (Tasks): resolve-notifications, the related types of the notifications marked as resolved.</summary>
    public IReadOnlyList<string> Types { get; init; } = [];

    /// <summary>SCRUM-1304 (E1-B9): clone-record, the child models copied under the copy, each with its lookup to this model.</summary>
    public IReadOnlyList<(string Model, string Parent, IReadOnlyList<string> Skip)> Children { get; init; } = [];

    /// <summary>SCRUM-1250 (ERP round 1): the effect as written, for the kinds of <see cref="RecordAllocations"/> (allocate, consume, release, settle); null for the others.</summary>
    public JsonObject? Raw { get; init; }

    /// <summary>SCRUM-1426: the texts in both languages the expressions of the effect read as <c>step.texts.name</c> (<see cref="EffectTexts"/>); null for none.</summary>
    public JsonObject? Texts { get; init; }
}

/// <summary>One transition of a model workflow.</summary>
public sealed record FlowTransition(string Slug, string? En, string? Fa, IReadOnlyList<string> From, string To, IReadOnlyList<string> Roles, string? Condition, IReadOnlyList<FlowEffect> Effects, bool Retired)
{
    /// <summary>SCRUM-1287: the flow's initiator may not take this step (the old <c>ForbidInitiator</c>), compared on employee ids.</summary>
    public bool ForbidInitiator { get; init; }

    /// <summary>SCRUM-1287: this step starts the flow again (a resubmit after a return that ended the old instance): its actor becomes the initiator.</summary>
    public bool Start { get; init; }

    /// <summary>SCRUM-1287: the step leaves a responsible status, so the implicit separation of duties applies.</summary>
    public bool FromResponsible { get; init; }

    /// <summary>SCRUM-1304 (E1-B5): record rules over the record (values, counts, lookups, settings) that refuse the step while one holds, with its message (<see cref="RecordRules"/>).</summary>
    public IReadOnlyList<RecordRule> Guards { get; init; } = [];

    /// <summary>SCRUM-1250 (G2): the name of a row gate of the model (<see cref="RecordGates"/>) the user must pass for this step, as the rows part of a flow asks it; null for none. It comes after the role and permission checks.</summary>
    public string? Gate { get; init; }

    /// <summary>SCRUM-1399: where a flow beside the record must stand before this step; null for none.</summary>
    public FlowBeside? Beside { get; init; }

    /// <summary>SCRUM-1304: the permission <c>m.x.&lt;transition&gt;</c> is checked on a responsible status too (the old RequiredPermission); without it only the candidates are checked there.</summary>
    public bool RequirePermission { get; init; }

    /// <summary>SCRUM-1350: rules over <c>row</c> and <c>user</c> that refuse the step, each with its own message (<c>[{ when, message }]</c>, the shape of an action's deny rules); null for none.</summary>
    public JsonArray? Deny { get; init; }

    /// <summary>SCRUM-1350: the message of the first <see cref="Deny"/> rule that holds for the record and the user; null when none does.</summary>
    public TranslatableText? Denied(IReadOnlyDictionary<string, object?> row, FlowUser user)
    {
        if (Deny is null) return null;
        return First(FlowStepOverride.Binding(Deny, user), row, user);
    }

    /// <summary>SCRUM-1350: the message of the first <see cref="Deny"/> rule that holds and that a role of the user passes (<see cref="FlowStepOverride"/>); null when there is none.</summary>
    public TranslatableText? Overridden(IReadOnlyDictionary<string, object?> row, FlowUser user) => Deny is null ? null : First(FlowStepOverride.Passed(Deny, user), row, user);

    private static TranslatableText? First(JsonArray rules, IReadOnlyDictionary<string, object?> row, FlowUser user)
    {
        if (rules.Count == 0) return null;
        try { return EntityJson.Denied(rules, row.ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal), new Dictionary<string, string?>(), user); }
        catch (ExpressionException) { return TranslatableText.Of(("en", "The rule of this step could not be worked out."), ("fa", "قاعده‌ی این گام قابل محاسبه نبود.")); }   // fail closed, as a condition
    }

    /// <summary>SCRUM-1069: the check of the whole route before this step (<see cref="ModelFlowRouting"/>); null for none.</summary>
    public FlowRoute? Route { get; init; }

    /// <summary>SCRUM-1069: the step is the "otherwise" of a route, or (SCRUM-1399) <c>"by": "step"</c>: it is taken by that route, or by a step of an action that names it, and offered to nobody.</summary>
    public bool ByRoute { get; init; }

    /// <summary>SCRUM-1069: the step needs a comment.</summary>
    public bool CommentRequired { get; init; }

    /// <summary>SCRUM-1304 (E1-B11): the approve or reject step of a vote status it leaves: a participant taking it casts that vote, and the votes take it.</summary>
    public bool ByVote { get; init; }

    /// <summary>SCRUM-1250 (MOC fix round): a vote step whose vote is <see cref="FlowVote.PerRole"/>.</summary>
    public bool PerRoleVote { get; init; }

    /// <summary>
    /// SCRUM-1323 (G-2LEG, one flow from two old lifecycles): <c>flow</c> when only a record started in this flow (it has a start row: a governed record of the old platform, carried over with its
    /// Start row, or one created here) may take this step, <c>legacy</c> when only a record that never started (one the old service moved without an instance) may; null for every record.
    /// </summary>
    public string? Lifecycle { get; init; }

    /// <summary>
    /// SCRUM-1250 (E4): <c>"inbox": false</c> keeps the step out of My Work (<see cref="ModelInbox"/>): a record whose only steps for the user are such steps is no row of their inbox, as the old
    /// engine listed no stage whose candidates it could not resolve ahead (a dynamic role). The step is still offered on the record and taken as any other.
    /// </summary>
    public bool Inbox { get; init; } = true;

    /// <summary>SCRUM-1250 (ERP round 1): who may take the step by a rule table (<see cref="ModelFlowAuthority"/>); null = not limited so.</summary>
    public FlowAuthority? Authority { get; init; }

    /// <summary>SCRUM-1399: the right the step needs besides its roles, in place of the right a model has for each of its steps; null for none named.</summary>
    public string? Permission { get; init; }

    /// <summary>SCRUM-1399: the kind of act the step is (Approve, Reject, Return, ...): a page may name the step by it, and its button, reason and history follow it (<see cref="WorkflowComponents"/>).</summary>
    public string? Action { get; init; }

    /// <summary>Whether one of <paramref name="roles"/> may take the step (a step that names no role is open to every role).</summary>
    public bool Holds(IReadOnlyCollection<string> roles) => Roles.Count == 0 || Roles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase));

    public string Title(string? culture) => ModelFlow.TitleOf(En, Fa, culture) ?? Slug;
}

/// <summary>A published redesign workflow of the model <see cref="ModelKey"/> (<c>m.x</c>), as the runtime reads it. Pure, so it is tested without a database.</summary>
public sealed record ModelFlow(string ModelKey, string Slug, IReadOnlyList<FlowStatus> Statuses, IReadOnlyList<FlowTransition> Transitions)
{
    /// <summary>The workflow of <paramref name="modelKey"/> from its payload; null for the old workflow document, for a payload that names another model, or for one that does not parse.</summary>
    public static ModelFlow? Parse(string modelKey, string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson) || !RecordSql.IsModelKey(modelKey, out _, out var model)) return null;
        JsonObject? root;
        try { root = JsonNode.Parse(payloadJson) as JsonObject; }
        catch (JsonException) { return null; }
        if (root is null || !SlugWorkflowShape.IsSlugShape(root)) return null;
        if (KindChecks.Str(root["model"]) is { } named && named != model) return null;
        var statuses = new List<FlowStatus>();
        foreach (var node in Objects(root["statuses"]))
            if (StatusOf(node) is { } status && statuses.All(s => s.Slug != status.Slug)) statuses.Add(status);
        if (statuses.Count == 0) return null;
        var steps = Objects(root["transitions"]).ToList();
        var otherwise = steps.Select(t => ModelFlowRouting.RouteOf(t["route"])?.Otherwise).OfType<string>().ToHashSet(StringComparer.Ordinal);   // SCRUM-1069
        var transitions = new List<FlowTransition>();
        foreach (var node in steps)
            if (TransitionOf(node, statuses, otherwise) is { } step && transitions.All(t => t.Slug != step.Slug)) transitions.Add(step);
        return new ModelFlow(modelKey, KindChecks.Str(root["slug"]) ?? model, statuses, transitions)
        {
            Timers = Objects(root["timers"]).Select(TimerOf).OfType<FlowTimer>().ToList(), StartGiven = KindChecks.Str(root["start"]) == "given", Rows = root["rows"] as JsonObject,
            Facts = ModelFlowRouting.FactsOf(root["facts"]), Of = KindChecks.Str(root["of"]),
        };
    }

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => (node as JsonArray ?? []).OfType<JsonObject>();

    private static IReadOnlyList<string> Names(JsonNode? node) => (node as JsonArray ?? []).Select(KindChecks.Str).OfType<string>().Where(s => s.Length > 0).ToList();

    private static (string? En, string? Fa) Text(JsonNode? node) => node is JsonObject o ? (KindChecks.Str(o["en"]), KindChecks.Str(o["fa"])) : (KindChecks.Str(node), KindChecks.Str(node));

    internal static string? TitleOf(string? en, string? fa, string? culture) => culture?.StartsWith("fa", StringComparison.OrdinalIgnoreCase) == true ? fa ?? en : en ?? fa;

    /// <summary>A status; null without a valid slug.</summary>
    private static FlowStatus? StatusOf(JsonObject s)
    {
        if (KindChecks.Str(s["slug"]) is not { } slug || !PEMS.Application.Definitions.Slug.IsValid(slug)) return null;
        var (en, fa) = Text(s["title"]);
        return new FlowStatus(slug, en, fa, On(s["initial"]), On(s["final"]), On(s["retired"]))
        {
            Responsible = s["responsible"] is JsonObject or JsonArray,
            SlaHours = WholeNumber(s["slaHours"]) is > 0 and var hours ? hours : null,
            EscalationRole = KindChecks.Str(s["escalationRole"]),
            Aside = On(s["aside"]),   // SCRUM-1350
            Vote = VoteOf(s["vote"] as JsonObject),
            Actors = (s["responsible"] is JsonObject one ? [one] : Objects(s["responsible"]))
                .Select(r => new FlowResponsible(KindChecks.Str(r["kind"]) ?? "", WholeNumber(r["level"]), KindChecks.Str(r["field"]), KindChecks.Str(r["skip"]))
                {
                    When = KindChecks.Str(r["when"]), Responsibility = KindChecks.Str(r["key"]),
                }).ToList(),
            Enter = EffectsOf(s["enter"]),   // SCRUM-1069
        };
    }

    /// <summary>The vote of a status; null without its approve and reject steps.</summary>
    private static FlowVote? VoteOf(JsonObject? vote)
    {
        if (KindChecks.Str(vote?["approve"]) is not { } approve || KindChecks.Str(vote!["reject"]) is null && KindChecks.Str(vote["strategy"]) != SlugWorkflowShape.LastVote) return null;
        var people = vote!["participants"] as JsonObject;
        return new FlowVote(KindChecks.Str(vote["strategy"]) ?? "all", WholeNumber(vote["minimum"]), approve, KindChecks.Str(vote["reject"]) ?? "", Names(people?["roles"]), KindChecks.Str(people?["field"]))
        {
            PerRole = On(vote["perRole"]), EachVote = On(vote["eachVote"]), Each = EachOf(people), EmptyApproves = KindChecks.Str(vote["empty"]) == "approve",   // SCRUM-1250 (G1)
            Given = On(people?["given"]),
            Choices = (vote["choices"] as JsonArray)?.Select(KindChecks.Str).OfType<string>().Select(c => c.ToLowerInvariant()).ToList(),
        };
    }

    /// <summary>A step; null without a valid slug or a target. <paramref name="otherwise"/>: the steps a route ends in.</summary>
    private static FlowTransition? TransitionOf(JsonObject t, IReadOnlyList<FlowStatus> statuses, IReadOnlySet<string> otherwise)
    {
        if (KindChecks.Str(t["slug"]) is not { } slug || !PEMS.Application.Definitions.Slug.IsValid(slug) || KindChecks.Str(t["to"]) is not { } to) return null;
        var (en, fa) = Text(t["title"]);
        var from = Names(t["from"]);
        var left = statuses.Where(s => from.Contains(s.Slug, StringComparer.Ordinal)).ToList();
        var votes = left.Select(s => s.Vote).OfType<FlowVote>().Where(v => v.Approve == slug || v.Reject == slug).ToList();
        return new FlowTransition(slug, en, fa, from, to, Names(t["roles"]), KindChecks.Str(t["condition"]), EffectsOf(t["effects"]), On(t["retired"]))
        {
            ForbidInitiator = On(t["forbidInitiator"]), Start = On(t["start"]), FromResponsible = !ModelFlowRouting.ByGate(t) && left.Any(s => s.Responsible),   // SCRUM-1069: by: "gate"
            ByVote = votes.Count > 0, PerRoleVote = votes.Any(v => v.PerRole),
            RequirePermission = On(t["requirePermission"]),
            Lifecycle = KindChecks.Str(t["lifecycle"]),   // SCRUM-1323 (G-2LEG)
            Inbox = !ModelFlowRouting.ByStep(t) && (t["inbox"] is not JsonValue inbox || !inbox.TryGetValue<bool>(out var listed) || listed),   // SCRUM-1250 (E4)
            Guards = RecordRules.Parse(t["guards"]) ?? [],
            Gate = KindChecks.Str(t["gate"]),   // SCRUM-1250 (G2)
            Deny = t["deny"] as JsonArray,   // SCRUM-1350
            Route = ModelFlowRouting.RouteOf(t["route"]), ByRoute = otherwise.Contains(slug) || ModelFlowRouting.ByStep(t), CommentRequired = KindChecks.Str(t["comment"]) == ModelFlowRouting.CommentRequired,   // SCRUM-1069
            Authority = ModelFlowAuthority.Parse(t["authority"]),   // SCRUM-1250 (ERP round 1)
            Permission = KindChecks.Str(t["permission"]), Action = KindChecks.Str(t["action"]), Beside = FlowBeside.Parse(t["beside"]),
        };
    }

    /// <summary>SCRUM-1304 (E1-B12): a timer of a status after some hours, or (SCRUM-1080) of the rows of a where; null for any other.</summary>
    private static FlowTimer? TimerOf(JsonObject t)
    {
        var (status, after, where) = (KindChecks.Str(t["status"]), WholeNumber(t["afterHours"]) ?? 0, t["where"] as JsonObject);
        if ((status is null || after <= 0) && where is null) return null;
        return new FlowTimer(status ?? "", after, WholeNumber(t["repeatHours"]) is > 0 and var repeat ? repeat : null, Names(t["notify"]?["roles"]), t["notify"]?["text"] as JsonObject, KindChecks.Str(t["transition"]))
        {
            Where = where, AgeSetting = KindChecks.Str(t["age"]?["setting"]), AgeUnit = KindChecks.Str(t["age"]?["unit"]) ?? "days",
        };
    }

    /// <summary>The effects of a list (a transition's <c>effects</c>, a status's <c>enter</c>).</summary>
    internal static List<FlowEffect> EffectsOf(JsonNode? node) => Objects(node).Select(EffectOf).ToList();

    private static FlowEffect EffectOf(JsonObject e)
    {
        var kind = KindChecks.Str(e["kind"]) ?? "";
        return new FlowEffect(kind, KindChecks.Str(e["field"]), e["value"]?.DeepClone(), KindChecks.Str(e["model"]), Names(e["roles"]), e["text"] as JsonObject)
        {
            Notify = RecordNotify.IsExtended(e) ? e : null,   // SCRUM-1250 (wave 2, P21)
            When = kind == "notify" ? null : KindChecks.Str(e["when"]), KeepExisting = KindChecks.Str(e["onExisting"]) == "keep", Each = e["each"] as JsonObject,   // SCRUM-1080
            After = e["after"] is JsonArray after ? new JsonObject { ["after"] = after.DeepClone() } : null, Rules = kind == RecordPersonalRules.Kind ? e : null,
            Raw = RecordAllocations.IsKind(kind) ? e : null,   // SCRUM-1250 (ERP round 1)
            Values = e["values"] as JsonObject, Match = e["match"] as JsonObject, Where = e["where"] as JsonObject, ExceptSelf = On(e["exceptSelf"]), Set = e["set"] as JsonObject,
            Transition = KindChecks.Str(e["transition"]), Link = KindChecks.Str(e["link"]), Types = Names(e["types"]), First = e["first"] as JsonObject, Lookups = e["lookups"] as JsonArray, Key = Names(e["key"]),
            Post = e[RecordPosting.Kind] as JsonObject, Texts = e["texts"] as JsonObject,
            Children = Objects(e["children"]).Select(c => (Model: KindChecks.Str(c["model"]) ?? "", Parent: KindChecks.Str(c["parent"]) ?? "", Skip: Names(c["skip"]))).Where(c => c.Model.Length > 0 && c.Parent.Length > 0).ToList(),
        };
    }

    /// <summary>SCRUM-1250 (G1): the <c>each</c> participants of a vote, or null.</summary>
    private static FlowVoteEach? EachOf(JsonObject? participants)
        => participants is not null && KindChecks.Str(participants["each"]) is { } field && participants["voters"] as JsonObject is { } voters
            && KindChecks.Str(voters["entity"]) is { } entity && KindChecks.Str(voters["match"]) is { } match
            ? new FlowVoteEach(field, entity, match, KindChecks.Str(voters["active"]), KindChecks.Str(participants["title"]?["entity"]), KindChecks.Str(participants["title"]?["label"]), KindChecks.Str(participants["legacyRole"]))
            : null;

    /// <summary>SCRUM-1250 (wave 2, P17): the rows part of the flow (<see cref="ModelFlowRows"/>): a record with a scope reads its statuses and transitions from rows.</summary>
    public JsonObject? Rows { get; init; }

    /// <summary>SCRUM-1080: <c>"start": "given"</c>: a create that gives the status field a status of the flow starts there; without one (or without this input) a record starts in the initial status.</summary>
    public bool StartGiven { get; init; }

    /// <summary>SCRUM-1250 (wave 2, P17): this flow was built from the rows of one scope (its steps need the rows' gate, not roles or permissions).</summary>
    public bool Resolved { get; init; }

    /// <summary>SCRUM-1069: the values the flow reads besides the record's own fields (<see cref="ModelFlowRouting"/>).</summary>
    public IReadOnlyList<FlowFact> Facts { get; init; } = [];

    /// <summary>SCRUM-1304 (E1-B12): the timers of the flow (<see cref="ModelFlowTimers"/>).</summary>
    public IReadOnlyList<FlowTimer> Timers { get; init; } = [];

    /// <summary>
    /// SCRUM-1304 (E1-B3): when a record in <paramref name="status"/> is due, the old rule (WorkflowReadModelService.cs:92-108): the earliest entry of its open tasks plus the status's SLA hours.
    /// Null for no SLA, a final status, or no open task (a record from before the tasks).
    /// </summary>
    public static DateTime? Due(FlowStatus? status, IEnumerable<DateTime> openEntries)
    {
        if (status is not { SlaHours: { } hours, Final: false }) return null;
        var entries = openEntries.ToList();
        return entries.Count == 0 ? null : entries.Min().AddHours(hours);
    }

    /// <summary>SCRUM-1304 (E1-B3): overdue when due and now is past it (the old IsOverdue; the status is the current one).</summary>
    public static bool Overdue(DateTime? due, DateTime now) => due is { } d && d < now;

    /// <summary>The status a new record starts in: the live status marked initial, else the first live status.</summary>
    public FlowStatus? Initial => Statuses.FirstOrDefault(s => s.Initial && !s.Retired) ?? Statuses.FirstOrDefault(s => !s.Retired);

    public FlowStatus? Status(string? slug) => slug is null ? null : Statuses.FirstOrDefault(s => s.Slug == slug);

    /// <summary>The status of a stored value: the value itself, or the initial status for a record that has none yet (made before the workflow).</summary>
    public string? Current(object? stored) => stored is string { Length: > 0 } s ? s : Initial?.Slug;

    /// <summary>The transitions that can leave <paramref name="current"/>: not retired, leaving that status, reaching a live status.</summary>
    public IReadOnlyList<FlowTransition> Leaving(string? current)
        => current is null ? [] : Transitions.Where(t => !t.Retired && t.From.Contains(current, StringComparer.Ordinal) && Status(t.To) is { Retired: false }).ToList();

    /// <summary>SCRUM-1350: the statuses of one lifecycle: the initial one and every end of the live transitions a record that started in the flow (or one that never did) may take.</summary>
    public IReadOnlySet<string> StatusesOf(bool started)
    {
        var other = started ? "legacy" : "flow";
        var steps = Transitions.Where(t => !t.Retired && t.Lifecycle != other).ToList();
        var found = new HashSet<string>(StringComparer.Ordinal);
        if (Initial is { } initial) found.Add(initial.Slug);
        else found.UnionWith(steps.SelectMany(t => t.From));
        // a step of both lifecycles may also leave a status of the other one: only what the record can reach is a stage
        while (steps.Where(t => t.From.Any(found.Contains)).Select(t => t.To).Where(to => !found.Contains(to)).ToList() is { Count: > 0 } next) found.UnionWith(next);
        return found;
    }

    /// <summary>SCRUM-1399: the model or record type this flow runs beside (<see cref="FlowPlace"/>); null for the flow of a status.</summary>
    public string? Of { get; init; }

    /// <summary>The status of a record of <paramref name="type"/> whose stored place is <paramref name="stored"/>: a flow beside a record that was not started has none, not the initial one.</summary>
    public string? At(RecordType type, object? stored) => type.Beside is null ? Current(stored) : stored as string;

    /// <summary>SCRUM-1399: the step a request names: by its slug, else by the act it is (<see cref="FlowTransition.Action"/>); a Comment is an approval with a note.</summary>
    public FlowTransition? Named(string? current, string? name)
        => Leaving(current, name) ?? Leaving(current).FirstOrDefault(t => t.Action is not null && t.Action == name) ?? (name == CommentAct && Leaving(current).FirstOrDefault(t => t.Action == "Approve") is { } approve ? approve with { Action = CommentAct } : null);

    /// <summary>SCRUM-1399: whether a record in <paramref name="status"/> does not run in this flow: not started, or ended.</summary>
    public bool Idle(string? status) => status is null || Status(status) is { Final: true };

    /// <summary>The act of an approval with a note.</summary>
    public const string CommentAct = "Comment";

    /// <summary>The transition <paramref name="slug"/> when it can leave <paramref name="current"/>; null otherwise.</summary>
    public FlowTransition? Leaving(string? current, string? slug) => Leaving(current).FirstOrDefault(t => t.Slug == slug);

    /// <summary>The field the workflow drives: the model's field of type <c>status</c> (the one with the slug <c>status</c> when there are several); null when the model has none.</summary>
    public static RecordField? StatusField(RecordType type)
        => type.Beside is not null ? FlowPlace.Field : type.Fields.FirstOrDefault(f => f.Type == "status" && f.Name == "status") ?? type.Fields.FirstOrDefault(f => f.Type == "status");
}

/// <summary>Whether the user may take a transition now, and why not.</summary>
public sealed record FlowCheck(bool Allowed, bool Offered, TranslatableText? Reason)
{
    public static readonly FlowCheck Yes = new(true, true, null);
}
