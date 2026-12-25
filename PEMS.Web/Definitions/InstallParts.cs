using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;
using PEMS.Persistence.Seed;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1397: the parts of <see cref="DefinitionInstall"/> in their one order: the definitions, then what follows from them. Whatever a new version needs in the database besides its schema is a part
/// here or an applier a part runs; nothing else writes definitions or what follows from them at start.
/// </summary>
public static class InstallParts
{
    /// <summary>The settings the parts read; a changed one installs again.</summary>
    private static readonly string[] Settings = [RecordReferenceDataApplier.SamplesSetting, ModuleSwitch.SettingPrefix.TrimEnd(':')];

    public static IServiceCollection AddPemsInstall(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new InstallContent(Path.Combine(AppContext.BaseDirectory, SystemDefinitionSeeder.FolderName), InstallContent.ProgramsOf(typeof(InstallParts).Assembly),
            Settings.SelectMany(name => configuration.GetSection(name).AsEnumerable())));
        foreach (var part in All) services.AddSingleton(part);
        return services.AddSingleton<DefinitionInstall>();
    }

    public static readonly IReadOnlyList<InstallPart> All =
    [
        // SCRUM-579: the definitions that ship with the product go into the definition tables (System origin); the engines read the database only
        new("definitions", async (services, ct) => InstallPartResult.Done(SystemDefinitionSeeder.Describe(await SystemDefinitionSeeder.SeedAsync(services, ct: ct)))),
        // ADR-0017: the record and model tables, the permission sets, the lists with a record type or model, the workflows and the help articles; a publish of those kinds runs the same (SCRUM-1272)
        new("module data", async (services, ct) => new(null, await ModuleDataAppliers.ApplyAsync(services, ct))),
        // the matrix rows, named actions and user roles as grants and role assignments, which the access decision reads
        new("access", async (services, _) => { await AccessControlSeeder.SeedFromLegacyAsync(services); return InstallPartResult.Done(); }),
        // SCRUM-1348: the lists that name a table of the platform, in the order they need each other
        new("reference lists", async (services, ct) => new(null, await PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyStoredAsync(services, ct))),
        // SCRUM-1387: every sidebar item is a published menu definition; an item an administrator changed stays
        new("sidebar", async (services, ct) => InstallPartResult.Done($"{await PEMS.Web.Navigation.SidebarMenuSync.ApplyAsync(services, ct)} item(s) changed")),
        // SCRUM-1415: what no installation can work without; last, because it looks at what the parts before it left
        new("base", async (services, ct) => new(null, await MissingAsync(services, ct))),
    ];

    /// <summary>One line for each thing of the base that is not there: the models of the admin module, the grants of the roles, the sidebar.</summary>
    private static async Task<IReadOnlyList<string>> MissingAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        var models = await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Model, ct: ct);
        var missing = new List<string>();
        if (!models.Any(m => Slug.TryParseKey(SlugKinds.Model, m.Key, out var module, out _, out _) && module == Slug.AdminModule)) missing.Add("base: no model of the admin module is published.");
        if (!await db.RolePermissionGrants.AnyAsync(ct)) missing.Add("base: no role holds a permission.");
        if (!await db.NavigationMenuItems.AnyAsync(ct)) missing.Add("base: the sidebar is empty.");
        return missing;
    }
}
