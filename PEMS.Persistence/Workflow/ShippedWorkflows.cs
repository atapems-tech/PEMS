using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Context;
using PEMS.WorkflowPlatform.Entities;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Persistence.Workflow;

// SCRUM-517: shipped workflow content. A workflow the product ships is a document (stages with stable keys, transitions between those keys), not a C# seeder. The loader never touches what the customer runs:
// a workflow that does not exist is created and published; one that exists keeps its versions (the customer's published version stays active, running instances finish on the version they started with, versions are
// immutable); when the shipped document changed, the new structure is stored as a Draft version marked "upstream-changed" with a diff against the active version, for an administrator to review and publish.

public sealed class ShippedStage
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string? NameFa { get; set; }
    public int Order { get; set; }
    public string StageType { get; set; } = "Sequential";
    public string? ResponsibleRole { get; set; }
    public string ApprovalStrategy { get; set; } = "AllApprovalsRequired";
    public int? MinimumApprovalCount { get; set; }
    public bool IsMandatory { get; set; } = true;
    public bool IsSkippable { get; set; }
    public bool IsDelegatable { get; set; } = true;
    public bool IsEscalatable { get; set; }
    public int? TimeoutHours { get; set; }
    public string? EscalationRole { get; set; }
    public string? NotificationKey { get; set; }
    public string? Description { get; set; }
    public string? BusinessStatus { get; set; }
    public string? ResponsibilityKey { get; set; }
    public string? EntryCondition { get; set; }

    /// <summary>SCRUM-1019: the owner of the stage as data; the applier turns it into <see cref="ResponsibilityKey"/> and a platform responsibility row (left out of the hash when absent).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ShippedResponsible? Responsible { get; set; }
}

/// <summary>
/// SCRUM-1019: a stage owner a definition can declare: <c>{ "kind": "requester-manager", "level": 1 }</c> (the requester's manager, 1 = direct, up to 3) or <c>{ "kind": "record-field", "field": "receiver" }</c>
/// (the user named in a user field of the record behind the workflow). Each shape has one stable platform key (<see cref="Key"/>), so every workflow that needs it shares one responsibility row.
/// </summary>
public sealed class ShippedResponsible
{
    public const string RequesterManager = "requester-manager";
    public const string RecordField = "record-field";
    public const string RecordFieldPrefix = "record-field.";
    private static readonly System.Text.RegularExpressions.Regex FieldName = new("^[a-z][A-Za-z0-9]{0,63}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    public string Kind { get; set; } = "";
    public int? Level { get; set; }
    public string? Field { get; set; }

    /// <summary>The stable responsibility key of this shape: requester-manager-{level} or record-field.{field}.</summary>
    public string Key => Kind == RequesterManager ? $"requester-manager-{Level ?? 1}" : RecordFieldPrefix + Field;

    /// <summary>What is wrong with the shape, or null.</summary>
    public string? Problem() => Kind switch
    {
        RequesterManager => Level is null or (>= 1 and <= 3) && Field is null ? null : "A requester-manager owner has a level from 1 to 3 and no field.",
        // SCRUM-1304 (E1-B2): a model field is named by its slug (requested-by), so a slug is accepted too
        RecordField => Field is not null && (FieldName.IsMatch(Field) || PEMS.Application.Definitions.Slug.IsValid(Field)) && Level is null ? null : "A record-field owner names a field of the record (small letters and digits) and no level.",
        _ => $"responsible.kind is {RequesterManager} or {RecordField}.",
    };
}

public sealed class ShippedTransition
{
    /// <summary>Key of the stage it leaves; null = the start.</summary>
    public string? From { get; set; }
    /// <summary>Key of the stage it enters; null = the end.</summary>
    public string? To { get; set; }
    public string Action { get; set; } = "";
    public string? Condition { get; set; }
    public int Priority { get; set; }
    public string? Permission { get; set; }
    public bool ForbidInitiator { get; set; }
    public string? Label { get; set; }
    public string? LabelFa { get; set; }
}

public sealed class ShippedWorkflow
{
    public string Module { get; set; } = "";
    public string Context { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public List<ShippedStage> Stages { get; set; } = [];
    public List<ShippedTransition> Transitions { get; set; } = [];

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    /// <summary>Reads a shipped workflow document; the problems found are returned, an invalid document is never shipped.</summary>
    public static (ShippedWorkflow? Workflow, IReadOnlyList<string> Problems) Parse(string json)
    {
        ShippedWorkflow? w;
        try { w = JsonSerializer.Deserialize<ShippedWorkflow>(json, Options); }
        catch (JsonException e) { return (null, [$"The document is not valid JSON: {e.Message}"]); }
        if (w is null) return (null, ["The document is empty."]);

        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(w.Module)) problems.Add("module is required.");
        if (string.IsNullOrWhiteSpace(w.Context)) problems.Add("context is required.");
        if (string.IsNullOrWhiteSpace(w.Name)) problems.Add("name is required.");
        if (w.Stages.Count == 0) problems.Add("A workflow has at least one stage.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in w.Stages)
        {
            if (string.IsNullOrWhiteSpace(s.Key) || string.IsNullOrWhiteSpace(s.Name)) problems.Add("Every stage has a key and a name.");
            else if (!keys.Add(s.Key)) problems.Add($"The stage key '{s.Key}' is used twice.");
            // SCRUM-1019: the owner as data, or a key of a responsibility the customer configures, not both
            if (s.Responsible is { } r)
            {
                if (r.Problem() is { } problem) problems.Add($"Stage '{s.Key}': {problem}");
                if (!string.IsNullOrWhiteSpace(s.ResponsibilityKey)) problems.Add($"Stage '{s.Key}' has both responsible and responsibilityKey.");
            }
        }
        foreach (var t in w.Transitions)
        {
            if (string.IsNullOrWhiteSpace(t.Action)) problems.Add("Every transition has an action.");
            if (t.From is not null && !keys.Contains(t.From)) problems.Add($"A transition leaves the unknown stage '{t.From}'.");
            if (t.To is not null && !keys.Contains(t.To)) problems.Add($"A transition enters the unknown stage '{t.To}'.");
        }
        return (problems.Count == 0 ? w : null, problems);
    }

    /// <summary>A short fingerprint of the content: the same document always gives the same hash, any change gives another.</summary>
    public string Hash()
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(this, Options))))[..16].ToLowerInvariant();

    [JsonIgnore]
    public string Marker => "shipped:" + Hash();
}

public enum ShipOutcome
{
    /// <summary>The workflow did not exist: created, validated and published as version 1.</summary>
    Created,
    /// <summary>The shipped content was already stored (published or as an upstream draft): nothing done.</summary>
    Unchanged,
    /// <summary>The shipped content changed: stored as a draft version for review, the active version untouched.</summary>
    UpstreamStored,
    /// <summary>The shipped content changed but an administrator has a draft open: nothing stored, ship again after it is published or discarded.</summary>
    DraftOpen,
    /// <summary>SCRUM-1250 (N8): an administrator published the definition: its content is published as the next version, running instances stay on theirs.</summary>
    Published,
}

public sealed record ShipResult(ShipOutcome Outcome, IReadOnlyList<string> Changes, int? VersionId = null);

public sealed class WorkflowShipper(PEMSDbContext db, IWorkflowDefinitionService defs)
{
    public const string UpstreamNote = " upstream-changed";

    /// <summary>
    /// Ships the document as a product update: a new workflow is published, a change of a known one is stored as a draft. <paramref name="known"/>: the stored definition when the document names it
    /// otherwise (the product changed the name, SCRUM-1250 X3); without it the definition is found by module, context and name.
    /// </summary>
    public async Task<ShipResult> ShipAsync(ShippedWorkflow shipped, WorkflowActor actor, CancellationToken ct = default, WorkflowDefinition? known = null)
    {
        var definition = known ?? await db.WorkflowDefinitions.FirstOrDefaultAsync(d => d.Module == shipped.Module && d.Category == shipped.Context && d.Name == shipped.Name, ct);
        if (definition is null)
        {
            definition = await defs.CreateDefinitionAsync(shipped.Name, shipped.Context, shipped.Module, shipped.Description, actor, ct);
            return await PublishFirstAsync(definition.WorkflowDefinitionId, shipped, actor, ct);
        }

        var versions = await db.WorkflowVersions.Where(v => v.WorkflowDefinitionId == definition.WorkflowDefinitionId).ToListAsync(ct);
        if (await FailedInstallAsync(versions, shipped, ct) is { } failed)
        {
            await defs.DiscardDraftAsync(failed.WorkflowVersionId, actor, ct);
            return await PublishFirstAsync(definition.WorkflowDefinitionId, shipped, actor, ct);
        }
        if (versions.Any(v => v.ChangeSummary != null && v.ChangeSummary.StartsWith(shipped.Marker, StringComparison.Ordinal))) return new ShipResult(ShipOutcome.Unchanged, []);
        if (versions.Any(v => v.Status is "Draft" or "Validated")) return new ShipResult(ShipOutcome.DraftOpen, []);

        var active = versions.Where(v => v.Status == "Published").OrderByDescending(v => v.VersionNumber).FirstOrDefault();
        List<string> changes = active is null ? [] : (await DiffAsync(shipped, active.WorkflowVersionId, ct)).ToList();
        if (active is not null && !IsShipped(active)) changes.RemoveAll(IsPersianNameAdded);   // SCRUM-1250 (U2): only at start and only over a version the old C# seeder stored; a shipped version and a publish compare the Persian names too
        if (!string.Equals(definition.Name, shipped.Name, StringComparison.OrdinalIgnoreCase)) changes.Insert(0, $"name {definition.Name} -> {shipped.Name}");
        else if (active is not null && changes.Count == 0) return new ShipResult(ShipOutcome.Unchanged, []);   // an install made by the old C# seeder already has this structure: no review draft for nothing
        else
            // SCRUM-1250 (X3): the product did not change the workflow when a version it stored before has this very content (only the hash of the document moved); what differs is the customer's edit
            foreach (var stored in versions.Where(v => v.WorkflowVersionId != active?.WorkflowVersionId && IsShipped(v)))
                if ((await DiffAsync(shipped, stored.WorkflowVersionId, ct)).Count == 0) return new ShipResult(ShipOutcome.Unchanged, []);
        var draft = await defs.CreateDraftVersionAsync(definition.WorkflowDefinitionId, actor, shipped.Marker + UpstreamNote, ct);
        await FillAsync(draft.WorkflowVersionId, shipped, actor, ct);
        return new ShipResult(ShipOutcome.UpstreamStored, changes, draft.WorkflowVersionId);
    }

    /// <summary>
    /// SCRUM-1250 (N8): the document is the one an administrator published (or went back to), so it takes effect: when it differs from the active version it is published as the next version; running
    /// instances stay on the version they started with. An open draft with this content is the one published; an open draft the shipper stored and nobody edited is superseded (discarded, kept in the
    /// history); any other open draft is an administrator's and stops it (<see cref="ShipOutcome.DraftOpen"/>). A document the validator refuses stays an open draft and throws.
    /// </summary>
    public async Task<ShipResult> PublishAsync(ShippedWorkflow shipped, WorkflowDefinition? known, WorkflowActor publishedBy, CancellationToken ct = default)
    {
        var system = ShippedWorkflowCatalog.SystemActor;   // what the shipper writes is told from an administrator's edit by this name
        if (known is null) return await ShipAsync(shipped, system, ct);

        var versions = await db.WorkflowVersions.Where(v => v.WorkflowDefinitionId == known.WorkflowDefinitionId).ToListAsync(ct);
        var active = versions.Where(v => v.Status == WorkflowVersionStatus.Published).OrderByDescending(v => v.VersionNumber).FirstOrDefault();
        List<string> changes = active is null ? [] : (await DiffAsync(shipped, active.WorkflowVersionId, ct)).ToList();
        int? published = null;
        if (active is null || changes.Count > 0)
        {
            var next = versions.FirstOrDefault(v => WorkflowVersionStatus.IsEditable(v.Status));
            if (next is not null && (await DiffAsync(shipped, next.WorkflowVersionId, ct)).Count > 0)
            {
                var open = next.WorkflowVersionId;
                var edited = !IsShipped(next) || await db.WorkflowConfigAudits.AnyAsync(a => a.WorkflowVersionId == open && a.Action == WorkflowConfigAuditActions.DraftEdited && a.ActorName != system.Name, ct);
                if (edited) return new ShipResult(ShipOutcome.DraftOpen, changes, next.WorkflowVersionId);
                await defs.DiscardDraftAsync(next.WorkflowVersionId, system, ct);
                next = null;
            }
            if (next is null)
            {
                next = await defs.CreateDraftVersionAsync(known.WorkflowDefinitionId, system, shipped.Marker, ct);
                await FillAsync(next.WorkflowVersionId, shipped, system, ct);
            }
            var result = await defs.ValidateVersionAsync(next.WorkflowVersionId, publishedBy, ct);
            if (!result.IsValid) throw new InvalidOperationException($"The published workflow '{shipped.Name}' is not valid, it stays a draft: " + string.Join("; ", result.Errors.Select(e => $"{e.Code}: {e.Message}")));
            await defs.PublishVersionAsync(next.WorkflowVersionId, publishedBy, null, ct);
            published = next.WorkflowVersionId;
        }
        if (known.Name != shipped.Name)
        {
            changes.Insert(0, $"name {known.Name} -> {shipped.Name}");
            await defs.UpdateDefinitionAsync(known.WorkflowDefinitionId, shipped.Name, known.NameFa, known.Description, system, ct);
        }
        else if (published is null) return new ShipResult(ShipOutcome.Unchanged, []);
        return new ShipResult(ShipOutcome.Published, changes, published);
    }

    /// <summary>
    /// SCRUM-1250 (U2): a stage the old C# seeders stored has no Persian name and the flow that replaced the seeder gives one; at start that alone is no change of the installed workflow.
    /// </summary>
    public static bool IsPersianNameAdded(string change)
        => change.StartsWith("stage ", StringComparison.Ordinal) && change.Contains(": name (fa) (none) -> ", StringComparison.Ordinal);

    /// <summary>True for a version the shipper stored (its marker is in the change summary).</summary>
    private static bool IsShipped(WorkflowVersion version) => version.ChangeSummary?.StartsWith("shipped:", StringComparison.Ordinal) == true;

    private async Task<ShipResult> PublishFirstAsync(int definitionId, ShippedWorkflow shipped, WorkflowActor actor, CancellationToken ct)
    {
        var first = await defs.CreateDraftVersionAsync(definitionId, actor, shipped.Marker, ct);
        await FillAsync(first.WorkflowVersionId, shipped, actor, ct);
        var result = await defs.ValidateVersionAsync(first.WorkflowVersionId, actor, ct);
        if (!result.IsValid) throw new InvalidOperationException($"The shipped workflow '{shipped.Name}' is not valid: " + string.Join("; ", result.Errors.Select(e => $"{e.Code}: {e.Message}")));
        await defs.PublishVersionAsync(first.WorkflowVersionId, actor, null, ct);
        return new ShipResult(ShipOutcome.Created, [], first.WorkflowVersionId);
    }

    /// <summary>
    /// SCRUM-767: the draft a refused first install left behind: the workflow never had a published version, its one open version is the shipper's own draft, and nobody changed its structure. It is
    /// installed again at the next start, so a database that met a faulty shipped document repairs itself. Null when there is none; a draft an administrator changed is theirs and stays.
    /// </summary>
    private async Task<WorkflowVersion?> FailedInstallAsync(List<WorkflowVersion> versions, ShippedWorkflow shipped, CancellationToken ct)
    {
        if (versions.Any(v => v.Status is not ("Draft" or "Discarded")) || versions.Where(v => v.Status == "Draft").ToList() is not [var draft]) return null;
        if (draft.ChangeSummary?.StartsWith("shipped:", StringComparison.Ordinal) != true || draft.ChangeSummary.EndsWith(UpstreamNote, StringComparison.Ordinal)) return null;
        // SCRUM-1250 (X3): only the structure decides here, as before (stages, their type, owner and order, transitions); a corrected value of the next document is the repair itself
        return (await DiffAsync(shipped, draft.WorkflowVersionId, ct)).Any(IsStructural) ? null : draft;
    }

    private static bool IsStructural(string change)
        => change.StartsWith("stage added:", StringComparison.Ordinal) || change.StartsWith("stage removed:", StringComparison.Ordinal) || change.StartsWith("transition added:", StringComparison.Ordinal)
            || change.StartsWith("transition removed:", StringComparison.Ordinal) || (change.StartsWith("stage ", StringComparison.Ordinal) && (change.Contains(": type ", StringComparison.Ordinal) || change.Contains(": responsible ", StringComparison.Ordinal) || change.Contains(": order ", StringComparison.Ordinal)));

    private async Task FillAsync(int versionId, ShippedWorkflow shipped, WorkflowActor actor, CancellationToken ct)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var s in shipped.Stages.OrderBy(s => s.Order))
        {
            var stage = await defs.AddStageAsync(versionId, new WorkflowStageInput
            {
                Name = s.Name, NameFa = s.NameFa, StageOrder = s.Order, StageType = s.StageType, ResponsibleRole = s.ResponsibleRole, ApprovalStrategy = s.ApprovalStrategy,
                MinimumApprovalCount = s.MinimumApprovalCount, IsMandatory = s.IsMandatory, IsSkippable = s.IsSkippable, IsDelegatable = s.IsDelegatable, IsEscalatable = s.IsEscalatable,
                TimeoutHours = s.TimeoutHours, EscalationRole = s.EscalationRole, NotificationKey = s.NotificationKey, Description = s.Description, BusinessStatus = s.BusinessStatus,
                ResponsibilityKey = s.ResponsibilityKey, EntryCondition = s.EntryCondition,
            }, actor, ct);
            ids[s.Key] = stage.WorkflowStageId;
        }
        foreach (var t in shipped.Transitions)
            await defs.AddTransitionAsync(versionId, new WorkflowTransitionInput
            {
                FromStageId = t.From is null ? null : ids[t.From], ToStageId = t.To is null ? null : ids[t.To], ActionType = t.Action, ConditionExpression = t.Condition, Priority = t.Priority,
                RequiredPermission = t.Permission, ForbidInitiator = t.ForbidInitiator, Label = t.Label, LabelFa = t.LabelFa,
            }, actor, ct);
    }

    private async Task<IReadOnlyList<string>> DiffAsync(ShippedWorkflow shipped, int versionId, CancellationToken ct)
        => Diff(shipped, await db.WorkflowStages.AsNoTracking().Where(s => s.WorkflowVersionId == versionId).ToListAsync(ct),
            await db.WorkflowTransitions.AsNoTracking().Where(t => t.WorkflowVersionId == versionId).ToListAsync(ct));

    private static string TransitionKey(string? from, string? to, string action) => $"{from ?? "(start)"} -> {to ?? "(end)"} [{action}]";

    private static readonly string[] TransitionValues = ["condition", "priority", "permission", "forbid initiator", "label", "label (fa)"];

    /// <summary>
    /// What the shipped content changes compared with the stages and transitions of a version: added, removed, or changed in any property the shipper stores (SCRUM-1250 X3: before, only the type, role
    /// and order of a stage). Two ways to write the same thing are no change: empty and absent, a default given or left out, spaces in a condition, the order of the roles. Pure.
    /// </summary>
    public static IReadOnlyList<string> Diff(ShippedWorkflow shipped, IReadOnlyList<WorkflowStage> stages, IReadOnlyList<WorkflowTransition> transitions)
    {
        var changes = new List<string>();
        var current = new Dictionary<string, WorkflowStage>(StringComparer.Ordinal);
        var removed = new List<string>();   // also the second stage of a name, which a document cannot tell apart
        foreach (var c in stages.OrderBy(c => c.StageOrder))
            if (!current.TryAdd(c.Name.Trim(), c)) removed.Add(c.Name.Trim());
        foreach (var s in shipped.Stages)
        {
            var name = s.Name.Trim();
            if (!current.TryGetValue(name, out var c)) { changes.Add($"stage added: {name}"); continue; }
            void Compare(string what, string? before, string? after) { if (before != after) changes.Add($"stage {name}: {what} {before ?? "(none)"} -> {after ?? "(none)"}"); }
            Compare("type", Text(c.StageType) ?? "Sequential", Text(s.StageType) ?? "Sequential");
            Compare("responsible", Roles(c.ResponsibleRole), Roles(s.ResponsibleRole));
            Compare("order", Number(c.StageOrder), Number(s.Order));
            Compare("name (fa)", Text(c.NameFa), Text(s.NameFa));
            Compare("approval strategy", Text(c.ApprovalStrategy) ?? "AllApprovalsRequired", Text(s.ApprovalStrategy) ?? "AllApprovalsRequired");
            Compare("minimum approvals", c.MinimumApprovalCount is > 0 ? Number(c.MinimumApprovalCount) : null, s.MinimumApprovalCount is > 0 ? Number(s.MinimumApprovalCount) : null);
            Compare("mandatory", Flag(c.IsMandatory), Flag(s.IsMandatory));
            Compare("skippable", Flag(c.IsSkippable), Flag(s.IsSkippable));
            Compare("delegatable", Flag(c.IsDelegatable), Flag(s.IsDelegatable));
            Compare("escalatable", Flag(c.IsEscalatable), Flag(s.IsEscalatable));
            Compare("timeout hours", Number(c.TimeoutHours), Number(s.TimeoutHours));
            Compare("escalation role", Text(c.EscalationRole), Text(s.EscalationRole));
            Compare("notification", Text(c.NotificationKey), Text(s.NotificationKey));
            Compare("description", Text(c.Description), Text(s.Description));
            // a stage stored before the business status was filled in from its key has none
            if (Text(c.BusinessStatus) is not null || Text(s.BusinessStatus) != s.Key) Compare("business status", Text(c.BusinessStatus), Text(s.BusinessStatus));
            Compare("responsibility", Text(c.ResponsibilityKey), Text(s.ResponsibilityKey));
            Compare("entry condition", Condition(c.EntryCondition), Condition(s.EntryCondition));
        }
        removed.AddRange(current.Keys.Where(n => shipped.Stages.All(s => s.Name.Trim() != n)));
        changes.AddRange(removed.Select(n => $"stage removed: {n}"));

        var names = shipped.Stages.ToDictionary(s => s.Key, s => s.Name.Trim(), StringComparer.Ordinal);
        var byId = stages.ToDictionary(s => s.WorkflowStageId, s => s.Name.Trim());
        var next = shipped.Transitions.ToLookup(t => TransitionKey(t.From is null ? null : names[t.From], t.To is null ? null : names[t.To], t.Action),
            t => new[] { Condition(t.Condition), Number(t.Priority), Text(t.Permission), Flag(t.ForbidInitiator), Text(t.Label), Text(t.LabelFa) }, StringComparer.Ordinal);
        var now = transitions.ToLookup(t => TransitionKey(t.FromStageId is { } f ? byId[f] : null, t.ToStageId is { } to ? byId[to] : null, t.ActionType),
            t => new[] { Condition(t.ConditionExpression), Number(t.Priority), Text(t.RequiredPermission), Flag(t.ForbidInitiator), Text(t.Label), Text(t.LabelFa) }, StringComparer.Ordinal);
        foreach (var t in next.Where(t => !now.Contains(t.Key))) changes.Add($"transition added: {t.Key}");
        foreach (var t in now.Where(t => !next.Contains(t.Key))) changes.Add($"transition removed: {t.Key}");
        foreach (var t in next.Where(t => now.Contains(t.Key)))
        {
            var (after, before) = (t.ToList(), now[t.Key].ToList());
            if (after.Count == 1 && before.Count == 1)
            {
                for (var i = 0; i < TransitionValues.Length; i++)
                    if (before[0][i] != after[0][i]) changes.Add($"transition {t.Key}: {TransitionValues[i]} {before[0][i] ?? "(none)"} -> {after[0][i] ?? "(none)"}");
            }
            else if (!Lines(before).SequenceEqual(Lines(after), StringComparer.Ordinal)) changes.Add($"transition {t.Key}: one of several with this action changed");
        }
        return changes;

        static IEnumerable<string> Lines(List<string?[]> values) => values.Select(v => string.Join("\u001f", v)).OrderBy(v => v, StringComparer.Ordinal);
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Number(int? value) => value?.ToString(CultureInfo.InvariantCulture);

    private static string Flag(bool value) => value ? "true" : "false";

    /// <summary>The roles of a stage in one order, without spaces (the engine splits them the same way).</summary>
    private static string? Roles(string? value)
        => Text(string.Join(",", (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).OrderBy(r => r, StringComparer.Ordinal)));

    /// <summary>A condition with single spaces outside its quoted texts.</summary>
    private static string? Condition(string? value)
        => Text(string.Join("'", (value ?? "").Split('\'').Select((part, i) => i % 2 == 0 ? System.Text.RegularExpressions.Regex.Replace(part, @"\s+", " ") : part)));
}
