using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1258: the runtime read side with the definitions derived from the models (<see cref="ModelDefaults"/>); a stored definition of the same kind and key always wins, and everything else is
/// <paramref name="stored"/> as it is, a model with the parts it takes from another (<see cref="BorrowedModelParts"/>). The keys, all built from slugs:
/// <list type="bullet">
/// <item>page <c>m.x</c>: the list (a module screen <c>m.s</c> when <c>m.s</c> is no model); page <c>m.x._detail</c>: the detail; page <c>m.x.s</c>: the screen <c>s</c> of the model;</item>
/// <item>form <c>m.x</c>: create and edit; form <c>m.x.s</c> or <c>m.s</c>: a screen with purpose form;</item>
/// <item>data-source <c>m.x</c>: the grid; data-source <c>m.x.options</c>: the options for lookups; data-source <c>m.x.f.options</c>: the choices of the field <c>f</c>;</item>
/// <item>action <c>m.x.save</c>, <c>m.x.delete</c>, <c>m.x.export</c>; SCRUM-1270: as the old engine's rule (<see cref="ActionConventions"/>: a key no screen uses is not derived), delete and
/// export only while a screen offers them (see <c>OfferedAsync</c>), save only for what the forms offer;</item>
/// <item>SCRUM-1264, for a model with a workflow: data-source <c>m.x.workflow</c> and action <c>m.x.transition</c>, and the detail screen shows the workflow.</item>
/// </list>
/// Lists hold the stored definitions only. <paramref name="lookup"/> gives the text resources of the text keys <c>m.x.f</c>. SCRUM-1277: <paramref name="offers"/> holds the index that
/// <c>OfferedAsync</c> reads (<see cref="OfferCache"/>); null for the one the process shares.
/// </summary>
public sealed partial class DerivedModelStore(IDefinitionStore stored, Func<string, string, string?>? lookup = null, DerivedModelStore.OfferCache? offers = null, EntityCatalog? catalog = null) : IDefinitionStore
{
    private readonly IDefinitionStore inner = new BorrowedPartsStore(stored);

    private readonly OfferCache _offers = offers ?? OfferCache.Shared;

    /// <summary>SCRUM-1302: the entity catalog the options of a lookup to a platform entity are read from (<paramref name="catalog"/>, else the platform's own, <see cref="EntityCatalog.Default"/>).</summary>
    private static readonly Lazy<EntityCatalog> PlatformCatalog = new(EntityCatalog.Default);
    private EntityCatalog Catalog => catalog ?? PlatformCatalog.Value;

    public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
    {
        var stored = await inner.GetPublishedAsync(kind, key, appKey, ct);
        if (stored is not null || appKey != "core" || kind is not ("page" or "form" or "data-source" or "action")) return stored;
        try
        {
            if (key.Contains('.')) return await DeriveAsync(kind, key, appKey, ct);
            // SCRUM-1424: a choice list a model took over keeps answering by its old key
            return kind == DerivedDataSources.Kind && await ConvertedKeys.OptionsNowAsync(inner, key, ct) is { } now ? await DeriveAsync(kind, now, appKey, ct) is { } list ? list with { Key = key } : null : null;
        }
        catch (JsonException) { return null; }
    }

    public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default) => inner.ListPublishedAsync(kind, appKey, ct);

    /// <summary>
    /// SCRUM-1283: the definitions this store derives for the model <c>m.x</c> besides its screens (a screen <c>m.x.s</c> gives the page or form of the same key): the list the derivation itself
    /// is held to (<c>DeriveAsync</c> derives no other fixed key), so whoever lists a model's addresses reads them here. Whether each one exists depends on the model (a workflow) and its screens.
    /// </summary>
    public static IReadOnlyList<(string Kind, string Key)> DerivedKeys(string modelKey)
        =>
        [
            ("page", modelKey), ("page", modelKey + "." + ModelDefaults.DetailSuffix), ("form", modelKey),
            ("data-source", modelKey), ("data-source", modelKey + "." + ModelDefaults.OptionsSuffix), ("data-source", modelKey + "." + ModelDefaults.WorkflowSuffix),
            ("data-source", modelKey + "." + ModelDefaults.OptionsGridSuffix),   // SCRUM-1302: only while a cascading lookup points to the model
            ("data-source", modelKey + "." + ModelDefaults.TreeNodesSuffix),   // SCRUM-1302 (A13): only while the model has a tree lookup
            ("action", modelKey + "." + ModelDefaults.ImageSuffix),   // SCRUM-1302 (A13): only while a rich-text field takes pictures
            ("action", modelKey + "." + ModelDefaults.ToggleSuffix),   // SCRUM-1302: only while a screen names the active switch
            .. ModelDefaults.Actions.Append(ModelDefaults.TransitionSuffix).Select(verb => ("action", modelKey + "." + verb)),
        ];

    private async Task<PublishedDefinition?> DeriveAsync(string kind, string key, string appKey, CancellationToken ct)
    {
        var parts = key.Split('.');
        // SCRUM-1302 (E1-A9 part a): m.x.f.options, the options of the lookup f of m.x to a platform entity; SCRUM-1420: of its choices, or of its status
        if (parts.Length == 4 && kind == "data-source" && parts[3] == ModelDefaults.OptionsSuffix && Slug.IsValid(parts[0]) && Slug.IsValid(parts[1]) && Slug.IsValid(parts[2]))
        {
            if (await ModelAsync(parts[0], parts[1], appKey, ct) is not { } owner || owner.Field(parts[2]) is not { } field) return null;
            if (field.TargetEntity is null) return Make(kind, key, ModelDefaults.ListedOptions(field, field.Type == "status" ? await FlowAsync(owner, appKey, ct) : null), owner, owner.Title);
            return Make(kind, key, field.Type == "lookup" && !owner.DerivedOff.Contains(ModelDerivedOff.Read) ? ModelDefaults.EntityOptions(field, Catalog, owner) : null, owner, owner.Title);
        }
        if (parts.Length is < 2 or > 3 || !Slug.IsValid(parts[0]) || !Slug.IsValid(parts[1])) return null;
        var last = parts.Length == 3 ? parts[2] : null;
        if (last is not null && last != ModelDefaults.DetailSuffix && !Slug.IsValid(last)) return null;

        // a module screen m.s (when m.s is not a model): its own page or form
        var model = await ModelAsync(parts[0], parts[1], appKey, ct);
        if (model is null)
            return parts.Length == 2 && kind is "page" or "form" && await ScreenAsync(key, appKey, ct) is { } moduleScreen ? Whole(kind, key, moduleScreen, null) : null;
        var ownKey = DerivedKeys(model.Key).Contains((kind, key));   // SCRUM-1283: a fixed key of the model is derived only when DerivedKeys lists it
        // SCRUM-1302 (A13, E2 IB2): a screen m.x.s with a view gives its rows (data source, provider model-view) and its move (action view.move) at its own key
        if (kind is "data-source" or "action" && last is not null && !ownKey
            && await ScreenAsync(key, appKey, ct) is { } viewScreen && ScreenArrangement.From(JsonNode.Parse(viewScreen.PayloadJson) as JsonObject).View is { } view)
            return Make(kind, key, kind == "data-source" ? ScreenViews.Source(model, view) : ScreenViews.MoveAction(model, view), model, TitleOf(viewScreen), viewScreen.ContentHash);
        if (!ownKey) return kind is "page" or "form" && last is not null and not ModelDefaults.DetailSuffix ? await ScreenPartAsync(kind, key, model, appKey, ct) : null;   // a screen key m.x.s is a page or form of its own
        if (kind is "page" or "data-source" && model.DerivedOff.Contains(ModelDerivedOff.Read)) return null;   // SCRUM-1086: the model gives its rows only through its own sources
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

    /// <summary>The payload of a data source of the model at one of its fixed keys; null when the model has none there.</summary>
    private async Task<JsonObject?> SourceAsync(ModelInfo model, string? last, string appKey, CancellationToken ct) => last switch
    {
        null => ModelDefaults.Grid(model, (await ScreenOfAsync(model, "list", appKey, ct)).Arrangement, await TitlesAsync(model, appKey, ct), (await ScreenOfAsync(model, "detail", appKey, ct)).Arrangement),
        ModelDefaults.OptionsSuffix => ModelDefaults.Options(model),
        ModelDefaults.OptionsGridSuffix => await FilteredByAsync(model, appKey, ct) is { Count: > 0 } filterFields ? ModelDefaults.OptionsGrid(model, filterFields) : null,   // SCRUM-1302 (E1-A8)
        ModelDefaults.TreeNodesSuffix => ModelDefaults.TreeParent(model) is { } parent ? ModelDefaults.TreeNodes(model, parent) : null,   // SCRUM-1302 (A13)
        ModelDefaults.WorkflowSuffix => await FlowAsync(model, appKey, ct) is not null ? ModelDefaults.WorkflowSource(model) : null,   // SCRUM-1264
        _ => null,
    };

    /// <summary>The payload of an action of the model at one of its fixed keys, null when the model does not offer it, and the hash of the forms a save was read from.</summary>
    private async Task<(JsonObject? Action, string? FormsHash)> ActionAsync(ModelInfo model, string? last, string appKey, CancellationToken ct)
    {
        switch (last)
        {
            case ModelDefaults.ImageSuffix:   // SCRUM-1302 (A13, E2 IB7): the pictures of the rich-text editor, under the model's write permission
                return (model.Fields.Any(f => RecordHtml.IsHtml(f.Format) && f.Images) ? EditorImageAction.Definition(model) : null, null);
            case ModelDefaults.TransitionSuffix:   // SCRUM-1264; SCRUM-1250: not served when the model turns it off (derivedOff transition)
                return (!model.DerivedOff.Contains(ModelDerivedOff.Transition) && await FlowAsync(model, appKey, ct) is not null ? ModelDefaults.TransitionAction(model) : null, null);
            case "save" when !model.System:   // SCRUM-1270: only the fields and modes the forms of the model offer; SCRUM-1250 (E6c): a mode the model turns off is not saved
                var (exposure, formsHash) = await ExposureAsync(model, appKey, ct);
                return (ModelDefaults.SaveAction(model, ModelDerivedOff.Apply(model, exposure)), formsHash);
            case ModelDefaults.ToggleSuffix when !model.System && !model.DerivedOff.Contains(ModelDerivedOff.Toggle):   // SCRUM-1302: while a list screen names it or a screen calls it
                return (await ToggleOfferedAsync(model, appKey, ct) ? ModelDefaults.ToggleAction(model) : null, null);
            case "delete" when !model.System && !model.DerivedOff.Contains(last) && await OfferedAsync(model, last, appKey, ct):   // SCRUM-1270: only while a screen offers it
                return (ModelDefaults.DeleteAction(model), null);
            case "export" when !model.DerivedOff.Contains(last) && await OfferedAsync(model, last, appKey, ct):
                return (ModelDefaults.ExportAction(model), null);
            default: return (null, null);   // SCRUM-1302 (SCRUM-1292): users only read a system model; SCRUM-1250 (E6c): turned off by the model, whatever a screen names
        }
    }

    /// <summary>The list <c>/m/x</c>.</summary>
    private async Task<PublishedDefinition?> ListAsync(string key, ModelInfo model, string appKey, CancellationToken ct)
    {
        var (screen, arrangement) = await ScreenOfAsync(model, "list", appKey, ct);
        if (arrangement.Page is not null) return Whole("page", key, screen!, model);
        var (form, formHash) = await FormOfferAsync(model, appKey, ct);   // SCRUM-1270: new and edit only while the form offers them
        var (detailScreen, detail) = await ScreenOfAsync(model, "detail", appKey, ct);   // SCRUM-1270: open carries the permission of the detail screen
        var page = arrangement.Dress(ModelDefaults.ListPage(model, ModelDerivedOff.Apply(model, arrangement), form, detail));
        return Make("page", key, await WithViewAsync(model, screen?.Key, arrangement, page, appKey, ct), model, TitleOf(screen), screen?.ContentHash + ":" + formHash + ":" + detailScreen?.ContentHash);
    }

    /// <summary>The detail <c>/m/x/{id}</c>.</summary>
    private async Task<PublishedDefinition?> DetailAsync(string key, ModelInfo model, string appKey, CancellationToken ct)
    {
        var (screen, arrangement) = await ScreenOfAsync(model, "detail", appKey, ct);
        if (arrangement.Page is not null) return Whole("page", key, screen!, model);
        var (form, formHash) = await FormOfferAsync(model, appKey, ct);   // SCRUM-1270: edit only while the form offers it
        var page = arrangement.Dress(ModelDefaults.DetailPage(model, arrangement, await FlowAsync(model, appKey, ct) is not null, form.Edit));
        return Make("page", key, await WithViewAsync(model, screen?.Key, arrangement, page, appKey, ct), model, TitleOf(screen), screen?.ContentHash + ":" + formHash);
    }

    /// <summary>The form <c>/m/x/new</c> and <c>/m/x/{id}/edit</c>; none for a system model (SCRUM-1302).</summary>
    private async Task<PublishedDefinition?> FormAsync(string key, ModelInfo model, string appKey, CancellationToken ct)
    {
        if (model.System) return null;
        var (screen, arrangement) = await ScreenOfAsync(model, "form", appKey, ct);
        if (arrangement.Form is not null) return Whole("form", key, screen!, model);
        arrangement = ModelDerivedOff.Apply(model, arrangement);   // SCRUM-1250 (E6c): a mode the model turns off is left out
        return arrangement.Modes is { Count: 0 } ? null : Make("form", key, arrangement.Dress(ModelDefaults.Form(model, arrangement)), model, TitleOf(screen), screen?.ContentHash);   // SCRUM-1270: no mode, no derived form
    }

    /// <summary>A screen of the model at <c>/m/x/&lt;screen&gt;</c>: its own page or form, else the derived screen of its purpose with its arrangement.</summary>
    private async Task<PublishedDefinition?> ScreenPartAsync(string kind, string key, ModelInfo model, string appKey, CancellationToken ct)
    {
        if (await ScreenAsync(key, appKey, ct) is not { } screen) return null;
        var payload = JsonNode.Parse(screen.PayloadJson) as JsonObject;
        var arrangement = ScreenArrangement.From(payload);
        if ((kind == "page" ? arrangement.Page : arrangement.Form) is not null) return Whole(kind, key, screen, model);
        string? formHash = null;
        JsonObject? derived = null;
        switch (kind, Str(payload?["purpose"]))
        {
            case ("page", "list"):
            {
                (var form, formHash) = await FormOfferAsync(model, appKey, ct);   // SCRUM-1270
                arrangement = ModelDerivedOff.Apply(model, arrangement);   // SCRUM-1250 (E6c): the verbs the model turns off are offered by no derived screen
                var page = arrangement.Dress(ModelDefaults.ListPage(model, arrangement, form, (await ScreenOfAsync(model, "detail", appKey, ct)).Arrangement));
                derived = await WithViewAsync(model, key, arrangement, page, appKey, ct);
                break;
            }
            case ("page", "detail"):
            {
                (var form, formHash) = await FormOfferAsync(model, appKey, ct);
                var page = arrangement.Dress(ModelDefaults.DetailPage(model, arrangement, await FlowAsync(model, appKey, ct) is not null, form.Edit));
                derived = await WithViewAsync(model, key, arrangement, page, appKey, ct);
                break;
            }
            case ("page", "custom") when arrangement.View is { } view:   // SCRUM-1302 (A13, IB2)
                derived = ScreenViews.Page(model, key, view, await FlowAsync(model, appKey, ct), await TitlesAsync(model, appKey, ct));
                break;
            case ("form", "form"):
                arrangement = ModelDerivedOff.Apply(model, arrangement);
                if (arrangement.Modes is not { Count: 0 }) derived = arrangement.Dress(ModelDefaults.Form(model, arrangement, key));   // SCRUM-1270: no mode, no form
                break;
        }
        return Make(kind, key, derived, model, TitleOf(screen), screen.ContentHash + ":" + formHash);
    }

    /// <summary>
    /// SCRUM-1302 (E1-A8): the fields of <paramref name="target"/> that the cascading lookups of the published models filter by (empty when no lookup to it is filtered), in model order.
    /// </summary>
    private async Task<IReadOnlyList<string>> FilteredByAsync(ModelInfo target, string appKey, CancellationToken ct)
    {
        var names = new List<string>();
        foreach (var d in await inner.ListPublishedAsync(SlugKinds.Model, appKey, ct))
        {
            if (!RecordSql.IsModelKey(d.Key, out var m, out var x)) continue;
            foreach (var cascade in ModelRecords.Parse(m, x, d.PayloadJson).Fields.Where(l => l.Type == "lookup" && l.Target == target.Key && l.Filter is not null))
                foreach (var name in cascade.Filter!.Keys)
                    if (target.Field(name) is not null && !names.Contains(name)) names.Add(name);
        }
        return names;
    }

    /// <summary>SCRUM-1270: the title of the written screen that arranges a derived one (its heading, as the menu shows it); null without one.</summary>
    private static JsonNode? TitleOf(PublishedDefinition? screen) => screen is null ? null : ModelTexts.Parse(screen.TitleJson);

    private async Task<ModelInfo?> ModelAsync(string module, string slug, string appKey, CancellationToken ct)
        => await inner.GetPublishedAsync(SlugKinds.Model, Slug.Address(module, slug), appKey, ct) is { } definition ? ModelInfo.From(definition, lookup) : null;

    private Task<PublishedDefinition?> ScreenAsync(string key, string appKey, CancellationToken ct) => inner.GetPublishedAsync(SlugKinds.Screen, key, appKey, ct);

    /// <summary>
    /// SCRUM-1302 (A13, E2 IB2): a derived list or detail page with the view of its screen <paramref name="screenKey"/> (<see cref="ScreenViews.Expand"/>: a list's view replaces the grid, a
    /// detail's is added after its parts); the page as it is when the screen has no view.
    /// </summary>
    private async Task<JsonObject> WithViewAsync(ModelInfo model, string? screenKey, ScreenArrangement arrangement, JsonObject page, string appKey, CancellationToken ct)
        => arrangement.View is { } view && screenKey is not null
            ? ScreenViews.Expand(model, screenKey, view, page, await FlowAsync(model, appKey, ct), await TitlesAsync(model, appKey, ct))
            : page;

    /// <summary>SCRUM-1302 (A13), SCRUM-1264: the published workflow <c>m.x</c> that drives a status field of the model (<see cref="ModelFlow"/>); null when it has none.</summary>
    private async Task<ModelFlow?> FlowAsync(ModelInfo model, string appKey, CancellationToken ct)
        => model.Fields.Any(f => f.Type == "status") ? ModelFlow.Parse(model.Key, (await inner.GetPublishedAsync(SlugKinds.Workflow, model.Key, appKey, ct))?.PayloadJson) : null;

    /// <summary>The title field of each lookup's target model (null when it has none), the labels of the grid's lookups.</summary>
    private async Task<Dictionary<string, string?>> TitlesAsync(ModelInfo model, string appKey, CancellationToken ct)
    {
        var titles = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var target in model.Fields.Where(f => f.Type == "lookup" && f.Target is not null && f.TargetEntity is null).Select(f => f.Target!).Distinct(StringComparer.Ordinal))   // SCRUM-1302: an entity is labelled by targetLabel
            titles[target] = RecordSql.IsModelKey(target, out var tm, out var tx) && await ModelAsync(tm, tx, appKey, ct) is { } t ? t.TitleField : null;
        return titles;
    }

    /// <summary>
    /// SCRUM-1270: the modes the form <c>m.x</c> really offers at <c>/m/x/new</c> and <c>/m/x/{id}/edit</c>: the form as this store serves it (a stored form, a screen's whole form or the derived
    /// one; none when the model has no form), and its hash, which versions the pages whose buttons follow it.
    /// </summary>
    private async Task<(FormOffer Offer, string? Hash)> FormOfferAsync(ModelInfo model, string appKey, CancellationToken ct)
    {
        PublishedDefinition? form;
        try { form = await GetPublishedAsync("form", model.Key, appKey, ct); }
        catch (JsonException) { form = null; }
        return form is null ? (FormOffer.None, "no-form") : (ModelDerivedOff.Apply(model, FormOffer.Of(form.PayloadJson)), form.ContentHash);   // SCRUM-1250 (E6c)
    }

    /// <summary>SCRUM-1302: whether a screen offers the active switch: a list screen whose <c>buttons</c> name <c>toggle</c>, or a screen, page or form that calls <c>/a/m.x.toggle</c>.</summary>
    private async Task<bool> ToggleOfferedAsync(ModelInfo model, string appKey, CancellationToken ct)
    {
        var index = await OfferIndexAsync(model, appKey, ct);
        return index.Named.Contains(model.Key + "." + ModelDefaults.ToggleSuffix)
            || index.Lists.TryGetValue(model.Key, out var lists) && lists.Any(l => l.Arrangement.Page is null && l.Arrangement.Offers(ModelDefaults.ToggleSuffix));
    }

    /// <summary>
    /// SCRUM-1282: a new exception for each lookup of a model whose screen could not be read, with the stored fault inside (rethrowing the one stored exception would write each request's stack into
    /// it). It is of the fault's base kind, so whoever catches a bad definition by kind catches it as before.
    /// </summary>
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

    /// <summary>
    /// SCRUM-1270: whether a screen offers the derived action <c>m.x.{verb}</c> (<c>delete</c> or <c>export</c>), the rule the old engine kept (<see cref="ActionConventions"/>: a key no screen
    /// uses is not derived, so a record type never gains an action it did not offer). A model with no screen of its own offers both, as its derived list does (every button). Otherwise one of:
    /// <list type="bullet">
    /// <item>a derived list of the model that offers the button: <c>/m/x</c> while no list screen arranges it (every button), or a list screen of the model without its own page whose
    /// <c>buttons</c> name it (at <c>/m/x</c> and at its own address), unless a stored page of that key replaces it;</item>
    /// <item>any written screen, stored page or stored form that names the action: <c>/a/m.x.{verb}</c> or <c>"actionKey": "m.x.{verb}"</c>; for the export also its API address
    /// <c>/api/m/x/export</c>.</item>
    /// </list>
    /// The API routes (<c>DELETE /api/m/x/{id}</c>, <c>GET /api/m/x/export</c>) run these actions, so they follow.
    /// </summary>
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
            var chosen = lists.OrderBy(l => l.Key == prefix + "list" ? 0 : 1).ThenBy(l => l.Key, StringComparer.Ordinal).First().Key;   // the list at /m/x, as ScreenOfAsync picks it
            foreach (var (listKey, arrangement) in lists)
                if (arrangement.Page is null && arrangement.Offers(verb) && (await Served(listKey) || listKey == chosen && await Served(model.Key))) return true;
        }

        // a screen, page or form that names it: /a/m.x.{verb}, "actionKey": "m.x.{verb}", for the export also /api/m/x/export
        return index.Named.Contains(model.Key + "." + verb) || verb == "export" && index.Exports.Contains(model.Address);
    }

    /// <summary>The index; a screen of <paramref name="model"/> that could not be read fails the lookup.</summary>
    private async Task<OfferIndex> OfferIndexAsync(ModelInfo model, string appKey, CancellationToken ct)
    {
        var screens = await inner.ListPublishedAsync(SlugKinds.Screen, appKey, ct);
        var pages = await inner.ListPublishedAsync("page", appKey, ct);
        var forms = await inner.ListPublishedAsync("form", appKey, ct);
        var signature = OfferIndex.SignatureOf(appKey, screens, pages, forms);
        var index = _offers.Get(signature, () => OfferIndex.Build(signature, screens, pages, forms));
        return index.Faults.TryGetValue(model.Key, out var fault) ? throw Unreadable(model.Key, fault) : index;
    }

    /// <summary>The payload of a definition; null for text that is not a JSON object.</summary>
    private static JsonObject? PayloadOf(PublishedDefinition definition)
    {
        try { return JsonNode.Parse(definition.PayloadJson) as JsonObject; }
        catch (JsonException) { return null; }
    }

    /// <summary>The written screens <c>m.x.s</c> of the model, with their purpose.</summary>
    private async Task<List<(PublishedDefinition Screen, JsonObject Payload, string? Purpose)>> ScreensAsync(ModelInfo model, string appKey, CancellationToken ct)
    {
        var prefix = model.Key + ".";
        var screens = new List<(PublishedDefinition, JsonObject, string?)>();
        foreach (var s in await inner.ListPublishedAsync(SlugKinds.Screen, appKey, ct))
            if (s.Key.StartsWith(prefix, StringComparison.Ordinal) && s.Key.IndexOf('.', prefix.Length) < 0 && PayloadOf(s) is { } payload) screens.Add((s, payload, Str(payload["purpose"])));
        return screens;
    }

    /// <summary>The written screen of the model with <paramref name="purpose"/> (list, detail or form) that wins over the derived one: the screen <c>m.x.{purpose}</c> when it has that purpose, else the first by key.</summary>
    private async Task<(PublishedDefinition? Screen, ScreenArrangement Arrangement)> ScreenOfAsync(ModelInfo model, string purpose, string appKey, CancellationToken ct)
    {
        var chosen = (await ScreensAsync(model, appKey, ct)).Where(s => s.Purpose == purpose)
            .OrderBy(s => s.Screen.Key == model.Key + "." + purpose ? 0 : 1).ThenBy(s => s.Screen.Key, StringComparer.Ordinal).FirstOrDefault();
        return chosen.Screen is null ? (null, ScreenArrangement.None) : (chosen.Screen, ScreenArrangement.From(chosen.Payload));
    }

    /// <summary>
    /// SCRUM-1270: what the forms of the model offer its derived save <c>m.x.save</c>, mode by mode (<see cref="SaveExposure"/>): each written screen of the model that holds a form (a whole
    /// <c>form</c> offers a mode when that mode's <c>actionKey</c> is <c>m.x.save</c>; a screen of purpose form arranges the derived form, which offers both) and each stored form whose
    /// <c>actionKey</c> is <c>m.x.save</c> add the fields they show; while no screen has purpose form the derived form <c>m.x</c> shows every field in both modes. <c>afterSave</c> is the
    /// model's form screen's. Null (every field, both modes, to the record) for a model with no written form; the hash versions the save with the forms it was read from.
    /// </summary>
    private async Task<(SaveExposure? Exposure, string? Hash)> ExposureAsync(ModelInfo model, string appKey, CancellationToken ct)
    {
        var saveKey = model.Key + ".save";
        List<string>? create = null, edit = null;
        var hash = new StringBuilder();
        void Offer(JsonObject form, IReadOnlyList<string>? modes = null)
        {
            foreach (var mode in new[] { FormModes.Create, FormModes.Edit })
            {
                if (modes is not null && !modes.Contains(mode, StringComparer.Ordinal) || !FormModes.Offers(form, mode)) continue;   // SCRUM-1270: a form screen's modes or the form leave a mode out
                if (FormModes.Apply(form, mode) is not JsonObject effective || Str(effective["actionKey"]) != saveKey) continue;   // a form without modes is the same in both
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
            if (payload["form"] is JsonObject whole) Offer(whole, ScreenArrangement.From(payload).Modes);   // SCRUM-1270: the screen's modes hold for its own form too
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

    /// <summary>A screen that holds its own page or form: that payload as it is (a model screen reads with <c>m.x.read</c> unless it names its own permission).</summary>
    private static PublishedDefinition? Whole(string kind, string key, PublishedDefinition screen, ModelInfo? model)
    {
        if (JsonNode.Parse(screen.PayloadJson) is not JsonObject root || root[kind == "page" ? "page" : "form"] is not JsonObject whole) return null;
        var payload = (JsonObject)whole.DeepClone();
        if (kind == "form")
        {
            // SCRUM-1270: the screen's modes hold for its own form too: none is no form, a mode left out is not offered
            var arrangement = ScreenArrangement.From(root);
            if (arrangement.Modes is { Count: 0 }) return null;
            if (payload[FormModes.Property] is null or JsonObject) arrangement.TurnOffModes(payload);
            payload["id"] ??= key;
        }
        if (kind == "form" && model is not null) ModelDefaults.FillChoices(model, payload);   // SCRUM-1270: a form lists the model's choices
        if (model is not null && payload["permission"] is null)
            payload["permission"] = kind == "page" ? model.ReadPermission : model.SavePermission;   // SCRUM-1302 (G-CE); SCRUM-1250 (E6): none when everyone may (Strip below)
        ModelOpenAccess.Strip(payload);
        var json = payload.ToJsonString();
        var hash = ModelInfo.HashOf("screen:" + kind + ":" + key + ":" + screen.ContentHash + ":" + json);
        return new PublishedDefinition(kind, key, screen.AppKey, screen.VersionNumber, json, hash, screen.TitleJson) { Module = screen.Module };
    }

    /// <summary>A derived definition under <paramref name="title"/>, else the title of the model; null without a payload.</summary>
    private static PublishedDefinition? Make(string kind, string key, JsonObject? payload, ModelInfo model, JsonNode? title = null, string? screenHash = null)
    {
        if (payload is null) return null;
        ModelOpenAccess.Strip(payload);   // SCRUM-1250 (E6): a permission that everyone holds is left out, not written as null
        var json = payload.ToJsonString();
        var hash = ModelInfo.HashOf("derived-model:" + kind + ":" + key + ":" + model.Hash + ":" + screenHash + ":" + json);
        return new PublishedDefinition(kind, key, "core", model.Version, json, hash, (title ?? model.Title).ToJsonString()) { Module = model.HeldBy };
    }
}
