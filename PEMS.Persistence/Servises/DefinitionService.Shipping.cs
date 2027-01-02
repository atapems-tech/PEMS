using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;

namespace PEMS.Persistence.Services;

/// <summary>What the start does with the definitions of the package: ships them, and takes out of publication what the package no longer needs.</summary>
public sealed partial class DefinitionService
{
    private sealed class Shipment(ShipDecisions decisions)
    {
        public ShipDecisions Decisions => decisions;
        public int Created, Upgraded, Unchanged, Kept, CustomerOwned;
        public readonly List<string> Problems = [], KeptMembers = [], Behind = [];
        public readonly HashSet<string> Kinds = new(StringComparer.Ordinal);
    }

    /// <summary>Writes the definitions that ship with the product as System definitions. A new key is created and published (version 1, also the shipped
    /// version); a key whose shipped content changed is upgraded to a new published version unless a customer changed it (then the customer's version stays
    /// published and the new shipped version is kept as a retired version they can compare with or roll back to); a key a customer created themselves is
    /// never touched. Running it twice changes nothing.</summary>
    public async Task<DefinitionShipResult> ShipAsync(IReadOnlyList<ShippedDefinition> items, string actor, CancellationToken ct = default,
        ShipDecisions? decisions = null)
    {
        // one query says which rows have nothing to do (most of them at every start): a customer's own, and those shipped as they are and changed by nobody
        var kinds = items.Select(i => i.Kind).Distinct().ToList();
        var stored = (await _db.Definitions.AsNoTracking().Where(d => kinds.Contains(d.Kind)).Select(d => new
        {
            d.Kind, d.AppKey, d.Key, d.Origin, d.IsCustomized, IsServed = d.PublishedVersionId != null, Shipped = d.Versions.Where(v => v.DefinitionVersionId == d.ShippedVersionId)
                .Select(v => new { v.ContentHash, v.TitleJson, v.DescriptionJson }).FirstOrDefault(),
        }).ToListAsync(ct)).ToDictionary(d => (d.Kind, d.AppKey, d.Key));

        var done = new Shipment(decisions ?? new());
        foreach (var item in items)
        {
            // each item is read, written and saved on its own: the entities of the earlier items are not needed (thousands of tracked definitions made
            // every later save slower and exhausted memory)
            _db.ChangeTracker.Clear();
            if (ShipProblem(item, out var canonical) is { } problem) done.Problems.Add($"{item.Kind}/{item.AppKey}/{item.Key}: {problem}");
            else if (!stored.Remove((item.Kind, item.AppKey, item.Key), out var row)) await ShipItemAsync(item, canonical, actor, done, ct);
            else if (row.Origin != DefinitionOrigin.System) done.CustomerOwned++;
            else if (!row.IsCustomized && row.IsServed && row.Shipped is { TitleJson: { } title } shipped && shipped.ContentHash == DefinitionSectionIndex.Hash(canonical)
                && SameTexts(title, shipped.DescriptionJson, item.TitleJson, item.DescriptionJson)) done.Unchanged++;
            else await ShipItemAsync(item, canonical, actor, done, ct);
        }
        foreach (var kind in done.Kinds) _store.Evict(kind);
        return new DefinitionShipResult(done.Created, done.Upgraded, done.Unchanged, done.Kept, done.CustomerOwned, done.Problems, done.KeptMembers, done.Behind);
    }

    /// <summary>Why an item of the package cannot be shipped, or null with its canonical payload.</summary>
    private string? ShipProblem(ShippedDefinition item, out string canonical)
    {
        canonical = "";
        if (!DefinitionSections.IsContainerKind(item.Kind)) return UnknownKind("", item.Kind).Message;
        if (!KeyPattern.IsMatch(item.Key) || !AppKeyPattern.IsMatch(item.AppKey)) return "the key is not valid.";
        if (!IsJsonValue(item.TitleJson)) return "the title must be a string or a language map.";
        canonical = Canonicalize(item.PayloadJson, out var error) ?? "";
        if (error != null) return error.Message;
        var invalid = Check(item.Kind, canonical);
        return invalid.Count > 0 ? string.Join(" | ", invalid.Take(20).Select(x => $"{x.Pointer} {x.Message}")) : null;
    }

    private async Task ShipItemAsync(ShippedDefinition item, string canonical, string actor, Shipment done, CancellationToken ct)
    {
        var now = Clock.UtcNow;
        var def = await _db.Definitions.Include(d => d.Versions)
            .FirstOrDefaultAsync(d => d.AppKey == item.AppKey && d.Kind == item.Kind && d.Key == item.Key, ct);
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
        // A changed title is a change too; a shipped version of before did not keep its title, so it gets the one shipped now
        if (shipped?.ContentHash == DefinitionSectionIndex.Hash(canonical) && (def.IsCustomized || shipped.TitleJson is null
            || SameTexts(shipped.TitleJson, shipped.DescriptionJson, item.TitleJson, item.DescriptionJson)))
        {
            if (HasProductTitle(def)) (def.TitleJson, def.DescriptionJson) = (item.TitleJson, item.DescriptionJson);
            (shipped.TitleJson, shipped.DescriptionJson) = (item.TitleJson, item.DescriptionJson);
            await _db.SaveChangesAsync(ct);
            // a way back to the version before took it out of publication, and this version has it again
            if (def is { IsCustomized: false, PublishedVersion: null })
            {
                await PublishShippedAsync(def, shipped, actor, ct);
                done.Kinds.Add(item.Kind);
                done.Upgraded++;
                return;
            }
            // an earlier update that did not fit is tried again, now with what the product changed since
            if (def.IsCustomized && ProductIn(def, def.PublishedVersion) is { } had && had != shipped && MembersOf(def, had, canonical, done.Decisions) is { } late)
                await KeepMembersAsync(def, late, actor, now, done, ct);
            done.Unchanged++;
            return;
        }

        // A container is customized per member: the product upgrades every member the customer did not change and keeps the ones they did
        var members = def.IsCustomized ? MembersOf(def, ProductIn(def, def.PublishedVersion) ?? shipped, canonical, done.Decisions) : null;
        var next = AddVersion(def, canonical, ShippedSummary + " (upgrade)", now, actor, shipped?.DefinitionVersionId);
        (next.TitleJson, next.DescriptionJson) = (item.TitleJson, item.DescriptionJson);
        if (def.IsCustomized && members is not { Kept.Count: 0 })
        {
            await KeepCustomizedAsync(def, next, members, actor, now, done, ct);
            return;
        }
        await PublishShippedAsync(def, next, actor, ct);
        done.Kinds.Add(item.Kind);
        done.Upgraded++;
    }

    private async Task PublishShippedAsync(Definition def, DefinitionVersion version, string actor, CancellationToken ct, bool envelopeAlreadyTouched = false)
    {
        version.IsShipped = true;
        await SaveValidatedAsync(def, version, actor, ct);
        await PublishVersionAsync(def, version, actor, ct, envelopeAlreadyTouched);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>The customer's published version stays; the new shipped one is kept beside it, and what the customer did not change comes from it.</summary>
    private async Task KeepCustomizedAsync(Definition def, DefinitionVersion next, MemberUpgrade? members, string actor, DateTime now,
        Shipment done, CancellationToken ct)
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
        done.Kept++;
    }

    private async Task KeepMembersAsync(Definition def, MemberUpgrade members, string actor, DateTime now, Shipment done, CancellationToken ct)
    {
        if (ProblemOf(def.Kind, members.PayloadJson) is { } problem) { done.Behind.Add($"{def.Kind} {def.Key}: {problem}"); return; }
        if (def.PublishedVersion is not { } current
            || !await PublishUpdateAsync(def, current, members.PayloadJson,
                UpdateSummary + ": kept as customized: " + string.Join(", ", members.Kept), actor, now, ct, members.IsDecided)) return;
        done.KeptMembers.AddRange(members.Kept.Select(m => $"{def.Kind} {def.Key}: {m}"));
        done.Kinds.Add(def.Kind);
    }

    /// <summary>True when the title and description are still those the product shipped, so its new ones follow; a customer's own stay.</summary>
    private static bool HasProductTitle(Definition def)
        => ShippedOf(def) is { TitleJson: { } title } shipped && SameTexts(title, shipped.DescriptionJson, def.TitleJson, def.DescriptionJson);

    /// <summary>Publishes the customer's version with the parts of the product update merged in; false when that is not valid or changes nothing (the
    /// customer's version then stays as it is).</summary>
    private async Task<bool> PublishUpdateAsync(Definition def, DefinitionVersion current, string mergedJson, string summary, string actor,
        DateTime now, CancellationToken ct, bool isDecided = false)
    {
        var canonical = Canonicalize(mergedJson, out var error);
        if (error != null || Check(def.Kind, canonical!).Count > 0 || (!isDecided && DefinitionSectionIndex.Hash(canonical!) == current.ContentHash)) return false;
        var version = AddVersion(def, canonical!, summary, now, actor, current.DefinitionVersionId);
        await SaveValidatedAsync(def, version, actor, ct);
        await PublishVersionAsync(def, version, actor, ct);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// The customer's published version with what the product changed in <paramref name="shippedNow"/>: a container with every member the
    /// customer left alone. Null when nothing of the customer's is kept in it.
    /// </summary>
    private string? MergedWithCustomer(Definition def, string shippedNow)
        => MembersOf(def, ProductIn(def, def.PublishedVersion) ?? ShippedOf(def), shippedNow) is { Kept.Count: > 0 } members
            ? members.PayloadJson : null;

    /// <summary>Saves a new version first (the start reports what went wrong), then gives it its
    /// references.</summary>
    private async Task SaveValidatedAsync(Definition def, DefinitionVersion version, string actor, CancellationToken ct)
    {
        version.Status = DefinitionStatus.Retired;   // beside an open draft of the customer: one open draft is allowed
        await _db.SaveChangesAsync(ct);
        await ReplaceReferencesAsync(version, def.Kind, ct);
        MarkValidated(version, actor);
    }

    /// <summary>
    /// The product upgrade of a customized container row, member by member (<see cref="DefinitionMembers.Upgrade"/>):
    /// <paramref name="shippedBefore"/> is the version shipped before (null: none), <paramref name="shippedNow"/> the new one. Null for a row nothing is
    /// published of.
    /// What the product adds to a customized head comes along when the result is valid.
    /// </summary>
    private MemberUpgrade? MembersOf(Definition def, DefinitionVersion? shippedBefore, string shippedNow, ShipDecisions? decisions = null)
    {
        if (def.PublishedVersion is not { } current || ServedDefinitions.Parse(current.PayloadJson) is not { } published
            || ServedDefinitions.Parse(shippedNow) is not { } now) return null;
        var before = shippedBefore is null ? null : ServedDefinitions.Parse(shippedBefore.PayloadJson);
        return decisions is null ? Merged(published) : DefinitionConflicts.Upgrade(def.Kind, def.Key, before, published, now, Merged, decisions);

        MemberUpgrade Merged(System.Text.Json.Nodes.JsonObject mine)
        {
            var upgrade = DefinitionMembers.Upgrade(def.Kind, def.Key, before, mine, now);
            return upgrade.Kept.Count > 0 && ProblemOf(def.Kind, upgrade.PayloadJson) is not null
                ? DefinitionMembers.Upgrade(def.Kind, def.Key, before, mine, now, additions: false) : upgrade;
        }
    }
}
