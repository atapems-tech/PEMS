using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;

namespace PEMS.Persistence.Seed;

/// <summary>The definitions that ship with the product (<c>definitions-system</c> next to the application, from
/// <c>Definitions/System</c>) are written into the definition tables as System definitions once per content, as the first part of the install: a fresh
/// install gets them, an upgrade gets the new versions of the ones nobody changed. Later changes stand in migration files beside them (<see
/// cref="DefinitionMigrations"/>). After this the engines read the database only; the files are not an owner,
/// they are the package this seeder installs. Idempotent.</summary>
public static class SystemDefinitionSeeder
{
    public const string FolderName = "definitions-system";

    public static async Task<DefinitionShipResult> SeedAsync(IServiceProvider services, string? folder = null, CancellationToken ct = default)
    {
        var root = folder ?? Path.Combine(AppContext.BaseDirectory, FolderName);
        InstalledSeeds.Take(() => ShippedDefinitionFiles.Held(root));   // first: the services of the install ask for them
        var kinds = services.GetServices<IDefinitionPart>().ToList();
        var limits = services.GetService<DefinitionLimits>() ?? new DefinitionLimits();
        CheckPackage(kinds, limits, root);   // a bad file stops the start
        var package = LoadContainers(root);
        var shipper = services.GetRequiredService<IDefinitionShipper>();
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("SystemDefinitionSeeder");
        var db = services.GetService<PEMS.Persistence.Context.PEMSDbContext>();
        // what a database of an earlier version holds is converted once, before anything of this version reads it
        ConversionStep[] steps = [new FourKindsStep(), .. MovedKeysStep.All(), .. MovedWordsStep.All(package), new ModelTablesStep(), new SeedStateStep()];
        var leftovers = new LeftoversStep(package);   // of a new database: nothing
        if (db is not null && !await db.Definitions.AnyAsync(ct)) steps = [.. steps, leftovers];
        if (db is not null && await ConversionStep.RunAsync(db, steps, log, ct)) await shipper.ReadReferencesAsync(ct);
        var migrations = DefinitionMigrations.Of(root);
        if (db is not null) package = await DefinitionMigrations.PackageAsync(db, migrations, package, log, ct);
        var decisions = services.GetService<ShipDecisions>();
        var result = await shipper.ShipAsync(package, "system", ct, decisions);
        log?.LogInformation("System definitions: {Created} created, {Upgraded} upgraded, {Unchanged} unchanged, {Kept} kept as customized, "
            + "{Customer} owned by customers.", result.Created, result.Upgraded, result.Unchanged, result.KeptCustomized, result.CustomerOwned);
        foreach (var problem in result.Problems) log?.LogError("System definition not shipped: {Problem}", problem);
        // A customized definition is upgraded part by part; the parts the customer changed stay theirs
        foreach (var member in result.KeptMembers ?? []) log?.LogWarning("Customized member kept, the rest of its definition upgraded: {Member}.", member);
        foreach (var one in result.Behind ?? [])
            log?.LogWarning("Customized definition without the product's changes, they do not fit: {Definition} Correct it in the editor; every start tries again.", one);
        if (!result.Ok) throw new InvalidOperationException("System definitions could not be shipped: " + string.Join("; ", result.Problems.Take(10)));
        // What an administrator changed in a part moves along when this version holds it in another definition; before the old rows are archived
        var moved = await shipper.CarryMovedAsync(package, "system", ct);
        foreach (var member in moved.Carried) log?.LogInformation("Customized definition carried to its new place: {Member}.", member);
        foreach (var member in moved.Left)
            log?.LogWarning("Customized definition not carried, the product's is served: {Member} The customized version stays in the history.", member);
        decisions?.Tell([.. result.Behind ?? [], .. moved.Left], result.KeptMembers ?? []);
        foreach (var conflict in decisions?.Open ?? []) log?.LogWarning("Changed here and by the product, the customer's stays: {Place}.", conflict.Place);
        var kept = new List<string>();
        var archived = await shipper.ArchiveUnshippedAsync(package, ct, kept);
        if (archived > 0) log?.LogInformation("Definitions no longer shipped archived: {Count}.", archived);
        foreach (var key in kept)
            log?.LogInformation(
                "Definition no longer shipped, kept published (customized, an open draft or still used): {Definition}.", key);
        if (db is not null) await ConversionStep.RunAsync(db, [leftovers], log, ct);
        if (db is not null) await DefinitionMigrations.RecordAsync(db, migrations, log, ct);
        services.GetService<ModuleSwitch>()?.Changed();   // the module definitions may have changed; the appliers that follow read the switch again
        // What a stored row holds that nothing reads is told once per install, never a refusal to run
        if (log is not null && db is not null)
        {
            try
            {
                foreach (var line in await StoredWarningsAsync(db, ct)) log.LogWarning("Stored definition: {Warning}", line);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "The stored definitions could not be checked for what nothing reads; the start goes on.");
            }
        }
        return result;
    }

    /// <summary>What a run shipped, in a few words, for the start report (<see cref="PEMS.Persistence.Initialization.StartReport"/>). Pure.</summary>
    public static string Describe(DefinitionShipResult result)
        => $"{result.Created} created, {result.Upgraded} upgraded, {result.Unchanged} unchanged, {result.KeptCustomized} kept as customized, "
            + $"{result.CustomerOwned} owned by customers";

    /// <summary>What nothing reads in the definitions an administrator changed or made
    /// (<see cref="PEMS.Persistence.Services.DefinitionService.UnreadErrors"/>), and the form fields one loses today. The product's untouched definitions are
    /// the shipped files, which are checked by the tests.</summary>
    public static async Task<IReadOnlyList<string>> StoredWarningsAsync(PEMS.Persistence.Context.PEMSDbContext db, CancellationToken ct = default)
    {
        var lines = new List<string>();
        var containers = DefinitionSections.ContainerKinds.ToList();
        var changed = await db.Definitions.AsNoTracking()
            .Where(d => containers.Contains(d.Kind) && d.PublishedVersionId != null
                && (d.IsCustomized || d.Origin == PEMS.Domain.Entities.Definitions.DefinitionOrigin.Customer))
            .Select(d => new { d.AppKey, d.Kind, d.Key, d.PublishedVersion!.PayloadJson }).ToListAsync(ct);
        var index = changed.Count == 0 ? null : await PEMS.Persistence.Services.DefinitionStore.BuildSectionsAsync(db, ct);
        foreach (var d in changed)
            foreach (var e in PEMS.Persistence.Services.DefinitionService.UnreadErrors(d.Kind, d.PayloadJson)
                .Concat(await LostAsync(index, d.AppKey, d.Kind, d.Key, d.PayloadJson)))
                lines.Add($"{d.AppKey}:{d.Kind}:{d.Key} {e.Pointer}: {e.Message}");
        return lines;
    }

    private static async Task<IReadOnlyList<DefinitionFieldError>> LostAsync(DefinitionSectionIndex? index, string appKey, string kind, string key,
        string payloadJson)
        => index is not null && System.Text.Json.Nodes.JsonNode.Parse(payloadJson) is System.Text.Json.Nodes.JsonObject payload
            ? await LostParts.FindAsync(kind, key, payload, null,
                (k, name) => Task.FromResult(k is "form" or "page" ? null : index.Find(k, name, appKey)?.Definition.PayloadJson)) : [];

    /// <summary>Before the database answers: the page of the start is drawn from the package in <paramref name="program"/>. The start reads what is installed
    /// in its place, as soon as the install has run.</summary>
    public static void HoldShipped(string program)
    {
        var folder = Path.Combine(program, FolderName);
        InstalledSeeds.Take(() =>
        {
            ShippedDefinitionFiles.Pieces(folder).Ship();
            return ShippedDefinitionFiles.Held(folder);
        });
    }

    /// <summary>Every definition of the package, one for each file, as the migration files leave it, for the definition tables. <see cref="CheckPackage"/> checks the files; this only
    /// reads their envelopes.</summary>
    public static IReadOnlyList<ShippedDefinition> LoadContainers(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        ShippedDefinitionFiles.Pieces(folder).Ship();   // the definitions use the pieces of the modules
        return ShippedDefinitionFiles.Envelopes(folder).Select(d => ShippedDefinitionFiles.Shipped(d.Envelope)).OfType<ShippedDefinition>().OrderBy(d => d.Kind, StringComparer.Ordinal).ThenBy(d => d.AppKey, StringComparer.Ordinal)
            .ThenBy(d => d.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>Reads and checks the package with the same loader as the files (every text in both languages, every part by its kind); a bad file stops the
    /// start. Answers the parts the files give.</summary>
    public static IReadOnlyList<PublishedDefinition> CheckPackage(IReadOnlyCollection<IDefinitionPart> kinds, DefinitionLimits limits, string folder)
    {
        if (!Directory.Exists(folder)) return [];
        var reader = new FileDefinitionStore(kinds, limits, new DefinitionFileOptions { Folder = folder });
        return reader.All;
    }
}
