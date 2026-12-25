using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;

namespace PEMS.Web.Definitions;

// SCRUM-1303 (redesign C2), SCRUM-1399: the cut-over of the approvals of the old workflow tables to a flow. The flow's `legacy` block says which they were: the object types their instances were bound
// to, the module and context of the old workflow (left out: every instance of the types), the status of each old stage by its key or name, and the ends:
//   "legacy": { "recordType": "<old record type>" (or "objectTypes": [..]), "module": "..", "context": "..", "stages": { "<stage>": "<status>" }, "completed": "..", "rejected": "..", "returned": "..", "cancelled": "..",
//     "permissions": ["<a permission the old steps asked for and the delivered ones leave to their roles>"],
//     "keepsStatus": true (the record had this approval in its own status already: only the history moves),
//     "follows": the record and its review rows say where the approval stands (CutoverFollows) }
// A block with `entity` is an EF entity flow (E2 IC1), cut over by its own check and step: both here skip it.
// Each record's new status is decided by its newest instance first (running: its stage; else the instance's end), then by the stored value (Map 1: business status, stage name cut to 100 or
// stage key of every version's stage rows), and a never-started record gets the initial status (ruling 1: on a responsible initial status it is started as record.create starts it). Anything no
// map knows is reported and left unchanged, and the cut-over is marked incomplete. The history of every instance is carried over (Map 2; ruling 2: only an old Start row is a start row, every
// other row keeps its old action and is marked legacy); a running instance's open stage becomes an open task with its candidate snapshot and its votes unchanged, then the instance and its pending
// stages are Migrated (a Migrate row). A flow beside a record (FlowPlace) writes no status: a record that never ran is left out, and a run that ended leaves the task of its end. One run per flow,
// all in one transaction, recorded in [admin].[schema-ledger] (change flow-cut-over), so a second start changes nothing. What an installation changed in the old workflow itself is first written
// into the flow (LegacyFlowChanges).

/// <summary>SCRUM-1303 (C2): the <c>legacy</c> block of a flow cut over from the old workflow tables.</summary>
public sealed record CutoverLegacy(IReadOnlyList<string> ObjectTypes, IReadOnlyDictionary<string, string> Stages, string? Completed, string? Rejected, string? Returned, string? Cancelled)
{
    /// <summary>SCRUM-1399: the old workflow, by its module and context; null: every instance of the object types is one of its runs.</summary>
    public (string Module, string Context)? Workflow { get; init; }

    /// <summary>SCRUM-1399: the permissions of the old workflow the delivered steps give to their roles alone.</summary>
    public IReadOnlyList<string> Permissions { get; init; } = [];

    /// <summary>
    /// SCRUM-1399: <c>"keepsStatus": true</c>: the record carried this approval in its own status already, beside the old run. Only the history moves: the status is not written, and a run that is
    /// still open goes on in the record.
    /// </summary>
    public bool KeepsStatus { get; init; }

    /// <summary>SCRUM-1399: the record and its review rows say where the approval stands, not the old run; null for every other flow.</summary>
    public CutoverFollows? Follows { get; init; }

    /// <summary>The block of a flow root: null when there is none, or for a block with <c>entity</c> (an EF entity flow, E2 IC1, left to its own cut-over).</summary>
    public static CutoverLegacy? Of(JsonNode? root)
    {
        if (root?["legacy"] is not JsonObject legacy || legacy.ContainsKey("entity")) return null;
        var stages = (legacy["stages"] as JsonObject ?? new JsonObject()).Where(p => EntityJson.Str(p.Value) is not null).ToDictionary(p => p.Key, p => EntityJson.Str(p.Value)!, StringComparer.Ordinal);
        var types = legacy["objectTypes"] as JsonArray ?? [legacy["recordType"]?.DeepClone()];
        return new(types.Select(EntityJson.Str).OfType<string>().ToList(), stages, EntityJson.Str(legacy["completed"]), EntityJson.Str(legacy["rejected"]), EntityJson.Str(legacy["returned"]),
            EntityJson.Str(legacy["cancelled"]))
        {
            Workflow = EntityJson.Str(legacy["module"]) is { } module && EntityJson.Str(legacy["context"]) is { } context ? (module, context) : null,
            Permissions = (legacy["permissions"] as JsonArray ?? []).Select(EntityJson.Str).OfType<string>().ToList(),
            KeepsStatus = legacy["keepsStatus"] is JsonValue keeps && keeps.TryGetValue<bool>(out var on) && on,
            Follows = CutoverFollows.Parse(legacy["follows"]),
        };
    }

    /// <summary>The status of an old stage: by its business status, else by its name (a name of the block, or the English title of a status); null for one the flow does not have.</summary>
    public string? StatusOf(ModelFlow flow, WorkflowStage stage)
        => (stage.BusinessStatus is { } business ? Stages.GetValueOrDefault(business) : null) ?? Stages.GetValueOrDefault(stage.Name)
            ?? flow.Statuses.FirstOrDefault(s => !s.Final && s.En == stage.Name)?.Slug;

    /// <summary>The status an instance ends in by <paramref name="action"/>, the act that ended it.</summary>
    public string? End(string action) => action switch { "Reject" => Rejected, "Return" => Returned, "Cancel" => Cancelled, _ => Completed };
}

/// <summary>One history row as the model history keeps it (Map 2).</summary>
public sealed record CutoverHistoryRow(string? Transition, string? From, string? To, string? Comment, string? Role, string? CreatedBy, DateTime CreatedAtUtc, int? Employee, bool Legacy, string Action);

/// <summary>What one model's cut-over did, and what it could not map (then it is incomplete).</summary>
public sealed class CutoverReport(string model)
{
    public string Model { get; } = model;
    public bool AlreadyDone { get; set; }
    public int Records { get; set; }
    public int Changed { get; set; }
    public int Started { get; set; }
    public int History { get; set; }
    public int HistoryWithoutUser { get; set; }
    public int Tasks { get; set; }
    public int Closed { get; set; }
    public List<string> Unknown { get; } = [];
    /// <summary>SCRUM-1386: the running records that stood on a stage an administrator added (<see cref="LegacyStages"/>).</summary>
    public List<string> Added { get; } = [];
    public bool Complete => Unknown.Count == 0;

    public string Summary() => string.Create(CultureInfo.InvariantCulture,
        $"{Model}: {Records} records, {Changed} statuses written, {Started} started, {History} history rows ({HistoryWithoutUser} without a user), {Tasks} open tasks, {Closed} instances migrated, {Unknown.Count} unknown");
}

/// <summary>SCRUM-1303 (C2): what the cut-over writes on the model side, so that <see cref="ModelFlowCutoverRun.RunAsync"/> is tested over a fake (the old tables are read through EF).</summary>
public interface ICutoverTarget
{
    /// <summary>Whether this model's cut-over already ran (its ledger row).</summary>
    Task<bool> DoneAsync(CancellationToken ct);

    /// <summary>Every row of the model, as name to value.</summary>
    Task<IReadOnlyList<Dictionary<string, object?>>> RecordsAsync(CancellationToken ct);

    Task SetStatusAsync(int id, string status, CancellationToken ct);

    Task AddHistoryAsync(int id, CutoverHistoryRow row, CancellationToken ct);

    /// <summary>Opens the task of the record's status, with the old stage's resolution state and details; returns its id.</summary>
    Task<int> OpenTaskAsync(int id, string status, DateTime enteredAtUtc, string? state, string? details, CancellationToken ct);

    /// <summary>SCRUM-1399: the rows of <paramref name="recordType"/> whose field <paramref name="match"/> is the record.</summary>
    Task<IReadOnlyList<Dictionary<string, object?>>> ReviewsAsync(string recordType, string match, int id, CancellationToken ct);

    /// <summary>SCRUM-1399: whether the record has an open task of this flow.</summary>
    Task<bool> HasTaskAsync(int id, CancellationToken ct);

    Task AddCandidateAsync(int task, FlowCandidate candidate, CancellationToken ct);

    /// <summary>SCRUM-1399: a vote of the task of a status with a vote, as the old line of that person holds it.</summary>
    Task AddVoteAsync(int task, int id, string status, CarriedVote vote, CancellationToken ct);

    /// <summary>Ruling 1: starts a never-started record as record.create does (start row, entry into the initial status) by <paramref name="userName"/>; a refusal undoes only this record.</summary>
    Task<ActionOutcome?> StartAsync(Dictionary<string, object?> row, string userName, CancellationToken ct);

    /// <summary>SCRUM-1386: a running record enters <paramref name="status"/> as a move does: its task and the people who may take it; a refusal (nobody can take it) undoes only this entry.</summary>
    Task<ActionOutcome?> EnterAsync(Dictionary<string, object?> row, string status, int? initiator, CancellationToken ct);

    Task LedgerAsync(CutoverReport report, CancellationToken ct);
}

/// <summary>SCRUM-1303 (C2): the maps of the cut-over (see the file comment). Pure.</summary>
public static class ModelFlowCutover
{
    public const string LedgerChange = "flow-cut-over";
    public const int StoredMaxLength = 100;

    /// <summary>The status of each stage row the flow has (<see cref="CutoverLegacy.StatusOf"/>), by its id.</summary>
    public static IReadOnlyDictionary<int, string> Statuses(ModelFlow flow, CutoverLegacy legacy, IEnumerable<WorkflowStage> rows)
        => rows.Select(s => (s.WorkflowStageId, Status: legacy.StatusOf(flow, s))).Where(s => s.Status is not null).ToDictionary(s => s.WorkflowStageId, s => s.Status!);

    /// <summary>Map 1: a stored status value (the business status, the stage name cut to 100, the stage key of a stage row of any version; completed; rejected) to its status slug.</summary>
    public static IReadOnlyDictionary<string, string> StoredMap(IReadOnlyDictionary<int, string> statuses, IEnumerable<WorkflowStage> rows, CutoverLegacy legacy)
    {
        var map = new Dictionary<string, string>(legacy.Stages, StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (!statuses.TryGetValue(row.WorkflowStageId, out var slug)) continue;
            if (row.BusinessStatus is { Length: > 0 } business) map.TryAdd(business, slug);
            map.TryAdd(row.Name.Length > StoredMaxLength ? row.Name[..StoredMaxLength] : row.Name, slug);
        }
        if (legacy.Completed is { } completed) map.TryAdd("completed", completed);
        if (legacy.Rejected is { } rejected) map.TryAdd("rejected", rejected);
        return map;
    }

    /// <summary>
    /// The new status of a record: by its newest instance (running: its current stage; completed, rejected, returned, cancelled: that end), else by its stored value (Map 1), else (never
    /// started, nothing stored) the flow's initial status. Null when no map knows it.
    /// </summary>
    public static string? StatusOf(WorkflowInstance? newest, IReadOnlyDictionary<int, string> statuses, object? stored, IReadOnlyDictionary<string, string> map, CutoverLegacy legacy, ModelFlow flow)
    {
        if (newest is null) return stored is string { Length: > 0 } value ? map.GetValueOrDefault(value) : flow.Initial?.Slug;
        return newest.Status switch
        {
            "Running" => newest.CurrentStageId is { } stage ? statuses.GetValueOrDefault(stage) : null,
            "Completed" => legacy.Completed,
            "Rejected" => legacy.Rejected,
            "Returned" => legacy.Returned,
            "Cancelled" => legacy.Cancelled,
            _ => null,
        };
    }

    /// <summary>
    /// Map 2: one old history row as a model history row. From and to are the statuses of the stages (an instance's end by the action when there is no next stage); the transition is the
    /// flow's only one between them, else none (a row of an instance is a step of a started record, so a transition of the legacy lifecycle is not asked: SCRUM-1350). Ruling 2: only a Start row is a start row (no transition, the instance's initiator as its employee); every other row keeps its old action and is
    /// marked legacy. The employee's user name is the row's author; the local action date is stored as UTC.
    /// </summary>
    public static CutoverHistoryRow HistoryRow(WorkflowHistory h, WorkflowInstance instance, IReadOnlyDictionary<int, string> stages, CutoverLegacy legacy, ModelFlow flow,
        IReadOnlyDictionary<int, string> userNames)
    {
        string? Status(int? stage) => stage is { } id ? stages.GetValueOrDefault(id) : null;
        var start = h.ActionType == "Start";
        var from = Status(h.FromStageId);
        var to = h.ToStageId is not null ? Status(h.ToStageId) : legacy.End(h.ActionType);
        var between = start || from is null || to is null ? new List<FlowTransition>() : flow.Transitions
            .Where(t => ModelFlowActors.OfLifecycle(t.Lifecycle, started: true) && t.From.Contains(from, StringComparer.Ordinal) && t.To == to).ToList();
        var employee = start ? instance.InitiatedById : h.UserId;
        return new CutoverHistoryRow(between.Count == 1 ? between[0].Slug : null, from, to, h.ActionType == "AutoSkip" ? "auto-skip: " + h.Comment : h.Comment, h.Role,
            employee is { } e ? userNames.GetValueOrDefault(e) : null, DateTime.SpecifyKind(h.ActionDate, DateTimeKind.Local).ToUniversalTime(), employee, !start, h.ActionType);
    }

    /// <summary>
    /// The problems of a flow's <c>legacy</c> block: the object types are named, and every old stage and every end it names is a status of the flow. An end left out is one the old workflow could not
    /// reach; a record found there is reported. Empty for a flow with no block or an EF entity block (IC1).
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> Problems(JsonObject root, ModelFlow flow)
    {
        if (CutoverLegacy.Of(root) is not { } legacy) return [];
        var errors = new List<DefinitionFieldError>();
        bool Known(string? slug) => slug is not null && flow.Status(slug) is { Retired: false };
        if (legacy.ObjectTypes.Count == 0) errors.Add(new("/legacy/recordType", "required", "Def_Err_Required", "legacy.recordType (or objectTypes) is what the old instances are bound to."));
        foreach (var (stage, status) in legacy.Stages)
            if (!Known(status)) errors.Add(new($"/legacy/stages/{stage}", "unmapped", "Def_Err_UnknownField", $"The old stage '{stage}' is not mapped to a status of the flow."));
        foreach (var (name, slug) in new[] { ("completed", legacy.Completed), ("rejected", legacy.Rejected), ("returned", legacy.Returned), ("cancelled", legacy.Cancelled) })
            if (slug is not null ? !Known(slug) : name == "completed") errors.Add(new($"/legacy/{name}", "unmapped", "Def_Err_UnknownField", $"legacy.{name} must be a status of the flow."));
        if (root["legacy"]!["follows"] is not null)
            errors.AddRange(legacy.Follows?.Problems(flow, legacy.Cancelled) ?? [new("/legacy/follows", "wrong-type", "Def_Err_Type", "follows is { where, votes }.")]);
        return errors;
    }
}

/// <summary>SCRUM-1303 (C2): the keyed check of a flow's <c>legacy</c> block (<see cref="ModelFlowCutover.Problems"/>); an EF entity block is left to E2 IC1's check.</summary>
public sealed class ModelFlowCutoverCheck : IDefinitionKeyedCheck
{
    public string Kind => SlugKinds.Workflow;

    public Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(payloadJson) as JsonObject; } catch (JsonException) { return Task.FromResult<IReadOnlyList<DefinitionFieldError>>([]); }
        return Task.FromResult(root is not null && ModelFlow.Parse(key, payloadJson) is { } flow ? ModelFlowCutover.Problems(root, flow) : []);
    }
}
