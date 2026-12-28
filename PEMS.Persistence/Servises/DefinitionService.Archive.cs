using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Persistence.Services;

/// <summary>What the start takes out of publication: the old rows a container holds, and the ones the package no longer ships. Nothing is deleted.</summary>
public sealed partial class DefinitionService
{
    /// <summary>The kinds the product once brought along without a row, so that a customer's change of one is a row of the customer's own.</summary>
    private static readonly IReadOnlyList<string> TemplateKinds = ["component", "layout"];

    /// <summary>The old kinds a container may hold (members and heads): their rows are archived once a stored container holds them.</summary>
    public static readonly IReadOnlyList<string> ArchivedKinds =
        ["record-type", "workflow", "page", "form", "data-source", "action", "permission-set", "help-article", "route", "reference-data",
            .. TemplateKinds, "model", "screen", "module",
         MenuSection.Kind];   // a module's menu (a menu row an administrator changed is not held: DefinitionStore.BuildSectionsAsync)

    /// <summary>
    /// Every published old row that a stored container now holds (an old kind, or a model, screen or
    /// module of the old shape under a key another container gives) is archived: its published version becomes Retired and it is no longer served; the row,
    /// its history and its grants stay, and nothing is deleted. A container row is never archived. Idempotent: an archived row has no published version, so
    /// a second run finds nothing. A customized or customer row is archived too (its version stays in the history) and named in
    /// <paramref name="archivedCustomized"/>, so the seeder can say so.
    /// </summary>
    public async Task<int> ArchiveHeldAsync(string actor, CancellationToken ct = default, ICollection<string>? archivedCustomized = null)
    {
        var index = await DefinitionStore.BuildSectionsAsync(_db, ct);
        if (index.Count == 0) return 0;
        var kinds = ArchivedKinds.ToList();
        var published = await _db.Definitions.AsNoTracking().Where(d => kinds.Contains(d.Kind) && d.PublishedVersionId != null)
            .Select(d => new { d.DefinitionId, d.Kind, d.Key, d.AppKey }).ToListAsync(ct);
        var ids = published.Where(d => index.Find(d.Kind, d.Key, d.AppKey) is { SameRow: false } && !index.IsContainer(d.Kind, d.Key, d.AppKey))
            .Select(d => d.DefinitionId).ToList();
        return await ArchiveRowsAsync(ids, (def, version) =>
        {
            if (DefinitionSections.IsStoredContainer(def.Kind, version.PayloadJson)) return false;
            if (def.IsCustomized || def.Origin == DefinitionOrigin.Customer) archivedCustomized?.Add($"{def.Kind} {def.Key}");
            return true;
        }, ct);
    }

    /// <summary>
    /// A container an earlier version of the product shipped and this one does not
    /// (the shared screens of the module core, whose members the module containers took over) is archived the same way: Retired, no longer published,
    /// nothing deleted. Only a row that is the product's and untouched (Origin System, not customized, published as it was shipped, no open draft) and that
    /// the product moved: another published container serves a definition it holds. What it still served alone the product gave up; a definition of the
    /// customer that uses such a part keeps it published, and so does holding nothing that moved. A row that does not pass is named in
    /// <paramref name="kept"/>. Idempotent.
    /// </summary>
    public async Task<int> ArchiveUnshippedAsync(IReadOnlyList<ShippedDefinition> package, CancellationToken ct = default, ICollection<string>? kept = null)
    {
        if (package.Count == 0) return 0;   // no package says nothing about what is no longer shipped
        var shipped = package.Select(p => (p.Kind, p.AppKey, p.Key)).ToHashSet();
        var kinds = DefinitionSections.ContainerKinds.ToList();
        var rows = await _db.Definitions.AsNoTracking().Where(d => kinds.Contains(d.Kind) && d.Origin == DefinitionOrigin.System
            && d.PublishedVersionId != null)
            .Select(d => new { d.DefinitionId, d.Kind, d.Key, d.AppKey, Untouched = !d.IsCustomized && d.PublishedVersionId == d.ShippedVersionId
                && !d.Versions.Any(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated) }).ToListAsync(ct);
        rows.RemoveAll(d => shipped.Contains((d.Kind, d.AppKey, d.Key)));
        // what a shipped container holds too is served from that one, whichever key comes first
        var index = await DefinitionStore.BuildSectionsAsync(_db, ct, rows.Where(d => d.Untouched).Select(d => (d.AppKey, d.Kind, d.Key)).ToHashSet());
        var used = (await _db.DefinitionReferences.AsNoTracking().Where(r => r.FromVersion!.Definition!.IsCustomized
            || r.FromVersion.Definition.Origin == DefinitionOrigin.Customer).Select(r => new { r.ToKind, r.ToKey }).Distinct().ToListAsync(ct))
            .Select(r => (r.ToKind, r.ToKey)).ToHashSet();
        var needed = index.All.Where(h => used.Contains((h.Definition.Kind, h.Definition.Key)))
            .Select(h => (h.ContainerKind, h.ContainerAppKey, h.ContainerKey)).ToHashSet();
        rows.RemoveAll(d => !index.IsContainer(d.Kind, d.Key, d.AppKey));
        var ids = rows.Where(d => d.Untouched && !needed.Contains((d.Kind, d.AppKey, d.Key))).Select(d => d.DefinitionId).ToList();
        var gone = new HashSet<string>(StringComparer.Ordinal);
        var archived = await ArchiveRowsAsync(ids, (def, version) => !def.IsCustomized && def.Origin == DefinitionOrigin.System
            && JsonNode.Parse(version.PayloadJson) is JsonObject payload
            && DefinitionSections.Expand(def.Kind, def.Key, payload, index.Pieces).Definitions.Any(d => index.Find(d.Kind, d.Key, d.AppKey ?? def.AppKey)
                is { } held && (held.ContainerKind, held.ContainerKey) != (def.Kind, def.Key)) && gone.Add($"{def.Kind} {def.Key}"), ct);
        foreach (var name in rows.Select(d => $"{d.Kind} {d.Key}").Where(n => !gone.Contains(n))) kept?.Add(name);
        return archived;
    }

    /// <summary>The "replaces" rule of the screens of the package (<see cref="DefinitionSections.Replaced"/>); see <see
    /// cref="IDefinitionShipper.ArchiveReplacedAsync"/>.</summary>
    public async Task<int> ArchiveReplacedAsync(IReadOnlyList<ShippedDefinition> package, CancellationToken ct = default,
        ICollection<string>? archivedCustomized = null)
    {
        var shipped = package.Select(p => (p.Kind, p.AppKey, p.Key)).ToHashSet();
        var replaced = new HashSet<(string Kind, string Key)>();
        foreach (var item in package.Where(p => p.Kind == DefinitionSections.Screen))
            if (JsonNode.Parse(item.PayloadJson) is JsonObject payload)
                foreach (var row in DefinitionSections.Replaced(item.Kind, item.Key, payload)) replaced.Add(row);
        if (replaced.Count == 0) return 0;
        var kinds = replaced.Select(r => r.Kind).Distinct().ToList();
        var keys = replaced.Select(r => r.Key).Distinct().ToList();
        var rows = await _db.Definitions.AsNoTracking().Where(d => d.PublishedVersionId != null && kinds.Contains(d.Kind) && keys.Contains(d.Key))
            .Select(d => new { d.DefinitionId, d.Kind, d.Key, d.AppKey }).ToListAsync(ct);
        var ids = rows.Where(d => replaced.Contains((d.Kind, d.Key)) && !shipped.Contains((d.Kind, d.AppKey, d.Key))).Select(d => d.DefinitionId).ToList();
        return await ArchiveRowsAsync(ids, (def, _) =>
        {
            if (def.IsCustomized || def.Origin == DefinitionOrigin.Customer) archivedCustomized?.Add($"{def.Kind} {def.Key}");
            return true;
        }, ct);
    }

    private async Task<int> ArchiveRowsAsync(IReadOnlyList<int> ids, Func<Definition, DefinitionVersion, bool> may, CancellationToken ct)
    {
        var archived = 0;
        var touched = new HashSet<string>(StringComparer.Ordinal);
        foreach (var batch in ids.Chunk(200))
        {
            var rows = await _db.Definitions.Include(d => d.PublishedVersion).Where(d => batch.Contains(d.DefinitionId)).ToListAsync(ct);
            var now = _clock.GetUtcNow().UtcDateTime;
            foreach (var def in rows.Where(d => d.PublishedVersion is { } version && may(d, version)))
            {
                Unpublish(def, now);
                touched.Add(def.Kind);
                archived++;
            }
            await _db.SaveChangesAsync(ct);
            _db.ChangeTracker.Clear();
        }
        foreach (var kind in touched) await SaveStampAsync(kind, ct);
        _db.ChangeTracker.Clear();
        return archived;
    }

    private async Task SaveStampAsync(string kind, CancellationToken ct)
    {
        await BumpStampAsync(kind, ct);
        await _db.SaveChangesAsync(ct);
        _store.Evict(kind);
    }

    /// <summary>The old kinds whose definitions of a converted module the models replace (a permission set, a route, a menu or a workflow stays until retired
    /// by hand).</summary>
    private static readonly HashSet<string> ConvertedKinds = new(StringComparer.Ordinal) { "record-type", "page", "form", "action",
        "data-source", "reference-data" };

    public async Task<int> RetireSupersededAsync(IReadOnlyList<ShippedDefinition> package, string actor, CancellationToken ct = default,
        ICollection<string>? retiredCustomized = null)
    {
        var shipped = package.Select(p => (p.Kind, p.AppKey, p.Key)).ToHashSet();
        // a module whose models the package ships is converted to the four kinds; its old definitions keyed "m-..." of the kinds
        // the models replace (record types, pages, forms, actions, data sources, reference data) that the package no longer ships are retired like a
        // convention's, since the models, their derived screens and its screens now serve them
        var converted = package.Where(p => p.Kind == SlugKinds.Model && p.Key.IndexOf('.') > 0).Select(p => p.Key[..p.Key.IndexOf('.')])
            .Where(m => m != Slug.AdminModule).Select(m => m + "-").ToHashSet(StringComparer.Ordinal);
        // A record type whose key does not start with the module of its model is named by the model itself (legacy.recordType), with what was keyed after it
        var replaced = package.Where(p => p.Kind == SlugKinds.Model).Select(p => ConvertedKeys.RecordTypeOf(p.PayloadJson)).OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        converted.UnionWith(replaced.Select(type => type + "-"));
        // a package without a kind says nothing about what of it is no longer shipped
        var kinds = _kinds.Keys.Where(k => package.Any(p => p.Kind == k)).ToList();
        var ids = (await _db.Definitions.AsNoTracking().Where(d => kinds.Contains(d.Kind) && d.Origin == DefinitionOrigin.System
            && d.PublishedVersionId != null)
            .Select(d => new { d.DefinitionId, d.Kind, d.AppKey, d.Key }).ToListAsync(ct)).Where(d => !shipped.Contains((d.Kind, d.AppKey, d.Key))).Select(d
                => d.DefinitionId).ToList();
        var candidates = new List<Definition>();   // the few the package no longer ships, with their payload
        foreach (var batch in ids.Chunk(200))
            candidates.AddRange(await _db.Definitions.Include(d => d.PublishedVersion).Where(d => batch.Contains(d.DefinitionId)).ToListAsync(ct));

        var retired = 0;
        foreach (var rows in candidates.Where(d => MaySupersede(d, converted, replaced)).GroupBy(d => d.Kind).OrderBy(g => kinds.IndexOf(g.Key)))
        {
            foreach (var def in rows)
            {
                if (def.IsCustomized) retiredCustomized?.Add($"{def.Kind} {def.Key}");
                Unpublish(def, _clock.GetUtcNow().UtcDateTime);          // the engine now derives the definition
                retired++;
            }
            await SaveStampAsync(rows.Key, ct);
        }
        _db.ChangeTracker.Clear();
        return retired;
    }

    private bool MaySupersede(Definition def, IReadOnlySet<string> converted, IReadOnlySet<string> replaced)
    {
        if (def.PublishedVersion is not { } published) return false;
        if (!Runs(def, published.PayloadJson)) return true;
        // a customized row still wins over a convention; not over a converted module, whose old record table the model took over (a
        // published record type would make it again, empty) and whose old addresses redirect to the module's screens (a published page would keep answering
        // there, on retired data sources)
        if (def.Kind == "record-type" && replaced.Contains(def.Key) || ConvertedKinds.Contains(def.Kind)
            && converted.Any(prefix => def.Key.StartsWith(prefix, StringComparison.Ordinal))) return true;
        return !def.IsCustomized && _kinds[def.Kind].SupersededByConvention(def.Key, published.PayloadJson);
    }

    public async Task<int> UpgradeStoredAsync(CancellationToken ct = default)
    {
        var versions = await _db.DefinitionVersions.Where(v => v.PayloadJson.Contains("\"options\":")).ToListAsync(ct);
        var changed = 0;
        foreach (var version in versions)
        {
            JsonNode? node;
            try { node = JsonNode.Parse(version.PayloadJson); }
            catch (JsonException) { continue; }
            if (ComponentSettings.Split(node) == 0) continue;
            version.PayloadJson = Sort(node)!.ToJsonString(CanonicalOptions);
            version.ContentHash = Hash(version.PayloadJson);
            version.PayloadSchemaVersion = Math.Max(version.PayloadSchemaVersion, 2);   // 2: rendered components hold settings and inputs
            changed++;
        }
        if (changed > 0) await _db.SaveChangesAsync(ct);
        return changed + await RetireMergedFormKeysAsync(ct) + await RetireHeldDetailsPagesAsync(ct);
    }

    /// <summary>A shipped list page now holds its details page as a block (<see cref="PageDetails"/>). The old System page {key}-details that nobody
    /// customized stops being published (the versions are kept), so /p/{key}-details is served from the block; a customized or customer page keeps its key
    /// and wins.</summary>
    private async Task<int> RetireHeldDetailsPagesAsync(CancellationToken ct)
    {
        var withBlock = await _db.Definitions.AsNoTracking()
            .Where(d => d.Kind == "page" && d.PublishedVersion != null && d.PublishedVersion.PayloadJson.Contains("\"" + PageDetails.Property + "\":"))
            .Select(d => new { d.AppKey, d.Key, d.PublishedVersion!.PayloadJson }).ToListAsync(ct);
        return await RetireKeysAsync("page", withBlock.Where(p => PageDetails.BlockOf(p.PayloadJson) is not null)
            .Select(p => (p.AppKey, p.Key + PageDetails.Suffix)).ToHashSet(), ct);
    }

    /// <summary>The shipped {base}-create and {base}-edit forms became one form {base} with modes. Their old System definitions that nobody customized stop
    /// being published (the versions are kept), so the old keys open the merged form through the pipeline; a customized or customer definition keeps its key
    /// and wins.</summary>
    private async Task<int> RetireMergedFormKeysAsync(CancellationToken ct)
    {
        var withModes = await _db.Definitions.AsNoTracking()
            .Where(d => d.Kind == "form" && d.Origin == DefinitionOrigin.System && d.PublishedVersion != null
                && d.PublishedVersion.PayloadJson.Contains("\"" + FormModes.Property + "\":"))
            .Select(d => new { d.AppKey, d.Key, d.PublishedVersion!.PayloadJson }).ToListAsync(ct);
        static bool HasModes(string json) { try { return FormModes.HasModes(JsonNode.Parse(json)); } catch (JsonException) { return false; } }
        return await RetireKeysAsync("form", withModes.Where(m => HasModes(m.PayloadJson))
            .SelectMany(m => new[] { (m.AppKey, m.Key + "-" + FormModes.Create), (m.AppKey, m.Key + "-" + FormModes.Edit) }).ToHashSet(), ct);
    }

    private async Task<int> RetireKeysAsync(string kind, HashSet<(string AppKey, string Key)> held, CancellationToken ct)
    {
        if (held.Count == 0) return 0;
        var names = held.Select(k => k.Key).ToList();
        var rows = (await _db.Definitions.Include(d => d.PublishedVersion)
            .Where(d => d.Kind == kind && d.Origin == DefinitionOrigin.System && !d.IsCustomized && d.PublishedVersionId != null && names.Contains(d.Key))
                .ToListAsync(ct))
            .Where(d => held.Contains((d.AppKey, d.Key))).ToList();
        if (rows.Count == 0) return 0;
        var now = _clock.GetUtcNow().UtcDateTime;
        foreach (var def in rows) Unpublish(def, now);
        await SaveStampAsync(kind, ct);
        return rows.Count;
    }
}
