using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>One definition as the graphical editor shows it: the draft (otherwise the published version), what was published, and what is wrong with it, read
/// once for a picture or a list of cards. The addresses come from the data source as templates (<c>/f/some-form?ref={ref}&amp;slug={slug}</c>), so no form,
/// page or definition is named here.</summary>
public sealed partial class StudioView
{
    private readonly IReadOnlyList<DefinitionFieldError> _problems;

    private StudioView(string reference, string culture, ServedDefinition served, JsonObject current, JsonObject? published,
        IReadOnlyList<DefinitionFieldError> problems)
    {
        (Reference, Culture, Served, Current, Published, _problems) = (reference, culture, served, current, published, problems);
        if (served.Row.Kind == DefinitionSections.Model)   // a field shows the title its name gives; the draft itself is read and saved by the designers
            foreach (var shown in new[] { current, published }) StandardTexts.WriteOut(shown?["fields"]);
        Changes = DefinitionChanges.Of(published, current, culture);
    }

    public string Reference { get; }
    public string Culture { get; }
    public ServedDefinition Served { get; }
    public JsonObject Current { get; }
    public JsonObject? Published { get; }
    public IReadOnlyList<DefinitionChange> Changes { get; }
    public int Problems => _problems.Count;
    public bool Persian => DefinitionChanges.IsPersian(Culture);

    /// <summary>An older model names its fields with <c>name</c>: the designers do not change it, so it is shown and not edited here.</summary>
    public bool Older => Objects(Current["fields"]).Any(f => f["slug"] is null && f["name"] is not null);

    public static async Task<StudioView?> OpenAsync(IServiceProvider services, string reference, string culture, CancellationToken ct)
    {
        if (await DefinitionEditorProblems.FindAsync(services, reference, ct) is not { } found || found.Version.Root is not { } current) return null;
        var published = await ServedDefinitions.PublishedAsync(services.GetRequiredService<IDefinitionService>(), found.Served.Row, ct);
        return new(reference, culture, found.Served, current, published is null ? null
            : ServedDefinitions.Parse(found.Served.DocumentIn(published.PayloadJson)), found.Problems);
    }

    public string Say(string en, string fa) => Persian ? fa : en;

    public string Say(TranslatableText text) => DefaultTexts.In(text, Persian ? "fa" : "en");

    public string Join(IEnumerable<string> words) => string.Join(EngineWords.Say(Persian, "list.comma"), words);

    /// <summary>A text of a definition in the language of the reader; null when it is none.</summary>
    public string? TextOf(JsonNode? node) => PageRenderer.TextOf(node, CultureInfo.GetCultureInfo(Persian ? "fa" : "en"));

    /// <summary>What is wrong with a part, all findings in it together; null when nothing is.</summary>
    public string? ProblemAt(string pointer)
        => _problems.Where(p => p.Pointer == pointer || p.Pointer.StartsWith(pointer + "/", StringComparison.Ordinal)).Select(p => p.In(Persian)).Distinct().Take(3)
            .ToList() is { Count: > 0 } wrong
            ? string.Join(" ", wrong) : null;

    /// <summary>How an item of a list differs from the published version, as a mark; null when it does not.</summary>
    public JsonObject? ChangeMark(string list, string slug) => Changes.FirstOrDefault(c => c.List == list && c.Slug == slug && slug.Length > 0)?.Kind switch
    {
        "added" => Mark(Say(EngineText("studio.newlyAdded")), "info"),
        "changed" => Mark(Say(EngineText("studio.changedHere")), "warning"),
        _ => null,
    };

    public static JsonObject Mark(string label, string tone, string? url = null)
    {
        var mark = new JsonObject { ["label"] = label, ["tone"] = tone };
        if (url is not null) mark["url"] = url;
        return mark;
    }

    /// <summary>An address of the data source with <c>{ref}</c>, <c>{module}</c>, <c>{model}</c> and the values given, each escaped; null when the source names
    /// none or an older definition is only read.</summary>
    public string? Address(string? template, params (string Name, string Value)[] values) => string.IsNullOrEmpty(template) || Older ? null
        : Fill(template, Uri.EscapeDataString, values);

    /// <summary>A text with its <c>{names}</c> replaced; a name nobody gives stays (<c>{from}</c> of a joining address).</summary>
    public string Fill(string template, Func<string, string> write, params (string Name, string Value)[] values) => Fill(template, Reference, write, values);

    /// <summary>The same for a reference whose definition may not exist yet.</summary>
    public static string Fill(string template, string reference, Func<string, string> write, params (string Name, string Value)[] values)
    {
        var key = ServedDefinitions.Plain(reference).Split(':', 3)[^1];
        var (module, model) = key.Split('.', 2) is [var m, var rest] ? (m, rest) : (key, "");
        var all = values.Append(("ref", reference)).Append(("module", module)).Append(("model", model)).ToList();
        return Named().Replace(template, match => all.FirstOrDefault(v => v.Item1 == match.Groups[1].Value) is { Item1: not null } value ? write(value.Item2)
            : match.Value);
    }

    [GeneratedRegex(@"\{([a-z][A-Za-z]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex Named();
}

/// <summary>What the providers of the graphical editor share: the definition of the filter <c>ref</c>, and one answer of rows.</summary>
public abstract class StudioProvider(IServiceScopeFactory scopes, string key) : DefinitionHandler(key), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var reference = WorkbenchRows.FilterValue(request, "ref");
        if (ReadsFlow(request)) reference = await FlowAsync(scope.ServiceProvider, reference, WorkbenchRows.FilterValue(request, "flow"), ct);
        var rows = await StudioView.OpenAsync(scope.ServiceProvider, reference, request.Culture, ct) is { } view
            ? await RowsAsync(scope.ServiceProvider, view, request, ct) : Missing(request);
        return (rows.Skip((Math.Max(1, request.Grid.Page) - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).ToList(), rows.Count);
    }

    /// <summary>Whether the rows are of a workflow, so the reference of a model means its workflow (the one of the filter <c>flow</c>, else the first, else the
    /// one it does not have yet).</summary>
    protected virtual bool ReadsFlow(GridDataRequest request) => false;

    private static async Task<string> FlowAsync(IServiceProvider services, string reference, string asked, CancellationToken ct)
    {
        if (ServedDefinitions.Plain(reference).Split(':', 3) is not [var app, SlugKinds.Model, var model]) return reference;
        var flows = await FlowsOfModel.OfAsync(services.GetRequiredService<IDefinitionService>(), services.GetService<IDefinitionStore>(), reference, ct);
        return flows.Contains(asked) ? asked : flows.FirstOrDefault() ?? $"{app}:{SlugKinds.Flow}:{model}";
    }

    protected abstract Task<IReadOnlyList<JsonObject>> RowsAsync(IServiceProvider services, StudioView view, GridDataRequest request, CancellationToken ct);

    /// <summary>The rows when there is no such definition yet.</summary>
    protected virtual IReadOnlyList<JsonObject> Missing(GridDataRequest request) => [];

    protected static JsonNode? Json(GridDataRequest request, string name) => DefinitionEditorPayload.Parse(request.Parameters.GetValueOrDefault(name));
}
