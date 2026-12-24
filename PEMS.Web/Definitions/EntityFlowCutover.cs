using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1300 (E2-IC1a of SCRUM-1250, spec IC1 and ruling 3): the cut-over of an EF entity flow, pure. A model's `legacy` block with `entity` names an adopted dbo entity whose status is its own
// column, written by its service. Its `values` map turns every stored value into a flow status slug (case sensitive), its `histories` import the `*StatusHistory` rows as `legacy: true` history
// rows, and the column decides first: the instance only supplies the open task. A block without `entity` is a record-workflow block and stays C2's. Nothing here is registered (IC1b does that).

/// <summary>One stored column value and the flow status it maps to; an unmapped value keeps its stored text as its status.</summary>
public sealed record EntityValue(string Stored, string Status, bool Mapped);

/// <summary>One <c>legacy.histories</c> entry: a <c>*StatusHistory</c> table and the names of its columns.</summary>
public sealed record EntityHistoryMap(string Table, string Key, string? From, string To, string? By, string At, string? Comment);

/// <summary>One model history row; <see cref="Legacy"/> marks a row imported from a <c>*StatusHistory</c> table.</summary>
public sealed record EntityHistoryRow(string Key, string? From, string To, string? By, DateTime At, string? Comment, bool Legacy)
{
    /// <summary>SCRUM-1300 (IC1b): the employee id of <c>by</c> as stored (the model history's <c>employee</c>).</summary>
    public int? Employee { get; init; }

    /// <summary>SCRUM-1300 (IC1b): the stored <c>to</c> value as it was (the old name of the step, shown when no transition of the flow matches the row).</summary>
    public string? Action { get; init; }
}

/// <summary>SCRUM-1300 (IC1b): one row the cut-over writes to <c>[admin].[workflow-history]</c> (created at <see cref="At"/>, UTC).</summary>
public sealed record EntityHistoryInsert(int Record, string? Transition, string? From, string? To, string? Comment, string? Role, string? CreatedBy, int? Employee, bool Legacy, string? Action, DateTime At);

/// <summary>SCRUM-1300 (IC1b): the open task an agreeing running instance carries over: entered at the earliest pending assignment (UTC), its resolution state and details, and its candidates unchanged.</summary>
public sealed record CarriedTask(DateTime EnteredAt, string? State, string? Details, IReadOnlyList<FlowCandidate> Candidates);

/// <summary>SCRUM-1250 (E9): one line of an old parallel stage, as the vote carry-over reads it (<see cref="EntityFlowCutover.Votes"/>).</summary>
public sealed record OldLine(string? Role, int? Employee, string Status, string? Decision, DateTime? ActionDate);

/// <summary>SCRUM-1250 (E9): one vote a carried task of a vote status starts with: its participant, its decision (Pending, Approve or Reject) and when it was given.</summary>
public sealed record CarriedVote(string Participant, string Decision, DateTime? When);

/// <summary>SCRUM-1300 (IC1b): one pending stage of an old instance, as the carry-over reads it.</summary>
public sealed record PendingStage(DateTime Assigned, string? State, string? Details, IReadOnlyList<FlowCandidate> Candidates);

/// <summary>The merged history (time order, not de-duplicated) and what could not be mapped.</summary>
public sealed record EntityHistoryResult(IReadOnlyList<EntityHistoryRow> Rows, int UnknownUsers, int UnmappedValues);

/// <summary>The cut-over decision for one entity row: whether it applies, the status it gets, whether an instance step runs, and the report line (null when nothing is reported).</summary>
public sealed record EntityDecision(bool Applies, string? Status, bool InstanceStep, string? Report);

/// <summary>
/// SCRUM-1250 (E9): one strict case of the cut-over, <c>{ "value": "PendingSeniorApproval", "stage": "SeniorApproval", "open": [ "SystemAdmin" ], "status": "senior-sys-left" }</c>: the row's stored
/// status value as the table holds it (<see cref="AnyValue"/> when <c>value</c> is left out; JSON null is a stored NULL), the stage of its running instance (the <c>legacy.stages</c> key, else the
/// stage name; <see cref="AnyStage"/> when <c>stage</c> is left out; JSON null is no running instance), the roles of that stage's open lines (<c>AssignedToRole</c> as stored, in any order, one entry
/// per line; an entry ending in <c>*</c> matches by prefix, as <c>Discipline:*</c>; null when <c>open</c> is left out), and the flow status the row gets.
/// </summary>
public sealed record EntityCase(string? Value, bool AnyValue, string? Stage, bool AnyStage, IReadOnlyList<string>? Open, string Status)
{
    /// <summary>Whether the case holds for a row: its stored value, the stage of its running instance (null for none) and the roles of that stage's open lines.</summary>
    public bool Matches(string? stored, string? stage, IReadOnlyList<string?> open)
    {
        if (!AnyValue && !string.Equals(Value, stored, StringComparison.Ordinal)) return false;
        if (!AnyStage && !string.Equals(Stage, stage, StringComparison.Ordinal)) return false;
        if (Open is null) return true;
        if (Open.Count != open.Count) return false;
        var left = open.Select(o => o ?? "").ToList();
        foreach (var expected in Open)
        {
            var at = left.FindIndex(actual => expected.EndsWith('*') ? actual.StartsWith(expected[..^1], StringComparison.Ordinal) : string.Equals(expected, actual, StringComparison.Ordinal));
            if (at < 0) return false;
            left.RemoveAt(at);
        }
        return true;
    }
}

/// <summary>
/// SCRUM-1069: <c>"unstarted": { "initiator": "requester", "otherwise": "blocked", "set": { "reason": "LegacyRoute" } }</c>: a row that stands on a status with a responsible but has no running
/// instance to take a task from enters that status as a move does (its responsible is resolved, a status that is not needed is skipped), with the employee in <c>initiator</c> as the one who
/// started it. When nobody can take the step the row gets the status <c>otherwise</c> and the texts (or null) of <c>set</c>.
/// </summary>
public sealed record EntityUnstarted(string? Initiator, string Otherwise, IReadOnlyDictionary<string, string?> Set);

/// <summary>A parsed EF <c>legacy</c> block.</summary>
public sealed record EntityFlowLegacy(string Entity, string? BusinessObjectType, string? Workflow, IReadOnlyDictionary<string, string> Values,
    IReadOnlyDictionary<string, string> Stages, IReadOnlyList<EntityHistoryMap> Histories)
{
    /// <summary>Only an entity that runs on WorkflowPlatform has an instance (and an open task) to carry over.</summary>
    public bool HasInstanceStep => BusinessObjectType is not null;

    /// <summary>
    /// SCRUM-1250 (E9): the strict cases (<see cref="EntityCase"/>); when there are any, they alone decide each row (the first that holds wins), and a row none holds for stops the whole cut-over of
    /// the model: it is rolled back, reported, and run again at the next start.
    /// </summary>
    public IReadOnlyList<EntityCase> Cases { get; init; } = [];

    /// <summary>SCRUM-1069: how a row without a running instance is taken up; null: its status is mapped and nothing else.</summary>
    public EntityUnstarted? Unstarted { get; init; }
}

public static class EntityFlowCutover
{
    private const string Root = "/legacy";

    /// <summary>True for a <c>legacy</c> block with <c>entity</c>: an EF entity flow, checked and cut over here and skipped by C2.</summary>
    public static bool IsEntityBlock(JsonNode? legacy) => legacy is JsonObject o && o["entity"] is not null;

    /// <summary>The EF block, or null for a block without <c>entity</c> (a record workflow, C2's).</summary>
    public static EntityFlowLegacy? Parse(JsonNode? legacy)
    {
        if (!IsEntityBlock(legacy)) return null;
        var o = (JsonObject)legacy!;
        var histories = new List<EntityHistoryMap>();
        if (o["histories"] is JsonArray list)
            foreach (var h in list.OfType<JsonObject>())
                histories.Add(new EntityHistoryMap(Text(h, "table") ?? "", Text(h, "key") ?? "", Text(h, "from"), Text(h, "to") ?? "", Text(h, "by"), Text(h, "at") ?? "", Text(h, "comment")));
        return new EntityFlowLegacy(Text(o, "entity") ?? "", Text(o, "businessObjectType"), Text(o, "workflow"), Map(o["values"]), Map(o["stages"]), histories) { Cases = CasesOf(o["cases"]), Unstarted = UnstartedOf(o["unstarted"]) };
    }

    private static EntityUnstarted? UnstartedOf(JsonNode? node)
        => node is JsonObject o && Slug(o["otherwise"]) is { } otherwise
            ? new EntityUnstarted(Slug(o["initiator"]), otherwise, (o["set"] as JsonObject ?? []).ToDictionary(p => p.Key, p => p.Value is JsonValue v && v.TryGetValue<string>(out var text) ? text : null, StringComparer.Ordinal))
            : null;

    /// <summary>SCRUM-1069: whether the row is taken up by <see cref="EntityFlowLegacy.Unstarted"/>: no running instance, a mapped status, and that status waits for a responsible.</summary>
    public static bool TakesUp(EntityFlowLegacy legacy, ModelFlow flow, EntityDecision decision, bool running)
        => legacy.Unstarted is not null && !running && decision is { Applies: true, Report: null, Status: { } status } && flow.Status(status) is { Final: false, Responsible: true };

    /// <summary>SCRUM-1250 (E9): the cases of a block, in order; an entry without a status is left out (the keyed check refuses it).</summary>
    private static IReadOnlyList<EntityCase> CasesOf(JsonNode? node)
        => (node as JsonArray ?? []).OfType<JsonObject>()
            .Where(c => Slug(c["status"]) is not null)
            .Select(c => new EntityCase(Text(c, "value"), !c.ContainsKey("value"), Text(c, "stage"), !c.ContainsKey("stage"),
                c["open"] is JsonArray open ? open.Select(r => r is JsonValue v && v.TryGetValue<string>(out var role) ? role : "").ToList() : null, Slug(c["status"])!))
            .ToList();

    /// <summary>SCRUM-1250 (E9): the first case that holds for a row (its stored value, its running instance's stage or null, the roles of that stage's open lines); null when none does.</summary>
    public static EntityCase? CaseOf(EntityFlowLegacy legacy, string? stored, string? stage, IReadOnlyList<string?> open)
        => legacy.Cases.FirstOrDefault(c => c.Matches(stored, stage, open));

    /// <summary>The flow status of a stored value, through the explicit <c>values</c> map (ordinal: the case mapping is explicit). Unmapped: the stored value, unchanged.</summary>
    public static EntityValue ValueOf(EntityFlowLegacy legacy, string stored)
        => legacy.Values.TryGetValue(stored, out var slug) ? new EntityValue(stored, slug, true) : new EntityValue(stored, stored, false);

    /// <summary>
    /// The column decides first. An instance of another business-object type is left alone. An unmapped value is reported and left unchanged. When the instance's stage disagrees with the
    /// mapped status, the row is reported and the column wins; the instance then only supplies the open task (<see cref="EntityDecision.InstanceStep"/>).
    /// </summary>
    public static EntityDecision Decide(EntityFlowLegacy legacy, string? stored, string? instanceType, string? instanceStage)
    {
        if (instanceType is not null && !string.Equals(instanceType, legacy.BusinessObjectType, StringComparison.Ordinal))
            return new EntityDecision(false, null, false, null);
        var instanceStep = legacy.HasInstanceStep && instanceType is not null;
        if (stored is null) return new EntityDecision(true, null, instanceStep, $"{legacy.Entity}: the status column is empty; left unchanged.");
        var value = ValueOf(legacy, stored);
        if (!value.Mapped) return new EntityDecision(true, stored, instanceStep, $"{legacy.Entity}: the stored value '{stored}' is not in legacy.values; left unchanged.");
        string? report = null;
        if (instanceStep && instanceStage is not null)
        {
            if (!legacy.Stages.TryGetValue(instanceStage, out var stageStatus))
                report = $"{legacy.Entity}: the instance stage '{instanceStage}' is not in legacy.stages; the column '{stored}' ({value.Status}) wins.";
            else if (!string.Equals(stageStatus, value.Status, StringComparison.Ordinal))
                report = $"{legacy.Entity}: the instance stage '{instanceStage}' ({stageStatus}) disagrees with the column '{stored}' ({value.Status}); the column wins.";
        }
        return new EntityDecision(true, value.Status, instanceStep, report);
    }

    /// <summary>
    /// The rows of one <c>*StatusHistory</c> table as <c>legacy: true</c> history rows, merged with the existing rows in time order (stable, not de-duplicated: G13). Statuses map through
    /// <c>values</c> (unmapped ones are kept and counted); <c>by</c> is an employee id, looked up to a user name like C2's <c>employee</c> (unknown ones are counted).
    /// </summary>
    public static EntityHistoryResult HistoryOf(EntityFlowLegacy legacy, EntityHistoryMap map, IEnumerable<IReadOnlyDictionary<string, object?>> rows,
        IEnumerable<EntityHistoryRow> existing, Func<object?, string?> userOf)
    {
        int unknownUsers = 0, unmapped = 0;
        string? Status(object? raw)
        {
            var text = Convert.ToString(raw, CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(text)) return null;
            var value = ValueOf(legacy, text);
            if (!value.Mapped) unmapped++;
            return value.Status;
        }
        var merged = new List<EntityHistoryRow>(existing);
        foreach (var row in rows)
        {
            string? by = null;
            if (map.By is not null && Cell(row, map.By) is { } id)
            {
                by = userOf(id);
                if (by is null) unknownUsers++;
            }
            var comment = map.Comment is not null && Cell(row, map.Comment) is { } note ? Convert.ToString(note, CultureInfo.InvariantCulture) : null;
            merged.Add(new EntityHistoryRow(Convert.ToString(Cell(row, map.Key), CultureInfo.InvariantCulture) ?? "", map.From is null ? null : Status(Cell(row, map.From)),
                Status(Cell(row, map.To)) ?? "", by, Time(Cell(row, map.At)), comment, Legacy: true)
            {
                Employee = map.By is null ? null : ModelFlowActors.Employee(Cell(row, map.By)),
                Action = Convert.ToString(Cell(row, map.To), CultureInfo.InvariantCulture),
            });
        }
        return new EntityHistoryResult(merged.OrderBy(r => r.At).ToList(), unknownUsers, unmapped);
    }

    /// <summary>
    /// The keyed check of an EF block against the statuses of the flow it names. A block without <c>entity</c> is not checked here (C2's), unless it has <c>businessObjectType</c>, which needs
    /// <c>entity</c>. No four ends are demanded: the column is the truth (G12).
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> Check(JsonNode? legacy, IReadOnlyCollection<string> flowStatuses)
    {
        var errors = new List<DefinitionFieldError>();
        if (legacy is not JsonObject o) return errors;
        var hasType = o["businessObjectType"] is not null;
        if (!IsEntityBlock(o))
        {
            if (hasType) errors.Add(Error(Root + "/entity", "required", "Def_Err_Required", "legacy.businessObjectType needs legacy.entity, the adopted entity whose status column is cut over."));
            return errors;
        }
        if (string.IsNullOrWhiteSpace(Text(o, "entity"))) errors.Add(Error(Root + "/entity", "required", "Def_Err_Required", "legacy.entity is a non-empty entity name."));
        if (hasType && string.IsNullOrWhiteSpace(Text(o, "businessObjectType")))
            errors.Add(Error(Root + "/businessObjectType", "wrong-type", "Def_Err_Type", "legacy.businessObjectType is a non-empty string."));
        if (!hasType && (o["stages"] is not null || o["workflow"] is not null))
            errors.Add(Error(Root + "/businessObjectType", "required", "Def_Err_Required", "legacy.stages and legacy.workflow need legacy.businessObjectType: only an entity on WorkflowPlatform has an instance."));

        var flow = new HashSet<string>(flowStatuses, StringComparer.Ordinal);
        var hasCases = o["cases"] is JsonArray;
        if (o["values"] is not JsonObject values)
        {
            if (!hasCases) errors.Add(Error(Root + "/values", "required", "Def_Err_Required", "legacy.values maps every stored value of the status column to a flow status."));
        }
        else
        {
            var covered = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (stored, node) in values)
            {
                var at = Root + "/values/" + JsonPointer.Escape(stored);
                if (Slug(node) is not { } slug) { errors.Add(Error(at, "wrong-type", "Def_Err_Type", $"legacy.values '{stored}' maps to a status slug.")); continue; }
                covered.Add(slug);
                if (!flow.Contains(slug)) errors.Add(Error(at, "unknown-status", "Def_Err_UnknownStatus", $"legacy.values '{stored}' maps to '{slug}', which is not a status of the flow."));
            }
            if (!hasCases)   // SCRUM-1250 (E9): with cases, they decide every row strictly, so a status no stored value names is no gap
                foreach (var status in flowStatuses.Where(s => !covered.Contains(s)))
                    errors.Add(Error(Root + "/values", "uncovered-status", "Def_Err_UncoveredStatus", $"No stored value maps to the flow status '{status}'."));
        }
        CheckCases(o, flow, hasType, errors);
        CheckUnstarted(o["unstarted"], flow, errors);

        if (o["stages"] is JsonObject stages)
        {
            foreach (var (stage, node) in stages)
                if (Slug(node) is not { } slug || !flow.Contains(slug))
                    errors.Add(Error(Root + "/stages/" + JsonPointer.Escape(stage), "unknown-status", "Def_Err_UnknownStatus", $"legacy.stages '{stage}' maps to a status that is not in the flow."));
        }
        else if (o["stages"] is not null) errors.Add(Error(Root + "/stages", "wrong-type", "Def_Err_Type", "legacy.stages is an object: old stage to flow status."));

        if (o["histories"] is JsonArray histories)
        {
            for (var i = 0; i < histories.Count; i++)
            {
                var at = Root + "/histories/" + i.ToString(CultureInfo.InvariantCulture);
                if (histories[i] is not JsonObject h) { errors.Add(Error(at, "wrong-type", "Def_Err_Type", "A legacy.histories entry is an object.")); continue; }
                foreach (var name in new[] { "table", "key", "to", "at" })
                    if (string.IsNullOrWhiteSpace(Text(h, name))) errors.Add(Error(at + "/" + name, "required", "Def_Err_Required", $"A legacy.histories entry names its '{name}' column."));
                foreach (var name in new[] { "from", "by", "comment" })
                    if (h[name] is not null && string.IsNullOrWhiteSpace(Text(h, name))) errors.Add(Error(at + "/" + name, "wrong-type", "Def_Err_Type", $"'{name}' is a column name."));
            }
        }
        else if (o["histories"] is not null) errors.Add(Error(Root + "/histories", "wrong-type", "Def_Err_Type", "legacy.histories is a list."));
        return errors;
    }

    /// <summary>SCRUM-1069: unstarted names a status of the flow in <c>otherwise</c>, optionally the field of the initiator, and the texts or nulls to set.</summary>
    private static void CheckUnstarted(JsonNode? node, IReadOnlySet<string> flow, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject o) { errors.Add(Error(Root + "/unstarted", "wrong-type", "Def_Err_Type", "legacy.unstarted is { initiator, otherwise, set }.")); return; }
        foreach (var (name, _) in o)
            if (name is not ("initiator" or "otherwise" or "set")) errors.Add(Error(Root + "/unstarted/" + JsonPointer.Escape(name), "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a property of legacy.unstarted."));
        if (Slug(o["otherwise"]) is not { } otherwise || !flow.Contains(otherwise)) errors.Add(Error(Root + "/unstarted/otherwise", "unknown-status", "Def_Err_UnknownStatus", "otherwise is the flow status of a row whose step nobody can take."));
        if (o["initiator"] is { } initiator && !RecordSql.IsName(Slug(initiator))) errors.Add(Error(Root + "/unstarted/initiator", "invalid-name", "Def_Err_Key", "initiator is the field that holds the employee who started the record."));
        if (o["set"] is { } set && !(set is JsonObject map && map.All(p => RecordSql.IsName(p.Key) && (p.Value is null || p.Value is JsonValue v && v.TryGetValue<string>(out _)))))
            errors.Add(Error(Root + "/unstarted/set", "wrong-type", "Def_Err_Type", "set maps fields of the record to a text or null."));
    }

    /// <summary>SCRUM-1250 (E9): each case is an object with a flow <c>status</c>, an optional text (or null) <c>value</c> and <c>stage</c>, and an optional list of role texts <c>open</c>.</summary>
    private static void CheckCases(JsonObject o, IReadOnlySet<string> flow, bool hasType, List<DefinitionFieldError> errors)
    {
        if (o["cases"] is null) return;
        if (o["cases"] is not JsonArray cases) { errors.Add(Error(Root + "/cases", "wrong-type", "Def_Err_Type", "legacy.cases is a list of { value, stage, open, status }.")); return; }
        if (cases.Count == 0) errors.Add(Error(Root + "/cases", "required", "Def_Err_Required", "legacy.cases lists at least one case."));
        for (var i = 0; i < cases.Count; i++)
        {
            var at = Root + "/cases/" + i.ToString(CultureInfo.InvariantCulture);
            if (cases[i] is not JsonObject c) { errors.Add(Error(at, "wrong-type", "Def_Err_Type", "A case is an object.")); continue; }
            foreach (var (name, _) in c)
                if (name is not ("value" or "stage" or "open" or "status")) errors.Add(Error(at + "/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a property of a case."));
            if (Slug(c["status"]) is not { } status || !flow.Contains(status))
                errors.Add(Error(at + "/status", "unknown-status", "Def_Err_UnknownStatus", "A case names the flow status the row gets."));
            foreach (var name in new[] { "value", "stage" })
                if (c[name] is not null && Text(c, name) is null) errors.Add(Error(at + "/" + name, "wrong-type", "Def_Err_Type", $"'{name}' is a text, or null."));
            if (c.ContainsKey("stage") && !hasType)
                errors.Add(Error(at + "/stage", "required", "Def_Err_Required", "A case with stage needs legacy.businessObjectType: only an entity on WorkflowPlatform has an instance."));
            if (c["open"] is { } open && !(open is JsonArray roles && roles.All(r => r is JsonValue rv && rv.TryGetValue<string>(out var role) && role.Length > 0)))
                errors.Add(Error(at + "/open", "wrong-type", "Def_Err_Type", "open lists the roles of the open lines, one text per line."));
        }
    }

    private static DefinitionFieldError Error(string pointer, string code, string key, string message) => new(pointer, code, key, message);

    private static string? Text(JsonObject o, string name)
        => o[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static string? Slug(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    private static IReadOnlyDictionary<string, string> Map(JsonNode? node)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (node is JsonObject o)
            foreach (var (k, v) in o)
                if (Slug(v) is { } s) map[k] = s;
        return map;
    }

    private static object? Cell(IReadOnlyDictionary<string, object?> row, string column) => row.TryGetValue(column, out var v) && v is not DBNull ? v : null;

    /// <summary>The <c>legacy.stages</c> key of an old stage row: its <c>BusinessStatus</c> when that is a key, else its <c>Name</c> (C2's match, as the shipper's own Diff matches stages).</summary>
    public static string StageKey(EntityFlowLegacy legacy, string? businessStatus, string name)
        => businessStatus is not null && legacy.Stages.ContainsKey(businessStatus) ? businessStatus : name;

    /// <summary>The transition of <paramref name="flow"/> from <paramref name="from"/> to <paramref name="to"/> when exactly one exists (C2's Map 2 rule); else null.</summary>
    public static string? TransitionOf(ModelFlow flow, string? from, string? to)
    {
        if (from is null || to is null) return null;
        var matches = flow.Transitions.Where(t => t.To == to && t.From.Contains(from, StringComparer.Ordinal)).Take(2).ToList();
        return matches.Count == 1 ? matches[0].Slug : null;
    }

    /// <summary>
    /// A <c>*StatusHistory</c> row (already mapped by <see cref="HistoryOf"/>) as a model history row: carried over (<c>legacy</c>, so never a start row), with the flow's transition when exactly one
    /// matches, and the old stored value as its action name.
    /// </summary>
    public static EntityHistoryInsert FromStatusHistory(ModelFlow flow, int record, EntityHistoryRow row)
        => new(record, TransitionOf(flow, row.From, row.To), row.From, row.To, row.Comment, null, row.By, row.Employee, Legacy: true, Cap(row.Action, 60), row.At);

    /// <summary>
    /// A <c>WorkflowHistory</c> row of an old instance as a model history row, through C2's Map 2 (<see cref="ModelFlowCutover.HistoryRow"/>, one rule for both cut-overs): the stages map through
    /// <c>legacy.stages</c> (<paramref name="stageKeys"/>: stage id to its <see cref="StageKey"/>); only a Start row is a start row (the initiator as its employee), every other row keeps its old
    /// action and is legacy. An EF block has no ends, so a row with no next stage has no <c>to</c>.
    /// </summary>
    public static EntityHistoryInsert InstanceHistory(ModelFlow flow, EntityFlowLegacy legacy, PEMS.WorkflowPlatform.Entities.WorkflowHistory h, PEMS.WorkflowPlatform.Entities.WorkflowInstance owner,
        IReadOnlyDictionary<int, string> stageKeys, IReadOnlyDictionary<int, string> userNames)
    {
        var row = ModelFlowCutover.HistoryRow(h, owner, stageKeys, new CutoverLegacy(legacy.Workflow ?? "", legacy.BusinessObjectType ?? legacy.Entity, legacy.Stages, null, null, null, null), flow, userNames);
        return new(owner.BusinessObjectId, row.Transition, row.From, row.To, row.Comment, row.Role, row.CreatedBy, row.Employee, row.Legacy, Cap(row.Action, 60), row.CreatedAtUtc);
    }

    /// <summary>
    /// The open task of a running instance whose stage agrees with the column: entered at its earliest pending assignment, with the resolution snapshot of that stage and every candidate row
    /// unchanged (never resolved again, as the old engine never re-resolves an open request). Null when nothing is pending.
    /// </summary>
    public static CarriedTask? Carry(IReadOnlyList<PendingStage> pending)
    {
        if (pending.Count == 0) return null;
        var first = pending.OrderBy(p => p.Assigned).First();
        return new CarriedTask(Time(first.Assigned), first.State, first.Details, pending.SelectMany(p => p.Candidates).ToList());
    }

    /// <summary>
    /// SCRUM-1250 (E9, E8): the votes a carried task of a vote status starts with, from every line of the old parallel stage: a line of a role is the participant <c>role:{role}</c>, a line of
    /// one employee <c>employee:{id}</c> (a line with neither is left out); a pending line is a pending vote, a decided one keeps its decision (a reject stays a reject, anything else approves,
    /// as a comment counts as an approval in the old outcome) and its time. Who decided is not known from the line, so a carried decided vote blocks nobody from the votes still open.
    /// </summary>
    public static IReadOnlyList<CarriedVote> Votes(IEnumerable<OldLine> lines, string? legacyRole = null)
        => lines.Select(l => (Line: l, Participant: !string.IsNullOrWhiteSpace(l.Role) && EachValue(legacyRole, l.Role) is { } each ? FlowVoteEach.Prefix + each   // SCRUM-1250 (G1): a line of a voter group
            : !string.IsNullOrWhiteSpace(l.Role) ? "role:" + l.Role : l.Employee is { } e ? "employee:" + e.ToString(CultureInfo.InvariantCulture) : null))
            .Where(x => x.Participant is not null)
            .Select(x => x.Line.Status == "Pending"
                ? new CarriedVote(x.Participant!, "Pending", null)
                : new CarriedVote(x.Participant!, (x.Line.Decision ?? x.Line.Status).StartsWith("Reject", StringComparison.OrdinalIgnoreCase) ? "Reject" : "Approve", x.Line.ActionDate))
            .ToList();

    /// <summary>SCRUM-1250 (G1): the value of an old line's role by the <c>legacyRole</c> pattern (<c>Discipline:{value}</c>); null when there is no pattern or the role does not fit it.</summary>
    public static string? EachValue(string? legacyRole, string? role)
    {
        if (legacyRole is null || role is null || legacyRole.IndexOf("{value}", StringComparison.Ordinal) is not (>= 0 and var at)) return null;
        var (before, after) = (legacyRole[..at], legacyRole[(at + 7)..]);
        return role.Length > before.Length + after.Length && role.StartsWith(before, StringComparison.Ordinal) && role.EndsWith(after, StringComparison.Ordinal) ? role[before.Length..^after.Length] : null;
    }

    private static string? Cap(string? text, int max) => text is { } t && t.Length > max ? t[..max] : text;

    /// <summary>
    /// The select of one <c>legacy.histories</c> table, with the columns in the order key, from, to, by, at, comment (a column not named reads null). The table and its columns are found in the
    /// EF model (the table name and the column names EF maps), never taken as free text; a table or column EF does not map is the problem, and there is no select.
    /// </summary>
    public static (string? Sql, string? Problem) HistorySelect(IModel model, EntityHistoryMap map)
    {
        var type = model.GetEntityTypes().FirstOrDefault(t => string.Equals(t.GetTableName(), map.Table, StringComparison.Ordinal));
        if (type is null) return (null, $"legacy.histories: '{map.Table}' is not a table of the EF model.");
        var store = StoreObjectIdentifier.Table(map.Table, type.GetSchema());
        var columns = type.GetProperties().Select(p => p.GetColumnName(store)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var missing = new[] { map.Key, map.From, map.To, map.By, map.At, map.Comment }.OfType<string>().Where(c => !columns.Contains(c)).ToList();
        if (missing.Count > 0) return (null, $"legacy.histories: {map.Table} has no column {string.Join(", ", missing.Select(c => "'" + c + "'"))}.");
        static string Col(string? c) => c is null ? "NULL" : "[" + c.Replace("]", "]]") + "]";
        return ($"SELECT {Col(map.Key)}, {Col(map.From)}, {Col(map.To)}, {Col(map.By)}, {Col(map.At)}, {Col(map.Comment)} FROM {Col(type.GetSchema() ?? "dbo")}.{Col(map.Table)}", null);
    }

    /// <summary>A stored time as UTC: a value read from SQL Server (no kind) is the server's local time, as the services wrote it (<c>DateTime.Now</c>); the model history shows UTC.</summary>
    internal static DateTime Time(object? raw) => raw switch
    {
        DateTime { Kind: DateTimeKind.Utc } d => d,
        DateTime d => DateTime.SpecifyKind(d, DateTimeKind.Local).ToUniversalTime(),
        DateTimeOffset o => o.UtcDateTime,
        null => DateTime.MinValue,
        _ => Time(Convert.ToDateTime(raw, CultureInfo.InvariantCulture)),
    };
}

/// <summary>
/// SCRUM-1300 (E2-IC1b): the keyed check of a model flow's EF <c>legacy</c> block (one with <c>entity</c>), run on validate and publish with the other checks of kind <c>workflow</c>. A block
/// without <c>entity</c> is C2's (its four ends), except one with <c>businessObjectType</c>, which needs <c>entity</c> and is refused here. The flow's own statuses are those of its payload.
/// </summary>
public sealed class EntityFlowCheck : IDefinitionKeyedCheck
{
    public string Kind => SlugKinds.Workflow;

    public Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(payloadJson) as JsonObject; }
        catch (System.Text.Json.JsonException) { return Task.FromResult<IReadOnlyList<DefinitionFieldError>>([]); }
        if (root?["legacy"] is not JsonObject legacy || !SlugWorkflowShape.IsSlugShape(root)) return Task.FromResult<IReadOnlyList<DefinitionFieldError>>([]);
        var statuses = (root["statuses"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(s => s["slug"] is JsonValue v && v.TryGetValue<string>(out var slug) ? slug : null).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        return Task.FromResult(EntityFlowCutover.Check(legacy, statuses));
    }
}

/// <summary>
/// SCRUM-1300 (E2-IC1b): the cut-over of the EF entity flows, once per model whose published flow has an EF <c>legacy</c> block, at start after the module-data appliers (the admin tables exist then).
/// In one transaction per model: the status column is mapped through <c>legacy.values</c> (the column decides first; an unmapped value or a disagreeing instance is reported and the column wins);
/// an agreeing running instance carries its open task and candidates over unchanged; the old instance history (Map 2) and every <c>legacy.histories</c> table become model history rows, merged in
/// time order and not de-duplicated; the running instances of that business-object type are closed as <c>Migrated</c>; a ledger row makes it run once. SQL Server only: an in-memory world skips it.
/// </summary>
public static class EntityFlowCutoverRun
{
    /// <summary>The ledger change of a model's cut-over, and the actor of the rows it writes.</summary>
    public const string Change = "entity-cutover";

    public const string DoneSelect = """
        SELECT COUNT(*) FROM [admin].[schema-ledger] WHERE [module] = @p0 AND [model] = @p1 AND [change] = @p2;
        """;

    /// <summary>A carried-over history row keeps its own time, its legacy mark and its old action name.</summary>
    public const string HistoryInsert = """
        INSERT INTO [admin].[workflow-history] ([module], [model], [record], [transition], [from-status], [to-status], [comment], [role], [created-by], [employee], [legacy], [action], [created-at])
        VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12);
        """;

    /// <summary>A carried-over task keeps the time its stage was entered.</summary>
    public const string TaskInsert = """
        INSERT INTO [admin].[workflow-task] ([module], [model], [record], [status], [entered-at], [state], [details], [created-by]) OUTPUT INSERTED.[id] VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7);
        """;

    /// <summary>SCRUM-1250 (E9): a carried vote of a vote status, with its decision and time as the old line holds them.</summary>
    public const string VoteCarry = """
        INSERT INTO [admin].[workflow-vote] ([task], [module], [model], [record], [status], [participant], [decision], [when], [created-by]) VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8);
        """;

    /// <summary>
    /// SCRUM-1250 (E9): a task carried into a status with a vote gets the votes of the old stage's lines (<see cref="EntityFlowCutover.Votes"/>), so its participants vote on, and a vote already
    /// given counts; a status without a vote gets none.
    /// </summary>
    private static async Task CarryVotesAsync(PEMSDbContext db, ModelFlow flow, string status, int task, int instance, int stage, string module, string model, int record, CancellationToken ct)
    {
        if (flow.Status(status)?.Vote is null) return;
        var lines = await db.WorkflowInstanceStages.AsNoTracking().Where(s => s.WorkflowInstanceId == instance && s.WorkflowStageId == stage)
            .OrderBy(s => s.WorkflowInstanceStageId).Select(s => new OldLine(s.AssignedToRole, s.AssignedToEmployeeId, s.Status, s.Decision, s.ActionDate)).ToListAsync(ct);
        foreach (var vote in EntityFlowCutover.Votes(lines, flow.Status(status)!.Vote!.Each?.LegacyRole))
            await RecordDb.ExecuteAsync(db, VoteCarry, [task, module, model, record, status, vote.Participant, vote.Decision, vote.When, Change], ct);
    }

    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        if (!db.Database.IsSqlServer()) return [];
        var store = services.GetRequiredService<IDefinitionStore>();
        var registry = new RecordTypeRegistry(store);
        var problems = new List<string>();
        foreach (var published in await store.ListPublishedAsync(SlugKinds.Workflow, "core", ct))
        {
            JsonObject? root;
            try { root = JsonNode.Parse(published.PayloadJson) as JsonObject; } catch (System.Text.Json.JsonException) { continue; }
            if (EntityFlowCutover.Parse(root?["legacy"]) is not { } legacy) continue;
            if (ModelFlow.Parse(published.Key, published.PayloadJson) is not { } flow || await registry.GetAsync(published.Key, ct) is not { } type || ModelFlow.StatusField(type) is null)
            {
                problems.Add($"{published.Key}: the flow, its model or the model's status field is not published; the entity cut-over waits.");
                continue;
            }
            if (type.Adopt is not null && ModelAdoptions.TableOf(type.Key) is null)
            {
                problems.Add($"{type.Key}: the adopted table is not resolved (see the adoption problems); the entity cut-over waits.");
                continue;
            }
            RecordSql.IsModelKey(type.Key, out var module, out var model);
            try
            {
                if (Convert.ToInt32(await RecordDb.ScalarAsync(db, DoneSelect, [module, model, Change], ct), CultureInfo.InvariantCulture) > 0) continue;
            }
            catch (SqlException e) when (ModelFlowActors.NotMadeYet(e.Number)) { return problems; }   // the admin tables are not made yet: the next start runs it

            // one transaction per model, inside the context's execution strategy (a retry runs the whole body again, after the rollback)
            var report = new List<string>();
            var held = false;
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                (report, held) = await CutOverAsync(services, db, type, flow, legacy, ct);
                // SCRUM-1250 (E9): a row no case holds for undoes the whole cut-over of the model; nothing is written, not even the ledger row, so the next start runs it again
                if (held) { await tx.RollbackAsync(ct); return; }
                await RecordDb.ExecuteAsync(db, ModelSql.Ledger,
                    [module, model, null, Change, legacy.Entity, null, report.Count == 0 ? "applied" : "failed", report.Count == 0 ? null : string.Join(Environment.NewLine, report), Change, null], ct);
                await tx.CommitAsync(ct);
            });
            db.ChangeTracker.Clear();
            problems.AddRange(report.Select(r => $"{type.Key}: {r}"));
            if (held) problems.Add($"{type.Key}: the entity cut-over was rolled back (a row no legacy.cases entry holds for); it runs again at the next start.");
        }
        return problems;
    }

    /// <summary>SCRUM-1069: the row <paramref name="id"/> enters its status <paramref name="status"/> as a move does; a refusal (nobody can take the step) undoes only this row and gives it the status of <c>otherwise</c>.</summary>
    private static async Task TakeUpAsync(IServiceProvider services, PEMSDbContext db, RecordType type, ModelFlow flow, EntityUnstarted unstarted, int id, string status, CancellationToken ct)
    {
        if (await RecordFields.RowAsync(db, type, id, ct) is not { } row) return;
        row["id"] = id;
        var transaction = db.Database.CurrentTransaction!;
        var savepoint = "unstarted" + id.ToString(CultureInfo.InvariantCulture);
        await transaction.CreateSavepointAsync(savepoint, ct);
        var initiator = unstarted.Initiator is { } field ? ModelFlowActors.Employee(row.GetValueOrDefault(field)) : null;
        if (await ModelFlows.EnterAsync(services, db, flow, type, row, null, status, initiator, new ActionInvocation(new Dictionary<string, string?>(), "en", [], "system"), ct) is null) return;
        await transaction.RollbackToSavepointAsync(savepoint, ct);
        foreach (var (name, value) in unstarted.Set.Append(KeyValuePair.Create(ModelFlow.StatusField(type)!.Name, (string?)unstarted.Otherwise)))
        {
            if (RecordFields.Of(type, name) is null) continue;
            var (column, stored) = ModelAdoptions.WriteColumn(type, name, value);
            await RecordDb.ExecuteAsync(db, $"UPDATE {RecordSql.Quoted(type.Key)} SET {column} = @p0 WHERE {RecordSql.Sys(type, "id")} = @p1;", [stored, id], ct);
        }
    }

    private static async Task<(List<string> Report, bool Held)> CutOverAsync(IServiceProvider services, PEMSDbContext db, RecordType type, ModelFlow flow, EntityFlowLegacy legacy, CancellationToken ct)
    {
        var report = new List<string>();
        var held = false;
        RecordSql.IsModelKey(type.Key, out var module, out var model);
        var statusColumn = RecordSql.Column(type, ModelFlow.StatusField(type)!.Name);
        // SCRUM-1250 (E9): the cases read the stored value as the table holds it (the raw column, before an adopted model's value map)
        var rawColumn = ModelAdoptions.WriteColumn(type, ModelFlow.StatusField(type)!.Name, null).Column;
        var rows = await RecordDb.RowsAsync(db, $"SELECT {RecordSql.Sys(type, "id")}, {statusColumn}, {rawColumn} FROM {RecordSql.Quoted(type.Key)};", [], ["id", "status", "raw"], ct);
        var userNames = (await db.Users.AsNoTracking().Where(u => u.EmployeeId != null && u.UserName != null).Select(u => new { Employee = u.EmployeeId!.Value, u.UserName }).ToListAsync(ct))
            .GroupBy(u => u.Employee).ToDictionary(g => g.Key, g => g.First().UserName!);
        string? UserOf(object? employee) => ModelFlowActors.Employee(employee) is { } e && userNames.TryGetValue(e, out var name) ? name : null;

        // the old instances of this business-object type only (an entity with no platform flow has none); the newest one of a record supplies its open task
        var instances = legacy.HasInstanceStep
            ? await db.WorkflowInstances.Where(i => i.BusinessObjectType == legacy.BusinessObjectType).Include(i => i.CurrentStage).ToListAsync(ct)
            : new List<PEMS.WorkflowPlatform.Entities.WorkflowInstance>();
        var newest = instances.GroupBy(i => i.BusinessObjectId).ToDictionary(g => g.Key, g => g.OrderByDescending(i => i.WorkflowInstanceId).First());
        var history = new Dictionary<int, List<EntityHistoryInsert>>();
        void Add(EntityHistoryInsert row) { if (!history.TryGetValue(row.Record, out var list)) history[row.Record] = list = []; list.Add(row); }

        foreach (var row in rows)
        {
            if (ModelFlowActors.Employee(row.GetValueOrDefault("id")) is not { } id) continue;
            var stored = row.GetValueOrDefault("status") as string;
            newest.TryGetValue(id, out var instance);
            var running = instance is { Status: "Running" };
            var stage = running && instance!.CurrentStage is { } current ? EntityFlowCutover.StageKey(legacy, current.BusinessStatus, current.Name) : null;
            if (legacy.Cases.Count > 0)
            {
                // SCRUM-1250 (E9): strict: the first case that holds decides; none holds is an unknown combination, which holds the whole cut-over back
                var raw = row.GetValueOrDefault("raw") is { } rawValue ? Convert.ToString(rawValue, CultureInfo.InvariantCulture) : null;
                var lines = running && instance!.CurrentStageId is { } openStage
                    ? await db.WorkflowInstanceStages.AsNoTracking().Include(s => s.Candidates)
                        .Where(s => s.WorkflowInstanceId == instance.WorkflowInstanceId && s.WorkflowStageId == openStage && s.Status == "Pending").ToListAsync(ct)
                    : new List<PEMS.WorkflowPlatform.Entities.WorkflowInstanceStage>();
                if (EntityFlowCutover.CaseOf(legacy, raw, stage, lines.Select(l => l.AssignedToRole).ToList()) is not { } matched)
                {
                    held = true;
                    report.Add($"{id}: no legacy.cases entry holds for the value '{raw}', the stage '{stage ?? "(no running instance)"}' and the open lines [{string.Join(", ", lines.Select(l => l.AssignedToRole))}].");
                    continue;
                }
                if (!string.Equals(matched.Status, stored, StringComparison.Ordinal))
                {
                    var (caseColumn, caseValue) = ModelAdoptions.WriteColumn(type, ModelFlow.StatusField(type)!.Name, matched.Status);
                    await RecordDb.ExecuteAsync(db, $"UPDATE {RecordSql.Quoted(type.Key)} SET {caseColumn} = @p0 WHERE {RecordSql.Sys(type, "id")} = @p1;", [caseValue, id], ct);
                }
                // the open lines become the open task of the status the case names (a final status has none)
                if (lines.Count > 0 && flow.Status(matched.Status) is { Final: false }
                    && EntityFlowCutover.Carry(lines.Select(l => new PendingStage(l.AssignedDate, l.ResolutionState, l.ResolutionDetails,
                        l.Candidates.OrderBy(c => c.WorkflowInstanceStageCandidateId).Select(c => new FlowCandidate(c.EmployeeId, c.IsSelected, c.Reason)).ToList())).ToList()) is { } carried)
                {
                    var carriedId = Convert.ToInt32(await RecordDb.ScalarAsync(db, TaskInsert, [module, model, id, matched.Status, carried.EnteredAt, carried.State, carried.Details, Change], ct), CultureInfo.InvariantCulture);
                    foreach (var candidate in carried.Candidates) await RecordDb.ExecuteAsync(db, ModelFlowActors.CandidateInsert, [carriedId, candidate.Employee, candidate.Selected, candidate.Reason, Change], ct);
                    await CarryVotesAsync(db, flow, matched.Status, carriedId, instance!.WorkflowInstanceId, instance.CurrentStageId!.Value, module, model, id, ct);   // SCRUM-1250 (E9)
                }
                continue;
            }
            var decision = EntityFlowCutover.Decide(legacy, stored, instance?.BusinessObjectType, stage);
            if (decision.Report is { } line) report.Add($"{id}: {line}");
            if (decision.Status is { } status && !string.Equals(status, stored, StringComparison.Ordinal))
            {
                var (writeColumn, writeValue) = ModelAdoptions.WriteColumn(type, ModelFlow.StatusField(type)!.Name, status);   // SCRUM-1323 (G-WA): as the table stores it
                await RecordDb.ExecuteAsync(db, $"UPDATE {RecordSql.Quoted(type.Key)} SET {writeColumn} = @p0 WHERE {RecordSql.Sys(type, "id")} = @p1;", [writeValue, id], ct);
            }

            // the open task: only from a running instance that agrees with the column (a disagreeing one would hand its candidates a status they were not resolved for)
            if (running && decision is { InstanceStep: true, Report: null, Status: { } open } && flow.Status(open) is { Final: false } && instance!.CurrentStageId is { } stageId)
            {
                var pending = await db.WorkflowInstanceStages.AsNoTracking().Include(s => s.Candidates)
                    .Where(s => s.WorkflowInstanceId == instance.WorkflowInstanceId && s.WorkflowStageId == stageId && s.Status == "Pending").ToListAsync(ct);
                if (EntityFlowCutover.Carry(pending.Select(s => new PendingStage(s.AssignedDate, s.ResolutionState, s.ResolutionDetails,
                        s.Candidates.OrderBy(c => c.WorkflowInstanceStageCandidateId).Select(c => new FlowCandidate(c.EmployeeId, c.IsSelected, c.Reason)).ToList())).ToList()) is { } task)
                {
                    var taskId = Convert.ToInt32(await RecordDb.ScalarAsync(db, TaskInsert, [module, model, id, open, task.EnteredAt, task.State, task.Details, Change], ct), CultureInfo.InvariantCulture);
                    foreach (var c in task.Candidates) await RecordDb.ExecuteAsync(db, ModelFlowActors.CandidateInsert, [taskId, c.Employee, c.Selected, c.Reason, Change], ct);
                    await CarryVotesAsync(db, flow, open, taskId, instance!.WorkflowInstanceId, stageId, module, model, id, ct);   // SCRUM-1250 (E9)
                }
            }
            if (EntityFlowCutover.TakesUp(legacy, flow, decision, running)) await TakeUpAsync(services, db, type, flow, legacy.Unstarted!, id, decision.Status!, ct);   // SCRUM-1069
        }

        // Map 2: the old instance history of this type
        if (instances.Count > 0)
        {
            var ids = instances.Select(i => i.WorkflowInstanceId).ToList();
            var steps = await db.WorkflowHistories.AsNoTracking().Where(h => ids.Contains(h.WorkflowInstanceId)).OrderBy(h => h.WorkflowHistoryId).ToListAsync(ct);
            var stageIds = steps.SelectMany(h => new[] { h.FromStageId, h.ToStageId }).OfType<int>().Distinct().ToList();
            var stageKeys = (await db.WorkflowStages.AsNoTracking().Where(s => stageIds.Contains(s.WorkflowStageId)).ToListAsync(ct))
                .ToDictionary(s => s.WorkflowStageId, s => EntityFlowCutover.StageKey(legacy, s.BusinessStatus, s.Name));
            var byId = instances.ToDictionary(i => i.WorkflowInstanceId);
            foreach (var h in steps) Add(EntityFlowCutover.InstanceHistory(flow, legacy, h, byId[h.WorkflowInstanceId], stageKeys, userNames));
        }

        // the *StatusHistory tables, through the EF model
        foreach (var map in legacy.Histories)
        {
            var (sql, problem) = EntityFlowCutover.HistorySelect(db.Model, map);
            if (sql is null) { report.Add(problem!); continue; }
            var names = new[] { map.Key, map.From ?? "", map.To, map.By ?? "", map.At, map.Comment ?? "" };
            var read = (await RecordDb.RowsAsync(db, sql, [], names.Select((n, i) => n.Length == 0 ? "#" + i.ToString(CultureInfo.InvariantCulture) : n).ToList(), ct))
                .Select(r => (IReadOnlyDictionary<string, object?>)r).ToList();
            var result = EntityFlowCutover.HistoryOf(legacy, map, read, [], UserOf);
            if (result.UnknownUsers > 0) report.Add($"{map.Table}: {result.UnknownUsers} row(s) name an employee with no user; their created-by is empty.");
            if (result.UnmappedValues > 0) report.Add($"{map.Table}: {result.UnmappedValues} status value(s) are not in legacy.values; kept as stored.");
            foreach (var r in result.Rows)
                if (int.TryParse(r.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var record)) Add(EntityFlowCutover.FromStatusHistory(flow, record, r));
        }

        // every record's carried history in time order (stable: the old order within one time), not de-duplicated (G13)
        foreach (var (record, list) in history)
            foreach (var h in list.OrderBy(x => x.At))
                await RecordDb.ExecuteAsync(db, HistoryInsert,
                    [module, model, record, h.Transition, h.From, h.To, h.Comment is { Length: > ModelFlows.MaxComment } c ? c[..ModelFlows.MaxComment] : h.Comment, h.Role, h.CreatedBy, h.Employee, h.Legacy, h.Action, h.At], ct);

        // close the running instances of this type, so MyWork (Running and Pending only) drops them in the same transaction
        foreach (var instance in instances.Where(i => i.Status == "Running"))
        {
            instance.Status = "Migrated";
            foreach (var pending in await db.WorkflowInstanceStages.Where(s => s.WorkflowInstanceId == instance.WorkflowInstanceId && s.Status == "Pending").ToListAsync(ct))
                pending.Status = "Migrated";
            db.WorkflowHistories.Add(new PEMS.WorkflowPlatform.Entities.WorkflowHistory
            {
                WorkflowInstanceId = instance.WorkflowInstanceId, FromStageId = instance.CurrentStageId, ToStageId = null, ActionType = "Migrate", Decision = "Migrate",
                Comment = "cut over to the model flow " + flow.ModelKey, ActionDate = DateTime.Now,   // the same row as C2's
            });
        }
        await db.SaveChangesAsync(ct);
        return (report, held);
    }
}

/// <summary>SCRUM-1300 (E2-IC1b): runs <see cref="EntityFlowCutoverRun"/> once at start (after the module-data appliers, which run before the host starts); problems are logged.</summary>
public sealed class EntityFlowCutoverStart(IServiceScopeFactory scopes, ILogger<EntityFlowCutoverStart> log) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        // SCRUM-1359: under the start lock, so two instances that start together never both carry a model over (the ledger row is read before the transaction)
        await using var startLock = await PEMS.Persistence.Initialization.StartLock.AcquireAsync(scope.ServiceProvider.GetRequiredService<PEMSDbContext>(),
            scope.ServiceProvider.GetService<PEMS.Persistence.Initialization.StartLockOptions>(), log, cancellationToken);
        foreach (var problem in await EntityFlowCutoverRun.ApplyAsync(scope.ServiceProvider, cancellationToken))
            log.LogWarning("Entity flow cut-over: {Problem}", problem);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
