using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Initialization;
using PEMS.Persistence.Seed;

namespace PEMS.Web.Definitions;

/// <summary>The parts of <see cref="DefinitionInstall"/> in their one order: the definitions, then what follows from them.</summary>
public static class InstallParts
{
    private static readonly string[] Settings = [RecordReferenceDataApplier.SamplesSetting, ModuleSwitch.SettingPrefix.TrimEnd(':')];

    public static IServiceCollection AddPemsInstall(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new InstallContent(Path.Combine(AppContext.BaseDirectory, SystemDefinitionSeeder.FolderName),
            InstallContent.ProgramsOf(typeof(InstallParts).Assembly),
            Settings.SelectMany(name => configuration.GetSection(name).AsEnumerable())));
        foreach (var part in All) services.AddSingleton(part);
        if (configuration[DefinitionMigrationWriter.Setting] is { Length: > 0 } folder)
            services.AddScoped<IDefinitionPublished>(sp => new DefinitionMigrationWriter(sp.GetRequiredService<PEMSDbContext>(), folder));
        return services.AddSingleton<ShipDecisions>().AddSingleton<DefinitionInstall>();
    }

    public static readonly IReadOnlyList<InstallPart> All =
    [
        // the definitions that ship with the product go into the definition tables (System origin); the engines read the database only
        new("definitions", async (services,
            ct) => InstallPartResult.Done(SystemDefinitionSeeder.Describe(await SystemDefinitionSeeder.SeedAsync(services, ct: ct)))),
        // the model tables, the permission sets, the lists with a model, the workflows and the help articles; a publish of those kinds runs the same
        new("module data", async (services, ct) => new(null, await ModuleDataAppliers.ApplyAsync(services, ct))),
        // the roles of the users as role assignments, which the decision on one user reads
        new("access", async (services, _) => { await AccessControlSeeder.SeedRoleAssignmentsAsync(services); return InstallPartResult.Done(); }),
        // the lists that name a table of the platform, in the order they need each other
        new("reference lists", async (services, ct) => new(null, await ReferenceDataCatalog.ApplyStoredAsync(services, ct))),
        // every sidebar item is a published menu definition; an item an administrator changed stays
        new("sidebar", async (services, ct) => InstallPartResult.Done($"{await PEMS.Web.Navigation.SidebarMenuSync.ApplyAsync(services, ct)} item(s) changed")),
        // what no installation can work without; last, because it looks at what the parts before it left
        new("base", async (services, ct) => new(null, await MissingAsync(services, ct))),
    ];

    private static async Task<IReadOnlyList<string>> MissingAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        var models = await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Model, ct: ct);
        var missing = new List<string>();
        if (!models.Any(m => Slug.TryParseKey(SlugKinds.Model, m.Key, out var module, out _, out _) && module == Slug.AdminModule))
            missing.Add("base: no model of the admin module is published.");
        if (!await db.RolePermissionGrants.AnyAsync(ct)) missing.Add("base: no role holds a permission.");
        if (!await db.NavigationMenuItems.AnyAsync(ct)) missing.Add("base: the sidebar is empty.");
        return missing;
    }
}
