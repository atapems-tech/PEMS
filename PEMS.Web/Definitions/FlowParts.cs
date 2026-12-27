using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// The parts of a model flow: its statuses, votes, timers, responsibles, effects and transitions.

/// <summary>One status of a model workflow.</summary>
public sealed record FlowStatus(string Slug, string? En, string? Fa, bool Initial, bool Final, bool Retired)
{
    /// <summary>A responsible status (it has a <c>responsible</c> block): the initiator may not act on it (the old engine's implicit separation of duties). B2
    /// validates the block.</summary>
    public bool Responsible { get; init; }

    /// <summary>The owners of a responsible status (one, or a list whose first matching entry wins); empty for a role status.</summary>
    public IReadOnlyList<FlowResponsible> Actors { get; init; } = [];

    /// <summary>The effects that run when a record settles in the status (<see cref="ModelFlowRouting"/>).</summary>
    public IReadOnlyList<FlowEffect> Enter { get; init; } = [];

    /// <summary>The parallel vote of this status; null for none.</summary>
    public FlowVote? Vote { get; init; }

    /// <summary>The hours a record may stay here (the old stage's TimeoutHours); null for none.</summary>
    public int? SlaHours { get; init; }

    /// <summary>The role told when the SLA is passed, data for the inbox only (the old engine never executed escalation).</summary>
    public string? EscalationRole { get; init; }

    /// <summary>A status beside the main line (<c>"aside": true</c>, such as a cancellation): among the stages of a record only when the record is or was in
    /// it.</summary>
    public bool Aside { get; init; }

    public string Title(string? culture) => ModelFlow.TitleOf(En, Fa, culture) ?? Slug;
}

/// <summary>A status's parallel vote: participants (roles or a field of user names), strategy (all, any, minimum), and the steps the votes take.</summary>
public sealed record FlowVote(string Strategy, int? Minimum, string Approve, string Reject, IReadOnlyList<string> Roles, string? Field)
{
    /// <summary>One voter group per value of a field of the record (<see cref="FlowVoteEach"/>); null for the other participant kinds.</summary>
    public FlowVoteEach? Each { get; init; }

    /// <summary>The decisions a voter may record (approve, comment, reject); null: approve and reject. A comment counts as a response that does not
    /// reject.</summary>
    public IReadOnlyList<string>? Choices { get; init; }

    /// <summary><c>empty: approve</c>: a vote with no participant takes its approve step at once (the old non-mandatory parallel stage with no participant was
    /// skipped); else it refuses.</summary>
    public bool EmptyApproves { get; init; }

    /// <summary><c>perRole</c>: a user who holds several participant roles casts one vote for each (the old parallel stage's line per role), not one in
    /// all.</summary>
    public bool PerRole { get; init; }

    /// <summary><c>eachVote</c>: the effects of the approve or reject step run with every vote cast for it (as the old services wrote on each click), not once
    /// when decided.</summary>
    public bool EachVote { get; init; }

    /// <summary><c>participants: { "given": true }</c>: the step that enters the status names them (its value <c>participants</c>).</summary>
    public bool Given { get; init; }
}

/// <summary><c>participants: { each, voters: { entity, match, active }, title: { entity, label }, legacyRole }</c>: <see cref="Field"/> the record's list
/// field, one voter group per value; an employee of <see cref="Entity"/> whose <see cref="Match"/> property equals the value (and whose <see cref="Active"/>
/// property is true) may cast it; the title of a value is the <see cref="TitleLabel"/> property of the <see cref="TitleEntity"/> row with that key;
/// <see cref="LegacyRole"/> is the old line's role with <c>{value}</c>, so the cut-over maps running lines.</summary>
public sealed record FlowVoteEach(string Field, string Entity, string Match, string? Active, string? TitleEntity, string? TitleLabel, string? LegacyRole)
{
    public const string Prefix = "each:";
}

/// <summary>A timer of a flow: after <see cref="AfterHours"/> in <see cref="Status"/> (again every <see cref="RepeatHours"/>), notify the roles or take the
/// transition.</summary>
public sealed record FlowTimer(string Status, int AfterHours, int? RepeatHours, IReadOnlyList<string> Roles, JsonObject? Text, string? Transition)
{
    /// <summary>A timer over rows instead of a status: the rows of this where take the transition (<c>param:cutoff</c>: the day of
    /// <see cref="AgeSetting"/>).</summary>
    public JsonObject? Where { get; init; }

    /// <summary>The app setting with the age, a whole number of <see cref="AgeUnit"/>; missing or 0 turns the timer off.</summary>
    public string? AgeSetting { get; init; }
    public string AgeUnit { get; init; } = "days";
}

/// <summary>
/// the owner of a responsible status, the old stage's shape: requester-manager (level), record-field (field). <see cref="Skip"/> is the transition taken when
/// the resolution is Skipped.
/// </summary>
public sealed record FlowResponsible(string Kind, int? Level, string? Field, string? Skip)
{
    /// <summary>The condition over record and user under which this entry of a list owns the status (the first that holds wins); null always holds.</summary>
    public string? When { get; init; }

    /// <summary>Kind responsibility, the key of the WorkflowActorResponsibility row.</summary>
    public string? Responsibility { get; init; }

    /// <summary>
    /// The responsibility key the resolver reads, <see cref="PEMS.Persistence.Workflow.ShippedResponsible.Key"/>; A
    /// responsibility owner's own key.
    /// </summary>
    public string Key => Kind == SlugWorkflowShape.ResponsibilityKind ? Responsibility ?? ""
        : new PEMS.Persistence.Workflow.ShippedResponsible { Kind = Kind, Level = Level, Field = Field }.Key;
}

/// <summary>One effect of a transition: set-field (field, value), create-record (model, field: the new record's lookup back to this one) or notify (roles,
/// text).</summary>
public sealed record FlowEffect(string Kind, string? Field, JsonNode? Value, string? Model, IReadOnlyList<string> Roles, JsonObject? Text)
{
    /// <summary>The effect as written, when a notify uses the inputs of <see cref="RecordNotify"/> (to, exceptActor, when, title, link); null for the old roles
    /// effect.</summary>
    public JsonObject? Notify { get; init; }

    /// <summary>The condition of an effect other than notify over record, user, posted and step; an effect whose condition does not hold is left out. Null: it
    /// always runs.</summary>
    public string? When { get; init; }

    /// <summary>Create-record, <c>onExisting: "keep"</c>: a row with the same link and <see cref="Key"/> stays as it is.</summary>
    public bool KeepExisting { get; init; }

    /// <summary>Create-record, <c>each: { model, match, where }</c>: one new record for each matched row, which the values read as <c>row</c>; null = one
    /// record.</summary>
    public JsonObject? Each { get; init; }

    /// <summary>Create-record, <c>after</c>: the effects after the new row (as those of record.create), over that row.</summary>
    public JsonObject? After { get; init; }

    /// <summary>Personal-rules, the effect as written (<see cref="RecordPersonalRules"/>).</summary>
    public JsonObject? Rules { get; init; }

    /// <summary>Create-record's values, a field of the new record to an expression over record and user; null for none.</summary>
    public JsonObject? Values { get; init; }

    /// <summary>Update-records, the matched model's field to a field of this record.</summary>
    public JsonObject? Match { get; init; }

    /// <summary>Update-records, fixed values of the matched rows (as a count's where).</summary>
    public JsonObject? Where { get; init; }

    /// <summary>Update-records leaves this record out when the model is its own.</summary>
    public bool ExceptSelf { get; init; }

    /// <summary>Update-records, the matched model's field to an expression over record and user.</summary>
    public JsonObject? Set { get; init; }

    /// <summary>Update-records, the step of the matched model's own workflow taken on each row.</summary>
    public string? Transition { get; init; }

    /// <summary>Update-records, only the first matched row in this order (<c>first: { order, desc }</c>), e.g. the latest revision of a record's submissions;
    /// null for every matched row.</summary>
    public JsonObject? First { get; init; }

    /// <summary>Create-record, the labels of rows this record's lookups point to (<c>lookups: [ { name, field, label } ]</c>), readable in <c>values</c> as
    /// <c>record.name</c>; null for none.</summary>
    public JsonArray? Lookups { get; init; }

    /// <summary>Create-record, the fields that identify the row besides the link to this record: a row of the same link and values is written instead of a
    /// second one.</summary>
    public IReadOnlyList<string> Key { get; init; } = [];

    /// <summary>Post, the quantity posting of <see cref="RecordPosting"/> as written; null for every other effect.</summary>
    public JsonObject? Post { get; init; }

    /// <summary>Clone-record, the copy's lookup back to this record (a lookup of the model to itself); null for none.</summary>
    public string? Link { get; init; }

    /// <summary>Resolve-notifications, the related types of the notifications marked as resolved.</summary>
    public IReadOnlyList<string> Types { get; init; } = [];

    /// <summary>Clone-record, the child models copied under the copy, each with its lookup to this model.</summary>
    public IReadOnlyList<(string Model, string Parent, IReadOnlyList<string> Skip)> Children { get; init; } = [];

    /// <summary>The effect as written, for the kinds of <see cref="RecordAllocations"/> (allocate, consume, release, settle); null for the others.</summary>
    public JsonObject? Raw { get; init; }

    /// <summary>The texts in both languages the expressions of the effect read as <c>step.texts.name</c> (<see cref="EffectTexts"/>); null for none.</summary>
    public JsonObject? Texts { get; init; }
}

/// <summary>One transition of a model workflow.</summary>
public sealed record FlowTransition(string Slug, string? En, string? Fa, IReadOnlyList<string> From, string To, IReadOnlyList<string> Roles, string? Condition,
    IReadOnlyList<FlowEffect> Effects, bool Retired)
{
    /// <summary>The flow's initiator may not take this step (the old <c>ForbidInitiator</c>), compared on employee ids.</summary>
    public bool ForbidInitiator { get; init; }

    /// <summary>This step starts the flow again (a resubmit after a return that ended the old instance): its actor becomes the initiator.</summary>
    public bool Start { get; init; }

    /// <summary>The step leaves a responsible status, so the implicit separation of duties applies.</summary>
    public bool FromResponsible { get; init; }

    /// <summary>Record rules over the record (values, counts, lookups, settings) that refuse the step while one holds, with its message
    /// (<see cref="RecordRules"/>).</summary>
    public IReadOnlyList<RecordRule> Guards { get; init; } = [];

    /// <summary>The name of a row gate of the model (<see cref="RecordGates"/>) the user must pass for this step, as the rows part of a flow asks it; null for
    /// none. It comes after the role and permission checks.</summary>
    public string? Gate { get; init; }

    /// <summary>Where a flow beside the record must stand before this step; null for none.</summary>
    public FlowBeside? Beside { get; init; }

    /// <summary>The permission <c>m.x.&lt;transition&gt;</c> is checked on a responsible status too (the old RequiredPermission); without it only the
    /// candidates are checked there.</summary>
    public bool RequirePermission { get; init; }

    /// <summary>Rules over <c>row</c> and <c>user</c> that refuse the step, each with its own message (<c>[{ when, message }]</c>, the shape of an action's
    /// deny rules); null for none.</summary>
    public JsonArray? Deny { get; init; }

    /// <summary>The message of the first <see cref="Deny"/> rule that holds for the record and the user; null when none does.</summary>
    public TranslatableText? Denied(IReadOnlyDictionary<string, object?> row, FlowUser user)
    {
        if (Deny is null) return null;
        return First(FlowStepOverride.Binding(Deny, user), row, user);
    }

    /// <summary>The message of the first <see cref="Deny"/> rule that holds and that a role of the user passes (<see cref="FlowStepOverride"/>); null when
    /// there is none.</summary>
    public TranslatableText? Overridden(IReadOnlyDictionary<string, object?> row, FlowUser user) => Deny is null ? null
        : First(FlowStepOverride.Passed(Deny, user), row, user);

    private static TranslatableText? First(JsonArray rules, IReadOnlyDictionary<string, object?> row, FlowUser user)
    {
        if (rules.Count == 0) return null;
        try { return EntityJson.Denied(rules, row.ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal),
            new Dictionary<string, string?>(), user); }
        // fail closed, as a condition
        catch (ExpressionException) { return Msg("The rule of this step could not be worked out.", "قاعده‌ی این گام قابل محاسبه نبود."); }
    }

    /// <summary>The check of the whole route before this step (<see cref="ModelFlowRouting"/>); null for none.</summary>
    public FlowRoute? Route { get; init; }

    /// <summary>The step is the "otherwise" of a route, or <c>"by": "step"</c>: it is taken by that route, or by a step of an action that names it, and offered
    /// to nobody.</summary>
    public bool ByRoute { get; init; }

    /// <summary>The step needs a comment.</summary>
    public bool CommentRequired { get; init; }

    /// <summary>The approve or reject step of a vote status it leaves: a participant taking it casts that vote, and the votes take it.</summary>
    public bool ByVote { get; init; }

    /// <summary>A vote step whose vote is <see cref="FlowVote.PerRole"/>.</summary>
    public bool PerRoleVote { get; init; }

    /// <summary>
    /// <c>flow</c> when only a record started in this flow (it has a start row: a governed record of the old platform, carried over with its
    /// Start row, or one created here) may take this step, <c>legacy</c> when only a record that never started (one the old service moved without an instance)
    /// may; null for every record.
    /// </summary>
    public string? Lifecycle { get; init; }

    /// <summary>
    /// <c>"inbox": false</c> keeps the step out of My Work (<see cref="ModelInbox"/>): a record whose only steps for the user are such steps is no row of their
    /// inbox, as the old engine listed no stage whose candidates it could not resolve ahead (a dynamic role). The step is still offered on the record and taken
    /// as any other.
    /// </summary>
    public bool Inbox { get; init; } = true;

    /// <summary>Who may take the step by a rule table (<see cref="ModelFlowAuthority"/>); null = not limited so.</summary>
    public FlowAuthority? Authority { get; init; }

    /// <summary>The right the step needs besides its roles, in place of the right a model has for each of its steps; null for none named.</summary>
    public string? Permission { get; init; }

    /// <summary>The kind of act the step is (Approve, Reject, Return, ...): a page may name the step by it, and its button, reason and history follow it
    /// (<see cref="WorkflowComponents"/>).</summary>
    public string? Action { get; init; }

    /// <summary>Whether one of <paramref name="roles"/> may take the step (a step that names no role is open to every role).</summary>
    public bool Holds(IReadOnlyCollection<string> roles) => Roles.Count == 0 || Roles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase));

    public string Title(string? culture) => ModelFlow.TitleOf(En, Fa, culture) ?? Slug;
}

/// <summary>Whether the user may take a transition now, and why not.</summary>
public sealed record FlowCheck(bool Allowed, bool Offered, TranslatableText? Reason)
{
    public static readonly FlowCheck Yes = new(true, true, null);
}
