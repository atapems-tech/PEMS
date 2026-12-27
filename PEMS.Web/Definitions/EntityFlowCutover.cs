using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;

namespace PEMS.Web.Definitions;

// The cut-over of an EF entity flow, pure.

/// <summary>One stored column value and the flow status it maps to; an unmapped value keeps its stored text as its status.</summary>
public sealed record EntityValue(string Stored, string Status, bool Mapped);

/// <summary>One row the cut-over writes to <c>[admin].[workflow-history]</c> (created at <see cref="At"/>, UTC).</summary>
public sealed record EntityHistoryInsert(int Record, string? Transition, string? From, string? To, string? Comment, string? Role, string? CreatedBy,
    int? Employee, bool Legacy, string? Action, DateTime At);

/// <summary>The open task an agreeing running instance carries over: entered at the earliest pending assignment (UTC), its resolution state and details, and
/// its candidates unchanged.</summary>
public sealed record CarriedTask(DateTime EnteredAt, string? State, string? Details, IReadOnlyList<FlowCandidate> Candidates);

/// <summary>One line of an old parallel stage, as the vote carry-over reads it (<see cref="EntityFlowCutover.Votes"/>).</summary>
public sealed record OldLine(string? Role, int? Employee, string Status, string? Decision, DateTime? ActionDate);

/// <summary>One vote a carried task of a vote status starts with: its participant, its decision (Pending, Approve or Reject) and when it was given.</summary>
public sealed record CarriedVote(string Participant, string Decision, DateTime? When);

/// <summary>One pending stage of an old instance, as the carry-over reads it.</summary>
public sealed record PendingStage(DateTime Assigned, string? State, string? Details, IReadOnlyList<FlowCandidate> Candidates);

/// <summary>The cut-over decision for one entity row: whether it applies, the status it gets, whether an instance step runs, and the report line (null when
/// nothing is reported).</summary>
public sealed record EntityDecision(bool Applies, string? Status, bool InstanceStep, string? Report);

/// <summary>One strict case of the cut-over, <c>{ "value": "PendingSeniorApproval", "stage": "SeniorApproval", "open": [ "SystemAdmin" ], "status":
/// "senior-sys-left" }</c>.</summary>
public sealed record EntityCase(string? Value, bool AnyValue, string? Stage, bool AnyStage, IReadOnlyList<string>? Open, string Status)
{
    /// <summary>Whether the case holds for a row: its stored value, the stage of its running instance (null for none) and the roles of that stage's open
    /// lines.</summary>
    public bool Matches(string? stored, string? stage, IReadOnlyList<string?> open)
    {
        if (!AnyValue && !string.Equals(Value, stored, StringComparison.Ordinal)) return false;
        if (!AnyStage && !string.Equals(Stage, stage, StringComparison.Ordinal)) return false;
        if (Open is null) return true;
        if (Open.Count != open.Count) return false;
        var left = open.Select(o => o ?? "").ToList();
        foreach (var expected in Open)
        {
            var at = left.FindIndex(actual => expected.EndsWith('*') ? actual.StartsWith(expected[..^1], StringComparison.Ordinal)
                : string.Equals(expected, actual, StringComparison.Ordinal));
            if (at < 0) return false;
            left.RemoveAt(at);
        }
        return true;
    }
}

/// <summary>A parsed EF <c>legacy</c> block.</summary>
public sealed record EntityFlowLegacy(string Entity, string? BusinessObjectType, string? Workflow, IReadOnlyDictionary<string, string> Values,
    IReadOnlyDictionary<string, string> Stages)
{
    /// <summary>Only an entity that runs on WorkflowPlatform has an instance (and an open task) to carry over.</summary>
    public bool HasInstanceStep => BusinessObjectType is not null;

    /// <summary>The strict cases (<see cref="EntityCase"/>); when there are any, they alone decide each row (the first that holds wins), and a row none holds
    /// for stops the whole cut-over of the model.</summary>
    public IReadOnlyList<EntityCase> Cases { get; init; } = [];

    /// <summary>How a row without a running instance is taken up; null: its status is mapped and nothing else.</summary>
    public EntityUnstarted? Unstarted { get; init; }
}

public static partial class EntityFlowCutover
{
    private const string Root = "/legacy";

    /// <summary>True for a <c>legacy</c> block with <c>entity</c>: an EF entity flow, checked and cut over here and skipped by C2.</summary>
    public static bool IsEntityBlock(JsonNode? legacy) => legacy is JsonObject o && o["entity"] is not null;

    /// <summary>The EF block, or null for a block without <c>entity</c> (a record workflow, C2's).</summary>
    public static EntityFlowLegacy? Parse(JsonNode? legacy)
    {
        if (!IsEntityBlock(legacy)) return null;
        var o = (JsonObject)legacy!;
        return new EntityFlowLegacy(Str(o["entity"]) ?? "", Str(o["businessObjectType"]), Str(o["workflow"]), Map(o["values"]), Map(o["stages"]))
        {
            Cases = CasesOf(o["cases"]), Unstarted = EntityUnstarted.Parse(o["unstarted"])
        };
    }

    /// <summary>Whether the row is taken up by <see cref="EntityFlowLegacy.Unstarted"/>: no running instance, a mapped status, and that status waits for a
    /// responsible.</summary>
    public static bool TakesUp(EntityFlowLegacy legacy, ModelFlow flow, EntityDecision decision, bool running)
        => legacy.Unstarted is not null && !running && decision is { Applies: true, Report: null, Status: { } status }
            && flow.Status(status) is { Final: false, Responsible: true };

    private static IReadOnlyList<EntityCase> CasesOf(JsonNode? node)
        => Objects(node).Where(c => Word(c["status"]) is not null)
            .Select(c => new EntityCase(Str(c["value"]), !c.ContainsKey("value"), Str(c["stage"]), !c.ContainsKey("stage"),
                (c["open"] as JsonArray)?.Select(role => Str(role) ?? "").ToList(), Word(c["status"])!))
            .ToList();

    /// <summary>The first case that holds for a row (its stored value, its running instance's stage or null, the roles of that stage's open lines); null when
    /// none does.</summary>
    public static EntityCase? CaseOf(EntityFlowLegacy legacy, string? stored, string? stage, IReadOnlyList<string?> open)
        => legacy.Cases.FirstOrDefault(c => c.Matches(stored, stage, open));

    /// <summary>The flow status of a stored value, through the explicit <c>values</c> map (ordinal: the case mapping is explicit).</summary>
    public static EntityValue ValueOf(EntityFlowLegacy legacy, string stored)
        => legacy.Values.TryGetValue(stored, out var slug) ? new EntityValue(stored, slug, true) : new EntityValue(stored, stored, false);

    public static EntityDecision Decide(EntityFlowLegacy legacy, string? stored, string? instanceType, string? instanceStage)
    {
        if (instanceType is not null && !string.Equals(instanceType, legacy.BusinessObjectType, StringComparison.Ordinal))
            return new EntityDecision(false, null, false, null);
        var instanceStep = legacy.HasInstanceStep && instanceType is not null;
        if (stored is null) return new EntityDecision(true, null, instanceStep, $"{legacy.Entity}: the status column is empty; left unchanged.");
        var value = ValueOf(legacy, stored);
        if (!value.Mapped)
            return new EntityDecision(true, stored, instanceStep, $"{legacy.Entity}: the stored value '{stored}' is not in legacy.values; left unchanged.");
        string? report = null;
        if (instanceStep && instanceStage is not null)
        {
            if (!legacy.Stages.TryGetValue(instanceStage, out var stageStatus))
                report = $"{legacy.Entity}: the instance stage '{instanceStage}' is not in legacy.stages; the column '{stored}' ({value.Status}) wins.";
            else if (!string.Equals(stageStatus, value.Status, StringComparison.Ordinal))
                report = $"{legacy.Entity}: the instance stage '{instanceStage}' ({stageStatus}) disagrees with the column '{stored}' ({value.Status}); the "
                    + "column wins.";
        }
        return new EntityDecision(true, value.Status, instanceStep, report);
    }

    /// <summary>The decision for a row on a stage an administrator added: the column decides as without an instance; a value the map does not know is that of
    /// the known stage <paramref name="before"/>.</summary>
    public static EntityDecision DecideAdded(EntityFlowLegacy legacy, string? stored, string before)
        => stored is not null && ValueOf(legacy, stored).Mapped ? Decide(legacy, stored, null, null)
            : new EntityDecision(true, legacy.Stages[before], false, null);

    private static IReadOnlyDictionary<string, string> Map(JsonNode? node)
        => (node as JsonObject ?? []).Where(entry => Word(entry.Value) is not null)
            .ToDictionary(entry => entry.Key, entry => Word(entry.Value)!, StringComparer.Ordinal);

    /// <summary>The <c>legacy.stages</c> key of an old stage row: its <c>BusinessStatus</c> when that is a key, else its <c>Name</c> (C2's match, as the
    /// shipper's own Diff matches stages).</summary>
    public static string StageKey(EntityFlowLegacy legacy, string? businessStatus, string name)
        => businessStatus is not null && legacy.Stages.ContainsKey(businessStatus) ? businessStatus : name;

    /// <summary>A <c>WorkflowHistory</c> row of an old instance as a model history row, through C2's Map 2 (<see cref="ModelFlowCutover.HistoryRow"/>, one rule
    /// for both cut-overs). An EF block has no ends, so a row with no next stage has no <c>to</c>.</summary>
    public static EntityHistoryInsert InstanceHistory(ModelFlow flow, EntityFlowLegacy legacy, WorkflowHistory h, WorkflowInstance owner,
        IReadOnlyDictionary<int, string> statuses, IReadOnlyDictionary<int, string> userNames)
    {
        var row = ModelFlowCutover.HistoryRow(h, owner, statuses, new CutoverLegacy([], legacy.Stages, null, null, null, null), flow, userNames);
        return new(owner.BusinessObjectId, row.Transition, row.From, row.To, row.Comment, row.Role, row.CreatedBy, row.Employee, row.Legacy,
            Cap(row.Action, 60), row.CreatedAtUtc);
    }

    /// <summary>The open task of a running instance whose stage agrees with the column. Null when nothing is pending.</summary>
    public static CarriedTask? Carry(IReadOnlyList<PendingStage> pending)
    {
        if (pending.Count == 0) return null;
        var first = pending.OrderBy(p => p.Assigned).First();
        return new CarriedTask(Time(first.Assigned), first.State, first.Details, pending.SelectMany(p => p.Candidates).ToList());
    }

    /// <summary>The votes a carried task of a vote status starts with, from every line of the old parallel stage. Who decided is not known from the line, so a
    /// carried decided vote blocks nobody from the votes still open.</summary>
    public static IReadOnlyList<CarriedVote> Votes(IEnumerable<OldLine> lines, string? legacyRole = null)
        => lines.Select(l => (Line: l, Participant: ParticipantOf(l, legacyRole))).Where(x => x.Participant is not null)
            .Select(x => VoteOf(x.Line, x.Participant!)).ToList();

    private static string? ParticipantOf(OldLine line, string? legacyRole)
    {
        if (string.IsNullOrWhiteSpace(line.Role)) return line.Employee is { } e ? "employee:" + e.ToString(CultureInfo.InvariantCulture) : null;
        return EachValue(legacyRole, line.Role) is { } each ? FlowVoteEach.Prefix + each : "role:" + line.Role;   // a line of a voter group
    }

    private static CarriedVote VoteOf(OldLine line, string participant)
    {
        if (line.Status == "Pending") return new CarriedVote(participant, "Pending", null);
        var rejected = (line.Decision ?? line.Status).StartsWith("Reject", StringComparison.OrdinalIgnoreCase);
        return new CarriedVote(participant, rejected ? "Reject" : "Approve", line.ActionDate);
    }

    /// <summary>The value of an old line's role by the <c>legacyRole</c> pattern (<c>Discipline:{value}</c>); null when there is no pattern or the role does
    /// not fit it.</summary>
    public static string? EachValue(string? legacyRole, string? role)
    {
        if (legacyRole is null || role is null || legacyRole.IndexOf("{value}", StringComparison.Ordinal) is not (>= 0 and var at)) return null;
        var (before, after) = (legacyRole[..at], legacyRole[(at + 7)..]);
        var fits = role.Length > before.Length + after.Length && role.StartsWith(before, StringComparison.Ordinal)
            && role.EndsWith(after, StringComparison.Ordinal);
        return fits ? role[before.Length..^after.Length] : null;
    }

    private static string? Cap(string? text, int max) => text is { } t && t.Length > max ? t[..max] : text;

    private static DateTime Time(DateTime stored)
        => stored.Kind == DateTimeKind.Utc ? stored : DateTime.SpecifyKind(stored, DateTimeKind.Local).ToUniversalTime();
}
