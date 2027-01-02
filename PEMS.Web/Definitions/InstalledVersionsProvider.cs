using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Web.Services;

namespace PEMS.Web.Definitions;

/// <summary>A module of this installation; <see cref="Release"/> is the one of the product, also when a definition of it was changed or added here
/// (<see cref="ChangedHere"/>).</summary>
public sealed record InstalledModule(string Key, string? TitleJson, ModuleRelease? Release, bool ChangedHere);

/// <summary>The modules of this installation, and the definitions of the product that were changed here as <c>kind/key</c>.</summary>
public sealed record InstalledVersions(IReadOnlyList<InstalledModule> Modules, IReadOnlyList<string> Changed)
{
    public static async Task<InstalledVersions> ReadAsync(PEMSDbContext db, CancellationToken ct)
    {
        var published = db.Definitions.AsNoTracking().Where(d => d.AppKey == "core" && d.PublishedVersionId != null);
        var modules = await published.Where(d => d.Kind == DefinitionSections.Module)   // one row for each module
            .Select(d => new { d.Key, d.TitleJson, Payload = d.Versions.Where(v => v.DefinitionVersionId == (d.ShippedVersionId ?? d.PublishedVersionId))
                .Select(v => v.PayloadJson).FirstOrDefault() }).ToListAsync(ct);
        var changed = await published.Where(d => d.IsCustomized || d.Origin == DefinitionOrigin.Customer)
            .Select(d => new { d.Kind, d.Key, OfProduct = d.Origin != DefinitionOrigin.Customer }).ToListAsync(ct);

        var contents = new ModuleContents();
        var read = modules.Select(m => (m.Key, m.TitleJson, Payload: ServedDefinitions.Parse(m.Payload))).ToList();
        foreach (var (key, _, payload) in read) contents.Add(key, payload ?? []);
        var touched = changed.Select(d => contents.ModuleOf(d.Kind, d.Key)).ToHashSet(StringComparer.Ordinal);
        return new([.. read.Select(m => new InstalledModule(m.Key, m.TitleJson, ModuleRelease.Of(m.Payload), touched.Contains(m.Key)))],
            [.. changed.Where(d => d.OfProduct).Select(d => $"{d.Kind}/{d.Key}").Order(StringComparer.Ordinal)]);
    }
}

/// <summary>What is installed here: the core first, then every module by its name, each with <c>key</c>, <c>name</c>, <c>version</c>, <c>from</c> and
/// <c>to</c> (the versions of the core it fits), <c>changes</c> (what is new in it) and <c>changedHere</c>.</summary>
public sealed class InstalledVersionsProvider(IServiceScopeFactory scopes) : DefinitionHandler("installed-versions"), IGridDataProvider
{
    public override IReadOnlyCollection<string>? AllowedRoles => ["SystemAdmin"];

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var installed = await InstalledVersions.ReadAsync(scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), ct);
        Dictionary<string, object?> Row(string key, string name, string version, ModuleRelease? release, bool changedHere) => new()
        {
            ["key"] = key, ["name"] = name, ["version"] = version, ["from"] = release?.Fits.From ?? "", ["to"] = release?.Fits.To ?? "",
            ["changes"] = TextIn(release?.Changes, request.Culture) ?? "", ["changedHere"] = changedHere,
        };
        var rows = from module in installed.Modules
                   let name = TextIn(ServedDefinitions.Parse(module.TitleJson), request.Culture) ?? module.Key
                   orderby name
                   select Row(module.Key, name, module.Release?.Version ?? "", module.Release, module.ChangedHere);
        var core = Row("product", DefaultTexts.In(DefaultTexts.Text("version.core"), request.Culture), DefinitionPackages.ProductVersion, null, false);
        return GridRows.Answer([core, .. rows], request.Grid);
    }
}
