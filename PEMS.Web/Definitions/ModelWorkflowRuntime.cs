using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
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

    public string Title(string? culture) => (culture is not null && culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase) ? Fa ?? En : En ?? Fa) ?? Slug;
}

/// <summary>
/// SCRUM-1304: the owner of a responsible status, the old stage's shape: requester-manager (level), record-field (field). <see cref="Skip"/> is the transition taken when the resolution is Skipped.
/// </summary>
/// <summary>SCRUM-1304 (E1-B11): a status's parallel vote: participants (roles, a field of user names, or a function), strategy (all, any, minimum), and the steps the votes take.</summary>
public sealed record FlowVote(string Strategy, int? Minimum, string Approve, string Reject, IReadOnlyList<string> Roles, string? Field, string? Function)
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

    /// <summary>The old ApprovalStrategy of <see cref="Strategy"/>.</summary>
    public string OldStrategy => Strategy switch
    {
        "any" => PEMS.WorkflowPlatform.Services.ApprovalOutcome.FirstResponse,
        "minimum" => PEMS.WorkflowPlatform.Services.ApprovalOutcome.MinimumCount,
        _ => PEMS.WorkflowPlatform.Services.ApprovalOutcome.AllApprovalsRequired,
    };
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

public sealed record FlowResponsible(string Kind, int? Level, string? Field, string? Skip)
{
    /// <summary>SCRUM-1304 (E1-B10): the condition over record and user under which this entry of a list owns the status (the first that holds wins); null always holds.</summary>
    public string? When { get; init; }

    /// <summary>SCRUM-1304 (E1-B10): kind responsibility, the key of the WorkflowActorResponsibility row.</summary>
    public string? Responsibility { get; init; }

    /// <summary>SCRUM-1304 (E1-B10): kind function, the named function that returns the candidates.</summary>
    public string? Function { get; init; }

    /// <summary>
    /// The responsibility key the resolver reads, the same as the old applier gives the shape (<see cref="PEMS.Persistence.Workflow.ShippedResponsible.Key"/>); SCRUM-1304 (E1-B10): a
    /// responsibility owner's own key.
    /// </summary>
    public string Key => Kind == SlugWorkflowShape.ResponsibilityKind ? Responsibility ?? "" : new PEMS.Persistence.Workflow.ShippedResponsible { Kind = Kind, Level = Level, Field = Field }.Key;
}

/// <summary>One effect of a transition: set-field (field, value), create-record (model, field: the new record's lookup back to this one), notify (roles, text) or call (function).</summary>
public sealed record FlowEffect(string Kind, string? Field, JsonNode? Value, string? Model, IReadOnlyList<string> Roles, JsonObject? Text, string? Function)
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

    /// <summary>SCRUM-1304 (E1-B6): the named function (<see cref="INamedFunction"/>) that decides whether the step is allowed, run as a check; null for none.</summary>
    public string? CheckFunction { get; init; }

    /// <summary>SCRUM-1250 (G2): the name of a row gate of the model (<see cref="RecordGates"/>) the user must pass for this step, as the rows part of a flow asks it; null for none. It comes after the role and permission checks.</summary>
    public string? Gate { get; init; }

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

    /// <summary>SCRUM-1069: the step is the "otherwise" of a route: it is taken by that route only.</summary>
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

    public string Title(string? culture) => (culture is not null && culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase) ? Fa ?? En : En ?? Fa) ?? Slug;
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
        static bool Flag(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;
        static IReadOnlyList<string> Names(JsonNode? n) => (n as JsonArray ?? []).Select(KindChecks.Str).OfType<string>().Where(s => s.Length > 0).ToList();
        static (string? En, string? Fa) Text(JsonNode? n) => n is JsonObject o ? (KindChecks.Str(o["en"]), KindChecks.Str(o["fa"])) : (KindChecks.Str(n), KindChecks.Str(n));

        var statuses = new List<FlowStatus>();
        foreach (var s in (root["statuses"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (KindChecks.Str(s["slug"]) is not { } slug || !PEMS.Application.Definitions.Slug.IsValid(slug) || statuses.Any(x => x.Slug == slug)) continue;
            var (en, fa) = Text(s["title"]);
            statuses.Add(new FlowStatus(slug, en, fa, Flag(s["initial"]), Flag(s["final"]), Flag(s["retired"]))
            {
                Responsible = s["responsible"] is JsonObject or JsonArray,
                SlaHours = s["slaHours"] is JsonValue sla && sla.TryGetValue<int>(out var hours) && hours > 0 ? (int?)hours : null,
                EscalationRole = KindChecks.Str(s["escalationRole"]),
                Aside = Flag(s["aside"]),   // SCRUM-1350
                Vote = s["vote"] is JsonObject voting && KindChecks.Str(voting["approve"]) is { } approve && KindChecks.Str(voting["reject"]) is { } reject
                    ? new FlowVote(KindChecks.Str(voting["strategy"]) ?? "all", voting["minimum"] is JsonValue least && least.TryGetValue<int>(out var minimum) ? (int?)minimum : null, approve, reject,
                        Names(voting["participants"]?["roles"]), KindChecks.Str(voting["participants"]?["field"]), KindChecks.Str(voting["participants"]?["function"]))
                    { PerRole = Flag(voting["perRole"]), EachVote = Flag(voting["eachVote"]), Each = EachOf(voting["participants"] as JsonObject),   // SCRUM-1250 (G1)
                        Choices = voting["choices"] is JsonArray choiceList ? choiceList.Select(KindChecks.Str).OfType<string>().Select(c => c.ToLowerInvariant()).ToList() : null, EmptyApproves = KindChecks.Str(voting["empty"]) == "approve" }
                    : null,
                Actors = (s["responsible"] is JsonArray list ? list.OfType<JsonObject>() : s["responsible"] is JsonObject one ? new[] { one } : Array.Empty<JsonObject>())
                    .Select(r => new FlowResponsible(KindChecks.Str(r["kind"]) ?? "", r["level"] is JsonValue lv && lv.TryGetValue<int>(out var level) ? (int?)level : null, KindChecks.Str(r["field"]),
                        KindChecks.Str(r["skip"])) { When = KindChecks.Str(r["when"]), Responsibility = KindChecks.Str(r["key"]), Function = KindChecks.Str(r["function"]) })
                    .ToList(),
                Enter = EffectsOf(s["enter"]),   // SCRUM-1069
            });
        }
        var transitions = new List<FlowTransition>();
        var otherwise = (root["transitions"] as JsonArray ?? []).OfType<JsonObject>().Select(t => ModelFlowRouting.RouteOf(t["route"])?.Otherwise).OfType<string>().ToHashSet(StringComparer.Ordinal);   // SCRUM-1069
        foreach (var t in (root["transitions"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (KindChecks.Str(t["slug"]) is not { } slug || !PEMS.Application.Definitions.Slug.IsValid(slug) || transitions.Any(x => x.Slug == slug) || KindChecks.Str(t["to"]) is not { } to) continue;
            var (en, fa) = Text(t["title"]);
            var effects = EffectsOf(t["effects"]);
            var from = Names(t["from"]);
            transitions.Add(new FlowTransition(slug, en, fa, from, to, Names(t["roles"]), KindChecks.Str(t["condition"]), effects, Flag(t["retired"]))
            {
                ForbidInitiator = Flag(t["forbidInitiator"]), Start = Flag(t["start"]), FromResponsible = !ModelFlowRouting.ByGate(t) && from.Any(f => statuses.Any(x => x.Slug == f && x.Responsible)),   // SCRUM-1069: by: "gate"
                ByVote = from.Any(f => statuses.Any(x => x.Slug == f && x.Vote is { } vote && (vote.Approve == slug || vote.Reject == slug))),
                PerRoleVote = from.Any(f => statuses.Any(x => x.Slug == f && x.Vote is { PerRole: true } vote && (vote.Approve == slug || vote.Reject == slug))),
                RequirePermission = Flag(t["requirePermission"]),
                Lifecycle = KindChecks.Str(t["lifecycle"]),   // SCRUM-1323 (G-2LEG)
                Inbox = t["inbox"] is not JsonValue inboxFlag || !inboxFlag.TryGetValue<bool>(out var listedInInbox) || listedInInbox,   // SCRUM-1250 (E4)
                Guards = RecordRules.Parse(t["guards"]) ?? [],
                CheckFunction = KindChecks.Str(t["check"]),
                Gate = KindChecks.Str(t["gate"]),   // SCRUM-1250 (G2)
                Deny = t["deny"] as JsonArray,   // SCRUM-1350
                Route = ModelFlowRouting.RouteOf(t["route"]), ByRoute = otherwise.Contains(slug), CommentRequired = KindChecks.Str(t["comment"]) == ModelFlowRouting.CommentRequired,   // SCRUM-1069
                Authority = ModelFlowAuthority.Parse(t["authority"]),   // SCRUM-1250 (ERP round 1)
            });
        }
        // SCRUM-1304 (E1-B12): the timers of the flow
        var timers = (root["timers"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(t => (Status: KindChecks.Str(t["status"]), After: t["afterHours"] is JsonValue a && a.TryGetValue<int>(out var after) ? after : 0,
                Repeat: t["repeatHours"] is JsonValue r && r.TryGetValue<int>(out var repeat) && repeat > 0 ? (int?)repeat : null, Node: t))
            .Where(t => t.Status is not null && t.After > 0 || t.Node["where"] is JsonObject)
            .Select(t => new FlowTimer(t.Status ?? "", t.After, t.Repeat, Names(t.Node["notify"]?["roles"]), t.Node["notify"]?["text"] as JsonObject, KindChecks.Str(t.Node["transition"])) { Where = t.Node["where"] as JsonObject, AgeSetting = KindChecks.Str(t.Node["age"]?["setting"]), AgeUnit = KindChecks.Str(t.Node["age"]?["unit"]) ?? "days" })
            .ToList();
        return statuses.Count == 0 ? null : new ModelFlow(modelKey, KindChecks.Str(root["slug"]) ?? model, statuses, transitions) { Timers = timers, StartGiven = KindChecks.Str(root["start"]) == "given", Rows = root["rows"] as JsonObject, Facts = ModelFlowRouting.FactsOf(root["facts"]) };
    }

    /// <summary>The effects of a list (a transition's <c>effects</c>, a status's <c>enter</c>).</summary>
    internal static List<FlowEffect> EffectsOf(JsonNode? node)
        => (node as JsonArray ?? []).OfType<JsonObject>()
            .Select(e => new FlowEffect(KindChecks.Str(e["kind"]) ?? "", KindChecks.Str(e["field"]), e["value"]?.DeepClone(), KindChecks.Str(e["model"]), NamesOf(e["roles"]), e["text"] as JsonObject,
                KindChecks.Str(e["function"]))
            {
                Notify = RecordNotify.IsExtended(e) ? e : null,   // SCRUM-1250 (wave 2, P21)
                When = KindChecks.Str(e["kind"]) == "notify" ? null : KindChecks.Str(e["when"]), KeepExisting = KindChecks.Str(e["onExisting"]) == "keep", Each = e["each"] as JsonObject, After = e["after"] is JsonArray after ? new JsonObject { ["after"] = after.DeepClone() } : null, Rules = KindChecks.Str(e["kind"]) == RecordPersonalRules.Kind ? e : null,   // SCRUM-1080
                Raw = RecordAllocations.IsKind(KindChecks.Str(e["kind"])) ? e : null,   // SCRUM-1250 (ERP round 1)
                Values = e["values"] as JsonObject, Match = e["match"] as JsonObject, Where = e["where"] as JsonObject, ExceptSelf = IsOn(e["exceptSelf"]), Set = e["set"] as JsonObject,
                Transition = KindChecks.Str(e["transition"]), Link = KindChecks.Str(e["link"]), Types = NamesOf(e["types"]), First = e["first"] as JsonObject, Lookups = e["lookups"] as JsonArray, Key = NamesOf(e["key"]), Post = e[RecordPosting.Kind] as JsonObject,
                Children = (e["children"] as JsonArray ?? []).OfType<JsonObject>()
                    .Select(c => (KindChecks.Str(c["model"]) ?? "", KindChecks.Str(c["parent"]) ?? "", NamesOf(c["skip"]))).Where(c => c.Item1.Length > 0 && c.Item2.Length > 0).ToList(),
            })
            .ToList();

    private static bool IsOn(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    private static IReadOnlyList<string> NamesOf(JsonNode? n) => (n as JsonArray ?? []).Select(KindChecks.Str).OfType<string>().Where(s => s.Length > 0).ToList();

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

    /// <summary>The transition <paramref name="slug"/> when it can leave <paramref name="current"/>; null otherwise.</summary>
    public FlowTransition? Leaving(string? current, string? slug) => Leaving(current).FirstOrDefault(t => t.Slug == slug);

    /// <summary>The field the workflow drives: the model's field of type <c>status</c> (the one with the slug <c>status</c> when there are several); null when the model has none.</summary>
    public static RecordField? StatusField(RecordType type)
        => type.Fields.FirstOrDefault(f => f.Type == "status" && f.Name == "status") ?? type.Fields.FirstOrDefault(f => f.Type == "status");
}

/// <summary>Whether the user may take a transition now, and why not.</summary>
public sealed record FlowCheck(bool Allowed, bool Offered, TranslatableText? Reason)
{
    public static readonly FlowCheck Yes = new(true, true, null);
}

/// <summary>SCRUM-1264: the runtime of a model's workflow (see the file comment).</summary>
public static class ModelFlows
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
        SELECT TOP (100) [transition], [from-status], [to-status], [comment], [role], [created-by], [created-at], [employee], [legacy], [action] FROM [admin].[workflow-history]
        WHERE [module] = @p0 AND [model] = @p1 AND [record] = @p2 ORDER BY [id] DESC;
        """;

    public const int MaxComment = 4000;   // SCRUM-1250 (E4): the old engine's comment length
    public const int MaxNotified = 200;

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
    private static ActionOutcome NotSetUp() => ActionOutcome.Refused(Msg("The workflow is not set up.", "گردش‌کار درست تنظیم نشده است."));
    private static FlowCheck NotSetUpCheck() => new(false, true, Msg("The workflow is not set up.", "گردش‌کار درست تنظیم نشده است."));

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

    /// <summary>The entry into a status of a record on SQL (SCRUM-1304 B2, B10: its task, its owner's candidates, its skips).</summary>
    public sealed class FlowEntry(IServiceProvider services, PEMSDbContext db, RecordType type, Dictionary<string, object?> row, RecordField statusField, int? initiator,
        ActionInvocation invocation) : IFlowEntry
    {
        private int Id => Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);
        /// <summary>SCRUM-1069: the flow, for its facts.</summary>
        public ModelFlow? Flow { get; init; }
        /// <summary>SCRUM-1386: an employee who may take the step besides those its rule finds.</summary>
        public int? Also { get; init; }
        private Dictionary<string, object?>? _facts;
        private int? _task;   // SCRUM-1304 (E1-B11): the task OpenAsync wrote, for the votes on it

        public async Task<IReadOnlyList<string>> VotersAsync(FlowStatus status, CancellationToken ct)
        {
            if (status.Vote is not { } vote) return [];
            if (vote.Each is { } each)   // SCRUM-1250 (G1): one voter group per value of the record's list field (a link list reads as a comma list)
                return (Convert.ToString(row.GetValueOrDefault(each.Field), CultureInfo.InvariantCulture) ?? "").Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Select(v => FlowVoteEach.Prefix + v).ToList();
            if (vote.Roles.Count > 0) return vote.Roles.Select(r => "role:" + r).ToList();
            if (vote.Field is { } field)
                return (Convert.ToString(row.GetValueOrDefault(field), CultureInfo.InvariantCulture) ?? "").Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Select(u => "user:" + u).ToList();
            if (services.GetServices<INamedFunction>().FirstOrDefault(f => string.Equals(f.Name, vote.Function, StringComparison.Ordinal)) is not { } function) return [];
            var result = await function.RunAsync(new NamedFunctionCall(type.Key, Id, new Dictionary<string, object?>(row, StringComparer.Ordinal), "", status.Slug, status.Slug, invocation.UserName,
                invocation.Roles, services) { Check = true }, ct);
            return result.Ok ? (result.Actors ?? []).Distinct().Select(e => "employee:" + e.ToString(CultureInfo.InvariantCulture)).ToList() : [];
        }

        public async Task OpenVoteAsync(FlowStatus status, IReadOnlyList<string> voters, CancellationToken ct)
        {
            if (_task is not { } task) return;
            RecordSql.IsModelKey(type.Key, out var module, out var model);
            foreach (var voter in voters)
                await RecordDb.ExecuteAsync(db, ModelFlowActors.VoteInsert, [task, module, model, Id, status.Slug, voter, invocation.UserName], ct);
        }

        public async Task<FlowResolution> ResolveAsync(FlowStatus status, CancellationToken ct) => (await ByRuleAsync(status, ct)).With(Also);

        private async Task<FlowResolution> ByRuleAsync(FlowStatus status, CancellationToken ct)
        {
            // SCRUM-1304 (E1-B10): the first entry whose when holds; none skips the status, as the old engine skipped a stage whose EntryCondition was false (WorkflowRuntimeService.cs:523-524)
            if (status.Actors.Count == 0) return new(FlowResolutionKind.Failed, PEMS.Application.ActorResolution.ActorResolutionStates.NoConfiguration, []);
            // SCRUM-1250 (E5): a when may read user.employee and user.discipline (read only when one names them)
            var whenUser = await FlowUser.ForAsync(db, invocation.UserName, invocation.Roles, status.Actors.Select(a => a.When), ct);
            _facts ??= Flow is { Facts.Count: > 0 } ? await ModelFlowRouting.ValuesAsync(services, db, Flow, type, row, ct) : new Dictionary<string, object?>();   // SCRUM-1069
            if (ModelFlowActors.Pick(status.Actors, ModelFlowRouting.With(row, _facts), invocation.UserName, invocation.Roles, whenUser) is not { } owner)
                return new(FlowResolutionKind.Skipped, "EntryCondition", [], "EntryCondition", null, status.Actors[0].Skip);
            if (owner.Kind == SlugWorkflowShape.FunctionKind) return await FunctionAsync(status, owner, ct);
            // no resolver configured: fail closed, as the old engine (WorkflowRuntimeService.cs:513)
            if (services.GetService<PEMS.WorkflowPlatform.Interfaces.IWorkflowActorResolutionHook>() is not { } hook)
                return new(FlowResolutionKind.Failed, PEMS.Application.ActorResolution.ActorResolutionStates.NoConfiguration, []);
            RecordSql.IsModelKey(type.Key, out var module, out _);
            var facts = ModelFlowActors.Facts(type, row);
            foreach (var (name, value) in _facts) facts[name] = value is null ? null : EntityJson.Show(RecordValues.Shown(value));   // SCRUM-1069
            var outcome = await hook.ResolveAsync(new PEMS.WorkflowPlatform.Interfaces.WorkflowActorResolutionContext(
                new PEMS.WorkflowPlatform.Entities.WorkflowInstance { Module = module, BusinessObjectType = type.Key, BusinessObjectId = Id, InitiatedById = initiator },
                new PEMS.WorkflowPlatform.Entities.WorkflowStage { Name = status.Slug, ResponsibilityKey = owner.Key }, facts, initiator), ct);
            return ModelFlowActors.From(outcome, owner.Skip);
        }

        /// <summary>SCRUM-1304 (E1-B10): a function owner's candidates (<see cref="NamedFunctionResult.Actors"/>), all selected; not registered or refused fails closed, none skips.</summary>
        private async Task<FlowResolution> FunctionAsync(FlowStatus status, FlowResponsible owner, CancellationToken ct)
        {
            if (services.GetServices<INamedFunction>().FirstOrDefault(f => string.Equals(f.Name, owner.Function, StringComparison.Ordinal)) is not { } function)
                return new(FlowResolutionKind.Failed, PEMS.Application.ActorResolution.ActorResolutionStates.NoConfiguration, []);
            var result = await function.RunAsync(new NamedFunctionCall(type.Key, Id, new Dictionary<string, object?>(row, StringComparer.Ordinal), "", status.Slug, status.Slug, invocation.UserName,
                invocation.Roles, services) { Check = true }, ct);
            if (!result.Ok) return new(FlowResolutionKind.Failed, ModelFlowActors.FunctionRefused, [], null, result.ReasonEn ?? result.ReasonFa);
            var actors = (result.Actors ?? []).Distinct().ToList();
            return actors.Count == 0
                ? new(FlowResolutionKind.Skipped, PEMS.Application.ActorResolution.ActorResolutionStates.NotApplicable, [], PEMS.Application.ActorResolution.ActorResolutionStates.NotApplicable, null, owner.Skip)
                : new(FlowResolutionKind.Resolved, PEMS.Application.ActorResolution.ActorResolutionStates.Resolved, actors.Select(a => new FlowCandidate(a, true, "Function")).ToList(), null, null, owner.Skip);
        }

        public Task CloseAsync(string left, CancellationToken ct)
        {
            RecordSql.IsModelKey(type.Key, out var module, out var model);
            return RecordDb.ExecuteAsync(db, ModelFlowActors.TaskClose, [module, model, Id, left, invocation.UserName], ct);
        }

        public async Task OpenAsync(FlowStatus status, FlowResolution? resolution, CancellationToken ct)
        {
            RecordSql.IsModelKey(type.Key, out var module, out var model);
            var task = ModelFlowActors.Employee(await RecordDb.ScalarAsync(db, ModelFlowActors.TaskInsert, [module, model, Id, status.Slug, resolution?.State, resolution?.Details, invocation.UserName], ct));
            _task = task;
            if (resolution is null || task is null) return;
            foreach (var c in resolution.Candidates)   // written once, at entry, and never updated
                await RecordDb.ExecuteAsync(db, ModelFlowActors.CandidateInsert, [task.Value, c.Employee, c.Selected, c.Reason, invocation.UserName], ct);
        }

        public async Task<ActionOutcome?> SkipAsync(FlowStatus status, FlowTransition skip, string reason, CancellationToken ct)
        {
            // the old AutoSkip: a history row with the reason and no actor, then the skip transition's move and effects
            await WriteHistoryAsync(db, type, Id, skip.Slug, status.Slug, skip.To, "auto-skip: " + reason, null, null, null, ct);
            var (skipColumn, skipStored) = ModelAdoptions.WriteColumn(type, statusField.Name, skip.To);   // SCRUM-1323 (G-WA): as the table stores it
            await RecordAudit.UpdateAsync(db, type, $"{skipColumn} = @p0", $"{RecordSql.Sys(type, "id")} = @p1", [skipStored, Id],   // SCRUM-1250: with its audit row
                new Dictionary<string, object?>(StringComparer.Ordinal) { [statusField.Name] = skip.To }, invocation.UserName, ct);
            row[statusField.Name] = skip.To;
            foreach (var effect in skip.Effects)
                if (await RunEffectAsync(services, db, type, Id, row, statusField, skip, status.Slug, effect, invocation, ct) is { } refused) return refused;
            return null;
        }
    }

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
        // SCRUM-1323 (G-2LEG): a step of the other lifecycle of the record is not offered at all (as the old service refused it before any other check)
        if (transition.Lifecycle is not null && await OtherLifecycleAsync(services, type, transition, row, ct) is { } other) return other;
        if (transition.ByRoute) return new(false, false, Msg("This step is not available at the record's current status.", "این گام در وضعیت فعلی رکورد در دسترس نیست."));   // SCRUM-1069
        // SCRUM-1304 (E1-B11): a vote's approve or reject is offered to its participants only (no role, no permission; as the old parallel stage's participants), and cast as their vote
        if (transition.ByVote) return await VoteCheckAsync(services, type, transition, row, roles, userName, ct);
        if (await RefusalAsync(services, type, transition, roles, ct) is { } refused) return new(false, false, refused);
        // SCRUM-1250 (G2): a named row gate of the model (membership, involvement, role), the one the rows part of a flow asks
        if (transition.Gate is { } gate && (ModelFlowActors.Employee(row.GetValueOrDefault("id")) is not { } gateId
            || !await RecordGates.AllowsAsync(services, services.GetRequiredService<PEMSDbContext>(), type, gate, gateId, roles, userName, ct)))
            return new(false, true, RecordGates.MessageOf(type, gate));
        // SCRUM-1350: the step's own refusals over the record and the user (organization domain, steps already taken), each with its message
        if (transition.Deny is { } deny
            && transition.Denied(row, await FlowUser.ForStepAsync(services.GetRequiredService<PEMSDbContext>(), type, ModelFlowActors.Employee(row.GetValueOrDefault("id")), userName, roles,
                FlowUser.Whens(deny).ToList(), ct)) is { } denied)
            return new(false, true, denied);
        if (ModelFlowActors.Needs(transition))
        {
            if (parties is null)
            {
                if (ModelFlowActors.Employee(row.GetValueOrDefault("id")) is not { } id || await ForAsync(services, type, ct) is not { } flow) return NotSetUpCheck();
                parties = await ModelFlowActors.PartiesAsync(services.GetRequiredService<PEMSDbContext>(), flow, type, id, userName, ct, transition.FromResponsible);
            }
            // SCRUM-1304: on a responsible status, the no-employee rule, the initiator and the candidates first (the old order, WorkflowRuntimeService.cs:359-366)
            if (transition.FromResponsible && ModelFlowActors.MayAct(transition, parties.Task, parties.Actor, parties.Initiator) is { } candidate) return candidate;
            if (ModelFlowActors.Refusal(transition, parties) is { } sod) return sod;
        }
        // SCRUM-1250 (E5): the condition reads user.employee and user.discipline too (read only when it names them)
        if (transition.Condition is { Length: > 0 } condition
            && Unmet(condition, row, FlowUser.Needs(condition) ? await FlowUser.OfAsync(services.GetRequiredService<PEMSDbContext>(), userName, roles, ct, parties?.Actor, FlowUser.NeedsDomain(condition)) : FlowUser.Of(userName, roles)) is { } unmet)
            return unmet;
        // SCRUM-1304 (E1-B5): the guards, record rules over the record with the guards as its rules (RecordRules.CheckAsync); one that holds refuses the step with its message
        if (transition.Guards.Count > 0
            && await RecordRules.CheckAsync(services, services.GetRequiredService<PEMSDbContext>(), type with { Rules = transition.Guards }, row, ModelFlowActors.Employee(row.GetValueOrDefault("id")), userName, ct) is { } guard)
            return new(false, true, RecordRules.MessageOf(guard));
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
        if (services.GetServices<INamedFunction>().FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.Ordinal)) is not { } function) return NotSetUpCheck();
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
        return result.Ok ? FlowCheck.Yes : new(false, true, Msg(result.ReasonEn ?? result.ReasonFa ?? "The step was refused.", result.ReasonFa ?? result.ReasonEn ?? "گام پذیرفته نشد."));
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
        return ModelFlowActors.Slot(slots, userName, roles, employee, transition.PerRoleVote, each is null ? null : await ModelFlowActors.MemberAsync(db, each, employee, ct)) is null ? new(false, false, ModelFlowActors.NoVote) : FlowCheck.Yes;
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
            return ActionOutcome.Refused(Msg("The record no longer exists.", "رکورد دیگر وجود ندارد."));
        var stored = row.GetValueOrDefault(field.Name) as string;
        var current = flow.Current(stored);
        // SCRUM-1250 (E4): the action's deny rules over the record as shown, first
        if (deny is not null
            && await FlowUser.DeniedAsync(db, deny, row.ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal), invocation.Values, invocation.UserName, invocation.Roles, ct) is { } denied)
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
                ? ActionOutcome.Refused(Msg("This step is not available at the record's current status.", "این گام در وضعیت فعلی رکورد در دسترس نیست."))
                : ActionOutcome.Refused(firstReason ?? ModelFlowActors.NotACandidate);
        comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (comment is { Length: > MaxComment }) return ActionOutcome.Refused("comment", Msg($"The comment has at most {MaxComment} characters.", $"توضیح حداکثر {MaxComment} نویسه است."));

        if (transition.CommentRequired && comment is null) return ActionOutcome.Refused("comment", ModelFlowRouting.CommentNeeded);   // SCRUM-1069

        // a refusal is not committed: the whole step is undone
        FlowTransition step = transition;
        // SCRUM-1350: a deny rule a role of the user passes, read before the move changes the row; logged with the move
        var overridden = step.Deny is { } rules
            ? step.Overridden(row, await FlowUser.ForStepAsync(db, type, id, invocation.UserName, invocation.Roles, FlowUser.Whens(rules).ToList(), ct)) : null;
        return await RecordTransaction.RunAsync(db, async () =>
        {
            var outcome = step.ByVote && flow.Status(current)?.Vote is { } vote
                ? await VoteAsync(services, db, flow, type, id, row, field, stored, current, step, vote, comment, actor, initiator, invocation, ct)
                : await TakeAsync(services, db, flow, type, id, row, field, stored, current, step, comment, actor, initiator, invocation, ct);
            if (outcome.Ok && overridden is not null) await FlowStepOverride.LogAsync(db, type, id, step, overridden, comment, invocation, ct);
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
        if (await RecordFields.RowAsync(db, type, id, ct) is not { } row) return ActionOutcome.Refused(Msg("The record no longer exists.", "رکورد دیگر وجود ندارد."));
        var stored = row.GetValueOrDefault(field.Name) as string;
        var current = flow.Current(stored);
        if (flow.Leaving(current, transitionSlug) is not { } transition)
            return ActionOutcome.Refused(Msg("This step is not available at the record's current status.", "این گام در وضعیت فعلی رکورد در دسترس نیست."));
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
        if (ModelFlowActors.Slot(slots, invocation.UserName, invocation.Roles, actor, vote.PerRole, vote.Each is null ? null : await ModelFlowActors.MemberAsync(db, vote.Each, actor, ct)) is not { } slot) return ActionOutcome.Refused(ModelFlowActors.NoVote);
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

    /// <summary>SCRUM-1250 (E5): the value of a set-field effect on a number or lookup field that stores the actor's employee id.</summary>
    public const string ActorEmployee = "employee";

    /// <summary>SCRUM-1250 (E5): the user the expressions of an effect (values, set) read: with the employee and discipline when one of them names them.</summary>
    private static Task<FlowUser> EffectUserAsync(PEMSDbContext db, FlowEffect effect, ActionInvocation invocation, CancellationToken ct)
        => FlowUser.ForAsync(db, invocation.UserName, invocation.Roles,
            new[] { effect.Values, effect.Set }.OfType<JsonObject>().SelectMany(o => o.Select(p => KindChecks.Str(p.Value))), ct);

    /// <summary>One effect of <paramref name="transition"/>, inside the move's transaction (SCRUM-1304 B7: a call gets the move's services, which its tests show).</summary>
    public static async Task<ActionOutcome?> RunEffectAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, Dictionary<string, object?> row, RecordField statusField,
        FlowTransition transition, string? from, FlowEffect effect, ActionInvocation invocation, CancellationToken ct, IReadOnlyDictionary<string, object?>? matched = null)
    {
        if (effect.When is { } when && !await EffectHoldsAsync(db, when, row, StepRoot(type, statusField, transition, from, row, invocation), invocation, ct)) return null;   // SCRUM-1080
        switch (effect.Kind)
        {
            case RecordPersonalRules.Kind:   // SCRUM-1080
                if (effect.Rules is not { } personal) return NotSetUp();
                await RecordPersonalRules.RunAsync(services, db, type, id, new Dictionary<string, object?>(row, StringComparer.Ordinal), personal, invocation,
                    (then, rule, owner) => ModelFlow.EffectsOf(new JsonArray(then)) is [var one] ? RunEffectAsync(services, db, type, id, row, statusField, transition, from, one, owner, ct, rule) : Task.FromResult<ActionOutcome?>(NotSetUp()), ct);
                return null;
            case "set-field":
            {
                // a field of the model (never the status, which is the transition's); "now" for a date, "user" for a user field; no value clears it
                if (type.Field(effect.Field) is not { } field || field.Name == statusField.Name || field.Rollup is not null) return NotSetUp();
                var text = effect.Value is null ? null : KindChecks.Str(effect.Value) ?? effect.Value.ToJsonString();
                if (text is { } posted && posted.StartsWith("param:", StringComparison.Ordinal))   // SCRUM-1250 (Tasks): the value the step's request posted under that name; blank leaves the field as it is
                {
                    text = invocation.Values.GetValueOrDefault(posted[6..]);
                    if (string.IsNullOrWhiteSpace(text)) return null;
                    text = text.Trim();
                }
                // SCRUM-1250 (E5): "employee" for a number or lookup field is the actor's employee id (none clears it, as the old services stored a missing actor)
                if (text == ActorEmployee && field.Type is "number" or "lookup")
                    text = (await ModelFlowActors.EmployeeOfAsync(db, invocation.UserName, ct))?.ToString(CultureInfo.InvariantCulture);
                text = (text, field.Type) switch
                {
                    ("now", "date" or "datetime") => "$now",
                    ("user", "user" or "text") => "$user",
                    _ => text,
                };
                var value = RecordValues.Convert(field, text, invocation.UserName);
                if (value is EntityJson.NotConvertible) return NotSetUp();
                // SCRUM-1304 (E1-B4): through the update pipeline (computed fields, rules, unique, rollups), as a form's save
                var changes = new Dictionary<string, object?>(StringComparer.Ordinal) { [field.Name] = value };
                if (await RecordWrites.UpdateAsync(services, db, type, id, new Dictionary<string, object?>(row, StringComparer.Ordinal), changes, invocation.UserName, ct) is { } refused) return refused;
                foreach (var (name, changed) in changes) row[name] = changed;
                return null;
            }
            case "create-record":
                return await CreateRecordAsync(services, db, type, id, row, effect, invocation, ct, StepRoot(type, statusField, transition, from, row, invocation), matched);
            case "update-records":
                return await UpdateRecordsAsync(services, db, type, id, row, effect, invocation, ct, StepRoot(type, statusField, transition, from, row, invocation));
            case "clone-record":
                return await CloneRecordAsync(services, db, type, id, row, effect, invocation, ct);
            case RecordPosting.Kind:   // SCRUM-1250 (ERP round 1): in the step's transaction, a refusal undoes the step
                return effect.Post is { } post ? await RecordPosting.RunAsync(services, db, post, id, row, invocation, ct) : NotSetUp();
            case "resolve-notifications":
                await RecordNotify.ResolveAsync(services, id, effect.Types);
                return null;
            case "notify":
                await NotifyAsync(services, db, type, id, transition, effect, invocation, ct);
                return null;
            case "call":
            {
                var function = services.GetServices<INamedFunction>().FirstOrDefault(f => string.Equals(f.Name, effect.Function, StringComparison.Ordinal));
                if (function is null)
                    return ActionOutcome.Refused(Msg($"The function '{effect.Function}' is not registered.", $"تابع «{effect.Function}» ثبت نشده است."));
                var result = await function.RunAsync(new NamedFunctionCall(type.Key, id, new Dictionary<string, object?>(row, StringComparer.Ordinal), transition.Slug, from, transition.To,
                    invocation.UserName, invocation.Roles, services), ct);
                return result.Ok ? null : ActionOutcome.Refused(Msg(result.ReasonEn ?? result.ReasonFa ?? "The step was refused.", result.ReasonFa ?? result.ReasonEn ?? "گام پذیرفته نشد."));
            }
            default:
                // SCRUM-1250 (ERP round 1): allocate, consume, release and settle (RecordAllocations)
                return effect.Raw is { } raw ? await RecordAllocations.RunAsync(services, db, type, id, row, statusField, raw, invocation, ct) : NotSetUp();
        }
    }

    /// <summary>SCRUM-1080: whether the condition of an effect holds over the record, the user, the posted values and the step; one that cannot be worked out does not hold.</summary>
    private static async Task<bool> EffectHoldsAsync(PEMSDbContext db, string when, IReadOnlyDictionary<string, object?> row, IReadOnlyDictionary<string, object?> step, ActionInvocation invocation, CancellationToken ct)
        => EffectHolds(when, row, step, await FlowUser.ForAsync(db, invocation.UserName, invocation.Roles, [when], ct), invocation.Values, DateTime.Now);

    public static bool EffectHolds(string when, IReadOnlyDictionary<string, object?> row, IReadOnlyDictionary<string, object?> step, FlowUser user, IReadOnlyDictionary<string, string?> posted, DateTime now)
    {
        try
        {
            return ExpressionCompiler.Compile(when, SlugWorkflowShape.WhenRoots).EvaluateCondition(new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["record"] = row.ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal), ["user"] = user.Root(),
                ["posted"] = posted.ToDictionary(p => p.Key, p => (object?)p.Value, StringComparer.Ordinal), ["step"] = step.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
            }, now));
        }
        catch (ExpressionException) { return false; }
    }

    /// <summary>
    /// SCRUM-1250 (ERP round 1): the <c>step</c> root of an effect's values: the step (<c>slug</c>), where the record was (<c>from</c>) and where it is now (<c>to</c>: the step's target, or the
    /// status a settle effect before this one landed it in), both also as the status column stores them (<c>fromValue</c>, <c>toValue</c>), and the posted <c>comment</c>.
    /// </summary>
    public static Dictionary<string, object?> StepRoot(RecordType type, RecordField statusField, FlowTransition transition, string? from, IReadOnlyDictionary<string, object?> row, ActionInvocation invocation)
    {
        var to = row.GetValueOrDefault(statusField.Name) as string ?? transition.To;
        return new(StringComparer.Ordinal)
        {
            ["slug"] = transition.Slug, ["from"] = from, ["to"] = to,
            ["fromValue"] = from is null ? null : ModelAdoptions.WriteColumn(type, statusField.Name, from).Value,
            ["toValue"] = ModelAdoptions.WriteColumn(type, statusField.Name, to).Value,
            ["comment"] = invocation.Values.GetValueOrDefault("comment"),
        };
    }

    /// <summary>
    /// create-record: a new record of the model <c>m.y</c> the effect names (<see cref="NewRow"/>), written through the create pipeline (SCRUM-1304, E1-B4: compute, required, rules, unique,
    /// numbering, its own initial status and start, rollups; <see cref="RecordWrites.CreateAsync"/>) in the step's transaction, so a refusal undoes the whole step.
    /// </summary>
    private static async Task<ActionOutcome?> CreateRecordAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, IReadOnlyDictionary<string, object?> record, FlowEffect effect,
        ActionInvocation invocation, CancellationToken ct, IReadOnlyDictionary<string, object?>? step = null, IReadOnlyDictionary<string, object?>? matched = null)
    {
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(effect.Model, ct) is not { IsModel: true } target) return NotSetUp();
        if (effect.Each is { } each)   // SCRUM-1080: one new record for each matched row of a model
        {
            if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(KindChecks.Str(each["model"]), ct) is not { IsModel: true } source) return NotSetUp();
            var found = new List<object?>();
            var of = UpdateRecordsFilter(type, id, record, source, effect with { Where = each["where"] as JsonObject, Match = each["match"] as JsonObject }, invocation.UserName, found, invocation.Values);
            var rows = (await RecordDb.RowsAsync(db, $"SELECT TOP ({MaxUpdatedRecords + 1}) {RecordSql.Sys(source, "id")} FROM {RecordSql.Quoted(source.Key)}{of} ORDER BY {RecordSql.Sys(source, "id")};", found, ["id"], ct))
                .Select(r => Convert.ToInt32(r["id"], CultureInfo.InvariantCulture)).ToList();
            if (TooManyRecords(rows.Count) is { } many) return many;
            foreach (var one in rows)
                if (await RecordFields.RowAsync(db, source, one, ct) is { } sourceRow && await CreateRecordAsync(services, db, type, id, record, effect with { Each = null }, invocation, ct, step, sourceRow) is { } refusedRow) return refusedRow;
            return null;
        }
        if (effect.Lookups is { Count: > 0 } lookups)   // SCRUM-1250 (wave 2d): the labels of the rows this record's lookups point to, readable in values as record.name
        {
            var labelled = new List<Dictionary<string, object?>> { new(record, StringComparer.Ordinal) };
            await RecordLookups.ApplyAsync(services, db, type, labelled, lookups.ToJsonString(), invocation.Roles, invocation.UserName, invocation.Culture, ct);
            record = labelled[0];
        }
        var (row, problem) = NewRow(type, id, record, target, effect, invocation.UserName, invocation.Roles, await EffectUserAsync(db, effect, invocation, ct), invocation.Values, step, matched);
        if (row is null) return ActionOutcome.Refused(problem ?? Msg("The workflow is not set up.", "گردش‌کار درست تنظیم نشده است."));
        if (effect.Key.Count > 0 && await KeyedRowAsync(db, target, effect, row, ct) is { } held)   // SCRUM-1069
            return effect.KeepExisting ? null : await RecordWrites.UpdateAsync(services, db, target, Convert.ToInt32(held["id"], CultureInfo.InvariantCulture), held,
                row.Where(v => v.Key != "id" && target.Field(v.Key) is not null).ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal), invocation.UserName, ct);
        if (await RecordWrites.CreateAsync(services, db, target, row, invocation.UserName, invocation.Roles, null, ct) is { } uncreated) return uncreated;
        return effect.After is null ? null : await RecordEffects.AfterAsync(services, db, target, effect.After, RecordLookups.Id(row.GetValueOrDefault("id")) ?? 0, null, row, invocation, ct);   // SCRUM-1080
    }

    /// <summary>SCRUM-1069: the first row of <paramref name="target"/> with the link and the key values of <paramref name="row"/>, or null.</summary>
    private static async Task<Dictionary<string, object?>?> KeyedRowAsync(PEMSDbContext db, RecordType target, FlowEffect effect, IReadOnlyDictionary<string, object?> row, CancellationToken ct)
    {
        var parameters = new List<object?>();
        var same = new List<string>();
        foreach (var name in (effect.Field is { } link ? new[] { link } : []).Concat(effect.Key))
        {
            if (target.Field(name) is null || row.GetValueOrDefault(name) is not { } value) return null;
            same.Add($"{RecordSql.Column(target, name)} = @p{parameters.Count}");
            parameters.Add(value);
        }
        var id = RecordSql.Sys(target, "id");
        var found = await RecordDb.ScalarAsync(db, $"SELECT TOP (1) {id} FROM {RecordSql.Quoted(target.Key)} WHERE {string.Join(" AND ", same)} ORDER BY {id};", parameters, ct);
        return found is null or DBNull ? null : await RecordFields.RowAsync(db, target, Convert.ToInt32(found, CultureInfo.InvariantCulture), ct);
    }

    /// <summary>
    /// SCRUM-1304 (E1-B9): the values of <paramref name="source"/> a copy keeps: the fields of <paramref name="type"/> only (no id, stamps or other system column), without its numbered fields (a
    /// copy gets its own number), its status (a copy starts in the initial status) and the fields the engine works out (formula, rollup). Pure.
    /// </summary>
    public static Dictionary<string, object?> Copied(RecordType type, IReadOnlyDictionary<string, object?> source)
    {
        var status = ModelFlow.StatusField(type)?.Name;
        return type.Fields.Where(f => f.Name != status && f.Numbering is null && f.Rollup is null && f.Compute is null && source.ContainsKey(f.Name))
            .ToDictionary(f => f.Name, f => source[f.Name] is DBNull ? null : source[f.Name], StringComparer.Ordinal);
    }

    /// <summary>
    /// SCRUM-1304 (E1-B9): the copy of a clone-record effect: <see cref="Copied"/>, its <c>link</c> to the source, then <c>set</c> worked out over the source and the user. Null with the reason
    /// when a value of <c>set</c> cannot be worked out or does not fit. Pure.
    /// </summary>
    public static (Dictionary<string, object?>? Row, TranslatableText? Problem) CloneOf(RecordType type, int id, IReadOnlyDictionary<string, object?> source, FlowEffect effect, string? userName,
        IReadOnlyCollection<string> roles, FlowUser? user = null)
    {
        var row = Copied(type, source);
        if (effect.Link is { } link) row[link] = id;
        return Worked(effect.Set, source, type, row, userName, roles, user) is { } problem ? (null, problem) : (row, null);
    }

    /// <summary>
    /// SCRUM-1304 (E1-B9): clone-record. The copy (<see cref="CloneOf"/>) is written through the create pipeline (its own number, initial status and start), then each child model's rows of the
    /// source (at most <see cref="MaxUpdatedRecords"/> a model) are copied (<see cref="Copied"/>) under the copy, all in the step's transaction.
    /// </summary>
    private static async Task<ActionOutcome?> CloneRecordAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, IReadOnlyDictionary<string, object?> row, FlowEffect effect,
        ActionInvocation invocation, CancellationToken ct)
    {
        var (copy, problem) = CloneOf(type, id, row, effect, invocation.UserName, invocation.Roles, await EffectUserAsync(db, effect, invocation, ct));
        if (copy is null) return ActionOutcome.Refused(problem!);
        if (await RecordWrites.CreateAsync(services, db, type, copy, invocation.UserName, invocation.Roles, null, ct) is { } refused) return refused;
        var copyId = Convert.ToInt32(copy["id"], CultureInfo.InvariantCulture);
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        foreach (var (model, parent, skip) in effect.Children)
        {
            if (await registry.GetAsync(model, ct) is not { IsModel: true } child || child.Field(parent) is not { Type: "lookup" }) return NotSetUp();
            var where = $" WHERE {RecordSql.Column(child, parent)} = @p0";
            var count = Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT COUNT(*) FROM {RecordSql.Quoted(child.Key)}{where};", [id], ct), CultureInfo.InvariantCulture);
            if (TooManyRecords(count) is { } tooMany) return tooMany;
            var names = RecordFields.All(child);
            foreach (var source in await RecordDb.RowsAsync(db, $"SELECT {string.Join(", ", names.Select(n => RecordSql.Column(child, n)))} FROM {RecordSql.Quoted(child.Key)}{where} ORDER BY {RecordSql.Sys(child, "id")};", [id], names, ct))
            {
                var childCopy = Copied(child, source);
                foreach (var name in skip) childCopy.Remove(name);   // a copy does not carry what the child names in skip (a transmittal recipient's acknowledgement)
                childCopy[parent] = copyId;
                if (await RecordWrites.CreateAsync(services, db, child, childCopy, invocation.UserName, invocation.Roles, null, ct) is { } childRefused) return childRefused;
            }
        }
        return null;
    }

    /// <summary>
    /// SCRUM-1250 (wave 2d): the <c>TOP (1) </c> prefix and the ORDER BY of an update-records effect: with <c>first: { order, desc }</c> only the first matched row in that order (the id breaks ties the
    /// same way), without it every matched row by id. Pure.
    /// </summary>
    public static (string Top, string Order) FirstOrder(RecordType target, FlowEffect effect)
    {
        var id = RecordSql.Sys(target, "id");
        if (effect.First is not { } first || RecordFields.Of(target, KindChecks.Str(first["order"])) is not { } field) return ("", id);
        var down = first["desc"] is JsonValue d && d.TryGetValue<bool>(out var desc) && desc ? " DESC" : "";
        return ("TOP (1) ", $"{RecordSql.Column(target, field.Name)}{down}, {id}{down}");
    }

    /// <summary>SCRUM-1304 (E1-B8): the most rows one update-records effect changes; more refuses the step.</summary>
    public const int MaxUpdatedRecords = 500;

    /// <summary>SCRUM-1250 (G4): the prefix of a match value that is read from the posted values of the request.</summary>
    public const string PostedPrefix = "param:";

    /// <summary>
    /// SCRUM-1304 (E1-B8): the filter of the rows an update-records effect changes: its <c>where</c>, each <c>match</c> (their field equal to this record's, or empty when this record's is), and
    /// this record left out (<c>exceptSelf</c>, when the model is this record's own). Pure SQL text over <paramref name="parameters"/>.
    /// </summary>
    public static string UpdateRecordsFilter(RecordType type, int id, IReadOnlyDictionary<string, object?> record, RecordType target, FlowEffect effect, string? userName, List<object?> parameters, IReadOnlyDictionary<string, string?>? posted = null)
    {
        var filter = new RecordFilter(target, parameters);
        filter.Fixed(effect.Where, userName);
        foreach (var (theirs, mine) in effect.Match ?? [])
        {
            // SCRUM-1250 (G4): "param:name" is the value the step's request posted under that name (the row of the matched model is named by the caller); none, or one that does not fit, matches no row
            if (KindChecks.Str(mine) is { } named && named.StartsWith(PostedPrefix, StringComparison.Ordinal))
            {
                var text = posted?.GetValueOrDefault(named[PostedPrefix.Length..]);
                var converted = text is null || RecordFields.Of(target, theirs) is not { } matchedField ? null : RecordValues.Convert(matchedField, text, userName);
                filter.Add(converted is null or EntityJson.NotConvertible ? "1 = 0" : RecordSql.Column(target, theirs) + " = " + filter.Param(converted));
                continue;
            }
            var value = record.GetValueOrDefault(KindChecks.Str(mine) ?? "");
            filter.Add(value is null or DBNull ? RecordSql.Column(target, theirs) + " IS NULL" : RecordSql.Column(target, theirs) + " = " + filter.Param(value));
        }
        if (effect.ExceptSelf && target.Key == type.Key) filter.Add(RecordSql.Sys(target, "id") + " <> " + filter.Param(id));
        return filter.Sql;
    }

    /// <summary>SCRUM-1304 (E1-B8): the refusal when <paramref name="count"/> rows would change, more than <see cref="MaxUpdatedRecords"/>; null otherwise.</summary>
    public static ActionOutcome? TooManyRecords(int count)
        => count > MaxUpdatedRecords
            ? ActionOutcome.Refused(Msg($"This step would change {count} records, more than {MaxUpdatedRecords}; it is refused.", $"این گام {count} رکورد را تغییر می‌داد، بیش از {MaxUpdatedRecords}؛ پذیرفته نشد."))
            : null;

    /// <summary>
    /// SCRUM-1304 (E1-B8): update-records. Each matched row (at most <see cref="MaxUpdatedRecords"/>) is changed through the update pipeline (<see cref="RecordWrites.UpdateAsync"/>) with
    /// <c>set</c> worked out over this record and the user, or moved by its own flow's <c>transition</c> (<see cref="MoveAsync"/>, with the user's rights), in this step's transaction: a refusal
    /// of any row undoes the whole step.
    /// </summary>
    private static async Task<ActionOutcome?> UpdateRecordsAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, IReadOnlyDictionary<string, object?> row, FlowEffect effect,
        ActionInvocation invocation, CancellationToken ct, IReadOnlyDictionary<string, object?>? step = null)
    {
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(effect.Model, ct) is not { IsModel: true } target) return NotSetUp();
        var parameters = new List<object?>();
        var where = UpdateRecordsFilter(type, id, row, target, effect, invocation.UserName, parameters, invocation.Values);
        var count = Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT COUNT(*) FROM {RecordSql.Quoted(target.Key)}{where};", parameters, ct), CultureInfo.InvariantCulture);
        if (TooManyRecords(count) is { } tooMany) return tooMany;
        var (top, order) = FirstOrder(target, effect);   // SCRUM-1250 (wave 2d): first: { order, desc } keeps one row, the first in that order
        var ids = (await RecordDb.RowsAsync(db, $"SELECT {top}{RecordSql.Sys(target, "id")} FROM {RecordSql.Quoted(target.Key)}{where} ORDER BY {order};", parameters, ["id"], ct))
            .Select(r => Convert.ToInt32(r["id"], CultureInfo.InvariantCulture)).ToList();
        foreach (var matched in ids)
        {
            if (effect.Transition is { } transition)
            {
                var moved = await MoveAsync(services, target, matched, transition, null, invocation, ct);
                if (!moved.Ok) return moved;
                continue;
            }
            if (await RecordFields.RowAsync(db, target, matched, ct) is not { } current) continue;
            var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (Worked(effect.Set, row, target, changes, invocation.UserName, invocation.Roles, await EffectUserAsync(db, effect, invocation, ct), invocation.Values, step, current) is { } problem) return ActionOutcome.Refused(problem);
            if (await RecordWrites.UpdateAsync(services, db, target, matched, current, changes, invocation.UserName, ct) is { } refused) return refused;
        }
        return null;
    }

    /// <summary>
    /// SCRUM-1304 (E1-B4, B8): works out <paramref name="values"/> (a field of <paramref name="target"/> to an expression over <paramref name="record"/> and the user) into <paramref name="into"/>;
    /// the reason when one cannot be worked out or does not fit its field, null when all fit.
    /// </summary>
    public static TranslatableText? Worked(JsonObject? values, IReadOnlyDictionary<string, object?> record, RecordType target, Dictionary<string, object?> into, string? userName,
        IReadOnlyCollection<string> roles, FlowUser? user = null, IReadOnlyDictionary<string, string?>? posted = null, IReadOnlyDictionary<string, object?>? step = null,
        IReadOnlyDictionary<string, object?>? matched = null)
    {
        if (values is null) return null;
        var context = new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["record"] = record.ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal),
            ["user"] = (user ?? FlowUser.Of(userName, roles)).Root(),   // SCRUM-1250 (E5): one user root for every flow expression
            ["posted"] = (posted ?? new Dictionary<string, string?>()).ToDictionary(p => p.Key, p => (object?)p.Value, StringComparer.Ordinal),   // SCRUM-1250 (wave 2d): the values the step's request posted
            // SCRUM-1250 (ERP round 1): the step itself (StepRoot) and, for update-records, the matched row being changed (its own values, a DBNull read as nothing)
            ["step"] = step?.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
            ["row"] = matched?.ToDictionary(p => p.Key, p => p.Value is DBNull ? null : p.Value, StringComparer.Ordinal),
        }, DateTime.Now);
        foreach (var (slug, node) in values)
        {
            if (target.Field(slug) is not { } field || KindChecks.Str(node) is not { } expression) return Msg("The workflow is not set up.", "گردش‌کار درست تنظیم نشده است.");
            if (expression.StartsWith(PostedPrefix, StringComparison.Ordinal))   // SCRUM-1250 (wave 2b): "param:name" = the value the step's request posted under that name (blank = none)
            {
                var given = posted?.GetValueOrDefault(expression[PostedPrefix.Length..]);
                var convertedValue = string.IsNullOrWhiteSpace(given) ? null : RecordValues.Convert(field, given, userName);
                if (convertedValue is EntityJson.NotConvertible) return Msg($"The value of '{slug}' does not fit its field.", $"مقدار «{slug}» با فیلد خود جور نیست.");
                into[slug] = convertedValue;
                continue;
            }
            object? result;
            try { result = ExpressionCompiler.Compile(expression, SlugWorkflowShape.ValueRoots).Evaluate(context); }
            catch (ExpressionException) { return Msg($"The value of '{slug}' could not be worked out.", $"مقدار «{slug}» قابل محاسبه نبود."); }
            var text = result switch { null => null, DateTime d => d.ToString("s", CultureInfo.InvariantCulture), IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => result.ToString() };
            var value = RecordValues.Convert(field, text, userName);
            if (value is EntityJson.NotConvertible) return Msg($"The value of '{slug}' does not fit its field.", $"مقدار «{slug}» با فیلد خود جور نیست.");
            into[slug] = value;
        }
        return null;
    }

    /// <summary>
    /// SCRUM-1304 (E1-B4): the new row of a create-record effect: the target's defaults, its lookup back to this record (the effect's <c>field</c>, else its first lookup to this model) with this
    /// record's id, then the effect's <c>values</c> worked out over <paramref name="record"/> and the user. Null with the reason when the back link is no lookup (not set up) or a value cannot be
    /// worked out or does not fit its field. Pure, so it is tested without a database.
    /// </summary>
    public static (Dictionary<string, object?>? Row, TranslatableText? Problem) NewRow(RecordType type, int id, IReadOnlyDictionary<string, object?> record, RecordType target, FlowEffect effect,
        string? userName, IReadOnlyCollection<string> roles, FlowUser? user = null, IReadOnlyDictionary<string, string?>? posted = null, IReadOnlyDictionary<string, object?>? step = null,
        IReadOnlyDictionary<string, object?>? matched = null)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var f in target.Fields.Where(f => f.Default is not null))
        {
            var value = RecordValues.Default(f, f.Default, userName);
            if (value is not EntityJson.NotConvertible) row[f.Name] = value;
        }
        var back = effect.Field is not null ? target.Field(effect.Field) : target.Fields.FirstOrDefault(f => f.Type == "lookup" && f.Target == type.Key);
        if (effect.Field is not null && back is not { Type: "lookup" }) return (null, null);
        if (back is not null) row[back.Name] = id;
        return Worked(effect.Values, record, target, row, userName, roles, user, posted, step, matched) is { } problem ? (null, problem) : (row, null);
    }

    /// <summary>notify: an in-app notification to every active user in one of the effect's roles (at most <see cref="MaxNotified"/>), with a link to the record, in the language of the request.</summary>
    private static async Task NotifyAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, FlowTransition transition, FlowEffect effect, ActionInvocation invocation, CancellationToken ct)
    {
        if (effect.Notify is { } extended)   // SCRUM-1250 (wave 2, P21): targets from the record's values, a title, a link; the record as it is after the step
        {
            var record = await RecordFields.RowAsync(db, type, id, ct) ?? new Dictionary<string, object?>();
            await RecordNotify.SendAsync(services, db, type, id, record, record, extended, transition.Title(invocation.Culture), invocation, ct);
            return;
        }
        if (effect.Roles.Count == 0) return;
        var roleNames = effect.Roles.ToList();
        var users = await (from ur in db.UserRoles
                           join r in db.Roles on ur.RoleId equals r.Id
                           join u in db.Users on ur.UserId equals u.Id
                           where roleNames.Contains(r.Name!) && u.IsActive
                           select ur.UserId).Distinct().Take(MaxNotified).ToListAsync(ct);
        if (users.Count == 0) return;
        var fa = invocation.Culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase);
        RecordSql.IsModelKey(type.Key, out var module, out var model);
        var title = transition.Title(invocation.Culture);
        var message = (effect.Text is { } text ? KindChecks.Str(text[fa ? "fa" : "en"]) ?? KindChecks.Str(text[fa ? "en" : "fa"]) : null)
            ?? (fa ? $"رکورد {id} از {type.Key}: {title}" : $"{type.Key} record {id}: {title}");
        var notifications = services.GetRequiredService<INotificationService>();
        foreach (var user in users)
            await notifications.CreateAsync(user, title, message, $"/{module}/{model}/{id.ToString(CultureInfo.InvariantCulture)}", "model:" + type.Key, id);
    }

    /// <summary>The history of one record, newest first: transition, from, to, comment, role, who and when (UTC); empty when the history table is not made yet.</summary>
    public static async Task<List<Dictionary<string, object?>>> HistoryAsync(PEMSDbContext db, RecordType type, int id, CancellationToken ct)
    {
        RecordSql.IsModelKey(type.Key, out var module, out var model);
        try { return await RecordDb.RowsAsync(db, HistorySelect, [module, model, id], ["transition", "from-status", "to-status", "comment", "role", "created-by", "created-at", "employee", "legacy", "action"], ct); }
        catch (DbException) { return []; }
    }
}

/// <summary>
/// SCRUM-1264: <c>workflow.transition</c> takes a transition of a model's workflow. Parameters: <c>recordType</c> (the model <c>m.x</c>). Values: <c>id</c> (or <c>instanceId</c>, as the
/// <c>workflow-action-bar</c> posts it), <c>transition</c> (or <c>actionType</c>), <c>comment</c>. The checks and the move are <see cref="ModelFlows.MoveAsync"/>. Derived for every model with a workflow
/// as the action <c>m.x.transition</c>; the API posts it as <c>POST /api/m/x/{id}/{transition}</c>.
/// SCRUM-1250 (E4): <c>transition</c> may be a comma list, of which the first the user may take now is taken (<see cref="ModelFlows.MoveAsync"/>); the parameter <c>deny</c>
/// (<c>[{ "when": "row.status == 'closed'", "message": { "en", "fa" } }]</c>, over <c>row</c>, <c>values</c> and <c>user</c> with <c>user.employee</c> and <c>user.discipline</c>) refuses
/// before a step is chosen, with its own message.
/// </summary>
public sealed class WorkflowTransitionAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    /// <summary>
    /// SCRUM-1283: the rights part of the run's check (<see cref="ModelFlows.RefusalAsync"/>) for the posted transition; true when no transition of the model's flow is named (the run refuses that
    /// for another reason). SCRUM-1250 (E4): true for a list too: the run checks each listed step with the same check, and refuses one the user may take none of with the old engine's text.
    /// </summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var slug = (invocation.Values.GetValueOrDefault("transition") is { Length: > 0 } t ? t : invocation.Values.GetValueOrDefault("actionType"))?.Trim();
        if (ModelFlows.Listed(slug).Count > 1) return true;
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(invocation.Parameters?["recordType"]), ct);
        if (type is not { IsModel: true } || await ModelFlows.ForAsync(scope.ServiceProvider, type, ct) is not { } flow) return true;
        if (string.IsNullOrEmpty(slug))   // SCRUM-1250 (wave 2 audit): no step named yet (the page posts it): the action is open to a user who may take at least one step of the flow, not to everyone
        {
            foreach (var any in flow.Transitions)
                if (await ModelFlows.RefusalAsync(scope.ServiceProvider, type, any, invocation.Roles, ct) is null) return true;
            return flow.Transitions.Count == 0;
        }
        var transition = flow.Transitions.FirstOrDefault(x => string.Equals(x.Slug, slug, StringComparison.Ordinal));
        return transition is null || await ModelFlows.RefusalAsync(scope.ServiceProvider, type, transition, invocation.Roles, ct) is null;
    }

    public string Key => "workflow.transition";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        if (!RecordSql.IsModelKey(EntityJson.Str(parameters?["recordType"]), out _, out _))
            return [new("/recordType", "required", "Def_Err_Required", "parameters.recordType is the address of a model (module.model) whose workflow the action runs.")];
        var errors = EntityJson.CheckDeny(parameters?["deny"]).ToList();   // SCRUM-1250 (E4)
        if (parameters?["version"] is { } version && !RecordSql.IsName(EntityJson.Str(version))) errors.Add(new("/version", "wrong-type", "Def_Err_Type", "version is the name of the posted row version."));
        if (parameters?["stale"] is { } stale) DataSourceDefinitionKind.CheckLabel(stale, "/stale", errors);
        RecordAccess.CheckPermission(parameters?[RecordAccess.Permission], "/permission", errors);   // SCRUM-1364
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var values = invocation.Values;
        if (!int.TryParse(values.GetValueOrDefault("id") is { Length: > 0 } posted ? posted : values.GetValueOrDefault("instanceId"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            return ActionOutcome.Refused(TranslatableText.Of(("en", "The record is missing."), ("fa", "رکورد مشخص نیست.")));
        var transition = (values.GetValueOrDefault("transition") is { Length: > 0 } t ? t : values.GetValueOrDefault("actionType"))?.Trim();
        if (string.IsNullOrEmpty(transition)) transition = values.GetValueOrDefault("to")?.Trim();   // SCRUM-1250 (wave 2, P17): the status row a record with a scope moves to
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(invocation.Parameters?["recordType"]), ct);
        if (type is not { IsModel: true }) return ActionOutcome.Refused(TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است.")));
        // SCRUM-1250 (Tasks): "version" = the posted name of the row version the page was built on, "stale" = the refusal text; a changed row is refused before the move
        if (EntityJson.Str(invocation.Parameters?["version"]) is { Length: > 0 } versionName && values.GetValueOrDefault(versionName) is { Length: > 0 } postedVersion)
        {
            var stale = invocation.Parameters?["stale"] is JsonObject staleText && staleText.Deserialize<TranslatableText>(PemsJson.Options) is { } own ? own : RecordWrites.Stale;
            var column = ModelViews.VersionColumnOf(type);
            var bytes = RecordWrites.Version(postedVersion);
            var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
            if (bytes is null || column is null
                || Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT COUNT(*) FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Sys(type, "id")} = @p0 AND {column} = @p1;", [id, bytes], ct), CultureInfo.InvariantCulture) == 0)
                return ActionOutcome.Refused(stale);
        }
        return await ModelFlows.MoveAsync(scope.ServiceProvider, type, id, transition, values.GetValueOrDefault("comment"), invocation, ct, invocation.Parameters?["deny"],
            EntityJson.Str(invocation.Parameters?[RecordAccess.Permission]));
    }
}

/// <summary>
/// SCRUM-1264: the workflow of one model record for its detail screen, in the rows the <c>entity-workflow</c> component reads (the same parts as <see cref="RecordWorkflowProvider"/>):
/// <c>{ "kind": "grid", "provider": "model-workflow", "parameters": { "recordType": "m.x" } }</c>, read as <c>/d/m.x.workflow?f.id=..&amp;f.part=..</c>. Parts: <c>instance</c> (instanceId is the record id,
/// status, stage); <c>stage</c> (each live status: done when the record has been there, current, else upcoming); <c>action</c> (each transition that leaves the current status and that the user's roles and
/// the permission <c>m.x.{transition}</c> allow; one whose condition does not hold is shown disabled with the reason); <c>history</c> (title, detail from → to, actor, comment, when, tone).
/// Derived for every model with a workflow as the data source <c>m.x.workflow</c>.
/// </summary>
public sealed class ModelWorkflowProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    /// <summary>SCRUM-1283: the read of the record type, as the run checks it once a record is named.</summary>
    public Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    public string Key => "model-workflow";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        if (!RecordSql.IsModelKey(EntityJson.Str(parameters?["recordType"]), out _, out _))
            return [new("/recordType", "required", "Def_Err_Required", "parameters.recordType is the address of a model (module.model) with a workflow.")];
        return [];
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        string? Filter(string name) => request.Grid.Filters.FirstOrDefault(f => string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
        if (!int.TryParse(Filter("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return ([], 0);
        var part = Filter("part") is { Length: > 0 } p ? p : null;
        if (part is not null && part != "votes" && !RecordWorkflowProvider.Parts.Contains(part)) throw new GridQueryException("part is instance, stages, actions, history or votes.");
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var (gated, may) = await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct);   // SCRUM-1283: the gate MayAsync asks
        var type = gated ?? throw new GridQueryException("unknown model");
        if (!may) throw new UnauthorizedAccessException();
        var flow = await ModelFlows.ForAsync(services, type, ct);
        var field = ModelFlow.StatusField(type);
        if (flow is null || field is null) return ([], 0);
        var db = services.GetRequiredService<PEMSDbContext>();
        if (await RecordFields.RowAsync(db, type, id, ct) is not { } row
            || (!await RecordRowAccess.CanSeeAsync(db, type, id, request.Roles, request.UserName, ct) && !await ModelFlowActors.IsSelectedCandidateAsync(db, type, id, request.UserName, ct)))   // ruling 3
            return ([], 0);

        if (part == "votes") { var lines = await ModelFlowActors.VoteLinesAsync(db, flow, type, id, ct); return (lines, lines.Count); }   // SCRUM-1250 (G1): the review list
        // SCRUM-1250 (wave 2, P17): a record with a scope shows the statuses and the steps of its scope; a step needs the rows' gate only
        var storedStatus = row.GetValueOrDefault(field.Name);
        var gateOpen = true;
        if (ModelFlowRows.Of(flow, row) is { } scoped)
        {
            if (await ModelFlowRows.ResolveAsync(services, db, flow, scoped, row, ct) is not { } resolved) return ([], 0);
            flow = resolved.Flow;
            storedStatus = ModelFlowRows.Current(flow, scoped, row);
            gateOpen = EntityJson.Str(scoped["gate"]) is not { } gate || await RecordGates.AllowsAsync(services, db, type, gate, id, request.Roles, request.UserName, ct);
        }
        var history = part is null or "stages" or "history" ? await ModelFlows.HistoryAsync(db, type, id, ct) : [];
        var checks = new List<(FlowTransition Transition, FlowCheck Check)>();
        if (part is null or "actions")
        {
            var leaving = flow.Leaving(flow.Current(storedStatus));
            // SCRUM-1287: the actor's and the initiator's employees, read once for all the steps (and only when one has separation of duties)
            var parties = leaving.Any(ModelFlowActors.Needs) ? await ModelFlowActors.PartiesAsync(db, flow, type, id, request.UserName, ct, leaving.Any(t => t.FromResponsible)) : new FlowParties(null, null);
            foreach (var t in leaving)
                checks.Add((t, flow.Resolved ? gateOpen ? FlowCheck.Yes : new FlowCheck(false, false, null) : await ModelFlows.CheckAsync(services, type, t, row, request.Roles, request.UserName, ct, parties)));
        }
        var actors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (part is null or "history")
        {
            var names = history.Select(h => h.GetValueOrDefault("created-by") as string).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (names.Count > 0)
                foreach (var u in await db.Users.AsNoTracking().Where(u => names.Contains(u.UserName!)).Select(u => new { u.UserName, u.FullName }).ToListAsync(ct))
                    if (u.UserName is not null && !string.IsNullOrWhiteSpace(u.FullName)) actors[u.UserName] = u.FullName.Trim();
        }
        // SCRUM-1304 (E1-B3): the entries of the open tasks of the current status, for its SLA
        var current = flow.Status(flow.Current(storedStatus));
        var entries = part is null or "stages" or "instance" && current?.SlaHours is not null ? await ModelFlowActors.OpenEntriesAsync(db, type, id, current.Slug, ct) : [];
        // SCRUM-1350: a flow with two lifecycles shows the statuses of the record's own; the current stage names the permissions its forward steps wait for, the instance the name and version of the flow
        var started = !flow.Transitions.Any(t => t.Lifecycle is not null) || await ModelFlowActors.StartedAsync(db, flow, type, id, ct);
        var shown = flow.Transitions.Any(t => t.Lifecycle is not null) && part is null or "stages" ? flow.StatusesOf(started) : null;
        var published = part is null or "instance" ? await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync(SlugKinds.Workflow, type.Key, "core", ct) : null;
        var info = new FlowInfo(TextOf(published?.TitleJson, request.Culture), published?.VersionNumber, current is null ? [] : WaitingFor(type, flow, current.Slug), shown) { Started = started };
        var rows = Rows(flow, id, storedStatus, request.Culture, part, checks, history, actors, entries, info: info);
        return (rows, rows.Count);
    }

    /// <summary>SCRUM-1350: what the rows say beside the flow's own parts: its published name and version, whom the current stage waits for, and the statuses shown (null: all).</summary>
    public sealed record FlowInfo(string? Name, int? Version, IReadOnlyList<string> WaitingFor, IReadOnlySet<string>? Shown)
    {
        /// <summary>SCRUM-1385: false for a record that runs without the flow (its second lifecycle), which waits for nobody by design.</summary>
        public bool Started { get; init; } = true;
    }

    private static string? TextOf(string? json, string culture)
        => string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json)?.Deserialize<TranslatableText>(PemsJson.Options)?.Resolve(CultureInfo.GetCultureInfo(culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase) ? "fa" : "en"));

    /// <summary>SCRUM-1350: the roles, else the permission of the gate, of the steps out of <paramref name="status"/> that make a row in the inbox (the forward steps), each once.</summary>
    public static IReadOnlyList<string> WaitingFor(RecordType type, ModelFlow flow, string status)
        => flow.Leaving(status).Where(t => t.Inbox).SelectMany(t => t.Roles.Count > 0 ? t.Roles : type.Gates?.Gates.GetValueOrDefault(t.Gate ?? "")?.Permission is { } p ? [p] : (IReadOnlyList<string>)[])
            .Distinct(StringComparer.Ordinal).ToList();

    /// <summary>SCRUM-1385: what is wrong with the place of a record in its flow: nobody may take the next step, or the stage is past its time. None at the end of the flow.</summary>
    public static IEnumerable<TranslatableText> Warnings(FlowStatus? current, FlowInfo? info, IReadOnlyList<DateTime> openEntries, DateTime now)
    {
        if (current is not { Final: false }) yield break;
        if (info is { Started: true, WaitingFor.Count: 0 }) yield return TranslatableText.Of(("en", "The current stage has no pending participant."), ("fa", "مرحله‌ی جاری هیچ شرکت‌کننده‌ی در انتظاری ندارد."));
        if (ModelFlow.Overdue(ModelFlow.Due(current, openEntries), now)) yield return TranslatableText.Of(("en", "The current stage is past its time."), ("fa", "مهلت مرحله‌ی جاری گذشته است."));
    }

    /// <summary>The rows of one record's workflow for one part (all parts when null). Pure, so it is tested without a database.</summary>
    /// <param name="openEntries">SCRUM-1304 (E1-B3): when the record entered its current status (the open tasks' entered-at, UTC), for the SLA of the current stage.</param>
    /// <param name="now">The time the SLA is judged at (UTC); now when not given.</param>
    public static List<object> Rows(ModelFlow flow, int id, object? stored, string culture, string? part, IReadOnlyList<(FlowTransition Transition, FlowCheck Check)> checks,
        IReadOnlyList<Dictionary<string, object?>> history, IReadOnlyDictionary<string, string>? actors = null, IReadOnlyList<DateTime>? openEntries = null, DateTime? now = null,
        FlowInfo? info = null)
    {
        var fa = culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase);
        var current = flow.Current(stored);
        string? TitleOf(object? slug) => slug is string s ? flow.Status(s)?.Title(culture) ?? s : null;
        var rows = new List<object>();
        if (part is null or "instance")
            rows.Add(new Dictionary<string, object?> { ["part"] = "instance", ["instanceId"] = id, ["status"] = current, ["stage"] = TitleOf(current), ["workflow"] = info?.Name, ["version"] = info?.Version, ["waitingFor"] = string.Join(", ", info?.WaitingFor ?? []),
                ["warnings"] = string.Join(" | ", Warnings(flow.Status(current), info, openEntries ?? [], now ?? DateTime.UtcNow).Select(w => w.Resolve(CultureInfo.GetCultureInfo(fa ? "fa" : "en")))) });
        if (part is null or "stages")
        {
            var visited = history.SelectMany(h => new[] { h.GetValueOrDefault("from-status") as string, h.GetValueOrDefault("to-status") as string }).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var order = 0;
            foreach (var s in flow.Statuses)
            {
                order++;
                if ((s.Retired || s.Aside) && s.Slug != current && !visited.Contains(s.Slug)) continue;
                if (info?.Shown is { } shown && s.Slug != current && !visited.Contains(s.Slug) && !shown.Contains(s.Slug)) continue;   // SCRUM-1350: a status of the other lifecycle
                var state = s.Slug == current ? "current" : visited.Contains(s.Slug) ? "done" : "upcoming";
                // SCRUM-1304 (E1-B3): the SLA of the stage, its due and overdue on the current one (the old WorkflowSlaView)
                var due = s.Slug == current ? ModelFlow.Due(s, openEntries ?? []) : null;
                rows.Add(new Dictionary<string, object?>
                {
                    ["part"] = "stage", ["instanceId"] = id, ["key"] = s.Slug, ["label"] = s.Title(culture), ["state"] = state, ["order"] = order,
                    ["slaHours"] = s.SlaHours, ["escalationRole"] = s.EscalationRole,
                    ["due"] = due is { } d ? DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture) : null,
                    ["overdue"] = ModelFlow.Overdue(due, now ?? DateTime.UtcNow),
                    ["waitingFor"] = s.Slug == current ? string.Join(", ", info?.WaitingFor ?? []) : "",   // SCRUM-1350
                });
            }
        }
        if (part is null or "actions")
            foreach (var (t, check) in checks.Where(c => c.Check.Offered))
                rows.Add(new Dictionary<string, object?>
                {
                    ["part"] = "action", ["instanceId"] = id, ["actionType"] = t.Slug, ["label"] = t.Title(culture), ["tone"] = flow.Status(t.To) is { Final: true } ? "success" : "primary",
                    ["allowed"] = check.Allowed, ["deniedReason"] = check.Allowed ? null : check.Reason?.Resolve(CultureInfo.GetCultureInfo(fa ? "fa" : "en")), ["target"] = TitleOf(t.To),
                    ["requireComment"] = t.CommentRequired, ["confirm"] = null,   // SCRUM-1350: "comment": "required"
                });
        if (part is null or "history")
            foreach (var h in history)
            {
                var transition = h.GetValueOrDefault("transition") as string;
                var from = TitleOf(h.GetValueOrDefault("from-status"));
                var to = TitleOf(h.GetValueOrDefault("to-status"));
                var by = h.GetValueOrDefault("created-by") as string;
                // SCRUM-1287 (ruling 2): a row carried over from the old engine that matches no transition keeps its old action name (Return, AutoSkip, ...); it is no start, and it is titled
                // and toned as the old history showed it (WorkflowComponents.History)
                var legacy = h.GetValueOrDefault("legacy") is true && transition is null
                    ? PEMS.Web.Models.WorkflowComponents.History([new PEMS.WorkflowPlatform.Interfaces.WorkflowHistorySummaryItem { ActionType = h.GetValueOrDefault("action") as string ?? "" }], fa).Single()
                    : null;
                rows.Add(new Dictionary<string, object?>
                {
                    ["part"] = "history", ["instanceId"] = id,
                    ["title"] = legacy is not null ? legacy.Title : (transition is null ? DefaultTexts.In(DefaultTexts.Text("workflow.started"), fa ? "fa" : "en") : flow.Transitions.FirstOrDefault(x => x.Slug == transition)?.Title(culture) ?? transition),
                    ["detail"] = from is null ? to : to is null ? from : from + " → " + to,
                    ["actor"] = by is not null && actors is not null && actors.TryGetValue(by, out var name) && name.Length > 0 ? name : by,
                    ["comment"] = h.GetValueOrDefault("comment") as string,
                    ["when"] = h.GetValueOrDefault("created-at") is DateTime at ? DateTime.SpecifyKind(at, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture) : null,
                    ["tone"] = legacy is not null ? legacy.Tone : transition is null ? "info" : flow.Status(h.GetValueOrDefault("to-status") as string) is { Final: true } ? "success" : "neutral",
                });
            }
        return rows;
    }
}
