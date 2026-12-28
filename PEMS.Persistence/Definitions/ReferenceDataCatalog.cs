using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;

namespace PEMS.Persistence.Definitions;

/// <summary>SCRUM-803: the lists that ship as reference data and where their rows live. SCRUM-1250: the running application reads them from the definition
/// store (<see cref="ApplyStoredAsync(IServiceProvider, string, CancellationToken)"/>).</summary>
public static class ReferenceDataCatalog
{
    public const string Folder = "reference-data";
    private static readonly Lazy<IReadOnlyList<KeyValuePair<string, ReferenceTable>>> Shipped =
        new(() => Tables(ShippedDefinitionFiles.OfKind(Path.Combine(AppContext.BaseDirectory, "definitions-system"), Folder)
            .SelectMany(d => ReferenceDataKind.Lists(d.Key, d.PayloadJson)).Select(l => (l.Key, l.PayloadJson))));
    private static readonly Lazy<IReadOnlyList<string>> Lists = new(() => Ordered(new(Shipped.Value)));

    /// <summary>SCRUM-1348: the shipped lists that name their table, in the order they are applied: a list follows the lists of the tables it names.</summary>
    public static IReadOnlyList<string> ListKeys => Lists.Value;

    /// <summary>The lists that name their table, with it.</summary>
    private static List<KeyValuePair<string, ReferenceTable>> Tables(IEnumerable<(string Key, string PayloadJson)> lists)
        => lists.Select(l => (l.Key, Table: ReferenceTable.Of(l.PayloadJson))).Where(l => l.Table is not null)
            .Select(l => KeyValuePair.Create(l.Key, l.Table!)).ToList();

    private static List<string> Ordered(Dictionary<string, ReferenceTable> lists)
    {
        var ordered = new List<string>();
        while (lists.Count > 0)
        {
            var waiting = lists.Values.Select(t => t.Entity).ToHashSet(StringComparer.Ordinal);
            var ready = lists.Where(l => !l.Value.Needs.Any(waiting.Contains)).Select(l => l.Key).Order(StringComparer.Ordinal).ToList();
            if (ready.Count == 0)
                throw new InvalidOperationException("The reference lists name each other in a circle: " + string.Join(", ", lists.Keys));
            foreach (var key in ready) lists.Remove(key);
            ordered.AddRange(ready);
        }
        return ordered;
    }

    /// <summary>
    /// The payload of a shipped list: definitions-system/reference-data/core/{list}.json, or (SCRUM-1230) the inner list of that key in a bundle file of
    /// the folder (platform.json).
    /// SCRUM-1313: or the same definition held in the <c>seed</c> section of a container (<see cref="ShippedDefinitionFiles"/>).
    /// </summary>
    public static string LoadPayload(string list, string? folder = null)
    {
        var root = folder ?? Path.Combine(AppContext.BaseDirectory, "definitions-system");
        var path = Path.Combine(root, Folder, "core", list + ".json");
        var shipped = ShippedDefinitionFiles.OfKind(root, Folder).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
        if (shipped.FirstOrDefault(d => d.Key == list) is { } own && !ReferenceDataKind.IsBundle(own.PayloadJson)) return own.PayloadJson;
        foreach (var definition in shipped)
            if (ReferenceDataKind.IsBundle(definition.PayloadJson) && ReferenceDataKind.Lists(definition.Key, definition.PayloadJson)
                .FirstOrDefault(l => l.Key == list) is { PayloadJson: { } found })
                return found;
        throw new FileNotFoundException($"The reference data definition '{list}' is not shipped.", path);
    }

    /// <summary>
    /// SCRUM-1230: the published lists, one entry per list key. A bundle gives one entry per inner list under the inner key (the ListKey its rows are
    /// remembered under), so moving lists into a bundle changes no stored state. A stored single-list definition whose key a bundle also carries is an old
    /// copy (the shipper does not retire a definition whose file is gone): an untouched system copy is skipped, a customized or customer copy wins over the
    /// bundle's list, as any customized definition does, and is reported.
    /// </summary>
    public static async Task<IReadOnlyList<PublishedDefinition>> EffectiveAsync(PEMSDbContext db, IReadOnlyList<PublishedDefinition> published,
        List<string> problems, CancellationToken ct = default)
    {
        var bundled = published.Where(d => ReferenceDataKind.IsBundle(d.PayloadJson))
            .SelectMany(d => ReferenceDataKind.Lists(d.Key, d.PayloadJson)
                .Select(l => new PublishedDefinition(d.Kind, l.Key, d.AppKey, d.VersionNumber, l.PayloadJson, d.ContentHash,
                d.TitleJson) { Module = d.Module })).ToList();
        var bundledKeys = bundled.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        var singles = published.Where(d => !ReferenceDataKind.IsBundle(d.PayloadJson)).ToList();
        var overlap = singles.Where(d => bundledKeys.Contains(d.Key)).Select(d => d.Key).ToList();
        HashSet<string> kept = overlap.Count == 0 ? [] : (await db.Definitions.AsNoTracking()
            .Where(d => d.Kind == Folder && overlap.Contains(d.Key) && (d.Origin != PEMS.Domain.Entities.Definitions.DefinitionOrigin.System || d.IsCustomized))
                .Select(d => d.Key).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        foreach (var key in kept)
            problems.Add(InstallNote.Kept($"reference-data {key}: the stored list was customized and is applied instead of the shipped list of the same "
                + "key in a bundle."));
        return singles.Where(d => !bundledKeys.Contains(d.Key) || kept.Contains(d.Key)).Concat(bundled.Where(l => !kept.Contains(l.Key))).ToList();
    }

    /// <summary>
    /// SCRUM-1250 (N9): applies the list the definition store publishes to its table: what an install runs for a list (the shipped definitions are stored
    /// before the seeders run) and what follows a publish or an undo. The rules of the rows are the same whoever changed the list. A list the store does
    /// not hold is read from the shipped file, as before. A stored list that cannot be applied is reported and leaves its table as it is; it never stops
    /// the start. Returns what was not applied.
    /// </summary>
    public static async Task<IReadOnlyList<string>> ApplyStoredAsync(IServiceProvider services, string list, CancellationToken ct = default)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        var published = services.GetService<IDefinitionStore>() is { } store
            ? (await EffectiveAsync(db, await store.ListPublishedAsync(Folder, "core", ct), [], ct)).FirstOrDefault(d => d.Key == list) : null;
        if (published is null) return Kept(list, await ApplyAsync(db, list, null, ct));
        try { return Kept(list, await ApplyPayloadAsync(db, list, published.PayloadJson, ct)); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException or InvalidCastException
            or OverflowException or DbUpdateException)
        {
            db.ChangeTracker.Clear();   // nothing of the failed list is saved with what follows
            services.GetService<ILoggerFactory>()?.CreateLogger("ReferenceDataCatalog")
                .LogError(ex, "The published reference data list {List} cannot be applied; its table is left as it is.", list);
            return [$"reference-data {list}: not applied, {ex.Message}"];
        }
    }

    /// <summary>SCRUM-1250 (N9): every list that names a table, at the start and after a publish or an undo of reference data: the shipped ones and
    /// (SCRUM-1455) the ones an administrator added.</summary>
    public static async Task<IReadOnlyList<string>> ApplyStoredAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var problems = new List<string>();
        var tables = new Dictionary<string, ReferenceTable>(Shipped.Value);
        if (services.GetService<IDefinitionStore>() is { } store)
            foreach (var (list, table) in Tables((await EffectiveAsync(services.GetRequiredService<PEMSDbContext>(),
                await store.ListPublishedAsync(Folder, "core", ct), [], ct)).Select(l => (l.Key, l.PayloadJson)))) tables[list] = table;
        var lists = ListKeys;
        try { lists = Ordered(tables); } catch (InvalidOperationException ex) { problems.Add(ex.Message); }
        foreach (var list in lists) problems.AddRange(await ApplyStoredAsync(services, list, ct));
        return problems;
    }

    private static IReadOnlyList<string> Kept(string list, ReferenceDataApplyResult result)
        => result.UpstreamChanged.Select(row => InstallNote.Kept($"reference-data {list}: a row of the customer is kept ({row})."))
            .Concat(result.Unresolved.Select(row => $"reference-data {list}: a row is skipped ({row}).").Select(t => result.AddOnly ? InstallNote.Kept(t) : t))
                .ToList();

    /// <summary>Applies the shipped file of a list to its table.</summary>
    public static Task<ReferenceDataApplyResult> ApplyAsync(PEMSDbContext db, string list, string? folder = null, CancellationToken ct = default)
        => ApplyPayloadAsync(db, list, LoadPayload(list, folder), ct);

    /// <summary>SCRUM-1348: the list names its table; a customized copy from before that input takes the table of the shipped list.</summary>
    private static async Task<ReferenceDataApplyResult> ApplyPayloadAsync(PEMSDbContext db, string list, string payload, CancellationToken ct)
    {
        var table = ReferenceTable.Of(payload) ?? ReferenceTable.Of(LoadPayload(list))
            ?? throw new ArgumentException($"The reference data list '{list}' names no table.", nameof(list));
        var apply = typeof(ReferenceDataCatalog).GetMethod(nameof(ApplyTableAsync),
            BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(Entity(db, table.Entity).ClrType);
        return await (Task<ReferenceDataApplyResult>)apply.Invoke(null, [db, list, payload, table, ct])!;
    }

    private static async Task<ReferenceDataApplyResult> ApplyTableAsync<T>(PEMSDbContext db, string list, string payload, ReferenceTable table,
        CancellationToken ct) where T : class, new()
    {
        List<ReferenceLookup> Targets(IReadOnlyDictionary<string, ReferenceTarget> named) => named.Select(t =>
        {
            var entity = Entity(db, t.Value.Entity);
            return new ReferenceLookup(t.Key, entity.ClrType, t.Value.Code, entity.FindPrimaryKey()!.Properties.Single().Name) { Aliases = t.Value.Aliases,
                Active = t.Value.Active, Optional = t.Value.Optional };
        }).ToList();
        void OnCreate(T row)
        {
            Set(row, "IsSystemDefault", true);   // the product's own row
            foreach (var (name, value) in table.Defaults)
                if (!Set(row, name, value)) throw new InvalidOperationException($"'{name}' is not a property of {typeof(T).Name} (list '{list}').");
        }
        var binding = new ReferenceListBinding<T>(list, table.Key, Property<T>("IsActive")?.Name, OnCreate, table.MatchBy, Targets(table.Lookups)) 
        {
            AddOnly = table.AddOnly, WhenNone = table.WhenNone, OnlyEmpty = table.OnlyEmpty, FillEmpty = table.FillEmpty, Name = table.Name,
                Aliases = table.Aliases, Links = Targets(table.Links),
        };
        return await new ReferenceDataApplier(db).ApplyAsync(payload, binding, ct);
    }

    private static Microsoft.EntityFrameworkCore.Metadata.IEntityType Entity(PEMSDbContext db, string name)
        => db.Model.GetEntityTypes().FirstOrDefault(e => e.ClrType.Name == name)
            ?? throw new InvalidOperationException($"'{name}' is not an entity of the database.");

    private static PropertyInfo? Property<T>(string name) => typeof(T).GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

    private static bool Set<T>(T row, string name, object value)
    {
        if (Property<T>(name) is not { } property) return false;
        property.SetValue(row, value is string text ? ReferenceDataApplier.Parse(text, property.PropertyType) : value);
        return true;
    }
}
