using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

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
        if (Str(root["model"]) is { } named && named != model) return null;
        var statuses = new List<FlowStatus>();
        foreach (var node in Objects(root["statuses"]))
            if (StatusOf(node) is { } status && statuses.All(s => s.Slug != status.Slug)) statuses.Add(status);
        if (statuses.Count == 0) return null;
        var steps = Objects(root["transitions"]).ToList();
        var otherwise = steps.Select(t => ModelFlowRouting.RouteOf(t["route"])?.Otherwise).OfType<string>().ToHashSet(StringComparer.Ordinal);   // SCRUM-1069
        var transitions = new List<FlowTransition>();
        foreach (var node in steps)
            if (TransitionOf(node, statuses, otherwise) is { } step && transitions.All(t => t.Slug != step.Slug)) transitions.Add(step);
        return new ModelFlow(modelKey, Str(root["slug"]) ?? model, statuses, transitions)
        {
            Timers = Objects(root["timers"]).Select(TimerOf).OfType<FlowTimer>().ToList(), StartGiven = Str(root["start"]) == "given", Rows = root["rows"] as JsonObject,
            Facts = ModelFlowRouting.FactsOf(root["facts"]), Of = Str(root["of"]),
        };
    }

    private static IReadOnlyList<string> Names(JsonNode? node) => (node as JsonArray ?? []).Select(Str).OfType<string>().Where(s => s.Length > 0).ToList();

    private static (string? En, string? Fa) Text(JsonNode? node) => node is JsonObject o ? (Str(o["en"]), Str(o["fa"])) : (Str(node), Str(node));

    internal static string? TitleOf(string? en, string? fa, string? culture) => culture?.StartsWith("fa", StringComparison.OrdinalIgnoreCase) == true ? fa ?? en : en ?? fa;

    /// <summary>A status; null without a valid slug.</summary>
    private static FlowStatus? StatusOf(JsonObject s)
    {
        if (Str(s["slug"]) is not { } slug || !PEMS.Application.Definitions.Slug.IsValid(slug)) return null;
        var (en, fa) = Text(s["title"]);
        return new FlowStatus(slug, en, fa, On(s["initial"]), On(s["final"]), On(s["retired"]))
        {
            Responsible = s["responsible"] is JsonObject or JsonArray,
            SlaHours = WholeNumber(s["slaHours"]) is > 0 and var hours ? hours : null,
            EscalationRole = Str(s["escalationRole"]),
            Aside = On(s["aside"]),   // SCRUM-1350
            Vote = VoteOf(s["vote"] as JsonObject),
            Actors = (s["responsible"] is JsonObject one ? [one] : Objects(s["responsible"]))
                .Select(r => new FlowResponsible(Str(r["kind"]) ?? "", WholeNumber(r["level"]), Str(r["field"]), Str(r["skip"]))
                {
                    When = Str(r["when"]), Responsibility = Str(r["key"]),
                }).ToList(),
            Enter = EffectsOf(s["enter"]),   // SCRUM-1069
        };
    }

    /// <summary>The vote of a status; null without its approve and reject steps.</summary>
    private static FlowVote? VoteOf(JsonObject? vote)
    {
        if (Str(vote?["approve"]) is not { } approve || Str(vote!["reject"]) is null && Str(vote["strategy"]) != SlugWorkflowShape.LastVote) return null;
        var people = vote!["participants"] as JsonObject;
        return new FlowVote(Str(vote["strategy"]) ?? "all", WholeNumber(vote["minimum"]), approve, Str(vote["reject"]) ?? "", Names(people?["roles"]), Str(people?["field"]))
        {
            PerRole = On(vote["perRole"]), EachVote = On(vote["eachVote"]), Each = EachOf(people), EmptyApproves = Str(vote["empty"]) == "approve",   // SCRUM-1250 (G1)
            Given = On(people?["given"]),
            Choices = (vote["choices"] as JsonArray)?.Select(Str).OfType<string>().Select(c => c.ToLowerInvariant()).ToList(),
        };
    }

    /// <summary>A step; null without a valid slug or a target. <paramref name="otherwise"/>: the steps a route ends in.</summary>
    private static FlowTransition? TransitionOf(JsonObject t, IReadOnlyList<FlowStatus> statuses, IReadOnlySet<string> otherwise)
    {
        if (Str(t["slug"]) is not { } slug || !PEMS.Application.Definitions.Slug.IsValid(slug) || Str(t["to"]) is not { } to) return null;
        var (en, fa) = Text(t["title"]);
        var from = Names(t["from"]);
        var left = statuses.Where(s => from.Contains(s.Slug, StringComparer.Ordinal)).ToList();
        var votes = left.Select(s => s.Vote).OfType<FlowVote>().Where(v => v.Approve == slug || v.Reject == slug).ToList();
        return new FlowTransition(slug, en, fa, from, to, Names(t["roles"]), Str(t["condition"]), EffectsOf(t["effects"]), On(t["retired"]))
        {
            ForbidInitiator = On(t["forbidInitiator"]), Start = On(t["start"]), FromResponsible = !ModelFlowRouting.ByGate(t) && left.Any(s => s.Responsible),   // SCRUM-1069: by: "gate"
            ByVote = votes.Count > 0, PerRoleVote = votes.Any(v => v.PerRole),
            RequirePermission = On(t["requirePermission"]),
            Lifecycle = Str(t["lifecycle"]),   // SCRUM-1323 (G-2LEG)
            Inbox = !ModelFlowRouting.ByStep(t) && (t["inbox"] is not JsonValue inbox || !inbox.TryGetValue<bool>(out var listed) || listed),   // SCRUM-1250 (E4)
            Guards = RecordRules.Parse(t["guards"]) ?? [],
            Gate = Str(t["gate"]),   // SCRUM-1250 (G2)
            Deny = t["deny"] as JsonArray,   // SCRUM-1350
            Route = ModelFlowRouting.RouteOf(t["route"]), ByRoute = otherwise.Contains(slug) || ModelFlowRouting.ByStep(t), CommentRequired = Str(t["comment"]) == ModelFlowRouting.CommentRequired,   // SCRUM-1069
            Authority = ModelFlowAuthority.Parse(t["authority"]),   // SCRUM-1250 (ERP round 1)
            Permission = Str(t["permission"]), Action = Str(t["action"]), Beside = FlowBeside.Parse(t["beside"]),
        };
    }

    /// <summary>SCRUM-1304 (E1-B12): a timer of a status after some hours, or (SCRUM-1080) of the rows of a where; null for any other.</summary>
    private static FlowTimer? TimerOf(JsonObject t)
    {
        var (status, after, where) = (Str(t["status"]), WholeNumber(t["afterHours"]) ?? 0, t["where"] as JsonObject);
        if ((status is null || after <= 0) && where is null) return null;
        return new FlowTimer(status ?? "", after, WholeNumber(t["repeatHours"]) is > 0 and var repeat ? repeat : null, Names(t["notify"]?["roles"]), t["notify"]?["text"] as JsonObject, Str(t["transition"]))
        {
            Where = where, AgeSetting = Str(t["age"]?["setting"]), AgeUnit = Str(t["age"]?["unit"]) ?? "days",
        };
    }

    /// <summary>The effects of a list (a transition's <c>effects</c>, a status's <c>enter</c>).</summary>
    internal static List<FlowEffect> EffectsOf(JsonNode? node) => Objects(node).Select(EffectOf).ToList();

    private static FlowEffect EffectOf(JsonObject e)
    {
        var kind = Str(e["kind"]) ?? "";
        return new FlowEffect(kind, Str(e["field"]), e["value"]?.DeepClone(), Str(e["model"]), Names(e["roles"]), e["text"] as JsonObject)
        {
            Notify = RecordNotify.IsExtended(e) ? e : null,   // SCRUM-1250 (wave 2, P21)
            When = kind == "notify" ? null : Str(e["when"]), KeepExisting = Str(e["onExisting"]) == "keep", Each = e["each"] as JsonObject,   // SCRUM-1080
            After = e["after"] is JsonArray after ? new JsonObject { ["after"] = after.DeepClone() } : null, Rules = kind == RecordPersonalRules.Kind ? e : null,
            Raw = RecordAllocations.IsKind(kind) ? e : null,   // SCRUM-1250 (ERP round 1)
            Values = e["values"] as JsonObject, Match = e["match"] as JsonObject, Where = e["where"] as JsonObject, ExceptSelf = On(e["exceptSelf"]), Set = e["set"] as JsonObject,
            Transition = Str(e["transition"]), Link = Str(e["link"]), Types = Names(e["types"]), First = e["first"] as JsonObject, Lookups = e["lookups"] as JsonArray, Key = Names(e["key"]),
            Post = e[RecordPosting.Kind] as JsonObject, Texts = e["texts"] as JsonObject,
            Children = Objects(e["children"]).Select(c => (Model: Str(c["model"]) ?? "", Parent: Str(c["parent"]) ?? "", Skip: Names(c["skip"]))).Where(c => c.Model.Length > 0 && c.Parent.Length > 0).ToList(),
        };
    }

    /// <summary>SCRUM-1250 (G1): the <c>each</c> participants of a vote, or null.</summary>
    private static FlowVoteEach? EachOf(JsonObject? participants)
        => participants is not null && Str(participants["each"]) is { } field && participants["voters"] as JsonObject is { } voters
            && Str(voters["entity"]) is { } entity && Str(voters["match"]) is { } match
            ? new FlowVoteEach(field, entity, match, Str(voters["active"]), Str(participants["title"]?["entity"]), Str(participants["title"]?["label"]), Str(participants["legacyRole"]))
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
