using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;

namespace PEMS.Persistence.Services;

/// <summary>The page of a module: its settings, its parts and a new model.</summary>
public sealed partial class DefinitionDesigner
{
    private static readonly string[] PartKinds = [SlugKinds.Model, SlugKinds.Flow, SlugKinds.Screen];

    public async Task<List<ModuleRow>> ModulesAsync(string? module = null, string? culture = null)
    {
        var only = Clean(module);
        var modules = (await AllAsync(SlugKinds.Module)).Where(d => only is null || d.Key == only).ToList();
        var parts = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var kind in PartKinds)
            parts[kind] = (await AllAsync(kind)).Select(d => Slug.TryParseKey(kind, d.Key, out var m, out _, out _) ? m : null).OfType<string>().ToList();
        var rows = new List<ModuleRow>();
        foreach (var d in modules)
        {
            var payload = await SettingsOfAsync(d);
            var (en, fa) = Texts(ParseOrNull(d.TitleJson));
            rows.Add(new ModuleRow(d.Key, en, fa, payload is null || On(payload["enabled"]),
                WholeNumber(payload?["order"]) is { } n ? n.ToString(CultureInfo.InvariantCulture) : "",
                Str(payload?["license"]) ?? "", parts[SlugKinds.Model].Count(m => m == d.Key), parts[SlugKinds.Flow].Count(m => m == d.Key),
                    parts[SlugKinds.Screen].Count(m => m == d.Key),
                d.PublishedVersion is not null, d.HasDraft));
        }
        return rows.OrderBy(r => r.Order.Length == 0 ? int.MaxValue : int.Parse(r.Order, CultureInfo.InvariantCulture))
            .ThenBy(r => r.Module, StringComparer.Ordinal).ToList();
    }

    public async Task<List<ModulePartRow>> ModulePartsAsync(string module, string kind, string? culture = null)
    {
        var only = Clean(module);
        var k = Clean(kind);
        if (only is null || k is null || !PartKinds.Contains(k)) return [];
        return (await OfModuleAsync(only, k)).Select(d =>
        {
            if (!Slug.TryParseKey(k, d.Key, out _, out var model, out var slug)) slug = d.Key;
            var (en, fa) = Texts(ParseOrNull(d.TitleJson));
            return new ModulePartRow(k, d.Key, model ?? "", slug, en, fa, d.PublishedVersion is not null, d.HasDraft);
        }).ToList();
    }

    public async Task<List<ModuleValues>> ModuleValuesAsync(string? module = null)
    {
        var only = Clean(module);
        var modules = await AllAsync(SlugKinds.Module);
        var taken = string.Join(",", modules.Select(d => d.Key).Where(x => x != only));
        var models = only is null ? "" : string.Join(",", await ModelSlugsAsync(only));
        var found = only is null ? null : modules.FirstOrDefault(d => d.Key == only);
        if (found is null) return [new ModuleValues(only ?? "", "", "", "true", "", "", taken, models)];
        var payload = await SettingsOfAsync(found);
        var (en, fa) = Texts(ParseOrNull(found.TitleJson));
        return [new ModuleValues(found.Key, en, fa, payload is null || On(payload["enabled"]) ? "true" : "",
            WholeNumber(payload?["order"]) is { } n ? n.ToString(CultureInfo.InvariantCulture)
                : "", Str(payload?["license"]) ?? "", taken, models)];
    }

    public async Task<(bool Success, string? Error)> CreateModuleAsync(string? slug, string titleEn, string titleFa, string? order,
        string? license, string actor)
    {
        if (Unnamed(titleEn, titleFa) is { } unnamed) return (false, unnamed);
        var s = Clean(slug) ?? Slug.FromName(titleEn);
        var check = Slug.Check(SlugKinds.Module, s, (await AllAsync(SlugKinds.Module)).Select(d => d.Key).ToList());
        if (!check.Available) return (false, Refusal(check));
        var settings = new JsonObject { ["enabled"] = true };
        if (SetModuleSettings(settings, order, license) is { } bad) return (false, bad);
        var payload = new JsonObject { [DefinitionSections.Module] = settings };
        return await CreateAsync(SlugKinds.Module, s, "core", titleEn, titleFa, payload, "module " + s, actor);
    }

    public async Task<(bool Success, string? Error)> SaveModuleAsync(string module, string titleEn, string titleFa, string? enabled, string? order,
        string? license, string actor)
    {
        if (Unnamed(titleEn, titleFa) is { } unnamed) return (false, unnamed);
        var key = Clean(module) ?? "";
        var saved = await EditAsync(Stored(key), actor, "Designer: module settings", root => DefinitionSections.Edit(DefinitionSections.Module, key, root,
            SlugKinds.Module, key, settings => SetSettings(settings, enabled, order, license)));
        if (!saved.Success) return saved;
        return await SaveNameAsync($"core:{SlugKinds.Module}:{key}", titleEn, titleFa, actor);
    }

    public async Task<List<DefinitionName>> NameAsync(string reference)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { IsMember: false, Row: var row }) return [];
        var (en, fa) = Texts(ParseOrNull(row.TitleJson));
        return [new(reference, row.Key, Address(row.Key).Module, en, fa)];
    }

    public async Task<(bool Success, string? Error)> SaveNameAsync(string reference, string titleEn, string titleFa, string actor)
    {
        if (Unnamed(titleEn, titleFa) is { } unnamed) return (false, unnamed);
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { IsMember: false, Row: var row }) return (false, ServedDefinitions.Missing(reference));
        if (Texts(ParseOrNull(row.TitleJson)) == (titleEn.Trim(), titleFa.Trim())) return (true, null);
        var title = InBoth(titleEn, titleFa);
        return ServedDefinitions.Answer(await definitions.UpdateEnvelopeAsync(row.Id, title.ToJsonString(), row.DescriptionJson, row.Revision, actor));
    }

    public async Task<(bool Success, string? Error)> CreateModelAsync(string module, string? slug, string titleEn, string titleFa, string actor)
    {
        if (Unnamed(titleEn, titleFa) is { } unnamed) return (false, unnamed);
        var m = Clean(module);
        if (m is null || await FindAsync($"core:{SlugKinds.Module}:{m}") is null) return (false, Say("designer.moduleUnknown", module));
        var s = Clean(slug) ?? Slug.FromName(titleEn);
        var check = Slug.Check(SlugKinds.Model, s, await ModelSlugsAsync(m));
        if (!check.Available) return (false, Refusal(check));
        // No right is given, so nobody opens it until one is
        var payload = new JsonObject { [DefinitionSections.Model] = new JsonObject { ["module"] = m, ["slug"] = s }, ["fields"] = new JsonArray() };
        return await CreateAsync(SlugKinds.Model, Slug.Address(m, s), "core", titleEn, titleFa, payload, "model " + s, actor);
    }

    /// <summary>The settings of a module. One that says none is enabled, and gets settings only when one says something (off, an order or a licence), so
    /// saving them as they are changes nothing.</summary>
    private static string? SetSettings(JsonObject settings, string? enabled, string? order, string? license)
    {
        var none = settings.Count == 0;
        if (SetModuleSettings(settings, order, license) is { } bad) return bad;
        if (!none || settings.Count > 0 || !IsOn(enabled)) settings["enabled"] = IsOn(enabled);
        return null;
    }

    /// <summary>The menu order (0 or more) and the licence key (at most 100 characters) of a module; empty removes them.</summary>
    private static string? SetModuleSettings(JsonObject payload, string? order, string? license)
    {
        if (SetInt(payload, "order", order, 0, 100_000) is { } bad) return bad;
        var key = Clean(license);
        if (key is { Length: > 100 }) return Say("designer.licenceTooLong", 100);
        Keep(payload, "license", key);
        return null;
    }

    private async Task<List<string>> ModelSlugsAsync(string module)
        => (await AllAsync(SlugKinds.Model)).Select(d => Slug.TryParseKey(SlugKinds.Model, d.Key, out var m, out _, out var slug) && m == module ? slug : null)
            .OfType<string>().ToList();

    /// <summary>Every definition of a kind: the stored rows, and what another row holds.</summary>
    private async Task<IReadOnlyList<DefinitionSummary>> AllAsync(string kind)
    {
        var all = (await definitions.ListAsync(new DefinitionListQuery(kind, "core", null, null, [], 1, 5000))).Items.ToList();
        if (store is null) return all;
        var rows = all.Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var held in (await store.ListPublishedAsync(kind)).Where(p => !rows.Contains(p.Key)))
            if (await ServedDefinitions.FindAsync(definitions, $"core:{kind}:{held.Key}") is { } served) all.Add(served.Summary);
        return all;
    }

    /// <summary>The settings of a module: of its draft, else of its published version; null when it says none, which means enabled.</summary>
    private async Task<JsonObject?> SettingsOfAsync(DefinitionSummary d)
    {
        var payload = d.HasDraft && await definitions.GetDraftAsync(d.Id) is { Success: true } draft ? draft.Value!.PayloadJson
            : d.PublishedVersion is { } v && await definitions.GetVersionAsync(d.Id, v) is { Success: true } p ? p.Value!.PayloadJson : null;
        return payload is null ? null : ParseOrNull(DefinitionSections.HeadOf(d.Kind, d.Key, payload)) as JsonObject;
    }
}
