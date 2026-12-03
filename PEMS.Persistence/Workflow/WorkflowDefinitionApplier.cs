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

    /// <summary>
    /// SCRUM-1019: a stage with <c>responsible</c> gets the stable key of its shape as its responsibility key, and the platform responsibility row of that key is created when it is missing
    /// (RequesterManager with its manager level, or RecordField, which the resolver reads from the record's field). An existing row is the customer's and is left as it is.
    /// </summary>
    public static async Task<int> EnsureResponsiblesAsync(PEMSDbContext db, ShippedWorkflow shipped, CancellationToken ct)
    {
        var created = 0;
        foreach (var stage in shipped.Stages.Where(s => s.Responsible is not null))
        {
            var r = stage.Responsible!;
            stage.ResponsibilityKey = r.Key;
            stage.Responsible = null;   // the shipped document hashes as the key it ships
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
}
