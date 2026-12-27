using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;

namespace PEMS.Persistence.Seed;

/// <summary>
/// SCRUM-579 (ADR-0014 cutover): the definitions that ship with the product (<c>definitions-system</c> next to the application, from
/// <c>Definitions/System</c>) are written into the definition tables as System definitions once per content, as the first part of the install (SCRUM-1397):
/// a fresh install gets them, an upgrade gets the new versions of the ones nobody changed. After this the engines read the database only; the files are not
/// an owner, they are the package this seeder installs. Idempotent.
/// </summary>
public static class SystemDefinitionSeeder
{
    public const string FolderName = "definitions-system";

    public static async Task<DefinitionShipResult> SeedAsync(IServiceProvider services, string? folder = null, CancellationToken ct = default)
    {
        var kinds = services.GetServices<IDefinitionKind>().ToList();
        var limits = services.GetService<DefinitionLimits>() ?? new DefinitionLimits();
        var root = folder ?? Path.Combine(AppContext.BaseDirectory, FolderName);
        var package = LoadPackage(kinds, limits, root);   // checks every file (a bad file stops the start); the old definitions they give, by old kind and key
        // SCRUM-1315: the definition tables store the files as they are, the four kinds (model, flow, screen, module) as containers; the engines read the
        // old keys through them
        var containers = LoadContainers(root);
        var result = await services.GetRequiredService<IDefinitionShipper>().ShipAsync(containers, "system", ct);
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("SystemDefinitionSeeder");
        log?.LogInformation("System definitions: {Created} created, {Upgraded} upgraded, {Unchanged} unchanged, {Kept} kept as customized, "
            + "{Customer} owned by customers.", result.Created, result.Upgraded, result.Unchanged, result.KeptCustomized, result.CustomerOwned);
        foreach (var problem in result.Problems) log?.LogError("System definition not shipped: {Problem}", problem);
        // SCRUM-1316: a customized container is upgraded member by member; the members the customer changed stay theirs
        foreach (var member in result.KeptMembers ?? []) log?.LogWarning("Customized member kept, the rest of its container upgraded: {Member}.", member);
        if (!result.Ok) throw new InvalidOperationException("System definitions could not be shipped: " + string.Join("; ", result.Problems.Take(10)));
        // SCRUM-1217: customised and customer definitions still written with one options list per rendered component get settings and inputs
        var upgraded = await services.GetRequiredService<IDefinitionShipper>().UpgradeStoredAsync(ct);
        if (upgraded > 0) log?.LogInformation("Definitions upgraded to settings and inputs: {Count} versions.", upgraded);
        // SCRUM-1397: what an administrator changed in a definition moves along when this version holds it in another container; before the steps that
        // archive the old rows
        var moved = await services.GetRequiredService<IDefinitionShipper>().CarryMovedAsync(containers, "system", ct);
        foreach (var member in moved.Carried) log?.LogInformation("Customized definition carried into its new container: {Member}.", member);
        foreach (var member in moved.Left)
            log?.LogWarning("Customized definition not carried, the product's is served: {Member} The customized version stays in the history.", member);
        await ArchiveOldAsync(services.GetRequiredService<IDefinitionShipper>(), package, containers, log, ct);
        services.GetService<ModuleSwitch>()?.Changed();   // SCRUM-1030: the module definitions may have changed; the appliers that follow read the switch again
        // SCRUM-1250 (N5, X2): what a stored row holds that nothing reads is told once per install, never a refusal to run
        if (log is not null && services.GetService<PEMS.Persistence.Context.PEMSDbContext>() is { } db)
        {
            try
            {
                foreach (var line in await StoredWarningsAsync(db, kinds, ct)) log.LogWarning("Stored definition: {Warning}", line);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "The stored definitions could not be checked for what nothing reads; the start goes on.");
            }
        }
        return result;
    }

    /// <summary>Takes the rows this version no longer serves out of service; nothing is deleted, and what a customer changed is told.</summary>
    private static async Task ArchiveOldAsync(IDefinitionShipper shipper, IReadOnlyList<ShippedDefinition> package, IReadOnlyList<ShippedDefinition> containers,
        ILogger? log, CancellationToken ct)
    {
        // SCRUM-1236: System rows the package no longer ships and the engine now derives (a conventional record action) are retired, unless a customer
        // changed them
        var retiredCustomized = new List<string>();
        // SCRUM-1315: judged by the old definitions the containers give (as before the move), plus the container rows themselves, which are shipped
        var shipped = package.Concat(containers.Where(c => c.Kind != DefinitionSections.Model)).ToList();
        var retired = package.Count == 0 ? 0 : await shipper.RetireSupersededAsync(shipped, "system", ct, retiredCustomized);
        if (retired > 0) log?.LogInformation("System definitions retired, now derived by convention: {Count}.", retired);
        // SCRUM-1270: a customized definition of a module converted to models is retired too; its version stays in the history, to be carried into the
        // module's models or screens by hand
        foreach (var key in retiredCustomized)
            log?.LogWarning("Customized definition retired, its module now runs on models: {Definition}. Its customized version stays in the history.", key);
        // SCRUM-1315: the old rows a stored container now holds are archived once (kept, no longer served; nothing is deleted)
        var archivedCustomized = new List<string>();
        var archived = containers.Count == 0 ? 0 : await shipper.ArchiveHeldAsync("system", ct, archivedCustomized);
        if (archived > 0) log?.LogInformation("Old definition rows archived, now served from their model, flow, screen or module: {Count}.", archived);
        foreach (var key in archivedCustomized)
            log?.LogWarning("Customized definition archived, its container now serves it: {Definition}. Its customized version stays in the history.", key);
        // SCRUM-1318 follow-up: the containers an earlier version shipped and this one does not (the shared screens of core) are archived once other
        // containers serve all they hold
        var keptUnshipped = new List<string>();
        var unshipped = await shipper.ArchiveUnshippedAsync(containers, ct, keptUnshipped);
        if (unshipped > 0) log?.LogInformation("Containers no longer shipped archived, other containers serve their definitions: {Count}.", unshipped);
        foreach (var key in keptUnshipped)
            log?.LogInformation("Container no longer shipped, kept published (customized, an open draft, or it still serves a definition): {Definition}.", key);
        // SCRUM-1250: the screens a shipped screen says it replaces (head "replaces") are archived, so the old address falls to the route table instead of
        // running a screen whose parts are gone
        var replacedCustomized = new List<string>();
        var replaced = await shipper.ArchiveReplacedAsync(containers, ct, replacedCustomized);
        if (replaced > 0) log?.LogInformation("Replaced screens archived, their address is answered by the route table: {Count}.", replaced);
        foreach (var key in replacedCustomized)
            log?.LogWarning("Customized definition archived, a shipped screen replaces it: {Definition}. Its customized version stays in the history.", key);
    }

    /// <summary>SCRUM-1359: what a run shipped, in a few words, for the start report (<see cref="PEMS.Persistence.Initialization.StartReport"/>).
    /// Pure.</summary>
    public static string Describe(DefinitionShipResult result)
        => $"{result.Created} created, {result.Upgraded} upgraded, {result.Unchanged} unchanged, {result.KeptCustomized} kept as customized, "
            + $"{result.CustomerOwned} owned by customers";

    /// <summary>
    /// SCRUM-1250 (N5, X2): the published rows of a kind no longer registered (nothing reads them; they are kept), and in every container an administrator
    /// changed or made what nothing reads
    /// (<see cref="PEMS.Persistence.Services.DefinitionService.UnreadErrors"/>). The product's untouched containers are the shipped files, which are
    /// checked by the tests.
    /// </summary>
    public static async Task<IReadOnlyList<string>> StoredWarningsAsync(PEMS.Persistence.Context.PEMSDbContext db, IReadOnlyCollection<IDefinitionKind> kinds,
        CancellationToken ct = default)
    {
        var lines = new List<string>();
        var known = kinds.Select(k => k.Key).Concat(DefinitionSections.ContainerKinds).ToHashSet(StringComparer.Ordinal);
        var stored = await db.Definitions.AsNoTracking().Where(d => d.PublishedVersionId != null).Select(d => new { d.AppKey, d.Kind, d.Key }).ToListAsync(ct);
        foreach (var d in stored.Where(d => !known.Contains(d.Kind)).OrderBy(d => d.Kind, StringComparer.Ordinal).ThenBy(d => d.Key, StringComparer.Ordinal))
            lines.Add($"{d.AppKey}:{d.Kind}:{d.Key} is of a kind no longer registered: it is kept, and nothing reads it.");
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

    // the form fields a stored container loses today (LostParts): told, never refused
    private static async Task<IReadOnlyList<DefinitionFieldError>> LostAsync(DefinitionSectionIndex? index, string appKey, string kind, string key,
        string payloadJson)
        => index is not null && System.Text.Json.Nodes.JsonNode.Parse(payloadJson) is System.Text.Json.Nodes.JsonObject payload
            && DefinitionSections.IsSectioned(kind, payload)
            ? await LostParts.FindAsync(kind, key, payload, null,
                (k, name) => Task.FromResult(k is "form" or "page" ? null : index.Find(k, name, appKey)?.Definition.PayloadJson)) : [];

    /// <summary>
    /// SCRUM-1315: every file of the package as it is, one shipped definition per file (a container under its own kind and key, with its sections), for the
    /// definition tables. The files are checked by <see cref="LoadPackage"/> first; this only reads their envelopes.
    /// </summary>
    public static IReadOnlyList<ShippedDefinition> LoadContainers(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        ShippedDefinitionFiles.Pieces(folder).Ship();   // the containers use the pieces of the modules
        var found = new List<ShippedDefinition>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            if (JsonNode.Parse(File.ReadAllText(file, Encoding.UTF8)) is not JsonObject root || root["payload"] is not JsonObject payload) continue;
            var kind = (string?)root["kind"];
            var key = (string?)root["key"];
            if (string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(key)) continue;
            found.Add(new ShippedDefinition(kind, key, (string?)root["appKey"] ?? "core", root["title"]?.ToJsonString() ?? "{}",
                root["description"]?.ToJsonString(), payload.ToJsonString()));
        }
        return found.OrderBy(d => d.Kind, StringComparer.Ordinal).ThenBy(d => d.AppKey, StringComparer.Ordinal)
            .ThenBy(d => d.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>Reads and checks the package with the same loader as the files (every text in both languages, every kind validated); a bad file stops the
    /// start.</summary>
    public static IReadOnlyList<ShippedDefinition> LoadPackage(IReadOnlyCollection<IDefinitionKind> kinds, DefinitionLimits limits, string folder)
    {
        if (!Directory.Exists(folder)) return [];
        // the package is read as files whatever the runtime ownership says: it is only the source of what the seeder installs
        var ownership = new DefinitionOwnership(kinds.ToDictionary(k => k.Key, _ => "files", StringComparer.Ordinal));
        using var reader = new FileDefinitionStore(kinds, limits,
            new DefinitionFileOptions { Folder = folder, Watch = false, FailOnInvalid = true }, ownership);
        // SCRUM-1313: a sectioned container (model, flow, screen, module) ships every old definition it holds and its own flat payload, each under its old
        // kind and key, so the definition tables get the same rows as before the move; the description is the file's, or the held definition's in its container
        return reader.All.OrderBy(d => d.Kind, StringComparer.Ordinal).ThenBy(d => d.AppKey, StringComparer.Ordinal).ThenBy(d => d.Key, StringComparer.Ordinal)
            .Select(d => new ShippedDefinition(d.Kind, d.Key, d.AppKey, d.TitleJson ?? "{}", reader.DescriptionOf(d.Kind, d.Key, d.AppKey), d.PayloadJson))
                .ToList();
    }
}
