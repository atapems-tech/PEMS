using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Web.Services;

namespace PEMS.Web.Definitions;

/// <summary>What is installed here: the core first, then every module by its name, each with <c>key</c>, <c>name</c>, <c>version</c>, <c>from</c> and
/// <c>to</c> (the versions of the core it fits), <c>changes</c> (what is new in it) and <c>changedHere</c>: a definition of it was changed or added in this
/// installation. The version is the one of the product, also for a module that was changed.</summary>
public sealed class InstalledVersionsProvider(IServiceScopeFactory scopes) : DefinitionHandler("installed-versions"), IGridDataProvider
{
    public override IReadOnlyCollection<string>? AllowedRoles => ["SystemAdmin"];

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var published = scope.ServiceProvider.GetRequiredService<PEMSDbContext>().Definitions.AsNoTracking()
            .Where(d => d.AppKey == "core" && d.PublishedVersionId != null);
        var modules = await published.Where(d => d.Kind == DefinitionSections.Module)   // one row for each module
            .Select(d => new { d.Key, d.TitleJson, Payload = d.Versions.Where(v => v.DefinitionVersionId == (d.ShippedVersionId ?? d.PublishedVersionId))
                .Select(v => v.PayloadJson).FirstOrDefault() }).ToListAsync(ct);
        var changed = await published.Where(d => d.IsCustomized || d.Origin == DefinitionOrigin.Customer).Select(d => new { d.Kind, d.Key }).ToListAsync(ct);

        var contents = new ModuleContents();
        var read = modules.Select(m => (m.Key, m.TitleJson, Payload: ServedDefinitions.Parse(m.Payload))).ToList();
        foreach (var (key, _, payload) in read) contents.Add(key, payload ?? []);
        var touched = changed.Select(d => contents.ModuleOf(d.Kind, d.Key)).ToHashSet(StringComparer.Ordinal);

        Dictionary<string, object?> Row(string key, string name, string version, ModuleRelease? release) => new()
        {
            ["key"] = key, ["name"] = name, ["version"] = version, ["from"] = release?.Fits.From ?? "", ["to"] = release?.Fits.To ?? "",
            ["changes"] = TextIn(release?.Changes, request.Culture) ?? "", ["changedHere"] = touched.Contains(key),
        };
        var rows = from module in read
                   let release = ModuleRelease.Of(module.Payload)
                   let name = TextIn(ServedDefinitions.Parse(module.TitleJson), request.Culture) ?? module.Key
                   orderby name
                   select Row(module.Key, name, release?.Version ?? "", release);
        var core = Row("product", DefaultTexts.In(DefaultTexts.Text("version.core"), request.Culture), DefinitionPackages.ProductVersion, null);
        return GridRows.Answer([core, .. rows], request.Grid);
    }
}
