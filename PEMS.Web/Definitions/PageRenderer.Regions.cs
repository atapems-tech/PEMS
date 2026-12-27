using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;

namespace PEMS.Web.Definitions;

/// <summary>The regions of a page: rows, columns, tabs, and the parts that stand in them.</summary>
public sealed partial class PageRenderer
{
    private static void CollectRegions(JsonObject node, HashSet<string> into)
    {
        if (node["region"] is JsonValue r) { into.Add((string)r!); return; }
        if (node["children"] is JsonArray c) foreach (var child in c.OfType<JsonObject>()) CollectRegions(child, into);
    }

    private async Task WriteNodeAsync(JsonObject node, JsonObject regions, PageRender render, StringBuilder html)
    {
        if (node["region"] is JsonValue region)
        {
            var name = (string)region!;
            if (regions[name] is JsonArray instances) await WriteRegionInstancesAsync(name, instances, render, html);
            else if (On(node["required"])) render.Problems.Add($"The required region \"{name}\" is empty.");
            return;
        }

        var tag = (string?)node["tag"] ?? "div";
        html.Append('<').Append(tag);
        if (node["css"] is JsonValue css && !string.IsNullOrWhiteSpace((string)css!))
            html.Append(" class=\"").Append(WebUtility.HtmlEncode((string)css!)).Append('"');
        html.Append('>');
        foreach (var child in Objects(node["children"])) await WriteNodeAsync(child, regions, render, html);
        html.Append("</").Append(tag).Append('>');
    }

    private const int MaxDepth = 4;

    /// <summary>One tab of a region: its key, the <c>tab</c> settings of its first instance (which name the tab) and its instances.</summary>
    private sealed record Tab(string Key, JsonObject Settings)
    {
        public List<JsonObject> Instances { get; } = [];
    }

    /// <summary>
    /// Renders all instances of a region. Instances without a <c>tab</c> property render directly;
    /// instances with <c>"tab": { "key": "...", "label": { "en": "...", "fa": "..." } }</c> are grouped
    /// by key into a standard <c>[data-pems-tabs]</c> tablist/tabpanel container.
    /// Typed Baseline: the group has the baseline tab look; <c>"tab": { "variant": "minimal" }</c> on any tab of the group gives the whole group that look
    /// (the first valid variant other than <c>default</c> wins; A legacy <c>type</c> is read as the variant), and a tab shows the live row count badge only
    /// with <c>"showCount": true</c> (F-03, opt-in; the baseline tabs had no counters).
    /// </summary>
    private async Task WriteRegionInstancesAsync(string regionName, JsonArray instances, PageRender render, StringBuilder html)
    {
        var tabs = new List<Tab>();
        var plain = new List<JsonObject>();
        string? look = null;
        foreach (var instance in instances.OfType<JsonObject>())
        {
            if (instance["tab"] is not JsonObject settings || Str(settings["key"]) is not { } key || string.IsNullOrWhiteSpace(key))
                { plain.Add(instance); continue; }
            if (tabs.Find(t => t.Key == key) is not { } tab) tabs.Add(tab = new Tab(key, settings));
            tab.Instances.Add(instance);
            if (look is null && ComponentLook.Named(ComponentLook.Of(settings, ComponentLook.Variant)
                ?? ComponentLook.Of(settings, ComponentLook.LegacyVariant)) is { } named && ComponentLook.IsValid(named)) look = named;
        }
        await WriteInstanceListAsync(plain, render, html);
        if (tabs.Count == 0) return;

        var open = tabs.Find(t => On(t.Settings["default"])) ?? tabs[0];   // the tab with "default": true opens first
        var groupId = WebUtility.HtmlEncode("region-tabs-" + regionName);
        html.Append($"<div class=\"pems-tabs mt-3\" id=\"{groupId}\" data-pems-tabs");
        if (look is not null) html.Append($" {ComponentLook.AttributeOf(ComponentLook.Variant)}=\"{look}\"");
        html.Append("><div class=\"pems-tabs__list\" role=\"tablist\">");
        foreach (var tab in tabs) WriteTabButton(tab, tab == open, groupId, render.Culture, html);
        html.Append("</div>");
        foreach (var tab in tabs)
        {
            var key = WebUtility.HtmlEncode(tab.Key);
            html.Append($"<div role=\"tabpanel\" id=\"{groupId}-panel-{key}\" class=\"pems-tabs__panel\" "
                + $"aria-labelledby=\"{groupId}-tab-{key}\"{(tab == open ? "" : " hidden")}>");
            await WriteTabInstancesAsync(tab, render, html);
            html.Append("</div>");
        }
        html.Append("</div>");
    }

    private static void WriteTabButton(Tab tab, bool open, string groupId, CultureInfo culture, StringBuilder html)
    {
        var key = WebUtility.HtmlEncode(tab.Key);
        html.Append($"<button type=\"button\" role=\"tab\" id=\"{groupId}-tab-{key}\" class=\"pems-tabs__tab\" data-tab-key=\"{key}\" "
            + $"aria-controls=\"{groupId}-panel-{key}\"");
        html.Append(open ? " aria-selected=\"true\" tabindex=\"0\"" : " aria-selected=\"false\" tabindex=\"-1\"");
        if (On(tab.Settings["hideWhenEmpty"])) html.Append(" data-hide-empty=\"1\"");
        if (On(tab.Settings["showCount"])) html.Append(" data-show-count=\"1\"");
        html.Append('>');
        if (Str(tab.Settings["icon"]) is { } icon && !string.IsNullOrWhiteSpace(icon))
            html.Append($"<i class=\"bi {WebUtility.HtmlEncode(icon)} me-1\" aria-hidden=\"true\"></i>");
        html.Append(WebUtility.HtmlEncode(TextOf(tab.Settings["label"], culture) ?? tab.Key)).Append("</button>");
    }

    private async Task WriteTabInstancesAsync(Tab tab, PageRender render, StringBuilder html)
    {
        // a tab laid out in columns
        if (tab.Instances.Any(i => i["col"] is JsonObject)) { await WriteInstanceListAsync(tab.Instances, render, html); return; }
        foreach (var instance in tab.Instances)
        {
            var skipCount = instance["tab"]!["countInTab"] is JsonValue counted && counted.GetValueKind() == JsonValueKind.False;
            if (skipCount) html.Append("<div data-skip-tab-count=\"1\">");
            await WriteInstanceAsync(instance, render, html, 0);
            if (skipCount) html.Append("</div>");
        }
    }

    /// <summary>The source of the searched filter <paramref name="field"/> of the page or of its template; null when there is none.</summary>
    public async Task<string?> SearchedFilterAsync(ResolvedDefinition page, string field, string appKey, CancellationToken ct)
        => page.Payload is JsonObject root ? PageFilterChoices.SearchedSource(await ResolveRegionsAsync(root, appKey, [], ct, page.Source.Key), field) : null;

    /// <summary>The regions of the page: those of its template (a component definition) with the template's arguments, then the page's own regions added after
    /// them.</summary>
    private async Task<JsonObject> ResolveRegionsAsync(JsonObject root, string appKey, List<string> problems, CancellationToken ct, string? pageKey = null)
    {
        var regions = new JsonObject();
        if (root["template"] is JsonValue tv && tv.GetValueKind() == JsonValueKind.String)
        {
            var key = (string)tv!;
            var definition = await store.GetPublishedAsync("component", key, appKey, ct);
            if (definition is null) problems.Add($"The template \"{key}\" does not exist.");
            else
                try
                {
                    // ${page} defaults take the page key
                    foreach (var (name, list) in ComponentTemplate.ExpandRegions((JsonObject)JsonNode.Parse(definition.PayloadJson)!,
                        root["args"] as JsonObject, pageKey, RegisteredOf(definition)))
                        regions[name] = list?.DeepClone();
                }
                catch (ComponentTemplateException ex) { problems.Add($"The template \"{key}\": {ex.Message}"); }
        }
        if (root["regions"] is JsonObject own)
            foreach (var (name, list) in own)
            {
                if (regions[name] is JsonArray existing && list is JsonArray more) foreach (var item in more) existing.Add(item?.DeepClone());
                else regions[name] = list?.DeepClone();
            }
        return regions;
    }

    /// <summary>
    /// consecutive instances with <c>"col": { "sm": 6, "md": 2, "lg": 8 }</c> share one registered <c>row</c>, each in a
    /// registered <c>col</c> with those widths; <c>"row": "new"</c> starts a new row. An instance without <c>col</c> is written as before, so a page without
    /// them is unchanged.
    /// </summary>
    private async Task WriteInstanceListAsync(IReadOnlyList<JsonObject> instances, PageRender render, StringBuilder html)
    {
        var cells = new StringBuilder();
        async Task FlushRowAsync()
        {
            if (cells.Length == 0) return;
            html.Append(await FrameAsync("row", new JsonObject { ["gap"] = "3", ["css"] = "mb-3" }, cells.ToString(), render.Culture));
            cells.Clear();
        }
        foreach (var instance in instances)
        {
            if (instance["col"] is not JsonObject col) { await FlushRowAsync(); await WriteInstanceAsync(instance, render, html, 0); continue; }
            if (Str(instance["row"]) == "new") await FlushRowAsync();
            var widths = new JsonObject();
            foreach (var name in ColWidths)
                if (col[name] is JsonValue width) widths[name == "xs" ? "span" : name] = AsText(width)!;
            if ((instance["bindings"] as JsonObject)?["each"] is JsonObject)
            {
                // R6 (D-944-09): a part repeated per row with a col is a grid of tiles: every row in its own column
                var pieces = new List<string>();
                await WritePartAsync(instance, render, new StringBuilder(), 0, pieces);
                foreach (var piece in pieces)
                    cells.Append(await FrameAsync("col", widths, instance["card"] is JsonObject card ? await CardAsync(card, piece, render.Culture)
                        : piece, render.Culture));
                continue;
            }
            var inner = new StringBuilder();
            await WriteInstanceAsync(instance, render, inner, 0);
            if (inner.Length > 0) cells.Append(await FrameAsync("col", widths, inner.ToString(), render.Culture));   // a hidden part leaves no empty column
        }
        await FlushRowAsync();
    }

    /// <summary>The breakpoints of <c>col</c>: xs is the width on the smallest screens.</summary>
    internal static readonly string[] ColWidths = ["xs", "sm", "md", "lg", "xl", "xxl"];

    /// <summary>A registered layout component (<c>row</c>, <c>col</c>, <c>content-card</c>, <c>heading</c>) around markup the renderer already produced: no
    /// hand-written frame markup.</summary>
    private async Task<string> FrameAsync(string component, JsonObject options, string inner, CultureInfo culture)
    {
        var parameters = catalog.ToParameters(component, options.ToJsonString());
        parameters["ChildContent"] = (Microsoft.AspNetCore.Components.RenderFragment)(b => b.AddMarkupContent(0, inner));
        return await renderer.RenderAsync(component, parameters, culture);
    }
}
