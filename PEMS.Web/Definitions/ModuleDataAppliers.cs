namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-767: the module-as-data appliers (ADR-0017) in their one order: the record tables, the permission sets (permissions, roles,
/// default grants), the reference data, the workflows and the help articles. Each is idempotent and additive. The application runs them
/// at start; SCRUM-1272: a package's definitions are drafts until they are published, so <see cref="ModuleDataOnPublish"/> runs them after
/// the publish (before, the migrator center ran them after it shipped definitions), and a grant, a table or a menu takes effect at once.
/// </summary>
public static class ModuleDataAppliers
{
    /// <summary>SCRUM-767: the start runs every applier and ends with one line that says whether everything was updated (each problem is logged by its own applier above it).</summary>
    public static async Task StartAsync(IServiceProvider services, ILogger logger, CancellationToken ct = default)
    {
        var problems = await ApplyAsync(services, ct);
        if (problems.Count == 0) logger.LogInformation("Module data: everything of this version is applied.");
        else logger.LogWarning("Module data: {Count} problem(s); these parts were NOT updated: {Problems}", problems.Count, string.Join(" | ", problems.Take(10)));
    }

    /// <summary>Runs every applier; returns the problems they reported (each applier also logs its own).</summary>
    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var problems = new List<string>();
        // SCRUM-38: the tables of the record types (schema mod), additive only; then the data sources and actions that name them are checked. Problems are logged, never a drop.
        problems.AddRange(await RecordSchemaApplier.ApplyAsync(services, ct));
        // SCRUM-1252: the [admin] tables of the four kinds take the definitions shipped or changed in the old tables (so the applier reads current models), then the schemas and tables of the
        // models ([module].[model], the admin module first, additive only, every change in [admin].[schema-ledger]), then once more (on the first start the [admin] tables are new)
        problems.AddRange(await PEMS.Persistence.Definitions.AdminDefinitionSync.SyncAsync(services, ct));
        problems.AddRange(await ModelSchemaApplier.ApplyAsync(services, ct));
        problems.AddRange(await PEMS.Persistence.Definitions.AdminDefinitionSync.SyncAsync(services, ct));
        // SCRUM-1270: the saved grid views of a converted module's old lists move to the lists of its models
        problems.AddRange(await ModelLegacyViews.ApplyAsync(services, ct));
        // SCRUM-1260: the rollup fields of the models fill the rows that have no total yet (a rollup column the model applier just added)
        problems.AddRange(await RecordRollups.HealModelsAsync(services, ct));
        // SCRUM-1258: the permissions of the models (m.x.read, m.x.write, m.x.delete, m.x.{transition}) and of the module screens (m.s.read), additive only, none granted by default;
        // SCRUM-1270: before the permission sets, so a set can grant them to its roles
        problems.AddRange(await ModelPermissions.ApplyAsync(services, null, ct));
        // SCRUM-1000: the permission sets of the modules (permissions, roles, default grants), additive only; a grant an administrator switched off stays off
        problems.AddRange(await PermissionSetApplier.ApplyAsync(services, ct));
        // SCRUM-1001: value lists and sample rows of the modules into their record types (samples only where Definitions:Samples:Apply is true)
        problems.AddRange(await RecordReferenceDataApplier.ApplyAsync(services, ct));
        // SCRUM-999: the workflow definitions of the modules (new: published; changed: upstream draft for review)
        problems.AddRange(await PEMS.Persistence.Workflow.WorkflowDefinitionApplier.ApplyAsync(services, ct));
        // SCRUM-985: help articles and reference procedures into the Help Center (customer edits kept)
        problems.AddRange(await HelpArticleApplier.ApplyAsync(services, ct));
        return problems;
    }
}

/// <summary>
/// SCRUM-1272: what the migrator center did after it shipped definitions (SCRUM-767) follows the publish now, because an imported definition stays a draft until it is published: publishing or
/// rolling back a menu runs the sidebar sync, and a permission set, a record type, reference data or a help article runs the module-data appliers, so it takes effect without a restart. Not inside a
/// change set (it holds the four kinds, which have their own hooks). Runs in its own scope; problems are logged and the publish stands.
/// </summary>
public sealed class ModuleDataOnPublish(IServiceScopeFactory scopes, ILogger<ModuleDataOnPublish>? log = null) : PEMS.Application.Definitions.IDefinitionPublished
{
    /// <summary>The kinds whose published definitions the module-data appliers read.</summary>
    public static readonly IReadOnlySet<string> ApplierKinds = new HashSet<string>(StringComparer.Ordinal) { "permission-set", "record-type", "reference-data", "help-article" };

    public async Task PublishedAsync(string kind, string key, string appKey, string actor, CancellationToken ct = default)
    {
        if (PEMS.Application.Definitions.DefinitionPublishScope.Current is not null || (kind != "menu" && !ApplierKinds.Contains(kind))) return;
        try
        {
            using var scope = scopes.CreateScope();
            if (kind == "menu")
            {
                var changed = await PEMS.Web.Navigation.SidebarMenuSync.ApplyAsync(scope.ServiceProvider, ct);
                log?.LogInformation("Menu {Key} published by {Actor}: {Changed} sidebar item(s) changed.", key, actor, changed);
                return;
            }
            var problems = await ModuleDataAppliers.ApplyAsync(scope.ServiceProvider, ct);
            foreach (var problem in problems) log?.LogWarning("Module data after {Kind} {Key} was published: {Problem}", kind, key, problem);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log?.LogError(ex, "What follows the publish of {Kind} {Key} failed; it applies at the next start.", kind, key);
        }
    }
}
