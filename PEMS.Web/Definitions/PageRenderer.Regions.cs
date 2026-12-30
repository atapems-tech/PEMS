using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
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
            if (render.Drawn?.GetValueOrDefault(name) is { } markup) html.Append(markup);
            else if (regions[name] is JsonArray instances) await WriteRegionInstancesAsync(name, instances, render, html);
            else if (On(node["required"])) render.Problems.Add($"The required region \"{name}\" is empty.");
            return;
        }

        var tag = (string?)node["tag"] ?? "div";
        html.Append('<').Append(tag);
        if (node["css"] is JsonValue css && !string.IsNullOrWhiteSpace((string)css!))
            html.Append(" class=\"").Append(WebUtility.HtmlEncode((string)css!)).Append('"');
        html.Append('>');
        foreach (var (place, child) in Objects(node["children"]).Index()) await WriteNodeAsync(child, regions, render.In(place + tag), html);
        html.Append("</").Append(tag).Append('>');
    }

    private const int MaxDepth = 4;

    /// <summary>One tab of a region: its key, the <c>tab</c> settings of its first instance (which name the tab) and its instances.</summary>
    private sealed record Tab(string Key, JsonObject Settings)
    {
        public List<JsonObject> Instances { get; } = [];
    }

    private async Task WriteRegionInstancesAsync(string regionName, JsonArray instances, PageRender render, StringBuilder html)
    {
        var tabs = new List<Tab>();
        var plain = new List<JsonObject>();
        string? look = null;
        foreach (var instance in await LiveAsync(instances, render.Ct))
        {
            if (instance["tab"] is not JsonObject settings || Str(settings["key"]) is not { } key || string.IsNullOrWhiteSpace(key))
                { plain.Add(instance); continue; }
            if (tabs.Find(t => t.Key == key) is not { } tab)
                tabs.Add(tab = new Tab(key, (JsonObject)instances.OfType<JsonObject>().First(i => TabOf(i) == key)["tab"]!));
            tab.Instances.Add(instance);
            if (look is null && ComponentLook.Named(ComponentLook.Of(settings, ComponentLook.Variant)
                ?? ComponentLook.Of(settings, ComponentLook.LegacyVariant)) is { } named && ComponentLook.IsValid(named)) look = named;
        }
        await WriteInstanceListAsync(plain, render, html);
        if (tabs.Count == 0) return;

        var drawn = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var tab in tabs)
        {
            var inner = new StringBuilder();
            await WriteTabInstancesAsync(tab, render.In("tab:" + tab.Key), inner);
            drawn[tab.Key] = inner.ToString();
        }
        html.Append(await renderer.RenderAsync(UiKeys.Tabs, new Dictionary<string, object?>
        {
            ["Options"] = new TabsOptions
            {
                Id = "region-tabs-" + regionName, Css = "mt-3", Variant = look, Open = tabs.Find(t => On(t.Settings["default"]))?.Key,
                Items = tabs.Select(t => ItemOf(t, render.Culture)).ToList()
            },
            ["ChildContent"] = (RenderFragment<TabItem>)(item => b => b.AddMarkupContent(0, drawn[item.Key]))
        }, render.Culture));
    }

    private static TabItem ItemOf(Tab tab, CultureInfo culture) => new()
    {
        Key = tab.Key, Label = TextOf(tab.Settings["label"], culture) ?? tab.Key, Icon = Str(tab.Settings["icon"]),
        HideWhenEmpty = On(tab.Settings["hideWhenEmpty"]), ShowCount = On(tab.Settings["showCount"])
    };

    private async Task WriteTabInstancesAsync(Tab tab, PageRender render, StringBuilder html)
    {
        // a tab laid out in columns
        if (tab.Instances.Any(i => i["col"] is JsonObject)) { await WriteInstanceListAsync(tab.Instances, render, html); return; }
        foreach (var instance in tab.Instances)
        {
            var skipCount = Off(instance["tab"]!["countInTab"]);
            if (skipCount) html.Append("<div data-skip-tab-count=\"1\">");
            await WriteInstanceAsync(instance, skipCount ? render.In("uncounted:" + Str(instance["id"])) : render, html, 0);
            if (skipCount) html.Append("</div>");
        }
    }

    /// <summary>The source of the searched filter <paramref name="field"/> of the page or of its template; null when there is none.</summary>
    public async Task<string?> SearchedFilterAsync(ResolvedDefinition page, string field, string appKey, CancellationToken ct)
        => page.Payload is JsonObject root ? PageFilterChoices.SearchedSource(await ResolveRegionsAsync(root, appKey, null, [], ct, page.Source.Key), field) : null;

    private async Task<JsonObject> ResolveRegionsAsync(JsonObject root, string appKey, IReadOnlyCollection<string>? roles, List<string> problems,
        CancellationToken ct, string? pageKey = null)
    {
        var regions = new JsonObject();
        if (Str(root["template"]) is { } key)
        {
            var definition = await store.GetPublishedAsync("component", key, appKey, ct);
            if (definition is null) problems.Add($"The template \"{key}\" does not exist.");
            else
                try
                {
                    // ${page} defaults take the page key
                    foreach (var (name, list) in ComponentTemplate.ExpandRegions(await PieceAsync(definition, roles, ct),
                        root["args"] as JsonObject, pageKey))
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
                // a part repeated per row with a col is a grid of tiles: every row in its own column
                var pieces = new List<string>();
                await WritePartAsync(instance, render, new StringBuilder(), 0, pieces);
                foreach (var piece in pieces)
                    cells.Append(await FrameAsync("col", widths, instance["card"] is JsonObject card ? await CardAsync(card, piece, render.Culture)
                        : piece, render.Culture));
                continue;
            }
            var inner = new StringBuilder();
            await WriteInstanceAsync(instance, render.In("col:" + Str(instance["id"])), inner, 0);
            if (inner.Length > 0) cells.Append(await FrameAsync("col", widths, inner.ToString(), render.Culture));   // a hidden part leaves no empty column
        }
        await FlushRowAsync();
    }

    /// <summary>The breakpoints of <c>col</c>: xs is the width on the smallest screens.</summary>
    internal static readonly string[] ColWidths = ["xs", "sm", "md", "lg", "xl", "xxl"];

    private async Task<string> FrameAsync(string component, JsonObject options, string inner, CultureInfo culture)
    {
        var parameters = catalog.ToParameters(component, options.ToJsonString());
        parameters["ChildContent"] = (RenderFragment)(b => b.AddMarkupContent(0, inner));
        return await renderer.RenderAsync(component, parameters, culture);
    }
}
