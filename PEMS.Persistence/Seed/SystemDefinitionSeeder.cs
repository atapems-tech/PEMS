using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;

namespace PEMS.Persistence.Seed;

/// <summary>
/// SCRUM-579 (ADR-0014 cutover): the definitions that ship with the product (<c>definitions-system</c> next to the application, from <c>Definitions/System</c>) are written into the definition tables as System
/// definitions at every start: a fresh install gets them, an upgrade gets the new versions of the ones nobody changed. After this the engines read the database only; the files are not an owner, they are the
/// package this seeder installs. Idempotent.
/// </summary>
public static class SystemDefinitionSeeder
{
    public const string FolderName = "definitions-system";

    public static async Task<DefinitionShipResult> SeedAsync(IServiceProvider services, string? folder = null, CancellationToken ct = default)
    {
        var kinds = services.GetServices<IDefinitionKind>().ToList();
        var limits = services.GetService<DefinitionLimits>() ?? new DefinitionLimits();
        var package = LoadPackage(kinds, limits, folder ?? Path.Combine(AppContext.BaseDirectory, FolderName));
        var result = await services.GetRequiredService<IDefinitionShipper>().ShipAsync(package, "system", ct);
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("SystemDefinitionSeeder");
        log?.LogInformation("System definitions: {Created} created, {Upgraded} upgraded, {Unchanged} unchanged, {Kept} kept as customized, {Customer} owned by customers.", result.Created, result.Upgraded, result.Unchanged, result.KeptCustomized, result.CustomerOwned);
        foreach (var problem in result.Problems) log?.LogError("System definition not shipped: {Problem}", problem);
        if (!result.Ok) throw new InvalidOperationException("System definitions could not be shipped: " + string.Join("; ", result.Problems.Take(10)));
        // SCRUM-1217: customised and customer definitions still written with one options list per rendered component get settings and inputs
        var upgraded = await services.GetRequiredService<IDefinitionShipper>().UpgradeStoredAsync(ct);
        if (upgraded > 0) log?.LogInformation("Definitions upgraded to settings and inputs: {Count} versions.", upgraded);
        // SCRUM-1236: System rows the package no longer ships and the engine now derives (a conventional record action) are retired, unless a customer changed them
        var retiredCustomized = new List<string>();
        var retired = package.Count == 0 ? 0 : await services.GetRequiredService<IDefinitionShipper>().RetireSupersededAsync(package, "system", ct, retiredCustomized);
        if (retired > 0) log?.LogInformation("System definitions retired, now derived by convention: {Count}.", retired);
        // SCRUM-1270: a customized definition of a module converted to models is retired too; its version stays in the history, to be carried into the module's models or screens by hand
        foreach (var key in retiredCustomized) log?.LogWarning("Customized definition retired, its module now runs on models: {Definition}. Its customized version stays in the history.", key);
        services.GetService<ModuleSwitch>()?.Changed();   // SCRUM-1030: the module definitions may have changed; the appliers that follow read the switch again
        return result;
    }

    /// <summary>Reads and checks the package with the same loader as the files (every text in both languages, every kind validated); a bad file stops the start.</summary>
    public static IReadOnlyList<ShippedDefinition> LoadPackage(IReadOnlyCollection<IDefinitionKind> kinds, DefinitionLimits limits, string folder)
    {
        if (!Directory.Exists(folder)) return [];
        // the package is read as files whatever the runtime ownership says: it is only the source of what the seeder installs
        var ownership = new DefinitionOwnership(kinds.ToDictionary(k => k.Key, _ => "files", StringComparer.Ordinal));
        using var reader = new FileDefinitionStore(kinds, limits, new DefinitionFileOptions { Folder = folder, Watch = false, FailOnInvalid = true }, ownership);
        return reader.All.OrderBy(d => d.Kind, StringComparer.Ordinal).ThenBy(d => d.AppKey, StringComparer.Ordinal).ThenBy(d => d.Key, StringComparer.Ordinal).Select(d =>
        {
            string? description = null;
            var path = Path.Combine(folder, d.Kind, d.AppKey, d.Key + ".json");
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject envelope && envelope["description"] is { } desc) description = desc.ToJsonString();
            return new ShippedDefinition(d.Kind, d.Key, d.AppKey, d.TitleJson ?? "{}", description, d.PayloadJson);
        }).ToList();
    }
}
