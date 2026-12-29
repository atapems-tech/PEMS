using System.Globalization;
using System.Text;
using PEMS.UI.Components;

namespace PEMS.UI.Rendering;

/// <summary>The look settings the page engine writes on a component that does not declare them itself (<see cref="ComponentLook"/>).</summary>
public sealed record PartLook(string? Variant = null, string? Size = null, string? Css = null);

/// <summary>
/// The parts of one page that may stand in the frame of a list: the filter bar, the strip of counts, the navigation strip, the view switch and the buttons
/// written before the list, and the links it names (<see cref="GridDockLinks"/>). Which list takes which part is known only when the whole page is written,
/// so a part leaves a mark in the page and <see cref="FillAsync"/> puts every part where it belongs.
/// </summary>
public sealed class PageParts(IPemsComponentRenderer renderer, CultureInfo culture)
{
    /// <summary>One part: what draws it, and the container of the page it stands in (<c>div/section/tab:files/</c>).</summary>
    private sealed record Part(string Component, IDictionary<string, object?> Parameters, object Options, PartLook Look, string At, string Html, int Order);

    private readonly List<Part> _parts = [];
    private readonly HashSet<Part> _taken = new(ReferenceEqualityComparer.Instance);

    /// <summary>Draws a component of the page. One that may stand in a list, or is a list, answers with a mark.</summary>
    /// <param name="at">The containers around the part, each ended by a slash; the innermost one last.</param>
    public async Task<string> WriteAsync(string component, IDictionary<string, object?> parameters, PartLook look, string at)
    {
        var html = ComponentLook.Stamp(await renderer.RenderAsync(component, parameters, culture), look.Variant, look.Size, look.Css);
        if (html.Length == 0 || parameters.Values.FirstOrDefault(MayMove) is not { } options) return html;
        if (options is DataGridOptions && !html.Contains("data-pems-grid", StringComparison.Ordinal)) return html;   // drawn as a table, as in a preview
        _parts.Add(new Part(component, parameters, options, look, at, html, _parts.Count));
        return Mark(_parts.Count - 1);
    }

    private static bool MayMove(object? options) => options is DataGridOptions or PageFiltersOptions or ContentBlocksOptions or SidePanelNavOptions
        or ActionButtonOptions or ButtonOptions;

    private static string Mark(int part) => $"<!--part:{part}-->";

    /// <summary>The page with every part in its place. The lists take their parts in the order they stand in the page.</summary>
    public async Task<string> FillAsync(string page)
    {
        var html = new Dictionary<Part, string>(ReferenceEqualityComparer.Instance);
        foreach (var part in _parts)
            if (part.Options is DataGridOptions { OneRow: false } list && await PlacesAsync(part, list) is { } places)
                html[part] = await DrawAsync(part, list with { Places = places });
        var filled = new StringBuilder(page);
        foreach (var part in _parts) filled.Replace(Mark(part.Order), _taken.Contains(part) ? "" : html.GetValueOrDefault(part, part.Html));
        return filled.ToString();
    }

    private async Task<string> DrawAsync(Part part, object options, string? css = null)
    {
        var parameters = part.Parameters.ToDictionary(p => p.Key, p => ReferenceEquals(p.Value, part.Options) ? options : p.Value);
        var html = await renderer.RenderAsync(part.Component, parameters, culture);
        return ComponentLook.Stamp(html, part.Look.Variant, part.Look.Size, FrameMarkup.Join(part.Look.Css, css));
    }

    /// <summary>What this list takes from the page; null when it takes nothing.</summary>
    private async Task<GridPlaces?> PlacesAsync(Part list, DataGridOptions options)
    {
        var before = _taken.Count;
        var places = options.TakesPageParts ? await PagePlacesAsync(list, options) : new GridPlaces();
        if (options.DockLinks is { } dock) places = places with { Links = LinksOf(dock) };
        if (options.IconTools && Take(list, p => p.Options is SidePanelNavOptions { Variant: "segmented" }) is { } views)
            places = places with { Switch = await DrawAsync(views, views.Options, "pems-grid__view-switch") };
        if (Take(list, p => p.Options is SidePanelNavOptions { Variant: Strip } or ContentBlocksOptions { Variant: Strip, Blocks.Count: > 0 }) is { } strip)
            places = places with { Strip = await DrawAsync(strip, strip.Options, "pems-grid__nav-strip") };
        if (options.IconTools) places = places with { Buttons = await ButtonsAsync(list) };
        return _taken.Count == before ? null : places;
    }

    private const string Strip = "toolbar-strip";

    /// <summary>The filter bar and the counts of the list's own part of the page, and the create button of the page.</summary>
    private async Task<GridPlaces> PagePlacesAsync(Part list, DataGridOptions options)
    {
        var places = new GridPlaces();
        if (Take(list, p => p.Options is PageFiltersOptions && Within(p, list)) is { } filters)
        {
            var bar = (PageFiltersOptions)filters.Options;
            var look = filters.Look with { Variant = filters.Look.Variant ?? options.Variant };   // the bar looks like its list
            places = places with { Filters = await DrawAsync(filters with { Look = look }, bar with { Attributes = Hidden(bar), Docked = true }, "pems-grid__pf-pop"),
                UsedFilters = bar.Fields.Count(f => f.InUse) };
        }
        if (Take(list, p => p.Options is DataGridOptions { OneRow: true, IsActionBar: false } && Within(p, list)) is { } counts)
        {
            var strip = (DataGridOptions)counts.Options;
            places = places with { CountsFolded = strip.Folded,
                Counts = await DrawAsync(counts, strip.Folded ? strip with { Attributes = Hidden(strip) } : strip, "pems-grid__summary-dock") };
        }
        if (Take(list, p => p.Options is ButtonOptions { Disabled: false, Href: { } to } && to.StartsWith("/f/", StringComparison.Ordinal)
                && p.At.EndsWith("section/", StringComparison.Ordinal)) is { } create)
            places = places with { Create = await DrawAsync(create, create.Options, "btn-sm pems-grid__create-btn") };
        return places;
    }

    private async Task<string?> ButtonsAsync(Part list)
    {
        var buttons = new StringBuilder();
        while (Take(list, p => p.Options is ActionButtonOptions) is { } part)
            buttons.Append(await DrawAsync(part, (ActionButtonOptions)part.Options with { ButtonCss = "btn-sm pems-grid__create-btn" }, "d-inline-flex m-0"));
        return buttons.Length == 0 ? null : buttons.ToString();
    }

    /// <summary>The links of the named content blocks, wherever the page has them, each with the icon of its place in the row.</summary>
    private List<GridLink> LinksOf(GridDockLinks dock)
    {
        var links = new List<GridLink>();
        foreach (var id in dock.From.Split(',', StringSplitOptions.TrimEntries))
        {
            if (_parts.Find(p => !_taken.Contains(p) && p.Options is ContentBlocksOptions blocks && blocks.Id == id) is not { } part) continue;
            var found = PemsContentBlocks.LinksOf((ContentBlocksOptions)part.Options);
            if (found.Count == 0) continue;
            _taken.Add(part);
            foreach (var link in found) links.Add(link with { Icon = IconOf(dock.Icons.ElementAtOrDefault(links.Count)) });
        }
        return links;
    }

    /// <summary>A Bootstrap icon; four short names of an earlier version are read too.</summary>
    private static string? IconOf(string? name) => PemsContentBlocks.SafeIcon(name switch
    {
        "plus" => "bi-plus-lg", "excel" => "bi-file-earmark-excel", "upload" => "bi-upload", "link" => "bi-link-45deg", _ => name
    });

    /// <summary>The first free part of the kind that stands before the list, not in the column beside it.</summary>
    private Part? Take(Part list, Func<Part, bool> kind)
    {
        var part = _parts.Take(list.Order).FirstOrDefault(p => !_taken.Contains(p) && (!Beside(p) || Beside(list)) && kind(p));
        if (part is not null) _taken.Add(part);
        return part;
    }

    private static bool Beside(Part part) => part.At.Contains("aside/", StringComparison.Ordinal);

    /// <summary>In the container of the list, or deeper in it.</summary>
    private static bool Within(Part part, Part list) => part.At.StartsWith(list.At, StringComparison.Ordinal);

    private static Dictionary<string, object> Hidden(FrameOptions options) => new(options.Attributes ?? new Dictionary<string, object>()) { ["hidden"] = true };
}
