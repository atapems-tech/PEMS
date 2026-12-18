using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.WorkflowPlatform.Entities;
using PEMS.WorkflowPlatform.Interfaces;
using PEMS.WorkflowPlatform.Services;

namespace PEMS.Persistence.Workflow;

/// <summary>
/// SCRUM-999 (ADR-0017): the <c>workflow</c> definitions of the modules go through the same shipper as the embedded documents (SCRUM-517/804): a new workflow is created, validated and published; a changed one
/// is stored as an upstream-changed draft for an administrator; a workflow the customer renamed is left alone. A stage without a business status gets its key as the business status, so a record's
/// <c>status</c> field can follow the stage (see the record status sink). Runs at start after the permission sets (the roles a stage names exist by then).
/// SCRUM-1250: what an administrator publishes goes through <see cref="PublishAsync"/> instead and takes effect at once.
/// </summary>
public static class WorkflowDefinitionApplier
{
    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("WorkflowDefinitionApplier");
        var store = services.GetRequiredService<IDefinitionStore>();
        var db = services.GetRequiredService<PEMSDbContext>();
        var problems = new List<string>();
        var outcomes = new Dictionary<ShipOutcome, int>();
        foreach (var definition in await store.ListPublishedAsync("workflow", "core", ct))
        {
            if (await ReadAsync(db, definition, problems, ct) is not { } shipped) continue;
            var (known, renamed) = await KnownAsync(db, shipped, ct);
            if (renamed) continue;
            try
            {
                // SCRUM-1250 (U2): the module action names (Issue, Respond, AP, ...) are known to the check, as the old C# seeders' own check knew them
                var result = await new WorkflowShipper(db, new WorkflowDefinitionService(db, new WorkflowVersionValidator(db, PemsWorkflowContracts.CreateActionRegistry()))).ShipAsync(shipped, ShippedWorkflowCatalog.SystemActor, ct, known);
                outcomes[result.Outcome] = outcomes.GetValueOrDefault(result.Outcome) + 1;
                // SCRUM-1250 (X3): told once, the draft carries the marker of this content and the next start finds it
                if (result.Outcome == ShipOutcome.UpstreamStored) log?.LogWarning("Workflow {Key}: its definition differs from the active version and is stored as a draft for review: {Changes}.", definition.Key, string.Join("; ", result.Changes));
            }
            catch (InvalidOperationException ex) { problems.Add($"workflow {definition.Key}: {ex.Message}"); }
        }
        log?.LogInformation("Workflow definitions: {Outcomes}.", string.Join(", ", outcomes.Select(o => $"{o.Value} {o.Key}")));
        foreach (var p in problems) log?.LogError("Workflow definition not shipped: {Problem}", p);
        return problems;
    }

    /// <summary>
    /// SCRUM-1250 (N8): what an administrator published (or went back to) takes effect at once: each workflow of <paramref name="keys"/> whose content differs from its active version is published as the next
    /// version by <paramref name="publishedBy"/>, after the check the workflow page makes; running approvals stay on their own version. Returns what did not take effect and why.
    /// </summary>
    public static async Task<IReadOnlyList<string>> PublishAsync(IServiceProvider services, IReadOnlyCollection<string> keys, string publishedBy, CancellationToken ct = default)
    {
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("WorkflowDefinitionApplier");
        var db = services.GetRequiredService<PEMSDbContext>();
        var shipper = new WorkflowShipper(db, new WorkflowDefinitionService(db, services.GetService<IWorkflowVersionValidator>()));
        var problems = new List<string>();
        foreach (var definition in (await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync("workflow", "core", ct)).Where(d => keys.Contains(d.Key)))
        {
            if (await ReadAsync(db, definition, problems, ct) is not { } shipped) continue;
            var (known, renamed) = await KnownAsync(db, shipped, ct);
            if (renamed) { problems.Add($"workflow {definition.Key}: the workflow page has it under another name, or a second one for the same module and context; it is left as it is."); continue; }
            try
            {
                var result = await shipper.PublishAsync(shipped, known, new WorkflowActor(null, publishedBy), ct);
                if (result.Outcome == ShipOutcome.DraftOpen) problems.Add($"workflow {definition.Key}: a draft is open on the workflow page; publish or discard it, then publish the definition again.");
                else log?.LogInformation("Workflow {Key} published by {Actor}: {Outcome} ({Changes}).", definition.Key, publishedBy, result.Outcome, string.Join("; ", result.Changes));
            }
            catch (InvalidOperationException ex) { problems.Add($"workflow {definition.Key}: {ex.Message}"); }
        }
        return problems;
    }

    /// <summary>The document of a definition, ready to ship (the business status of its stages and their owners filled in), or null: a model flow, or a document that is not valid (a problem).</summary>
    private static async Task<ShippedWorkflow?> ReadAsync(PEMSDbContext db, PublishedDefinition definition, List<string> problems, CancellationToken ct)
    {
        if (IsModelWorkflow(definition.PayloadJson))
        {
            // SCRUM-1264: a redesign workflow of a model runs in the model runtime (ModelFlows), not in the platform; SCRUM-1304: its owners get their responsibility rows here too
            await ResponsibilityRows.EnsureAsync(db, ResponsibilityRows.OfModelFlow(definition.PayloadJson), ct);
            return null;
        }
        var (shipped, invalid) = ShippedWorkflow.Parse(definition.PayloadJson);
        if (shipped is null) { problems.Add($"workflow {definition.Key}: {string.Join(" ", invalid)}"); return null; }
        shipped.Name = shipped.Name.Trim();   // as it is stored
        foreach (var stage in shipped.Stages) stage.BusinessStatus ??= stage.Key;
        await EnsureResponsiblesAsync(db, shipped, ct);   // SCRUM-1019
        return shipped;
    }

    /// <summary>
    /// The stored workflow of a document, by module and context. SCRUM-1250 (X3): one with another name is still the document's when the shipper made it and nobody else renamed it since (the document's
    /// name changed); any other is the customer's (<c>Renamed</c>) and the document is not shipped, as before.
    /// </summary>
    private static async Task<(WorkflowDefinition? Known, bool Renamed)> KnownAsync(PEMSDbContext db, ShippedWorkflow shipped, CancellationToken ct)
    {
        var stored = await db.WorkflowDefinitions.Where(d => d.Module == shipped.Module && d.Category == shipped.Context).ToListAsync(ct);
        if (stored.All(d => string.Equals(d.Name, shipped.Name, StringComparison.OrdinalIgnoreCase))) return (stored.FirstOrDefault(), false);   // without case, as the database compares
        if (stored is not [var only]) return (null, true);
        var system = ShippedWorkflowCatalog.SystemActor.Name;
        var audits = await db.WorkflowConfigAudits.AsNoTracking().Where(a => a.WorkflowDefinitionId == only.WorkflowDefinitionId
            && (a.Action == WorkflowConfigAuditActions.DefinitionCreated || a.Action == WorkflowConfigAuditActions.DefinitionUpdated)).Select(a => new { a.Action, a.ActorName }).ToListAsync(ct);
        if (audits.Any(a => a.Action == WorkflowConfigAuditActions.DefinitionCreated) && audits.All(a => a.ActorName == system)) return (only, false);
        return (null, true);
    }

    /// <summary>SCRUM-1264: true for a workflow of the redesign shape (it names statuses, its model or its own slug; the same test as SlugWorkflowShape.IsSlugShape in PEMS.Web).</summary>
    public static bool IsModelWorkflow(string payloadJson)
    {
        try { return System.Text.Json.Nodes.JsonNode.Parse(payloadJson) is System.Text.Json.Nodes.JsonObject root && (root.ContainsKey("statuses") || root.ContainsKey("model") || root.ContainsKey("slug")); }
        catch (System.Text.Json.JsonException) { return false; }
    }

    /// <summary>
    /// SCRUM-1019: a stage with <c>responsible</c> gets the stable key of its shape as its responsibility key, and the platform responsibility row of that key is created when it is missing
    /// (RequesterManager with its manager level, or RecordField, which the resolver reads from the record's field). An existing row is the customer's and is left as it is.
    /// </summary>
    public static async Task<int> EnsureResponsiblesAsync(PEMSDbContext db, ShippedWorkflow shipped, CancellationToken ct)
    {
        var owners = new List<ShippedResponsible>();
        foreach (var stage in shipped.Stages.Where(s => s.Responsible is not null))
        {
            var r = stage.Responsible!;
            stage.ResponsibilityKey = r.Key;
            stage.Responsible = null;   // the shipped document hashes as the key it ships
            owners.Add(r);
        }
        return await ResponsibilityRows.EnsureAsync(db, owners, ct);   // SCRUM-1304: the same rows for a model flow
    }
}

/// <summary>
/// SCRUM-1304 (E1-B2): the platform responsibility rows of the owners a workflow declares, extracted from <see cref="WorkflowDefinitionApplier.EnsureResponsiblesAsync"/> so that the old workflow
/// documents and the model flows (their statuses' <c>responsible</c>) get them the same way: the row of each owner's key is created when it is missing; an existing row is the customer's and is kept.
/// </summary>
public static class ResponsibilityRows
{
    public static async Task<int> EnsureAsync(PEMSDbContext db, IEnumerable<ShippedResponsible> owners, CancellationToken ct)
    {
        var created = 0;
        foreach (var r in owners)
        {
            if (await db.WorkflowActorResponsibilities.AnyAsync(x => x.ResponsibilityKey == r.Key, ct) || db.WorkflowActorResponsibilities.Local.Any(x => x.ResponsibilityKey == r.Key)) continue;
            var manager = r.Kind == ShippedResponsible.RequesterManager;
            var level = r.Level ?? 1;
            db.WorkflowActorResponsibilities.Add(new PEMS.Domain.Entities.WorkflowActorResponsibility
            {
                ResponsibilityKey = r.Key,
                Kind = manager ? PEMS.Domain.Entities.ActorResponsibilityKinds.RequesterManager : PEMS.Domain.Entities.ActorResponsibilityKinds.RecordField,
                ManagerLevel = manager ? level : null,
                DisplayName = manager ? $"Requester's manager (level {level})" : $"The user in the record field '{r.Field}'",
                DisplayNameFa = manager ? $"مدیر درخواست‌دهنده (سطح {level})" : $"کاربرِ فیلد «{r.Field}» رکورد",
                Description = "Shipped by a workflow definition (SCRUM-1019).",
                SelectionStrategy = manager ? PEMS.Domain.Entities.ActorSelectionStrategies.Queue : PEMS.Domain.Entities.ActorSelectionStrategies.SingleActor,
                IsActive = true,
            });
            created++;
        }
        if (created > 0) await db.SaveChangesAsync(ct);
        return created;
    }

    /// <summary>
    /// The owners a model flow declares: each <c>responsible</c> of its statuses (an object, or a list of them, SCRUM-1304 B10) of the kind requester-manager or record-field whose shape is
    /// valid. A <c>responsibility</c> entry names a row the customer configures, so it ships none. Empty for a payload that does not parse.
    /// </summary>
    public static IReadOnlyList<ShippedResponsible> OfModelFlow(string payloadJson)
    {
        System.Text.Json.Nodes.JsonObject? root;
        try { root = System.Text.Json.Nodes.JsonNode.Parse(payloadJson) as System.Text.Json.Nodes.JsonObject; }
        catch (System.Text.Json.JsonException) { return []; }
        static string? Str(System.Text.Json.Nodes.JsonNode? n) => n is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        static int? Int(System.Text.Json.Nodes.JsonNode? n) => n is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
        var owners = new List<ShippedResponsible>();
        foreach (var status in (root?["statuses"] as System.Text.Json.Nodes.JsonArray ?? []).OfType<System.Text.Json.Nodes.JsonObject>())
        {
            var entries = status["responsible"] switch
            {
                System.Text.Json.Nodes.JsonObject one => new List<System.Text.Json.Nodes.JsonObject> { one },
                System.Text.Json.Nodes.JsonArray list => list.OfType<System.Text.Json.Nodes.JsonObject>().ToList(),
                _ => new List<System.Text.Json.Nodes.JsonObject>(),
            };
            foreach (var e in entries)
            {
                var owner = new ShippedResponsible { Kind = Str(e["kind"]) ?? "", Level = Int(e["level"]), Field = Str(e["field"]) };
                if (owner.Kind is ShippedResponsible.RequesterManager or ShippedResponsible.RecordField && owner.Problem() is null && owners.All(o => o.Key != owner.Key)) owners.Add(owner);
            }
        }
        return owners;
    }
}
