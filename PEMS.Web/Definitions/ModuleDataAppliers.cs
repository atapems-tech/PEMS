using PEMS.Persistence.Initialization;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-767: the module-as-data appliers (ADR-0017) in their one order: the record tables, the permission sets (permissions, roles,
/// default grants), the reference data (the help articles are reference data of the help models) and the workflows. Each is idempotent and additive. They are a part of the
/// install of a version (<see cref="InstallParts"/>); SCRUM-1272: a package's definitions are drafts until they are published, so <see cref="ModuleDataOnPublish"/> runs them after
/// the publish (before, the migrator center ran them after it shipped definitions), and a grant, a table or a menu takes effect at once.
/// </summary>
public static class ModuleDataAppliers
{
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
        problems.AddRange(await OfModelsAsync(services, ct));   // SCRUM-1270: before the permission sets, so a set can grant the permissions to its roles
        // SCRUM-1000: the permission sets of the modules (permissions, roles, default grants), additive only; a grant an administrator switched off stays off
        problems.AddRange(await PermissionSetApplier.ApplyAsync(services, ct));
        // SCRUM-1001: value lists and sample rows of the modules into their record types (samples only where Definitions:Samples:Apply is true)
        problems.AddRange(await RecordReferenceDataApplier.ApplyAsync(services, ct));
        // SCRUM-999: the workflow definitions of the modules (new: published; changed: upstream draft for review)
        problems.AddRange(await PEMS.Persistence.Workflow.WorkflowDefinitionApplier.ApplyAsync(services, ct));
        return problems;
    }

    /// <summary>
    /// What a model or a screen brings besides its table. SCRUM-1260: the rollup fields of the models fill the rows that have no total yet (a rollup column the model applier just added). SCRUM-1258:
    /// the permissions of the models (m.x.read, m.x.write, m.x.delete, m.x.{transition}) and of the module screens (m.s.read), additive only, none granted by default.
    /// </summary>
    public static async Task<IReadOnlyList<string>> OfModelsAsync(IServiceProvider services, CancellationToken ct = default)
        => [.. await RecordRollups.HealModelsAsync(services, ct), .. await ModelPermissions.ApplyAsync(services, ct)];
}

/// <summary>
/// SCRUM-1272: what the migrator center did after it shipped definitions (SCRUM-767) follows the publish now, because an imported definition stays a draft until it is published: publishing or
/// rolling back a menu runs the sidebar sync, and a permission set, a record type or reference data (help articles too) runs the module-data appliers, so it takes effect without a restart.
/// SCRUM-1250: a workflow of the old engine is published as its next version. SCRUM-1397: a model, its workflow or a screen gets its permissions and totals (<see cref="ModuleDataAppliers.OfModelsAsync"/>).
/// SCRUM-767: also one that a container holds, when the publish changed it: once for everything a publish or a change set changed, after it is final. Never inside the transaction of a change set
/// (the appliers open their own connection). Runs in its own scope; problems are logged and the publish stands.
/// </summary>
public sealed class ModuleDataOnPublish(IServiceScopeFactory scopes, ILogger<ModuleDataOnPublish>? log = null) : PEMS.Application.Definitions.IDefinitionsChanged
{
    /// <summary>The kinds whose published definitions the module-data appliers read.</summary>
    public static readonly IReadOnlySet<string> ApplierKinds = new HashSet<string>(StringComparer.Ordinal) { "permission-set", "record-type", "reference-data" };

    /// <summary>
    /// SCRUM-1250 (X1): the kinds whose publish (or undo) runs the sidebar sync: a menu, and what the sidebar is made of besides: a module (its switch and its menu section), a model or a
    /// screen (its place, its title) and a page (the title of a link that names none).
    /// </summary>
    public static readonly IReadOnlySet<string> SidebarKinds = new HashSet<string>(StringComparer.Ordinal) { "menu", PEMS.Application.Definitions.ModuleSwitch.Kind, PEMS.Application.Definitions.SlugKinds.Model, PEMS.Application.Definitions.SlugKinds.Screen, "page" };

    public async Task ChangedAsync(IReadOnlyList<PEMS.Application.Definitions.ChangedDefinition> changed, string actor, CancellationToken ct = default)
    {
        if (PEMS.Application.Definitions.DefinitionPublishScope.Current is not null) return;
        var menus = changed.Where(c => SidebarKinds.Contains(c.Kind)).Select(c => c.Kind + " " + c.Key).ToList();
        if (menus.Count > 0)
            await FollowAsync(string.Join(", ", menus), async services =>
            {
                // a module switched on or off changes which menus are hidden: the switch is read again first
                if (changed.Any(c => c.Kind == PEMS.Application.Definitions.ModuleSwitch.Kind)) services.GetService<PEMS.Application.Definitions.ModuleSwitch>()?.Changed();
                var items = await PEMS.Web.Navigation.SidebarMenuSync.ApplyAsync(services, ct);
                log?.LogInformation("{Definitions} published by {Actor}: {Changed} sidebar item(s) changed.", string.Join(", ", menus), actor, items);
                return [];
            });
        var data = changed.Where(c => ApplierKinds.Contains(c.Kind)).Select(c => c.Kind + " " + c.Key).ToList();
        var names = string.Join(", ", data);
        if (data.Count > 0)
            await FollowAsync(names, async services =>
            {
                var problems = new List<string>(await ModuleDataAppliers.ApplyAsync(services, ct));
                problems.AddRange(await RecordFollows.ApplyAsync(services, ct));   // SCRUM-1130: a model that keeps a row for every row of a platform table gets the missing ones
                // SCRUM-1250 (N9): the lists with a table of their own
                if (changed.Any(c => c.Kind == "reference-data")) problems.AddRange(await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, ct));
                return problems;
            });
        else if (string.Join(", ", changed.Where(IsOfModel).Select(c => c.Kind + " " + c.Key)) is { Length: > 0 } models)   // the appliers above do this too
            await FollowAsync(models, services => ModuleDataAppliers.OfModelsAsync(services, ct));
        // SCRUM-1250 (N8): a workflow of the old engine is published as its next version; after the data above, because its stages name roles and permissions
        var workflows = changed.Where(c => c.Kind == "workflow").Select(c => c.Key).ToList();
        if (workflows.Count > 0)
            await FollowAsync("workflow " + string.Join(", ", workflows), services => PEMS.Persistence.Workflow.WorkflowDefinitionApplier.PublishAsync(services, workflows, actor, ct));
    }

    /// <summary>A model, its workflow or a screen of a module, by its key <c>m.x</c> (a workflow of the old engine has another key).</summary>
    private static bool IsOfModel(PEMS.Application.Definitions.ChangedDefinition changed)
        => changed.Kind is PEMS.Application.Definitions.SlugKinds.Model or PEMS.Application.Definitions.SlugKinds.Workflow or PEMS.Application.Definitions.SlugKinds.Screen && RecordSql.IsModelKey(changed.Key, out _, out _);

    /// <summary>Runs what follows in its own scope. A problem or a failure is logged, and the install of this version is opened again, so the next start repeats it (SCRUM-1397).</summary>
    private async Task FollowAsync(string what, Func<IServiceProvider, Task<IReadOnlyList<string>>> run)
    {
        string? failed;
        try
        {
            using var scope = scopes.CreateScope();
            var problems = (await run(scope.ServiceProvider)).Where(p => !InstallNote.Is(p)).ToList();
            foreach (var problem in problems) log?.LogWarning("After {Definitions} was published: {Problem}", what, problem);
            failed = problems.FirstOrDefault();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log?.LogError(ex, "What follows the publish of {Definitions} failed; the next start applies it.", what);
            failed = ex.GetBaseException().Message;
        }
        if (failed is not null) await ReopenAsync($"{what} was published: {failed}");
    }

    /// <summary>In a scope of its own: the one that failed may still hold what it could not save.</summary>
    private async Task ReopenAsync(string reason)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await InstallRecord.ReopenAsync(scope.ServiceProvider.GetRequiredService<PEMS.Persistence.Context.PEMSDbContext>(), reason, CancellationToken.None);
        }
        catch (Exception ex) { log?.LogError(ex, "The next start could not be told to repeat this: {Reason}", reason); }
    }
}
