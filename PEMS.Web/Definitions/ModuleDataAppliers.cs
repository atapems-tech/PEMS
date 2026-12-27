using PEMS.Persistence.Initialization;

namespace PEMS.Web.Definitions;

/// <summary>The module-as-data appliers in their one order: the record tables, the permission sets (permissions, roles, default grants), the reference data
/// (the help articles are reference data of the help models) and the responsibility rows of the flows. They are a part of the install of a version
/// (<see cref="InstallParts"/>).</summary>
public static class ModuleDataAppliers
{
    /// <summary>Runs every applier; returns the problems they reported (each applier also logs its own).</summary>
    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var problems = new List<string>();
        // the data sources and actions that name a record are checked; a problem is logged
        problems.AddRange(await RecordSchemaApplier.ApplyAsync(services, ct));
        // The [admin] tables of the four kinds take the definitions shipped or changed in the old tables (so the applier reads current models), then the
        // schemas and tables of the models ([module].[model], the admin module first, additive only, every change in [admin].[schema-ledger]), then once more
        // (on the first start the [admin] tables are new)
        problems.AddRange(await PEMS.Persistence.Definitions.AdminDefinitionSync.SyncAsync(services, ct));
        problems.AddRange(await ModelSchemaApplier.ApplyAsync(services, ct));
        problems.AddRange(await PEMS.Persistence.Definitions.AdminDefinitionSync.SyncAsync(services, ct));
        // the saved grid views of a converted module's old lists move to the lists of its models
        problems.AddRange(await ModelLegacyViews.ApplyAsync(services, ct));
        problems.AddRange(await OfModelsAsync(services, ct));   // before the permission sets, so a set can grant the permissions to its roles
        // the permission sets of the modules (permissions, roles, default grants), additive only; a grant an administrator switched off stays off
        problems.AddRange(await PermissionSetApplier.ApplyAsync(services, ct));
        // value lists and sample rows of the modules into their models (samples only where Definitions:Samples:Apply is true)
        problems.AddRange(await RecordReferenceDataApplier.ApplyAsync(services, ct));
        // the responsibility rows of the owners the flows declare
        await PEMS.Persistence.Workflow.ResponsibilityRows.ApplyAsync(services, ct);
        return problems.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>What a model or a screen brings besides its table. The adopted tables are read again first, so the columns the schema just made are
    /// used.</summary>
    public static async Task<IReadOnlyList<string>> OfModelsAsync(IServiceProvider services, CancellationToken ct = default)
        => [.. await RecordSchemaApplier.AdoptAgainAsync(services, ct), .. await RecordRollups.HealModelsAsync(services, ct),
            .. await ModelPermissions.ApplyAsync(services, ct)];
}

/// <summary>What the migrator center did after it shipped definitions follows the publish now, because an imported definition stays a draft until it is
/// published. Never inside the transaction of a change set (the appliers open their own connection).</summary>
public sealed class ModuleDataOnPublish(IServiceScopeFactory scopes,
    ILogger<ModuleDataOnPublish>? log = null) : PEMS.Application.Definitions.IDefinitionsChanged
{
    /// <summary>The kinds whose published definitions the module-data appliers read.</summary>
    public static readonly IReadOnlySet<string> ApplierKinds = new HashSet<string>(StringComparer.Ordinal) { "permission-set", "reference-data" };

    /// <summary>The kinds whose publish (or undo) runs the sidebar sync: a menu, and what the sidebar is made of besides.</summary>
    public static readonly IReadOnlySet<string> SidebarKinds = new HashSet<string>(StringComparer.Ordinal) { "menu",
        PEMS.Application.Definitions.ModuleSwitch.Kind, PEMS.Application.Definitions.SlugKinds.Model, PEMS.Application.Definitions.SlugKinds.Screen, "page" };

    public async Task ChangedAsync(IReadOnlyList<PEMS.Application.Definitions.ChangedDefinition> changed, string actor, CancellationToken ct = default)
    {
        if (PEMS.Application.Definitions.DefinitionPublishScope.Current is not null) return;
        var menus = changed.Where(c => SidebarKinds.Contains(c.Kind)).Select(c => c.Kind + " " + c.Key).ToList();
        if (menus.Count > 0)
            await FollowAsync(string.Join(", ", menus), async services =>
            {
                // a module switched on or off changes which menus are hidden: the switch is read again first
                if (changed.Any(c => c.Kind == PEMS.Application.Definitions.ModuleSwitch.Kind))
                    services.GetService<PEMS.Application.Definitions.ModuleSwitch>()?.Changed();
                var items = await PEMS.Web.Navigation.SidebarMenuSync.ApplyAsync(services, ct, changed);
                log?.LogInformation("{Definitions} published by {Actor}: {Changed} sidebar item(s) changed.", string.Join(", ", menus), actor, items);
                return [];
            });
        var data = changed.Where(c => ApplierKinds.Contains(c.Kind)).Select(c => c.Kind + " " + c.Key).ToList();
        var names = string.Join(", ", data);
        if (data.Count > 0)
            await FollowAsync(names, async services =>
            {
                var problems = new List<string>(await ModuleDataAppliers.ApplyAsync(services, ct));
                // a model that keeps a row for every row of a platform table gets the missing ones
                problems.AddRange(await RecordFollows.ApplyAsync(services, ct));
                // the lists with a table of their own
                if (changed.Any(c => c.Kind == "reference-data"))
                    problems.AddRange(await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, ct));
                return problems;
            });
        else if (string.Join(", ", changed.Where(IsOfModel).Select(c => c.Kind + " " + c.Key)) is { Length: > 0 } models)   // the appliers above do this too
            await FollowAsync(models, services => ModuleDataAppliers.OfModelsAsync(services, ct));
    }

    private static bool IsOfModel(PEMS.Application.Definitions.ChangedDefinition changed)
        => changed.Kind is PEMS.Application.Definitions.SlugKinds.Model or PEMS.Application.Definitions.SlugKinds.Workflow
            or PEMS.Application.Definitions.SlugKinds.Screen && RecordSql.IsModelKey(changed.Key, out _, out _);

    /// <summary>A problem or a failure is logged, and the install of this version is opened again, so the next start repeats it.</summary>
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
