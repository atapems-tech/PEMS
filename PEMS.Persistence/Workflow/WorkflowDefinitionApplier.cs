using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.WorkflowPlatform.Services;

namespace PEMS.Persistence.Workflow;

/// <summary>
/// SCRUM-999 (ADR-0017): the <c>workflow</c> definitions of the modules go through the same shipper as the embedded documents (SCRUM-517/804): a new workflow is created, validated and published; a changed one
/// is stored as an upstream-changed draft for an administrator; a workflow the customer renamed is left alone. A stage without a business status gets its key as the business status, so a record's
/// <c>status</c> field can follow the stage (see the record status sink). Runs at start after the permission sets (the roles a stage names exist by then).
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
            if (IsModelWorkflow(definition.PayloadJson))
            {
                // SCRUM-1264: a redesign workflow of a model runs in the model runtime (ModelFlows), not in the platform; SCRUM-1304: its owners get their responsibility rows here too
                await ResponsibilityRows.EnsureAsync(db, ResponsibilityRows.OfModelFlow(definition.PayloadJson), ct);
                continue;
            }
            var (shipped, invalid) = ShippedWorkflow.Parse(definition.PayloadJson);
            if (shipped is null) { problems.Add($"workflow {definition.Key}: {string.Join(" ", invalid)}"); continue; }
            foreach (var stage in shipped.Stages) stage.BusinessStatus ??= stage.Key;
            await EnsureResponsiblesAsync(db, shipped, ct);   // SCRUM-1019
            if (await db.WorkflowDefinitions.AnyAsync(d => d.Module == shipped.Module && d.Category == shipped.Context && d.Name != shipped.Name, ct)) continue;
            try
            {
                var result = await new WorkflowShipper(db, new WorkflowDefinitionService(db)).ShipAsync(shipped, ShippedWorkflowCatalog.SystemActor, ct);
                outcomes[result.Outcome] = outcomes.GetValueOrDefault(result.Outcome) + 1;
            }
            catch (InvalidOperationException ex) { problems.Add($"workflow {definition.Key}: {ex.Message}"); }
        }
        log?.LogInformation("Workflow definitions: {Outcomes}.", string.Join(", ", outcomes.Select(o => $"{o.Value} {o.Key}")));
        foreach (var p in problems) log?.LogError("Workflow definition not shipped: {Problem}", p);
        return problems;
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
