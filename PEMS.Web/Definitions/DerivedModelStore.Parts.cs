using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The parts of a page the store derives from a model: its source, its actions, its list, its detail, its form.</summary>
public sealed partial class DerivedModelStore
{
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
}
