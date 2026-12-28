using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Services;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;

namespace PEMS.Web.Definitions;

/// <summary>One screen a draft shows: a page, a form or the picture of a flow (kind <c>workflow</c>), with the title of its definition.</summary>
public sealed record PreviewScreen(string Kind, string Key, string AppKey, string? TitleJson)
{
    public string Reference => $"{Kind}:{Key}";
}

/// <summary>
/// some drafts as they will look once published together, for one request: the definitions are the published ones with the drafts over them, the pages and
/// forms are derived from those by the same engines as at run time, and every row and choice is a sample made from the field types. No row is read, nothing is
/// written, and no shared cache is filled. The parts of a page are shown as for a user with every right: there is nothing in them but the definition, which the
/// reader of the preview may read anyway.
/// </summary>
public sealed class DraftPreview(IDefinitionStore published, DraftedDefinitions drafts, IPemsComponentRenderer renderer, ComponentManifestCatalog catalog,
    IEnumerable<string> gridKeys,
    IEnumerable<string> optionKeys, Func<string, string, string?>? texts = null)
{
    private readonly IDefinitionStore _store = new DerivedModelStore(new DerivedDataSourceStore(new DraftedDefinitionStore(published, drafts)), texts,
        new DerivedModelStore.OfferCache());
    private readonly IReadOnlyCollection<PublishedDefinition> _given = drafts.All;
    private readonly List<string> _gridKeys = gridKeys.ToList();
    private readonly List<string> _optionKeys = optionKeys.ToList();

    /// <summary>The screens the drafts give or change: their own pages, forms and flows, the pages and form of a model or of the model a screen belongs to, and
    /// the lists of a module's models.</summary>
    public async Task<IReadOnlyList<PreviewScreen>> ScreensAsync(CancellationToken ct = default)
    {
        var found = new List<PreviewScreen>();
        foreach (var draft in _given)
            foreach (var (kind, key) in await CandidatesAsync(draft, ct))
                if (found.All(s => (s.Kind, s.Key, s.AppKey) != (kind, key, draft.AppKey))
                    && await _store.GetPublishedAsync(kind, key, draft.AppKey, ct) is { } screen)
                    found.Add(new PreviewScreen(kind, key, draft.AppKey, screen.TitleJson));
        return found;
    }

    private async Task<IEnumerable<(string Kind, string Key)>> CandidatesAsync(PublishedDefinition draft, CancellationToken ct)
    {
        static IEnumerable<(string Kind, string Key)> OfModel(string model) => DerivedModelStore.DerivedKeys(model).Where(d => d.Kind is "page" or "form");
        var parts = draft.Key.Split('.');
        return draft.Kind switch
        {
            "page" or "form" or SlugKinds.Workflow => [(draft.Kind, draft.Key)],
            SlugKinds.Model => OfModel(draft.Key),
            SlugKinds.Screen => [("page", draft.Key), ("form", draft.Key), .. parts.Length > 2 ? OfModel(parts[0] + "." + parts[1]) : []],
            SlugKinds.Module => (await _store.ListPublishedAsync(SlugKinds.Model, draft.AppKey, ct))
                .Where(m => m.Key.StartsWith(draft.Key + ".", StringComparison.Ordinal)).Select(m => ("page", m.Key)),
            _ => [],
        };
    }

    /// <summary>The screen, rendered; what is wrong with its definition is in the problems, as on every page.</summary>
    public async Task<RenderedPage> RenderAsync(PreviewScreen screen, PipelineRequest request, CultureInfo culture, CancellationToken ct = default)
    {
        if (await _store.GetPublishedAsync(screen.Kind, screen.Key, screen.AppKey, ct) is not { } definition
            || JsonNode.Parse(definition.PayloadJson) is not JsonObject payload)
            return new RenderedPage("", null, []);
        var asked = request with { Kind = screen.Kind, Key = screen.Key, AppKey = screen.AppKey };
        try
        {
            return screen.Kind switch
            {
                "page" => await PageAsync(definition, payload, asked, culture, ct),
                "form" => await FormAsync(payload, asked, culture, ct),
                _ => new RenderedPage(await renderer.RenderAsync("layered-diagram",
                    new Dictionary<string, object?> { ["Options"] = FlowPicture.Of(payload, culture) }, culture), null, []),
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or FormatException or KeyNotFoundException)
        {
            return new RenderedPage("", null, [ex.Message]);   // a draft may be half written: the preview says what the engine cannot read
        }
    }

    private Task<RenderedPage> PageAsync(PublishedDefinition definition, JsonObject payload, PipelineRequest request, CultureInfo culture, CancellationToken ct)
    {
        var rows = new DataSourceExecutor(_store, EveryRight.Instance, _gridKeys.Select(k => new SampleRowsProvider(k, _store)));
        var pages = new PageRenderer(new SampleComponentRenderer(renderer), catalog, _store, rows, access: EveryRight.Instance, optionLists: Options());
        var sample = new Dictionary<string, string>(request.Parameters ?? new Dictionary<string, string>(), StringComparer.Ordinal);
        sample.TryAdd("id", "1");   // the page of one record shows the first sample row
        return pages.RenderAsync(new ResolvedDefinition(definition, payload), request with { Parameters = sample }, culture, ct);
    }

    private FormOptionsHydrator Options() => new(_store, EveryRight.Instance, _optionKeys.Select(k => new SampleOptionsProvider(k)));

    /// <summary>The empty form in the first mode it offers, with sample choices.</summary>
    private async Task<RenderedPage> FormAsync(JsonObject payload, PipelineRequest request, CultureInfo culture, CancellationToken ct)
    {
        var parameters = new Dictionary<string, string>(request.Parameters ?? new Dictionary<string, string>(), StringComparer.Ordinal);
        if (FormModes.Offered(payload).FirstOrDefault() is { } mode) parameters.TryAdd(FormModes.Parameter, mode);
        var result = await new DefinitionPipeline(_store, EveryRight.Instance, [Options()]).RunAsync(request with { Parameters = parameters }, ct);
        if (result.Resolved is not { } resolved || resolved.Payload.Deserialize<FormDefinition>(PemsJson.Options) is not { } read)
            return new RenderedPage("", null, []);
        var form = read with { Id = request.Key, Action = "" };
        var options = resolved.Hydrated.TryGetValue(FormOptionsHydrator.OptionsKey, out var lists)
            && lists is IReadOnlyDictionary<string, IReadOnlyList<FieldOption>> given ? given
            : new Dictionary<string, IReadOnlyList<FieldOption>>();
        var values = form.Fields.Where(f => !string.IsNullOrEmpty(f.Name)).DistinctBy(f => f.Name)
            .ToDictionary(f => f.Name, _ => (string?)null, StringComparer.Ordinal);
        var context = new FormRequestContext(request.Culture, request.Key, request.Roles, request.UserName);
        var conditions = FormEngine.Evaluate(form, values, context);
        var state = new FormState { Values = values, Hidden = conditions.Where(c => !c.Value.Visible).Select(c => c.Key).ToList() };
        var shown = FormEngine.WithLinks(FormEngine.Effective(form, conditions, options), values, context);
        return new RenderedPage(await renderer.RenderAsync("form", new Dictionary<string, object?> { ["Definition"] = shown, ["State"] = state }, culture),
            null, []);
    }

    /// <summary>Every part is shown: the preview holds samples only, and its document can send nothing.</summary>
    private sealed class EveryRight : IDefinitionAccess
    {
        public static readonly EveryRight Instance = new();

        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }
}

/// <summary>Finds the drafts a preview is asked for: a definition's open draft (else what is published), one of its versions, or every draft of a change set.
/// Scoped.</summary>
public sealed class DraftPreviews(DefinitionStore store, IDefinitionService definitions, IDefinitionImpact impact, PEMSDbContext db,
    IPemsComponentRenderer renderer, ComponentManifestCatalog catalog,
    IEnumerable<IGridDataProvider> grids, IEnumerable<IDataSourceProvider> lists,
        Microsoft.Extensions.Localization.IStringLocalizer<PEMS.Web.Resources.SharedResource> texts)
{
    /// <summary>The definition of <paramref name="reference"/>, wherever it is stored, with everything its row holds; null when there is none.</summary>
    public async Task<DraftPreview?> OfAsync(string reference, int? version, CancellationToken ct = default)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference, drafts: version is null, ct) is not { Row: var row } served) return null;
        if (version is null && row.HasDraft) return Over(await impact.DraftsOfAsync([row.Id], ct));
        var payload = version is { } n
            ? await definitions.GetVersionAsync(row.Id, n, ct) is { Success: true, Value: var held } ? held?.PayloadJson : null
            : (await ServedDefinitions.CurrentAsync(definitions, served, ct))?.RowPayload;
        return payload is null ? null : Over(new DraftedDefinitions([new DraftedRow(row.Kind, row.Key, row.AppKey, version ?? row.PublishedVersion
            ?? 0, row.TitleJson, null, payload)]));
    }

    /// <summary>The open drafts of a change set, together.</summary>
    public async Task<DraftPreview?> OfSetAsync(int set, CancellationToken ct = default)
    {
        if (!await ChangeSetTables.ReadyAsync(db, ct) || await ChangeSetTables.GetAsync(db, set, ct) is null) return null;
        var items = (await ChangeSetTables.ItemsAsync(db, set, ct)).Where(i => i.Status == ChangeSetItemStatus.Draft).ToList();
        var rows = await ChangeSetTables.DefinitionsOfAsync(db, items, ct);
        return Over(await impact.DraftsOfAsync(items.Select(i => (i.Kind, i.Key)).Where(rows.ContainsKey).Select(i => rows[i]).ToList(), ct));
    }

    private DraftPreview Over(DraftedDefinitions drafts)
        => new(store, drafts, renderer, catalog, grids.Select(g => g.Key), lists.Select(l => l.Key), ModelTexts.FromLocalizer(texts));
}
