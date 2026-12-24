using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Persistence.Services;

/// <summary>What the start does with the definitions of the package (SCRUM-579): ships them, and takes out of publication what the package no longer needs.</summary>
public sealed partial class DefinitionService
{
    /// <summary>What <see cref="ShipAsync"/> did so far.</summary>
    private sealed class Shipment
    {
        public int Created, Upgraded, Unchanged, Kept, CustomerOwned, Merged;
        public readonly List<string> Problems = [], KeptMembers = [];
        public readonly HashSet<string> Kinds = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// SCRUM-515: what an update could not keep of the customer's application fields and data, before it changes anything: the forms, then (SCRUM-1317) the form members of the containers
    /// (<see cref="DefinitionMembers.OwnershipConflicts"/>), each under the form's old key. Only rows a customer changed can have one, and they are few: one query reads them.
    /// </summary>
    public async Task<IReadOnlyList<OwnershipProblem>> CheckOwnershipAsync(IReadOnlyList<ShippedDefinition> items, CancellationToken ct = default)
    {
        var problems = new List<OwnershipProblem>();
        var kinds = items.Select(i => i.Kind).Where(k => k == "form" || DefinitionSections.IsContainerKind(k)).Distinct().ToList();
        if (kinds.Count == 0) return problems;
        var customized = (await _db.Definitions.AsNoTracking().Where(d => kinds.Contains(d.Kind) && d.Origin == DefinitionOrigin.System && d.IsCustomized && d.PublishedVersion != null)
            .Select(d => new
            {
                d.AppKey, d.Kind, d.Key, Published = d.PublishedVersion!.PayloadJson,
                Shipped = d.Versions.Where(v => v.DefinitionVersionId == d.ShippedVersionId).Select(v => v.PayloadJson).FirstOrDefault(),
            }).ToListAsync(ct)).ToDictionary(d => (d.AppKey, d.Kind, d.Key));
        foreach (var item in items.OrderBy(i => i.Kind == "form" ? 0 : 1))
        {
            if (!customized.TryGetValue((item.AppKey, item.Kind, item.Key), out var row) || Canonicalize(item.PayloadJson, out _) is not { } canonical) continue;   // a wrong payload: the normal path says so
            if (item.Kind == "form")
                foreach (var c in FormOwnership.Merge(row.Published, canonical).Conflicts) problems.Add(new OwnershipProblem(item.Kind, item.AppKey, item.Key, c.Field, c.Code, c.Message));
            else if (ContainerOf(item.Kind, row.Published) is { } mine && ContainerOf(item.Kind, canonical) is { } now)
                foreach (var (appKey, form, c) in DefinitionMembers.OwnershipConflicts(item.Kind, row.Shipped is null ? null : ContainerOf(item.Kind, row.Shipped), mine, now))
                    problems.Add(new OwnershipProblem("form", appKey ?? item.AppKey, form, c.Field, c.Code, c.Message));
        }
        return problems;
    }

    /// <summary>
    /// Writes the definitions that ship with the product as System definitions. A new key is created and published (version 1, also the shipped version); a key whose shipped content changed is upgraded to a new
    /// published version unless a customer changed it (then the customer's version stays published and the new shipped version is kept as a retired version they can compare with or roll back to); a key a
    /// customer created themselves is never touched. Running it twice changes nothing.
    /// </summary>
    public async Task<DefinitionShipResult> ShipAsync(IReadOnlyList<ShippedDefinition> items, string actor, CancellationToken ct = default)
    {
        // an update that cannot keep the customer's application fields and data stops before it changes anything, with every conflict listed at once
        var conflicts = await CheckOwnershipAsync(items, ct);
        if (conflicts.Count > 0) return new DefinitionShipResult(0, 0, 0, 0, 0, conflicts.Select(c => c.Line).ToList());

        // one query says which rows have nothing to do (most of them at every start): a customer's own, and those shipped as they are and changed by nobody
        var kinds = items.Select(i => i.Kind).Distinct().ToList();
        var stored = (await _db.Definitions.AsNoTracking().Where(d => kinds.Contains(d.Kind)).Select(d => new
        {
            d.Kind, d.AppKey, d.Key, d.Origin, d.IsCustomized, Shipped = d.Versions.Where(v => v.DefinitionVersionId == d.ShippedVersionId).Select(v => v.ContentHash).FirstOrDefault(),
        }).ToListAsync(ct)).ToDictionary(d => (d.Kind, d.AppKey, d.Key));

        var done = new Shipment();
        foreach (var item in items)
        {
            _db.ChangeTracker.Clear();   // each item is read, written and saved on its own: the entities of the earlier items are not needed (thousands of tracked definitions made every later save slower and exhausted memory)
            if (ShipProblem(item, out var canonical) is { } problem) done.Problems.Add($"{item.Kind}/{item.AppKey}/{item.Key}: {problem}");
            else if (!stored.Remove((item.Kind, item.AppKey, item.Key), out var row)) await ShipItemAsync(item, canonical, actor, done, ct);
            else if (row.Origin != DefinitionOrigin.System) done.CustomerOwned++;
            else if (!row.IsCustomized && row.Shipped == Hash(canonical)) done.Unchanged++;
            else await ShipItemAsync(item, canonical, actor, done, ct);
        }
        foreach (var kind in done.Kinds) _store.Evict(kind);
        return new DefinitionShipResult(done.Created, done.Upgraded, done.Unchanged, done.Kept, done.CustomerOwned, done.Problems, done.Merged, done.KeptMembers);
    }

    /// <summary>Why an item of the package cannot be shipped, or null with its canonical payload.</summary>
    private string? ShipProblem(ShippedDefinition item, out string canonical)
    {
        canonical = "";
        if (!Known(item.Kind)) return $"'{item.Kind}' is not a registered definition kind.";
        if (!KeyPattern.IsMatch(item.Key) || !AppKeyPattern.IsMatch(item.AppKey)) return "the key is not valid.";
        if (!IsJsonValue(item.TitleJson)) return "the title must be a string or a language map.";
        canonical = Canonicalize(item.PayloadJson, out var error) ?? "";
        if (error != null) return error.Message;
        var invalid = Check(item.Kind, canonical);
        return invalid.Count > 0 ? string.Join(" | ", invalid.Take(20).Select(x => $"{x.Pointer} {x.Message}")) : null;
    }

    private async Task ShipItemAsync(ShippedDefinition item, string canonical, string actor, Shipment done, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var def = await _db.Definitions.Include(d => d.Versions).FirstOrDefaultAsync(d => d.AppKey == item.AppKey && d.Kind == item.Kind && d.Key == item.Key, ct);
        if (def == null)
        {
            (def, var first) = AddDefinition(item with { PayloadJson = canonical }, DefinitionOrigin.System, ShippedSummary, now, actor);
            await PublishShippedAsync(def, first, actor, ct, envelopeAlreadyTouched: true);
            done.Kinds.Add(item.Kind);
            done.Created++;
            return;
        }
        if (def.Origin != DefinitionOrigin.System) { done.CustomerOwned++; return; }

        var shipped = ShippedOf(def);
        if (shipped?.ContentHash == Hash(canonical))
        {
            // SCRUM-1316: a same-key row customized before the move still publishes its flat version beside the shipped container: its flat document goes into the container's head,
            // so the container's members are served from it (and not from their archived old rows)
            if (def.IsCustomized && def.PublishedVersion is { } flat && !DefinitionSections.IsStoredContainer(def.Kind, flat.PayloadJson) && MembersOf(def, null, canonical) is { Kept.Count: > 0 } repair)
                await KeepMembersAsync(def, repair, actor, now, done, ct);
            done.Unchanged++;
            return;
        }

        // SCRUM-1316: a container is customized per member: the product upgrades every member the customer did not change and keeps the ones they did
        var members = def.IsCustomized ? MembersOf(def, shipped, canonical) : null;
        var next = AddVersion(def, canonical, ShippedSummary + " (upgrade)", now, actor, shipped?.DefinitionVersionId);
        if (def.IsCustomized && members is not { Kept.Count: 0 })
        {
            await KeepCustomizedAsync(def, next, members, actor, now, done, ct);
            return;
        }
        await PublishShippedAsync(def, next, actor, ct, envelope: item);
        done.Kinds.Add(item.Kind);
        done.Upgraded++;
    }

    /// <summary>The new version is what the product ships and what is served.</summary>
    private async Task PublishShippedAsync(Definition def, DefinitionVersion version, string actor, CancellationToken ct, bool envelopeAlreadyTouched = false, ShippedDefinition? envelope = null)
    {
        await SaveValidatedAsync(def, version, actor, ct);
        if (envelope != null) (def.TitleJson, def.DescriptionJson) = (envelope.TitleJson, envelope.DescriptionJson);
        await PublishVersionAsync(def, version, actor, ct, envelopeAlreadyTouched);
        def.ShippedVersionId = version.DefinitionVersionId;
        def.IsCustomized = false;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>The customer's published version stays; the new shipped one is kept beside it, and what the customer did not change comes from it.</summary>
    private async Task KeepCustomizedAsync(Definition def, DefinitionVersion next, MemberUpgrade? members, string actor, DateTime now, Shipment done, CancellationToken ct)
    {
        await SaveValidatedAsync(def, next, actor, ct);
        next.Status = DefinitionStatus.Retired;
        next.RetiredAtUtc = now;
        def.ShippedVersionId = next.DefinitionVersionId;
        Touch(def, def.Revision);
        await _db.SaveChangesAsync(ct);
        if (members is not null) await KeepMembersAsync(def, members, actor, now, done, ct);
        if (def.Kind == "form" && def.PublishedVersion is { } current && FormOwnership.Merge(current.PayloadJson, next.PayloadJson) is { Ok: true, MergedJson: { } merged }
            && await PublishUpdateAsync(def, current, merged, "Product update: platform fields merged", actor, now, ct))
        {
            done.Merged++;
            done.Kinds.Add(def.Kind);
        }
        done.Kept++;
    }

    /// <summary>SCRUM-1316: publishes the upgraded container with the customer's members kept.</summary>
    private async Task KeepMembersAsync(Definition def, MemberUpgrade members, string actor, DateTime now, Shipment done, CancellationToken ct)
    {
        if (def.PublishedVersion is not { } current
            || !await PublishUpdateAsync(def, current, members.PayloadJson, "Product update: kept as customized: " + string.Join(", ", members.Kept), actor, now, ct)) return;
        done.KeptMembers.AddRange(members.Kept.Select(m => $"{def.Kind} {def.Key}: {m}"));
        done.Kinds.Add(def.Kind);
    }

    /// <summary>Publishes the customer's version with the parts of the product update merged in; false when that is not valid or changes nothing (the customer's version then stays as it is).</summary>
    private async Task<bool> PublishUpdateAsync(Definition def, DefinitionVersion current, string mergedJson, string summary, string actor, DateTime now, CancellationToken ct)
    {
        var canonical = Canonicalize(mergedJson, out var error);
        if (error != null || Check(def.Kind, canonical!).Count > 0 || Hash(canonical!) == current.ContentHash) return false;
        var version = AddVersion(def, canonical!, summary, now, actor, current.DefinitionVersionId);
        await SaveValidatedAsync(def, version, actor, ct);
        await PublishVersionAsync(def, version, actor, ct);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Saves a new version first, since the definition points at its id, then gives it its references.</summary>
    private async Task SaveValidatedAsync(Definition def, DefinitionVersion version, string actor, CancellationToken ct)
    {
        await _db.SaveChangesAsync(ct);
        await ReplaceReferencesAsync(version, def.Kind, ct);
        MarkValidated(version, actor);
    }

    /// <summary>
    /// SCRUM-1316: the product upgrade of a customized container row, member by member (<see cref="DefinitionMembers.Upgrade"/>): <paramref name="shippedBefore"/> is the version shipped
    /// before (null: none of the container's shape), <paramref name="shippedNow"/> the new one. Null for a row that is not a container kind or whose versions are not JSON objects.
    /// </summary>
    private static MemberUpgrade? MembersOf(Definition def, DefinitionVersion? shippedBefore, string shippedNow)
    {
        if (!DefinitionSections.IsContainerKind(def.Kind) || def.PublishedVersion is not { } current) return null;
        try
        {
            if (JsonNode.Parse(current.PayloadJson) is not JsonObject published || JsonNode.Parse(shippedNow) is not JsonObject now) return null;
            var before = shippedBefore is null ? null : JsonNode.Parse(shippedBefore.PayloadJson) as JsonObject;
            return DefinitionMembers.Upgrade(def.Kind, def.Key, before, published, now);
        }
        catch (JsonException) { return null; }
    }

    // ------------------------------------------------------------------ out of publication

    /// <summary>The old kinds a container may hold (members and heads): their rows are archived once a stored container holds them (SCRUM-1315).</summary>
    public static readonly IReadOnlyList<string> ArchivedKinds =
        ["record-type", "workflow", "page", "form", "data-source", "action", "permission-set", "help-article", "route", "reference-data", "model", "screen", "module",
         MenuSection.Kind];   // SCRUM-1250: a module's menu (a menu row an administrator changed is not held: DefinitionStore.BuildSectionsAsync)

    /// <summary>
    /// SCRUM-1315 (start-up, after the containers shipped): every published old row that a stored container now holds (an old kind, or a model, screen or module of the old shape under a key
    /// another container gives) is archived: its published version becomes Retired and it is no longer served; the row, its history and its grants stay, and nothing is deleted. A container
    /// row is never archived. Idempotent: an archived row has no published version, so a second run finds nothing. A customized or customer row is archived too (its version stays in the
    /// history) and named in <paramref name="archivedCustomized"/>, so the seeder can say so.
    /// </summary>
    public async Task<int> ArchiveHeldAsync(string actor, CancellationToken ct = default, ICollection<string>? archivedCustomized = null)
    {
        var index = await DefinitionStore.BuildSectionsAsync(_db, ct);
        if (index.Count == 0) return 0;
        var kinds = ArchivedKinds.ToList();
        var published = await _db.Definitions.AsNoTracking().Where(d => kinds.Contains(d.Kind) && d.PublishedVersionId != null)
            .Select(d => new { d.DefinitionId, d.Kind, d.Key, d.AppKey }).ToListAsync(ct);
        var ids = published.Where(d => index.Find(d.Kind, d.Key, d.AppKey) is { SameRow: false } && !index.IsContainer(d.Kind, d.Key, d.AppKey)).Select(d => d.DefinitionId).ToList();
        return await ArchiveRowsAsync(ids, (def, version) =>
        {
            if (DefinitionSections.IsStoredContainer(def.Kind, version.PayloadJson)) return false;
            if (def.IsCustomized || def.Origin == DefinitionOrigin.Customer) archivedCustomized?.Add($"{def.Kind} {def.Key}");
            return true;
        }, ct);
    }

    /// <summary>
    /// SCRUM-1318 follow-up (start-up, after <see cref="ArchiveHeldAsync"/>): a container an earlier version of the product shipped and this one does not (the shared screens of the module core,
    /// whose members the module containers took over) is archived the same way: Retired, no longer published, nothing deleted. Only a row that is the product's and untouched (Origin System, not
    /// customized, published as it was shipped, no open draft) and that serves nothing any more: every definition it holds is served from another published container. So no address, answer or permission changes.
    /// A row that does not pass stays published and is named in <paramref name="kept"/> when the product shipped it. Idempotent.
    /// </summary>
    public async Task<int> ArchiveUnshippedAsync(IReadOnlyList<ShippedDefinition> package, CancellationToken ct = default, ICollection<string>? kept = null)
    {
        if (package.Count == 0) return 0;   // no package says nothing about what is no longer shipped
        var shipped = package.Select(p => (p.Kind, p.AppKey, p.Key)).ToHashSet();
        var index = await DefinitionStore.BuildSectionsAsync(_db, ct);
        var serving = index.All.Select(h => (h.ContainerKind, h.ContainerAppKey, h.ContainerKey)).ToHashSet();
        var kinds = DefinitionSections.ContainerKinds.ToList();
        var rows = await _db.Definitions.AsNoTracking().Where(d => kinds.Contains(d.Kind) && d.Origin == DefinitionOrigin.System && d.PublishedVersionId != null)
            .Select(d => new { d.DefinitionId, d.Kind, d.Key, d.AppKey, Untouched = !d.IsCustomized && d.PublishedVersionId == d.ShippedVersionId
                && !d.Versions.Any(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated) }).ToListAsync(ct);
        var ids = new List<int>();
        foreach (var d in rows.Where(d => !shipped.Contains((d.Kind, d.AppKey, d.Key)) && index.IsContainer(d.Kind, d.Key, d.AppKey)))
        {
            if (d.Untouched && !serving.Contains((d.Kind, d.AppKey, d.Key))) ids.Add(d.DefinitionId);
            else kept?.Add($"{d.Kind} {d.Key}");
        }
        // a container that holds no definition is left alone: that nothing is served from it says nothing about it
        return await ArchiveRowsAsync(ids, (def, version) => !def.IsCustomized && def.Origin == DefinitionOrigin.System
            && JsonNode.Parse(version.PayloadJson) is JsonObject payload && DefinitionSections.Expand(def.Kind, def.Key, payload).Definitions.Count > 0, ct);
    }

    /// <summary>SCRUM-1250: the "replaces" rule of the screens of the package (<see cref="DefinitionSections.Replaced"/>); see <see cref="IDefinitionShipper.ArchiveReplacedAsync"/>.</summary>
    public async Task<int> ArchiveReplacedAsync(IReadOnlyList<ShippedDefinition> package, CancellationToken ct = default, ICollection<string>? archivedCustomized = null)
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

    /// <summary>The archive of SCRUM-1315: each row <paramref name="may"/> accepts is taken out of publication (<see cref="Unpublish"/>).</summary>
    private async Task<int> ArchiveRowsAsync(IReadOnlyList<int> ids, Func<Definition, DefinitionVersion, bool> may, CancellationToken ct)
    {
        var archived = 0;
        var touched = new HashSet<string>(StringComparer.Ordinal);
        foreach (var batch in ids.Chunk(200))
        {
            var rows = await _db.Definitions.Include(d => d.PublishedVersion).Where(d => batch.Contains(d.DefinitionId)).ToListAsync(ct);
            var now = DateTime.UtcNow;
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

    /// <summary>SCRUM-1270: the old kinds whose definitions of a converted module the models replace (a permission set, a route, a menu or a workflow stays until retired by hand).</summary>
    private static readonly HashSet<string> ConvertedKinds = new(StringComparer.Ordinal) { "record-type", "page", "form", "action", "data-source", "reference-data" };

    public async Task<int> RetireSupersededAsync(IReadOnlyList<ShippedDefinition> package, string actor, CancellationToken ct = default, ICollection<string>? retiredCustomized = null)
    {
        var shipped = package.Select(p => (p.Kind, p.AppKey, p.Key)).ToHashSet();
        // SCRUM-1270 (design §4): a module whose models the package ships is converted to the four kinds; its old definitions keyed "m-..." of the kinds the models replace (record types, pages,
        // forms, actions, data sources, reference data) that the package no longer ships are retired like a convention's, since the models, their derived screens and its screens now serve them
        var converted = package.Where(p => p.Kind == SlugKinds.Model && p.Key.IndexOf('.') > 0).Select(p => p.Key[..p.Key.IndexOf('.')])
            .Where(m => m != Slug.AdminModule).Select(m => m + "-").ToHashSet(StringComparer.Ordinal);
        // a package without a kind says nothing about what of it is no longer shipped; SCRUM-1245: except for the definitions the product now registers in code
        var kinds = _kinds.Keys.Where(k => package.Any(p => p.Kind == k) || RegisteredDefinitions.All.Any(e => e.Kind == k)).ToList();
        var ids = (await _db.Definitions.AsNoTracking().Where(d => kinds.Contains(d.Kind) && d.Origin == DefinitionOrigin.System && d.PublishedVersionId != null)
            .Select(d => new { d.DefinitionId, d.Kind, d.AppKey, d.Key }).ToListAsync(ct)).Where(d => !shipped.Contains((d.Kind, d.AppKey, d.Key))).Select(d => d.DefinitionId).ToList();
        var candidates = new List<Definition>();   // the few the package no longer ships, with their payload
        foreach (var batch in ids.Chunk(200))
            candidates.AddRange(await _db.Definitions.Include(d => d.PublishedVersion).Where(d => batch.Contains(d.DefinitionId)).ToListAsync(ct));

        var retired = 0;
        foreach (var rows in candidates.Where(d => MaySupersede(d, converted)).GroupBy(d => d.Kind).OrderBy(g => kinds.IndexOf(g.Key)))
        {
            foreach (var def in rows)
            {
                if (def.IsCustomized) retiredCustomized?.Add($"{def.Kind} {def.Key}");
                Unpublish(def, DateTime.UtcNow);          // the engine now derives the definition
                retired++;
            }
            await SaveStampAsync(rows.Key, ct);
        }
        _db.ChangeTracker.Clear();
        return retired;
    }

    private bool MaySupersede(Definition def, IReadOnlySet<string> converted)
    {
        if (def.PublishedVersion is not { } published) return false;
        // a customized row still wins over a convention; SCRUM-1270 (recovery): not over a converted module, whose old record table the model took over (a published record type would make
        // it again, empty) and whose old addresses redirect to the module's screens (a published page would keep answering there, on retired data sources)
        if (ConvertedKinds.Contains(def.Kind) && converted.Any(prefix => def.Key.StartsWith(prefix, StringComparison.Ordinal))) return true;
        if (def.IsCustomized) return false;
        return def.AppKey == RegisteredDefinitions.AppKey && RegisteredDefinitions.Has(def.Kind, def.Key)   // SCRUM-1245/1246: a System row of a template, layout or menu now in code
            || _kinds[def.Kind].SupersededByConvention(def.Key, published.PayloadJson);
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

    /// <summary>
    /// SCRUM-1241: a shipped list page now holds its details page as a block (<see cref="PageDetails"/>). The old System page {key}-details that nobody customized stops
    /// being published (the versions are kept), so /p/{key}-details is served from the block; a customized or customer page keeps its key and wins.
    /// </summary>
    private async Task<int> RetireHeldDetailsPagesAsync(CancellationToken ct)
    {
        var withBlock = await _db.Definitions.AsNoTracking()
            .Where(d => d.Kind == "page" && d.PublishedVersion != null && d.PublishedVersion.PayloadJson.Contains("\"" + PageDetails.Property + "\":"))
            .Select(d => new { d.AppKey, d.Key, d.PublishedVersion!.PayloadJson }).ToListAsync(ct);
        return await RetireKeysAsync("page", withBlock.Where(p => PageDetails.BlockOf(p.PayloadJson) is not null).Select(p => (p.AppKey, p.Key + PageDetails.Suffix)).ToHashSet(), ct);
    }

    /// <summary>
    /// SCRUM-1225: the shipped {base}-create and {base}-edit forms became one form {base} with modes. Their old System definitions that nobody customized stop being
    /// published (the versions are kept), so the old keys open the merged form through the pipeline; a customized or customer definition keeps its key and wins.
    /// </summary>
    private async Task<int> RetireMergedFormKeysAsync(CancellationToken ct)
    {
        var withModes = await _db.Definitions.AsNoTracking()
            .Where(d => d.Kind == "form" && d.Origin == DefinitionOrigin.System && d.PublishedVersion != null && d.PublishedVersion.PayloadJson.Contains("\"" + FormModes.Property + "\":"))
            .Select(d => new { d.AppKey, d.Key, d.PublishedVersion!.PayloadJson }).ToListAsync(ct);
        static bool HasModes(string json) { try { return FormModes.HasModes(JsonNode.Parse(json)); } catch (JsonException) { return false; } }
        return await RetireKeysAsync("form", withModes.Where(m => HasModes(m.PayloadJson))
            .SelectMany(m => new[] { (m.AppKey, m.Key + "-" + FormModes.Create), (m.AppKey, m.Key + "-" + FormModes.Edit) }).ToHashSet(), ct);
    }

    /// <summary>Takes the shipped rows of these keys that nobody customized out of publication.</summary>
    private async Task<int> RetireKeysAsync(string kind, HashSet<(string AppKey, string Key)> held, CancellationToken ct)
    {
        if (held.Count == 0) return 0;
        var names = held.Select(k => k.Key).ToList();
        var rows = (await _db.Definitions.Include(d => d.PublishedVersion)
            .Where(d => d.Kind == kind && d.Origin == DefinitionOrigin.System && !d.IsCustomized && d.PublishedVersionId != null && names.Contains(d.Key)).ToListAsync(ct))
            .Where(d => held.Contains((d.AppKey, d.Key))).ToList();
        if (rows.Count == 0) return 0;
        var now = DateTime.UtcNow;
        foreach (var def in rows) Unpublish(def, now);
        await SaveStampAsync(kind, ct);
        return rows.Count;
    }
}
