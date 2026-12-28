using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;

namespace PEMS.Persistence.Services;

/// <summary>The page of a module: its settings, its parts and a new model.</summary>
public sealed partial class KindDesigner
{
    private static readonly string[] PartKinds = [SlugKinds.Model, SlugKinds.Workflow, SlugKinds.Screen];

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
                Str(payload?["license"]) ?? "", parts[SlugKinds.Model].Count(m => m == d.Key), parts[SlugKinds.Workflow].Count(m => m == d.Key),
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
        return (await AllAsync(k))
            .Select(d => (d, ok: Slug.TryParseKey(k, d.Key, out var m, out var model, out var slug) && m == only, model, slug))
            .Where(x => x.ok)
            .Select(x =>
            {
                var (en, fa) = Texts(ParseOrNull(x.d.TitleJson));
                return new ModulePartRow(k, x.d.Key, x.model ?? "", x.slug, en, fa, x.d.PublishedVersion is not null, x.d.HasDraft);
            })
            .OrderBy(r => r.Key, StringComparer.Ordinal).ToList();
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
        if (Clean(titleEn) is null || Clean(titleFa) is null) return (false, "A module has its name in English and in Persian.");
        var s = Clean(slug) ?? Slug.FromName(titleEn);
        var check = Slug.Check(SlugKinds.Module, s, (await AllAsync(SlugKinds.Module)).Select(d => d.Key).ToList());
        if (!check.Available) return (false, Refusal("module", check, "the modules"));
        var settings = new JsonObject { ["enabled"] = true };
        if (SetModuleSettings(settings, order, license) is { } bad) return (false, bad);
        var payload = new JsonObject { [DefinitionSections.Module] = settings };
        var title = new JsonObject { ["en"] = titleEn.Trim(), ["fa"] = titleFa.Trim() };
        return Answer(await definitions.CreateAsync(new CreateDefinition(SlugKinds.Module, s, "core", title.ToJsonString(), null, payload.ToJsonString(),
            "Designer: module " + s), actor));
    }

    public async Task<(bool Success, string? Error)> SaveModuleAsync(string module, string titleEn, string titleFa, string? enabled, string? order,
        string? license, string actor)
    {
        if (Clean(titleEn) is null || Clean(titleFa) is null) return (false, "A module has its name in English and in Persian.");
        var key = Clean(module) ?? "";
        var saved = await EditAsync(Stored(key), actor, "Designer: module settings", root => DefinitionSections.Edit(DefinitionSections.Module, key, root,
            SlugKinds.Module, key, settings => SetSettings(settings, enabled, order, license)));
        if (!saved.Success) return saved;
        var found = await FindAsync($"core:{SlugKinds.Module}:{key}");
        if (found is null) return (false, $"The module {module} does not exist.");
        var title = new JsonObject { ["en"] = titleEn.Trim(), ["fa"] = titleFa.Trim() };
        if (ParseOrNull(found.TitleJson) is JsonObject old && Str(old["en"]) == titleEn.Trim() && Str(old["fa"]) == titleFa.Trim()) return saved;
        return Answer(await definitions.UpdateEnvelopeAsync(found.Id, title.ToJsonString(), found.DescriptionJson, found.Revision, actor));
    }

    public async Task<(bool Success, string? Error)> CreateModelAsync(string module, string? slug, string titleEn, string titleFa, string actor)
    {
        if (Clean(titleEn) is null || Clean(titleFa) is null) return (false, "A model has its name in English and in Persian.");
        var m = Clean(module);
        if (m is null || await FindAsync($"core:{SlugKinds.Module}:{m}") is null) return (false, $"The module {module} does not exist.");
        var s = Clean(slug) ?? Slug.FromName(titleEn);
        var check = Slug.Check(SlugKinds.Model, s, await ModelSlugsAsync(m));
        if (!check.Available) return (false, Refusal("model", check, "the models of the module"));
        // No right is given, so nobody opens it until one is
        var payload = new JsonObject { [DefinitionSections.Model] = new JsonObject { ["module"] = m, ["slug"] = s }, ["fields"] = new JsonArray() };
        var title = new JsonObject { ["en"] = titleEn.Trim(), ["fa"] = titleFa.Trim() };
        return Answer(await definitions.CreateAsync(new CreateDefinition(SlugKinds.Model, Slug.Address(m, s), "core", title.ToJsonString(), null,
            payload.ToJsonString(), "Designer: model " + s), actor));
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
        if (key is { Length: > 100 }) return "The licence key is at most 100 characters.";
        if (key is null) payload.Remove("license"); else payload["license"] = key;
        return null;
    }

    private async Task<List<string>> ModelSlugsAsync(string module)
        => (await AllAsync(SlugKinds.Model)).Select(d => Slug.TryParseKey(SlugKinds.Model, d.Key, out var m, out _, out var slug) && m == module ? slug : null)
            .OfType<string>().ToList();

    private async Task<IReadOnlyList<DefinitionSummary>> AllAsync(string kind)
        => (await definitions.ListAsync(new DefinitionListQuery(DefinitionSections.HeadedBy(kind), "core", null, null, [], 1, 5000))).Items;

    /// <summary>The settings of a module: of its draft, else of its published version; null when it says none, which means enabled.</summary>
    private async Task<JsonObject?> SettingsOfAsync(DefinitionSummary d)
    {
        var payload = d.HasDraft && await definitions.GetDraftAsync(d.Id) is { Success: true } draft ? draft.Value!.PayloadJson
            : d.PublishedVersion is { } v && await definitions.GetVersionAsync(d.Id, v) is { Success: true } p ? p.Value!.PayloadJson : null;
        return payload is null ? null : ParseOrNull(DefinitionSections.HeadOf(d.Kind, d.Key, payload)) as JsonObject;
    }
}
