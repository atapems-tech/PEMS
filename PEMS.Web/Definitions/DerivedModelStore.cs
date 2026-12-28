using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The runtime read side with the definitions derived from the models (<see cref="ModelDefaults"/>).</summary>
public sealed partial class DerivedModelStore(IDefinitionStore stored, Func<string, string, string?>? lookup = null,
    DerivedModelStore.OfferCache? offers = null, EntityCatalog? catalog = null) : IDefinitionStore
{
    private readonly IDefinitionStore inner = new BorrowedPartsStore(stored);

    private readonly OfferCache _offers = offers ?? OfferCache.Shared;

    /// <summary>The entity catalog the options of a lookup to a platform entity are read from (<paramref name="catalog"/>, else the platform's own,
    /// <see cref="EntityCatalog.Default"/>).</summary>
    private static readonly Lazy<EntityCatalog> PlatformCatalog = new(EntityCatalog.Default);
    private EntityCatalog Catalog => catalog ?? PlatformCatalog.Value;

    public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
    {
        var stored = await inner.GetPublishedAsync(kind, key, appKey, ct);
        if (stored is not null || appKey != "core" || kind is not ("page" or "form" or "data-source" or "action")) return stored;
        try
        {
            if (key.Contains('.')) return await DeriveAsync(kind, key, appKey, ct);
            // a choice list a model took over keeps answering by its old key
            return kind == DerivedDataSources.Kind && await ConvertedKeys.OptionsNowAsync(inner, key, ct) is { } now
                ? await DeriveAsync(kind, now, appKey, ct) is { } list ? list with { Key = key } : null : null;
        }
        catch (JsonException) { return null; }
    }

    public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
        => inner.ListPublishedAsync(kind, appKey, ct);

    /// <summary>The definitions this store derives for the model <c>m.x</c> besides its screens (a screen <c>m.x.s</c> gives the page or form of the same
    /// key).</summary>
    public static IReadOnlyList<(string Kind, string Key)> DerivedKeys(string modelKey)
        =>
        [
            ("page", modelKey), ("page", modelKey + "." + ModelDefaults.DetailSuffix), ("form", modelKey),
            ("data-source", modelKey), ("data-source", modelKey + "." + ModelDefaults.OptionsSuffix),
                ("data-source", modelKey + "." + ModelDefaults.WorkflowSuffix),
            ("data-source", modelKey + "." + ModelDefaults.OptionsGridSuffix),   // only while a cascading lookup points to the model
            ("data-source", modelKey + "." + ModelDefaults.TreeNodesSuffix),   // only while the model has a tree lookup
            ("action", modelKey + "." + ModelDefaults.ImageSuffix),   // only while a rich-text field takes pictures
            ("action", modelKey + "." + ModelDefaults.ToggleSuffix),   // only while a screen names the active switch
            .. ModelDefaults.Actions.Append(ModelDefaults.TransitionSuffix).Select(verb => ("action", modelKey + "." + verb)),
        ];

    private async Task<PublishedDefinition?> DeriveAsync(string kind, string key, string appKey, CancellationToken ct)
    {
        var parts = key.Split('.');
        // m.x.f.options, the options of the lookup f of m.x with a label of its own; Of its choices, or of its status
        if (parts.Length == 4 && kind == "data-source" && parts[3] == ModelDefaults.OptionsSuffix && Slug.IsValid(parts[0]) && Slug.IsValid(parts[1])
            && Slug.IsValid(parts[2]))
            return await OptionsAsync(kind, key, parts, appKey, ct);
        if (parts.Length is < 2 or > 3 || !Slug.IsValid(parts[0]) || !Slug.IsValid(parts[1])) return null;
        var last = parts.Length == 3 ? parts[2] : null;
        if (last is not null && last != ModelDefaults.DetailSuffix && !Slug.IsValid(last)) return null;

        // a module screen m.s (when m.s is not a model): its own page or form
        var model = await ModelAsync(parts[0], parts[1], appKey, ct);
        if (model is null)
            return parts.Length == 2 && kind is "page" or "form" && await ScreenAsync(key, appKey, ct) is { } moduleScreen
                ? Whole(kind, key, moduleScreen, null) : null;
        var ownKey = DerivedKeys(model.Key).Contains((kind, key));   // a fixed key of the model is derived only when DerivedKeys lists it
        // a screen m.x.s with a view gives its rows (data source, provider model-view) and its move (action view.move) at its own key
        if (kind is "data-source" or "action" && last is not null && !ownKey
            && await ScreenAsync(key, appKey, ct) is { } viewScreen
                && ScreenArrangement.From(JsonNode.Parse(viewScreen.PayloadJson) as JsonObject).View is { } view)
            return Make(kind, key, kind == "data-source" ? ScreenViews.Source(model, view)
                : ScreenViews.MoveAction(model, view), model, TitleOf(viewScreen), viewScreen.ContentHash);
        // a screen key m.x.s is a page or form of its own
        if (!ownKey)
            return kind is "page" or "form" && last is not null and not ModelDefaults.DetailSuffix ? await ScreenPartAsync(kind, key, model, appKey, ct) : null;
        // the model gives its rows only through its own sources
        if (kind is "page" or "data-source" && model.DerivedOff.Contains(ModelDerivedOff.Read)) return null;
        switch (kind)
        {
            case "data-source": return Make(kind, key, await SourceAsync(model, last, appKey, ct), model);
            case "action":
                var (action, formsHash) = await ActionAsync(model, last, appKey, ct);
                return Make(kind, key, action, model, null, formsHash);
            case "page": return last is null ? await ListAsync(key, model, appKey, ct) : await DetailAsync(key, model, appKey, ct);
            default: return await FormAsync(key, model, appKey, ct);
        }
    }

    private async Task<PublishedDefinition?> OptionsAsync(string kind, string key, string[] parts, string appKey, CancellationToken ct)
    {
        if (await ModelAsync(parts[0], parts[1], appKey, ct) is not { } owner || owner.Field(parts[2]) is not { } field) return null;
        if (field is not { Type: "lookup", TargetLabel: not null })
            return Make(kind, key, ModelDefaults.ListedOptions(field, field.Type == "status" ? await FlowAsync(owner, appKey, ct) : null), owner,
                owner.Title);
        return Make(kind, key, !owner.DerivedOff.Contains(ModelDerivedOff.Read) ? ModelDefaults.TargetOptions(field, owner) : null, owner, owner.Title);
    }

    private async Task<ModelInfo?> ModelAsync(string module, string slug, string appKey, CancellationToken ct)
        => await inner.GetPublishedAsync(SlugKinds.Model, Slug.Address(module, slug), appKey, ct) is { } definition ? ModelInfo.From(definition, lookup) : null;

    private Task<PublishedDefinition?> ScreenAsync(string key, string appKey, CancellationToken ct)
        => inner.GetPublishedAsync(SlugKinds.Screen, key, appKey, ct);

    private async Task<JsonObject> WithViewAsync(ModelInfo model, string? screenKey, ScreenArrangement arrangement, JsonObject page, string appKey,
        CancellationToken ct)
        => arrangement.View is { } view && screenKey is not null
            ? ScreenViews.Expand(model, screenKey, view, page, await FlowAsync(model, appKey, ct), await TitlesAsync(model, appKey, ct))
            : page;

    private async Task<ModelFlow?> FlowAsync(ModelInfo model, string appKey, CancellationToken ct)
        => model.Fields.Any(f => f.Type == "status")
            ? ModelFlow.Parse(model.Key, (await inner.GetPublishedAsync(SlugKinds.Workflow, model.Key, appKey, ct))?.PayloadJson) : null;

    private async Task<Dictionary<string, string?>> TitlesAsync(ModelInfo model, string appKey, CancellationToken ct)
    {
        var titles = new Dictionary<string, string?>(StringComparer.Ordinal);
        // an entity is labelled by targetLabel
        foreach (var target in model.Fields.Where(f => f.Type == "lookup" && f is { Target: not null, TargetLabel: null }).Select(f => f.Target!)
            .Distinct(StringComparer.Ordinal))
            titles[target] = RecordSql.IsModelKey(target, out var tm, out var tx) && await ModelAsync(tm, tx, appKey, ct) is { } t ? t.TitleField : null;
        return titles;
    }

    private async Task<(FormOffer Offer, string? Hash)> FormOfferAsync(ModelInfo model, string appKey, CancellationToken ct)
    {
        PublishedDefinition? form;
        try { form = await GetPublishedAsync("form", model.Key, appKey, ct); }
        catch (JsonException) { form = null; }
        return form is null ? (FormOffer.None, "no-form") : (ModelDerivedOff.Apply(model, FormOffer.Of(form.PayloadJson)), form.ContentHash);
    }

    private async Task<bool> ToggleOfferedAsync(ModelInfo model, string appKey, CancellationToken ct)
    {
        var index = await OfferIndexAsync(model, appKey, ct);
        return index.Named.Contains(model.Key + "." + ModelDefaults.ToggleSuffix)
            || index.Lists.TryGetValue(model.Key, out var lists)
                && lists.Any(l => l.Arrangement.Page is null && l.Arrangement.Offers(ModelDefaults.ToggleSuffix));
    }

    private static Exception Unreadable(string modelKey, Exception fault)
    {
        var message = $"A screen of the model {modelKey} could not be read: {fault.Message}";
        return fault switch
        {
            JsonException => new JsonException(message, fault),
            ArgumentException => new ArgumentException(message, fault),
            FormatException => new FormatException(message, fault),
            _ => new InvalidOperationException(message, fault),
        };
    }

    /// <summary>Whether a screen offers the derived action <c>m.x.{verb}</c> (<c>delete</c> or <c>export</c>), the rule the old engine kept
    /// (<see cref="ActionConventions"/>: a key no screen uses is not derived, so a record type never gains an action it did not offer).</summary>
    private async Task<bool> OfferedAsync(ModelInfo model, string verb, string appKey, CancellationToken ct)
    {
        var index = await OfferIndexAsync(model, appKey, ct);
        if (!index.Own.Contains(model.Key)) return true;   // no screen of its own: the derived list offers every button (the admin models, a model just added)

        // a derived list that offers the button
        async Task<bool> Served(string pageKey) => await inner.GetPublishedAsync("page", pageKey, appKey, ct) is null;
        var prefix = model.Key + ".";
        if (!index.Lists.TryGetValue(model.Key, out var lists)) { if (await Served(model.Key)) return true; }
        else
        {
            // the list at /m/x, as ScreenOfAsync picks it
            var chosen = lists.OrderBy(l => l.Key == prefix + "list" ? 0 : 1).ThenBy(l => l.Key, StringComparer.Ordinal).First().Key;
            foreach (var (listKey, arrangement) in lists)
                if (arrangement.Page is null && arrangement.Offers(verb) && (await Served(listKey) || listKey == chosen && await Served(model.Key)))
                    return true;
        }

        // a screen, page or form that names it: /a/m.x.{verb}, "actionKey": "m.x.{verb}", for the export also /api/m/x/export
        return index.Named.Contains(model.Key + "." + verb) || verb == "export" && index.Exports.Contains(model.Address);
    }

    private async Task<OfferIndex> OfferIndexAsync(ModelInfo model, string appKey, CancellationToken ct)
    {
        var screens = await inner.ListPublishedAsync(SlugKinds.Screen, appKey, ct);
        var pages = await inner.ListPublishedAsync("page", appKey, ct);
        var forms = await inner.ListPublishedAsync("form", appKey, ct);
        var signature = OfferIndex.SignatureOf(appKey, screens, pages, forms);
        var index = _offers.Get(signature, () => OfferIndex.Build(signature, screens, pages, forms));
        return index.Faults.TryGetValue(model.Key, out var fault) ? throw Unreadable(model.Key, fault) : index;
    }

    private static JsonObject? PayloadOf(PublishedDefinition definition)
    {
        try { return JsonNode.Parse(definition.PayloadJson) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private async Task<List<(PublishedDefinition Screen, JsonObject Payload, string? Purpose)>> ScreensAsync(ModelInfo model, string appKey,
        CancellationToken ct)
    {
        var prefix = model.Key + ".";
        var screens = new List<(PublishedDefinition, JsonObject, string?)>();
        foreach (var s in await inner.ListPublishedAsync(SlugKinds.Screen, appKey, ct))
            if (s.Key.StartsWith(prefix, StringComparison.Ordinal) && s.Key.IndexOf('.', prefix.Length) < 0 && PayloadOf(s) is { } payload)
                screens.Add((s, payload, Str(payload["purpose"])));
        return screens;
    }

    /// <summary>The written screen of the model with <paramref name="purpose"/> (list, detail or form) that wins over the derived one: the screen
    /// <c>m.x.{purpose}</c> when it has that purpose, else the first by key.</summary>
    private async Task<(PublishedDefinition? Screen, ScreenArrangement Arrangement)> ScreenOfAsync(ModelInfo model, string purpose, string appKey,
        CancellationToken ct)
    {
        var chosen = (await ScreensAsync(model, appKey, ct)).Where(s => s.Purpose == purpose)
            .OrderBy(s => s.Screen.Key == model.Key + "." + purpose ? 0 : 1).ThenBy(s => s.Screen.Key, StringComparer.Ordinal).FirstOrDefault();
        return chosen.Screen is null ? (null, ScreenArrangement.None) : (chosen.Screen, ScreenArrangement.From(chosen.Payload));
    }

    private async Task<(SaveExposure? Exposure, string? Hash)> ExposureAsync(ModelInfo model, string appKey, CancellationToken ct)
    {
        var saveKey = model.Key + ".save";
        List<string>? create = null, edit = null;
        var hash = new StringBuilder();
        void Offer(JsonObject form, IReadOnlyList<string>? modes = null)
        {
            foreach (var mode in new[] { FormModes.Create, FormModes.Edit })
            {
                // a form screen's modes or the form leave a mode out
                if (modes is not null && !modes.Contains(mode, StringComparer.Ordinal) || !FormModes.Offers(form, mode)) continue;
                // a form without modes is the same in both
                if (FormModes.Apply(form, mode) is not JsonObject effective || Str(effective["actionKey"]) != saveKey) continue;
                List<string> names;
                if (mode == FormModes.Create) names = create ??= [];
                else names = edit ??= [];
                foreach (var field in Objects(effective["fields"]))
                    if (Str(field["name"]) is { } name && !names.Contains(name)) names.Add(name);
            }
        }
        var written = false;
        var formScreen = false;
        foreach (var (s, payload, purpose) in await ScreensAsync(model, appKey, ct))
        {
            if (payload["form"] is JsonObject whole) Offer(whole, ScreenArrangement.From(payload).Modes);   // the screen's modes hold for its own form too
            else if (purpose == "form") { var arranged = ScreenArrangement.From(payload); Offer(ModelDefaults.Form(model, arranged, s.Key), arranged.Modes); }
            else continue;
            formScreen |= purpose == "form";
            written = true;
            hash.Append(s.Key).Append(':').Append(s.ContentHash).Append(';');
        }
        foreach (var d in await inner.ListPublishedAsync("form", appKey, ct))
        {
            if (!d.PayloadJson.Contains(saveKey, StringComparison.Ordinal) || PayloadOf(d) is not { } payload) continue;
            Offer(payload);
            written = true;
            hash.Append("form ").Append(d.Key).Append(':').Append(d.ContentHash).Append(';');
        }
        if (!written) return (null, null);
        if (!formScreen) Offer(ModelDefaults.Form(model));   // no screen of purpose form: the derived form m.x is at /m/x/new and /m/x/{id}/edit
        var afterSave = (await ScreenOfAsync(model, "form", appKey, ct)).Arrangement.AfterSave;
        return (new SaveExposure(create, edit, afterSave), hash.Append("after:").Append(afterSave).ToString());
    }

    private static PublishedDefinition? Whole(string kind, string key, PublishedDefinition screen, ModelInfo? model)
    {
        if (JsonNode.Parse(screen.PayloadJson) is not JsonObject root || root[kind == "page" ? "page" : "form"] is not JsonObject whole) return null;
        var payload = (JsonObject)whole.DeepClone();
        if (kind == "form")
        {
            // the screen's modes hold for its own form too: none is no form, a mode left out is not offered
            var arrangement = ScreenArrangement.From(root);
            if (arrangement.Modes is { Count: 0 }) return null;
            if (payload[FormModes.Property] is null or JsonObject) arrangement.TurnOffModes(payload);
            payload["id"] ??= key;
        }
        if (kind == "form" && model is not null) ModelDefaults.FillChoices(model, payload);   // a form lists the model's choices
        if (model is not null && payload["permission"] is null)
            payload["permission"] = kind == "page" ? model.ReadPermission : model.SavePermission;   // none when everyone may (Strip below)
        ModelOpenAccess.Strip(payload);
        var json = payload.ToJsonString();
        var hash = ModelInfo.HashOf("screen:" + kind + ":" + key + ":" + screen.ContentHash + ":" + json);
        return new PublishedDefinition(kind, key, screen.AppKey, screen.VersionNumber, json, hash, screen.TitleJson) { Module = screen.Module };
    }

    /// <summary>A derived definition under <paramref name="title"/>, else the title of the model; null without a payload.</summary>
    private static PublishedDefinition? Make(string kind, string key, JsonObject? payload, ModelInfo model, JsonNode? title = null, string? screenHash = null)
    {
        if (payload is null) return null;
        ModelOpenAccess.Strip(payload);   // a permission that everyone holds is left out, not written as null
        var json = payload.ToJsonString();
        var hash = ModelInfo.HashOf("derived-model:" + kind + ":" + key + ":" + model.Hash + ":" + screenHash + ":" + json);
        return new PublishedDefinition(kind, key, "core", model.Version, json, hash, (title ?? model.Title).ToJsonString()) { Module = model.HeldBy };
    }
}
