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
        // SCRUM-1223: a version that is not served leaves with its own title
        var (title, description) = v.TitleJson is { } own && v.DefinitionVersionId != def.PublishedVersionId ? (own, v.DescriptionJson)
            : (def.TitleJson, def.DescriptionJson);
        var item = new DefinitionPackageItem(def.Kind, def.Key, def.AppKey, title, description, v.PayloadJson, v.ContentHash, v.VersionNumber);
        return DefinitionOutcome<DefinitionPackage>.Ok(new DefinitionPackage(DefinitionPackage.CurrentFormat, _clock.GetUtcNow().UtcDateTime, new[] { item }));
    }

    /// <inheritdoc />
    public async Task<DefinitionOutcome<DefinitionImportResult>> ImportAsync(DefinitionPackage package, string actor, bool shipped = false,
        CancellationToken ct = default)
    {
        var errors = new List<DefinitionFieldError>();
        if (package.Format != DefinitionPackage.CurrentFormat)
            errors.Add(Err("/format", "unsupported-format", "Def_Err_Format",
                $"Expected '{DefinitionPackage.CurrentFormat}'.", $"قالب باید «{DefinitionPackage.CurrentFormat}» باشد."));
        if (package.Items.Count == 0) errors.Add(Err("/items", "empty", "Def_Err_Empty", "The package has no items.", "بسته هیچ موردی ندارد."));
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
            if (await IsHereAsync(row, items[i], shipped, ct)) continue;
            if (row != null && OpenDraft(row) != null)
                errors.Add(Err($"/items/{i}/key", "draft-exists", "Def_Err_DraftExists",
                    "This definition has an open draft; publish or discard it first.", "این تعریف پیش‌نویس باز دارد؛ نخست آن را منتشر کنید یا کنار بگذارید."));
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
        var now = _clock.GetUtcNow().UtcDateTime;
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
        // SCRUM-1257: an imported draft of the four kinds joins the importer's open change set, so it goes through the same check and publish
        foreach (var def in written)
            if (OpenDraft(def) is { } draft) await DraftedAsync(def, draft, actor, ct);
        var added = work.Count(w => w.Row == null);
        return new DefinitionImportResult(added, work.Count - added, written.Select(d => d.DefinitionId).ToList(), unchanged);
    }

    private static ShippedDefinition Shipped(DefinitionPackageItem item)
        => new(item.Kind, item.Key, item.AppKey, item.TitleJson, item.DescriptionJson, item.PayloadJson);

    /// <summary>
    /// SCRUM-1273: true when an import of <paramref name="item"/> would bring nothing: the open draft or what is served already is as the item, or (for the
    /// product's own package) the item is the shipped version the customer changed.
    /// </summary>
    private async Task<bool> IsHereAsync(Definition? row, DefinitionPackageItem item, bool shipped, CancellationToken ct)
    {
        var hash = Hash(item.PayloadJson);
        bool Is(DefinitionVersion? v) => v?.ContentHash == hash
            && (v.TitleJson is null || SameTexts(v.TitleJson, v.DescriptionJson, item.TitleJson, item.DescriptionJson));
        if (row != null && OpenDraft(row) is { } draft) return Is(draft) || Is(ProductOf(row, draft));
        if (row != null && shipped && row.IsCustomized && Is(ShippedOf(row))) return true;
        if (await HolderAsync(item.AppKey, item.Kind, item.Key, ct) is { } held)
        {
            var now = (await ExportHeldAsync(held, null, ct)).Value?.Items[0];
            if (now?.ContentHash == hash && SameTexts(now.TitleJson, now.DescriptionJson, item.TitleJson, item.DescriptionJson)) return true;
            if (!held.SameRow) return false;   // what is served is in the container, not in the row
        }
        return row?.PublishedVersion?.ContentHash == hash && SameTexts(row.TitleJson, row.DescriptionJson, item.TitleJson, item.DescriptionJson);
    }

    private static bool SameTexts(string? title, string? description, string? otherTitle, string? otherDescription)
        => DefinitionMembers.SameJson(title, otherTitle) && DefinitionMembers.SameJson(description, otherDescription);

    /// <summary>The canonical payload of item <paramref name="i"/> of a package; what is wrong with the item goes into <paramref name="errors"/>.</summary>
    private string? ImportedPayload(IReadOnlyList<DefinitionPackageItem> items, int i, List<DefinitionFieldError> errors)
    {
        var item = items[i];
        var at = $"/items/{i}";
        if (!Known(item.Kind)) errors.Add(UnknownKind(at + "/kind", item.Kind));
        if (item.Key.Length is 0 or > 200 || !KeyPattern.IsMatch(item.Key))
            errors.Add(Err(at + "/key", "invalid-key", "Def_Err_InvalidKey", "The key is not valid.", "کلید معتبر نیست."));
        if (item.AppKey.Length is 0 or > 100 || !AppKeyPattern.IsMatch(item.AppKey))
            errors.Add(Err(at + "/appKey", "invalid-app-key", "Def_Err_InvalidAppKey", "The app key is not valid.", "کلید برنامه معتبر نیست."));
        if (!IsJsonValue(item.TitleJson))
            errors.Add(Err(at + "/title", "invalid-json", "Def_Err_InvalidJson",
                "The title must be a string or a language map.", "عنوان باید متن یا فهرستی از متن هر زبان باشد."));
        var canonical = Canonicalize(item.PayloadJson, out var error);
        if (error != null) { errors.Add(error with { Pointer = at + "/payload" }); return null; }
        if (!string.Equals(Hash(canonical!), item.ContentHash, StringComparison.OrdinalIgnoreCase))
            errors.Add(Err(at + "/contentHash", "hash-mismatch", "Def_Err_Hash",
                "The payload does not match its content hash; the package was changed.", "محتوا با اثر انگشت آن هم‌خوان نیست؛ بسته تغییر کرده است."));
        if (Known(item.Kind)) errors.AddRange(Check(item.Kind, canonical!).Select(e => e with { Pointer = at + "/payload" + e.Pointer }));
        if (items.Take(i).Any(o => o.AppKey == item.AppKey && o.Kind == item.Kind && o.Key == item.Key))
            errors.Add(Err(at + "/key", "duplicate-in-package", "Def_Err_Duplicate",
                "The same definition appears twice in the package.", "یک تعریف دو بار در بسته آمده است."));
        return canonical;
    }
}
