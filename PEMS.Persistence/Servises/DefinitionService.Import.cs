using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;

namespace PEMS.Persistence.Services;

/// <summary>The definitions of a package: one version out as an item, and the items of a package in as drafts.</summary>
public sealed partial class DefinitionService
{
    public async Task<DefinitionOutcome<DefinitionPackage>> ExportAsync(int id, int? version, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: false, ct);
        if (def == null) return DefinitionOutcome<DefinitionPackage>.NotFound();
        var v = version is { } n ? def.Versions.FirstOrDefault(x => x.VersionNumber == n) : def.PublishedVersion;
        if (v == null) return DefinitionOutcome<DefinitionPackage>.Fail(version != null ? DefinitionFailure.NotFound : DefinitionFailure.Conflict,
            version != null ? "not-found" : "not-published");
        // A version that is not served leaves with its own title
        var (title, description) = v.TitleJson is { } own && v.DefinitionVersionId != def.PublishedVersionId ? (own, v.DescriptionJson)
            : (def.TitleJson, def.DescriptionJson);
        var item = new DefinitionPackageItem(def.Kind, def.Key, def.AppKey, title, description, v.PayloadJson, v.ContentHash, v.VersionNumber);
        return DefinitionOutcome<DefinitionPackage>.Ok(new DefinitionPackage(DefinitionPackage.CurrentFormat, Clock.UtcNow, new[] { item }));
    }

    /// <inheritdoc />
    public async Task<DefinitionOutcome<DefinitionImportResult>> ImportAsync(DefinitionPackage package, string actor, bool shipped = false,
        CancellationToken ct = default)
    {
        var errors = new List<DefinitionFieldError>();
        if (package.Format != DefinitionPackage.CurrentFormat)
            errors.Add(Told("/format", "unsupported-format", "Def_Err_Format", "definition.formatExpected", DefinitionPackage.CurrentFormat));
        if (package.Items.Count == 0) errors.Add(Told("/items", "empty", "Def_Err_Empty", "definition.packageNoItems"));
        var items = package.Items.Select((item, i) => item with { PayloadJson = ImportedPayload(package.Items, i, errors) ?? "" }).ToList();
        if (errors.Count > 0) return DefinitionOutcome<DefinitionImportResult>.Invalid(errors);

        var kinds = items.Select(i => i.Kind).Distinct().ToList();
        var keys = items.Select(i => i.Key).Distinct().ToList();
        var rows = (await _db.Definitions.Include(d => d.Versions).Include(d => d.PublishedVersion)
            .Where(d => kinds.Contains(d.Kind) && keys.Contains(d.Key)).ToListAsync(ct))
            .ToDictionary(d => (d.AppKey, d.Kind, d.Key));
        var work = new List<(DefinitionPackageItem Item, Definition? Row)>();
        for (var i = 0; i < items.Count; i++)
        {
            var row = rows.GetValueOrDefault((items[i].AppKey, items[i].Kind, items[i].Key));
            if (IsHere(row, items[i], shipped)) continue;
            if (row != null && OpenDraft(row) != null)
                errors.Add(Told($"/items/{i}/key", "draft-exists", "Def_Err_DraftExists", "definition.draftOpen"));
            work.Add((items[i], row));
        }
        if (errors.Count > 0) return DefinitionOutcome<DefinitionImportResult>.Invalid(errors);
        return await WriteDraftsAsync(work, items.Count - work.Count, actor, shipped, ct) is { } written ? DefinitionOutcome<DefinitionImportResult>.Ok(written)
            : DefinitionOutcome<DefinitionImportResult>.Stale();
    }

    /// <summary>One draft per item; null when a row was changed meanwhile.</summary>
    private async Task<DefinitionImportResult?> WriteDraftsAsync(IReadOnlyList<(DefinitionPackageItem Item, Definition? Row)> work, int unchanged, string actor,
        bool shipped, CancellationToken ct)
    {
        var now = Clock.UtcNow;
        var written = new List<Definition>();
        var merges = new List<(Definition Def, DefinitionVersion Product, string MergedJson)>();
        foreach (var (item, row) in work)
        {
            var summary = $"Imported (version {item.VersionNumber} of the source)";
            if (row == null)
            {
                var (created, first) = AddDefinition(Shipped(item), DefinitionOrigin.Customer, summary, now, actor);
                first.IsShipped = shipped;
                written.Add(created);
                continue;
            }
            Touch(row, row.Revision);
            var merged = shipped && row.IsCustomized ? MergedWithCustomer(row, item.PayloadJson) : null;
            if (!DefinitionMembers.SameJson(row.TitleJson, item.TitleJson)) summary += ", with a new title";
            var version = AddVersion(row, item.PayloadJson, summary, now, actor, null);
            (version.TitleJson, version.DescriptionJson, version.IsShipped) = (item.TitleJson, item.DescriptionJson, shipped);
            if (merged != null)
            {
                (version.Status, version.RetiredAtUtc) = (DefinitionStatus.Retired, now);
                merges.Add((row, version, merged));
            }
            written.Add(row);
        }
        if (!await SaveAsync(ct)) return null;
        // the drafts that carry the customer's parts: each names the product's version it was merged from, which has its id now
        foreach (var (row, product, mergedJson) in merges)
        {
            var draft = AddVersion(row, mergedJson, product.ChangeSummary + ", merged with the changes of this site", now, actor, product.DefinitionVersionId);
            if (HasProductTitle(row)) (draft.TitleJson, draft.DescriptionJson) = (product.TitleJson, product.DescriptionJson);
        }
        if (merges.Count > 0 && !await SaveAsync(ct)) return null;
        // An imported draft of the four kinds joins the importer's open change set, so it goes through the same check and publish
        foreach (var def in written)
            if (OpenDraft(def) is { } draft) await DraftedAsync(def, draft, actor, ct);
        var added = work.Count(w => w.Row == null);
        return new DefinitionImportResult(added, work.Count - added, written.Select(d => d.DefinitionId).ToList(), unchanged);
    }

    private static ShippedDefinition Shipped(DefinitionPackageItem item)
        => new(item.Kind, item.Key, item.AppKey, item.TitleJson, item.DescriptionJson, item.PayloadJson);

    /// <summary>
    /// True when an import of <paramref name="item"/> would bring nothing: the open draft or what is served already is as the item, or (for the
    /// product's own package) the item is the shipped version the customer changed.
    /// </summary>
    private static bool IsHere(Definition? row, DefinitionPackageItem item, bool shipped)
    {
        var hash = DefinitionSectionIndex.Hash(item.PayloadJson);
        bool Is(DefinitionVersion? v) => v?.ContentHash == hash
            && (v.TitleJson is null || SameTexts(v.TitleJson, v.DescriptionJson, item.TitleJson, item.DescriptionJson));
        if (row != null && OpenDraft(row) is { } draft) return Is(draft) || Is(ProductOf(row, draft));
        if (row != null && shipped && row.IsCustomized && Is(ShippedOf(row))) return true;
        return row?.PublishedVersion?.ContentHash == hash && SameTexts(row.TitleJson, row.DescriptionJson, item.TitleJson, item.DescriptionJson);
    }

    private static bool SameTexts(string? title, string? description, string? otherTitle, string? otherDescription)
        => DefinitionMembers.SameJson(title, otherTitle) && DefinitionMembers.SameJson(description, otherDescription);

    private string? ImportedPayload(IReadOnlyList<DefinitionPackageItem> items, int i, List<DefinitionFieldError> errors)
    {
        var item = items[i];
        var at = $"/items/{i}";
        if (!DefinitionSections.IsContainerKind(item.Kind)) errors.Add(UnknownKind(at + "/kind", item.Kind));
        if (item.Key.Length is 0 or > 200 || !KeyPattern.IsMatch(item.Key))
            errors.Add(Told(at + "/key", "invalid-key", "Def_Err_InvalidKey", "definition.keyNotValid"));
        if (item.AppKey.Length is 0 or > 100 || !AppKeyPattern.IsMatch(item.AppKey))
            errors.Add(Told(at + "/appKey", "invalid-app-key", "Def_Err_InvalidAppKey", "definition.appKeyNotValid"));
        if (!IsJsonValue(item.TitleJson))
            errors.Add(Told(at + "/title", "invalid-json", "Def_Err_InvalidJson", "definition.titleMustStringLanguageMap"));
        var canonical = Canonicalize(item.PayloadJson, out var error);
        if (error != null) { errors.Add(error with { Pointer = at + "/payload" }); return null; }
        if (!string.Equals(DefinitionSectionIndex.Hash(canonical!), item.ContentHash, StringComparison.OrdinalIgnoreCase))
            errors.Add(Told(at + "/contentHash", "hash-mismatch", "Def_Err_Hash", "definition.payloadDoesNotMatchContent"));
        if (DefinitionSections.IsContainerKind(item.Kind))
            errors.AddRange(Check(item.Kind, canonical!).Select(e => e with { Pointer = at + "/payload" + e.Pointer }));
        if (items.Take(i).Any(o => o.AppKey == item.AppKey && o.Kind == item.Kind && o.Key == item.Key))
            errors.Add(Told(at + "/key", "duplicate-in-package", "Def_Err_Duplicate", "definition.sameDefinitionAppearsTwicePackage"));
        return canonical;
    }
}
