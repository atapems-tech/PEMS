using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;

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
            d.Kind, d.AppKey, d.Key, d.Origin, d.IsCustomized, Shipped = d.Versions.Where(v => v.DefinitionVersionId == d.ShippedVersionId).Select(v => new { v.ContentHash, v.TitleJson, v.DescriptionJson }).FirstOrDefault(),
        }).ToListAsync(ct)).ToDictionary(d => (d.Kind, d.AppKey, d.Key));

        var done = new Shipment();
        foreach (var item in items)
        {
            _db.ChangeTracker.Clear();   // each item is read, written and saved on its own: the entities of the earlier items are not needed (thousands of tracked definitions made every later save slower and exhausted memory)
            if (ShipProblem(item, out var canonical) is { } problem) done.Problems.Add($"{item.Kind}/{item.AppKey}/{item.Key}: {problem}");
            else if (!stored.Remove((item.Kind, item.AppKey, item.Key), out var row)) await ShipItemAsync(item, canonical, actor, done, ct);
            else if (row.Origin != DefinitionOrigin.System) done.CustomerOwned++;
            else if (!row.IsCustomized && row.Shipped is { TitleJson: { } title } shipped && shipped.ContentHash == Hash(canonical)
                && SameTexts(title, shipped.DescriptionJson, item.TitleJson, item.DescriptionJson)) done.Unchanged++;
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
        // SCRUM-1223: a changed title is a change too; a shipped version of before did not keep its title, so it gets the one shipped now
        if (shipped?.ContentHash == Hash(canonical) && (def.IsCustomized || shipped.TitleJson is null || SameTexts(shipped.TitleJson, shipped.DescriptionJson, item.TitleJson, item.DescriptionJson)))
        {
            if (HasProductTitle(def)) (def.TitleJson, def.DescriptionJson) = (item.TitleJson, item.DescriptionJson);
            (shipped.TitleJson, shipped.DescriptionJson) = (item.TitleJson, item.DescriptionJson);
            // SCRUM-1316: a same-key row customized before the move still publishes its flat version beside the shipped container: its flat document goes into the container's head,
            // so the container's members are served from it (and not from their archived old rows)
            if (def.IsCustomized && def.PublishedVersion is { } flat && !DefinitionSections.IsStoredContainer(def.Kind, flat.PayloadJson) && MembersOf(def, null, canonical) is { Kept.Count: > 0 } repair)
                await KeepMembersAsync(def, repair, actor, now, done, ct);
            await _db.SaveChangesAsync(ct);
            done.Unchanged++;
            return;
        }

        // SCRUM-1316: a container is customized per member: the product upgrades every member the customer did not change and keeps the ones they did
        var keep = def.IsCustomized && (def.PublishedVersion is not { } served || _kinds[def.Kind].Runs(def.Key, served.PayloadJson));   // SCRUM-1399
        var members = keep ? MembersOf(def, shipped, canonical) : null;
        var next = AddVersion(def, canonical, ShippedSummary + " (upgrade)", now, actor, shipped?.DefinitionVersionId);
        (next.TitleJson, next.DescriptionJson) = (item.TitleJson, item.DescriptionJson);
        if (keep && members is not { Kept.Count: 0 })
        {
            await KeepCustomizedAsync(def, next, members, actor, now, done, ct);
            return;
        }
        await PublishShippedAsync(def, next, actor, ct);
        done.Kinds.Add(item.Kind);
        done.Upgraded++;
    }

    /// <summary>The new version is what the product ships and what is served.</summary>
    private async Task PublishShippedAsync(Definition def, DefinitionVersion version, string actor, CancellationToken ct, bool envelopeAlreadyTouched = false)
    {
        version.IsShipped = true;
        await SaveValidatedAsync(def, version, actor, ct);
        await PublishVersionAsync(def, version, actor, ct, envelopeAlreadyTouched);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>The customer's published version stays; the new shipped one is kept beside it, and what the customer did not change comes from it.</summary>
    private async Task KeepCustomizedAsync(Definition def, DefinitionVersion next, MemberUpgrade? members, string actor, DateTime now, Shipment done, CancellationToken ct)
    {
        next.IsShipped = true;
        await SaveValidatedAsync(def, next, actor, ct);
        next.Status = DefinitionStatus.Retired;
        next.RetiredAtUtc = now;
        if (HasProductTitle(def)) (def.TitleJson, def.DescriptionJson) = (next.TitleJson!, next.DescriptionJson);
        def.ShippedVersionId = next.DefinitionVersionId;
        Touch(def, def.Revision);
        await _db.SaveChangesAsync(ct);
        if (members is not null) await KeepMembersAsync(def, members, actor, now, done, ct);
        if (def.Kind == "form" && def.PublishedVersion is { } current && MergedWithCustomer(def, next.PayloadJson) is { } merged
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

    /// <summary>SCRUM-1223: true when the title and description are still those the product shipped, so its new ones follow; a customer's own stay.</summary>
    private static bool HasProductTitle(Definition def)
        => ShippedOf(def) is { TitleJson: { } title } shipped && SameTexts(title, shipped.DescriptionJson, def.TitleJson, def.DescriptionJson);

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

    /// <summary>
    /// SCRUM-1273: the customer's published version with what the product changed in <paramref name="shippedNow"/>: a form with its platform fields, a container with every member the customer left
    /// alone. Null when nothing of the customer's is kept in it, or the kind has no merge.
    /// </summary>
    private string? MergedWithCustomer(Definition def, string shippedNow)
    {
        if (def.Kind == "form") return def.PublishedVersion is { } mine && FormOwnership.Merge(mine.PayloadJson, shippedNow) is { Ok: true } form ? form.MergedJson : null;
        return ContainerOf(def.Kind, shippedNow) is not null && MembersOf(def, ShippedOf(def), shippedNow) is { Kept.Count: > 0 } members ? members.PayloadJson : null;
    }

    /// <summary>Saves a new version first (<see cref="SaveApartAsync"/> without its answer: the start reports what went wrong), then gives it its references.</summary>
    private async Task SaveValidatedAsync(Definition def, DefinitionVersion version, string actor, CancellationToken ct)
    {
        version.Status = DefinitionStatus.Retired;   // beside an open draft of the customer: one open draft is allowed
        await _db.SaveChangesAsync(ct);
        await ReplaceReferencesAsync(version, def.Kind, ct);
        MarkValidated(version, actor);
    }

    /// <summary>
    /// SCRUM-1316: the product upgrade of a customized container row, member by member (<see cref="DefinitionMembers.Upgrade"/>): <paramref name="shippedBefore"/> is the version shipped
    /// before (null: none of the container's shape), <paramref name="shippedNow"/> the new one. Null for a row that is not a container kind or whose versions are not JSON objects.
    /// SCRUM-1415: what the product adds to a customized head comes along when the result is valid.
    /// </summary>
    private MemberUpgrade? MembersOf(Definition def, DefinitionVersion? shippedBefore, string shippedNow)
    {
        if (!DefinitionSections.IsContainerKind(def.Kind) || def.PublishedVersion is not { } current) return null;
        try
        {
            if (JsonNode.Parse(current.PayloadJson) is not JsonObject published || JsonNode.Parse(shippedNow) is not JsonObject now) return null;
            var before = shippedBefore is null ? null : JsonNode.Parse(shippedBefore.PayloadJson) as JsonObject;
            var upgrade = DefinitionMembers.Upgrade(def.Kind, def.Key, before, published, now);
            return upgrade is { Kept.Count: > 0 } && ProblemOf(def.Kind, upgrade.PayloadJson) is not null ? DefinitionMembers.Upgrade(def.Kind, def.Key, before, published, now, additions: false) : upgrade;
        }
        catch (JsonException) { return null; }
    }
}
