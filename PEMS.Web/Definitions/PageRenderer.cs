using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;

namespace PEMS.Web.Definitions;

/// <summary>What the page renderer produced: the page markup, the title for the request's language, and what was wrong with the definition (a problem hides the part, it never breaks the page).</summary>
public sealed record RenderedPage(string Html, string? Title, IReadOnlyList<string> Problems);

/// <summary>
/// The render stage of the pipeline for a page definition (ADR-0011 point 8, SCRUM-438): the page names a layout (a definition of its own); the layout's containers are written
/// around the regions; every region holds component instances that are evaluated (<c>visible</c>, ADR-0015) and rendered by the component registry with the options of the
/// definition. Nothing about the page lives in code: a changed definition is a changed page.
/// </summary>
public sealed class PageRenderer(IPemsComponentRenderer renderer, ComponentManifestCatalog catalog, IDefinitionStore store, DataSourceExecutor? data = null)
{
    public async Task<RenderedPage> RenderAsync(ResolvedDefinition page, PipelineRequest request, CultureInfo culture, CancellationToken ct = default)
    {
        var problems = new List<string>();
        var root = (JsonObject)page.Payload;
        var layoutKey = (string?)root["layout"];
        var layout = layoutKey is null ? null : await store.GetPublishedAsync("layout", layoutKey, page.Source.AppKey, ct);
        if (layout is null)
            return new RenderedPage("", TitleOf(page.Source.TitleJson, culture), [$"The layout \"{layoutKey}\" does not exist."]);

        var layoutRoot = (JsonObject)JsonNode.Parse(layout.PayloadJson)!["root"]!;
        var known = new HashSet<string>(StringComparer.Ordinal);
        CollectRegions(layoutRoot, known);
        var regions = await ResolveRegionsAsync(root, page.Source.AppKey, problems, ct);
        foreach (var name in regions.Select(r => r.Key).Where(n => !known.Contains(n)))
            problems.Add($"The page fills the region \"{name}\", which the layout \"{layoutKey}\" does not have.");

        var expressions = BuildContext(page, request);
        var html = new StringBuilder();
        await WriteNodeAsync(layoutRoot, regions, expressions, culture, html, problems, page.Source.AppKey, request, ct);
        return new RenderedPage(html.ToString(), TitleOf(page.Source.TitleJson, culture), problems);
    }

    private static void CollectRegions(JsonObject node, HashSet<string> into)
    {
        if (node["region"] is JsonValue r) { into.Add((string)r!); return; }
        if (node["children"] is JsonArray c) foreach (var child in c.OfType<JsonObject>()) CollectRegions(child, into);
    }

    private async Task WriteNodeAsync(JsonObject node, JsonObject regions, ExpressionContext ctx, CultureInfo culture, StringBuilder html, List<string> problems, string appKey, PipelineRequest request, CancellationToken ct)
    {
        if (node["region"] is JsonValue regionName)
        {
            var rName = (string)regionName!;
            if (regions[rName] is JsonArray instances)
                await WriteRegionInstancesAsync(rName, instances, ctx, culture, html, problems, appKey, request, ct);
            else if (node["required"] is JsonValue req && req.GetValueKind() == JsonValueKind.True)
                problems.Add($"The required region \"{rName}\" is empty.");
            return;
        }

        var tag = (string?)node["tag"] ?? "div";
        html.Append('<').Append(tag);
        if (node["css"] is JsonValue css && !string.IsNullOrWhiteSpace((string)css!)) html.Append(" class=\"").Append(WebUtility.HtmlEncode((string)css!)).Append('"');
        if (node["attrs"] is JsonObject attrs)
            foreach (var a in attrs) html.Append(' ').Append(a.Key).Append("=\"").Append(WebUtility.HtmlEncode((string?)a.Value ?? "")).Append('"');
        html.Append('>');
        if (node["children"] is JsonArray children)
            foreach (var child in children.OfType<JsonObject>()) await WriteNodeAsync(child, regions, ctx, culture, html, problems, appKey, request, ct);
        html.Append("</").Append(tag).Append('>');
    }

    private const int MaxDepth = 4;

    /// <summary>
    /// Renders all instances of a region. Instances without a <c>tab</c> property render directly;
    /// instances with <c>"tab": { "key": "...", "label": { "en": "...", "fa": "..." } }</c> are grouped
    /// by key into a standard <c>[data-pems-tabs]</c> tablist/tabpanel container (SCRUM-857).
    /// Typed Baseline (SCRUM-938): the group has the baseline tab look; <c>"tab": { "type": "minimal" }</c> on any tab of the group gives the whole group that look
    /// (the first valid type wins), and a tab shows the live row count badge only with <c>"showCount": true</c> (F-03, opt-in; the baseline tabs had no counters).
    /// </summary>
    private async Task WriteRegionInstancesAsync(string regionName, JsonArray instances, ExpressionContext ctx, CultureInfo culture, StringBuilder html, List<string> problems, string appKey, PipelineRequest request, CancellationToken ct)
    {
        var tabOrder = new List<string>();
        var tabLabels = new Dictionary<string, string>(StringComparer.Ordinal);
        var tabIcons = new Dictionary<string, string?>(StringComparer.Ordinal);
        var tabHideEmpty = new Dictionary<string, bool>(StringComparer.Ordinal);
        var tabShowCount = new Dictionary<string, bool>(StringComparer.Ordinal);
        string? groupType = null;
        var tabItems = new Dictionary<string, List<JsonObject>>(StringComparer.Ordinal);
        string? openTab = null;   // SCRUM-889: the tab with "default": true opens first; none = the first tab

        foreach (var instance in instances.OfType<JsonObject>())
        {
            if (instance["tab"] is JsonObject tabObj && tabObj["key"] is JsonValue kv && kv.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)kv))
            {
                var key = (string)kv!;
                if (!tabItems.TryGetValue(key, out var list))
                {
                    tabOrder.Add(key);
                    list = [];
                    tabItems[key] = list;
                    tabLabels[key] = ResolveTabLabel(tabObj["label"], key, culture);
                    tabIcons[key] = tabObj["icon"] is JsonValue iv && iv.GetValueKind() == JsonValueKind.String ? (string?)iv : null;
                    tabHideEmpty[key] = tabObj["hideWhenEmpty"] is JsonValue hv && hv.GetValueKind() == JsonValueKind.True;
                    tabShowCount[key] = tabObj["showCount"] is JsonValue scv && scv.GetValueKind() == JsonValueKind.True;
                    if (openTab is null && tabObj["default"] is JsonValue dv && dv.GetValueKind() == JsonValueKind.True) openTab = key;
                }
                if (groupType is null && ComponentLook.Of(tabObj, ComponentLook.Type) is { } tabType && ComponentLook.IsValid(tabType)) groupType = tabType;
                list.Add(instance);
            }
            else
            {
                await WriteInstanceAsync(instance, ctx, culture, html, problems, appKey, request, 0, ct);
            }
        }

        if (tabOrder.Count == 0) return;
        openTab ??= tabOrder[0];

        var groupId = WebUtility.HtmlEncode("region-tabs-" + regionName);
        html.Append("<div class=\"pems-tabs mt-3\" id=\"").Append(groupId).Append("\" data-pems-tabs");
        if (groupType is not null) html.Append(' ').Append(ComponentLook.AttributeOf(ComponentLook.Type)).Append("=\"").Append(groupType).Append('"');
        html.Append('>');
        html.Append("<div class=\"pems-tabs__list\" role=\"tablist\">");
        for (var i = 0; i < tabOrder.Count; i++)
        {
            var key = tabOrder[i];
            var encKey = WebUtility.HtmlEncode(key);
            var active = key == openTab;
            html.Append("<button type=\"button\" role=\"tab\" id=\"").Append(groupId).Append("-tab-").Append(encKey)
                .Append("\" class=\"pems-tabs__tab\" data-tab-key=\"").Append(encKey)
                .Append("\" aria-controls=\"").Append(groupId).Append("-panel-").Append(encKey)
                .Append("\" aria-selected=\"").Append(active ? "true" : "false")
                .Append("\" tabindex=\"").Append(active ? "0" : "-1").Append('"');
            if (tabHideEmpty.GetValueOrDefault(key)) html.Append(" data-hide-empty=\"1\"");
            if (tabShowCount.GetValueOrDefault(key)) html.Append(" data-show-count=\"1\"");
            html.Append('>');
            if (!string.IsNullOrWhiteSpace(tabIcons.GetValueOrDefault(key)))
                html.Append("<i class=\"bi ").Append(WebUtility.HtmlEncode(tabIcons[key]!)).Append(" me-1\" aria-hidden=\"true\"></i>");
            html.Append(WebUtility.HtmlEncode(tabLabels[key])).Append("</button>");
        }
        html.Append("</div>");
        for (var i = 0; i < tabOrder.Count; i++)
        {
            var key = tabOrder[i];
            var encKey = WebUtility.HtmlEncode(key);
            var active = key == openTab;
            html.Append("<div role=\"tabpanel\" id=\"").Append(groupId).Append("-panel-").Append(encKey)
                .Append("\" class=\"pems-tabs__panel\" aria-labelledby=\"").Append(groupId).Append("-tab-").Append(encKey).Append('"');
            if (!active) html.Append(" hidden");
            html.Append('>');
            foreach (var inst in tabItems[key])
            {
                var skipCount = inst["tab"] is JsonObject instTab && instTab["countInTab"] is JsonValue cv && cv.GetValueKind() == JsonValueKind.False;
                if (skipCount) html.Append("<div data-skip-tab-count=\"1\">");
                await WriteInstanceAsync(inst, ctx, culture, html, problems, appKey, request, 0, ct);
                if (skipCount) html.Append("</div>");
            }
            html.Append("</div>");
        }
        html.Append("</div>");
    }

    private static string ResolveTabLabel(JsonNode? labelNode, string fallbackKey, CultureInfo culture)
    {
        if (labelNode is JsonValue lv && lv.GetValueKind() == JsonValueKind.String) return (string)lv!;
        if (labelNode is JsonObject obj)
        {
            var lang = culture.TwoLetterISOLanguageName;
            if (obj[lang] is JsonValue v1 && v1.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)v1)) return (string)v1!;
            if (obj["en"] is JsonValue v2 && v2.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)v2)) return (string)v2!;
            if (obj["fa"] is JsonValue v3 && v3.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)v3)) return (string)v3!;
        }
        return fallbackKey;
    }

    /// <summary>The regions of the page: those of its template (a component definition, SCRUM-589) with the template's arguments, then the page's own regions added after them.</summary>
    private async Task<JsonObject> ResolveRegionsAsync(JsonObject root, string appKey, List<string> problems, CancellationToken ct)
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
                    foreach (var (name, list) in ComponentTemplate.ExpandRegions((JsonObject)JsonNode.Parse(definition.PayloadJson)!, root["args"] as JsonObject))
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

    private async Task WriteInstanceAsync(JsonObject instance, ExpressionContext ctx, CultureInfo culture, StringBuilder html, List<string> problems, string appKey, PipelineRequest request, int depth, CancellationToken ct)
    {
        var id = (string?)instance["id"] ?? "?";
        try
        {
            if (instance["visible"] is JsonValue v && v.GetValueKind() == JsonValueKind.String
                && !ExpressionCompiler.Compile((string)v!, PageDefinitionKind.PageExpressionRoots).EvaluateCondition(ctx))
                return;
            var component = (string)instance["component"]!;
            if (ComponentTemplate.IsDefinitionRef(component))
            {
                if (depth >= MaxDepth) { problems.Add($"Instance \"{id}\": component definitions are nested too deep."); return; }
                var key = ComponentTemplate.KeyOf(component);
                var definition = await store.GetPublishedAsync("component", key, appKey, ct);
                if (definition is null) { problems.Add($"Instance \"{id}\": the component definition \"{key}\" does not exist."); return; }
                var children = ComponentTemplate.ExpandInstances((JsonObject)JsonNode.Parse(definition.PayloadJson)!, instance["options"] as JsonObject, id);
                foreach (var child in children.OfType<JsonObject>()) await WriteInstanceAsync(child, ctx, culture, html, problems, appKey, request, depth + 1, ct);
                return;
            }
            var options = RuntimeValues.Substitute((instance["options"] ?? new JsonObject()).DeepClone(), request) as JsonObject ?? new JsonObject();
            if (instance["bindings"] is JsonObject bindings && bindings["record"] is JsonObject record)
            {
                var values = await ReadRecordAsync(record, request, appKey, id, problems, ct);
                if (values is null && problems.Any(p => p.StartsWith($"Instance \"{id}\": the record", StringComparison.Ordinal))) return;   // not allowed or invalid: the part is hidden
                if (values is not null)
                {
                    // `map` feeds named options from row properties (a badge label, a number, a link); without it the whole row goes to `values` (the record view)
                    if (record["map"] is JsonObject map)
                    {
                        foreach (var (option, property) in map)
                            if (property is JsonValue pv && pv.GetValueKind() == JsonValueKind.String && values[(string)pv!] is { } cell) SetOption(options, option, cell.DeepClone());
                    }
                    else options["values"] = values;
                }
            }
            if (instance["bindings"] is JsonObject filterBindings && filterBindings["filterOptions"] is JsonArray filterOptions)
            {
                if (!await ApplyFilterOptionsAsync(filterOptions, options, request, appKey, id, problems, ct)) return;   // not allowed or invalid: the part is hidden
            }
            if (instance["bindings"] is JsonObject chartBindings && chartBindings["chart"] is JsonObject chart)
            {
                var spec = await BuildChartAsync(chart, request, culture, appKey, id, problems, ct);
                if (spec is null) return;   // not allowed or invalid: the part is hidden
                options["spec"] = spec;
            }
            if (instance["bindings"] is JsonObject stepBindings && stepBindings["steps"] is JsonObject stepSource)
            {
                if (!await ApplyStepsAsync(stepSource, options, request, appKey, id, problems, ct)) return;   // not allowed or invalid: the part is hidden
            }
            if (instance["bindings"] is JsonObject navBindings && navBindings["navItems"] is JsonObject navSource)
            {
                if (!await ApplyNavItemsAsync(navSource, options, request, appKey, id, problems, ct)) return;   // not allowed or invalid: the part is hidden
            }
            if (instance["bindings"] is JsonObject threadBindings && threadBindings["threadItems"] is JsonObject threadSource)
            {
                if (!await ApplyThreadItemsAsync(threadSource, options, request, appKey, id, problems, ct)) return;   // not allowed or invalid: the part is hidden
            }
            if (instance["bindings"] is JsonObject matrixBindings && matrixBindings["matrix"] is JsonObject matrix)
            {
                if (!await ApplyMatrixAsync(matrix, options, request, appKey, id, problems, ct)) return;   // not allowed or invalid: the part is hidden
            }
            var parameters = catalog.ToParameters(component, options.ToJsonString());
            // SCRUM-934, Typed Baseline: the type and size of the instance go on the component's root (a component that declares them handles them itself)
            var manifest = catalog.Get(component);
            html.Append(ComponentLook.Stamp(await renderer.RenderAsync(component, parameters, culture),
                ComponentManifestCatalog.Declares(manifest, ComponentLook.Type) ? null : ComponentLook.Of(options, ComponentLook.Type),
                ComponentManifestCatalog.Declares(manifest, ComponentLook.Size) ? null : ComponentLook.Of(options, ComponentLook.Size)));
        }
        catch (ExpressionException ex) { problems.Add($"Instance \"{id}\": {ex.Code}: {ex.Message}"); }
        catch (ComponentTemplateException ex) { problems.Add($"Instance \"{id}\": {ex.Message}"); }
        catch (ArgumentException ex) { problems.Add($"Instance \"{id}\": {ex.Message}"); }
    }

    /// <summary>
    /// A chart from the rows of a grid data source (SCRUM-619): <c>{ "source": "/d/key", "labelField": "month", "series": [{ "field": "count", "name": {en,fa}, "color": "..." }], "kind": "bar", "stacked": false,
    /// "top": 50, "sort": "-count", "ariaLabel": {en,fa}, "emptyText": {en,fa} }</c>. The rows are read through the same resolve and authorize steps as the grid, at most 200 of them.
    /// </summary>
    private async Task<JsonObject?> BuildChartAsync(JsonObject chart, PipelineRequest request, CultureInfo culture, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        if (data is null) { problems.Add($"Instance \"{id}\": the chart cannot be read here."); return null; }
        // batch 5: the source may carry the filters of the page (<c>/d/key?f.fromDate={{params.fromDate|url}}</c>), the same way the url of a grid does
        var source = RuntimeValues.Substitute(chart["source"]?.DeepClone(), request) is JsonValue sv0 && sv0.GetValueKind() == JsonValueKind.String ? (string?)sv0 : null;
        var sourceQuery = "";
        if (source is not null && source.IndexOf('?') is var qi and >= 0) { sourceQuery = source[(qi + 1)..]; source = source[..qi]; }
        var key = source is not null && System.Text.RegularExpressions.Regex.Match(source, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } m ? m.Groups[1].Value : null;
        var labelField = (string?)chart["labelField"];
        if (key is null || string.IsNullOrWhiteSpace(labelField) || chart["series"] is not JsonArray series || series.Count == 0)
        { problems.Add($"Instance \"{id}\": the chart binding needs a /d/ source, a labelField and series."); return null; }
        var top = chart["top"] is JsonValue tv && tv.TryGetValue<int>(out var t) ? Math.Clamp(t, 1, 200) : 50;
        var query = new List<KeyValuePair<string, string?>> { new("page", "1"), new("pageSize", top.ToString(CultureInfo.InvariantCulture)) };
        if (chart["sort"] is JsonValue sv && sv.GetValueKind() == JsonValueKind.String) query.Add(new("sort", (string)sv!));
        var extra = System.Web.HttpUtility.ParseQueryString(sourceQuery);
        foreach (var name in extra.AllKeys.Where(n => n is not null && n.StartsWith("f.", StringComparison.Ordinal))) if (!string.IsNullOrEmpty(extra[name])) query.Add(new(name!, extra[name]));
        var result = await data.QueryAsync(key, query, request.Culture, request.Roles, request.UserName, appKey, ct);
        switch (result.Status)
        {
            case DataStatus.Forbidden: problems.Add($"Instance \"{id}\": the chart data is not allowed for this user."); return null;
            case DataStatus.NotFound: problems.Add($"Instance \"{id}\": the chart source \"{key}\" does not exist."); return null;
            case DataStatus.Invalid: problems.Add($"Instance \"{id}\": the chart request is invalid: {result.Error}"); return null;
        }
        var rows = (result.Items ?? []).Select(i => JsonSerializer.SerializeToNode(i) as JsonObject).Where(r => r is not null).Cast<JsonObject>().ToList();
        string Cell(JsonObject row, string field) => row[field] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? (string?)v ?? "" : v.ToJsonString().Trim('"')) : "";
        var labels = new JsonArray();
        foreach (var r in rows) labels.Add(Cell(r, labelField));
        var outSeries = new JsonArray();
        foreach (var sd in series.OfType<JsonObject>())
        {
            var field = (string?)sd["field"];
            if (string.IsNullOrWhiteSpace(field)) continue;
            var values = new JsonArray();
            foreach (var r in rows) values.Add(double.TryParse(Cell(r, field), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0d);
            var entry = new JsonObject { ["name"] = ChartText(sd["name"], culture) ?? field, ["values"] = values };
            if (sd["color"] is JsonValue cv && cv.GetValueKind() == JsonValueKind.String) entry["color"] = (string)cv!;
            outSeries.Add(entry);
        }
        var kind = chart["kind"] is JsonValue kv && kv.GetValueKind() == JsonValueKind.String ? (string)kv! : "bar";
        var spec = new JsonObject
        {
            ["kind"] = kind, ["ariaLabel"] = ChartText(chart["ariaLabel"], culture) ?? "", ["emptyText"] = ChartText(chart["emptyText"], culture) ?? "-",
            ["labels"] = labels, ["series"] = outSeries,
            ["stacked"] = chart["stacked"] is JsonValue st && st.GetValueKind() == JsonValueKind.True
        };
        if (kind == "donut" && outSeries.Count > 0) spec["centerLabel"] = (string?)outSeries[0]!["name"];
        return spec;
    }

    /// <summary>
    /// SCRUM-835: the steps of a stepper from the rows of a grid data source: <c>{ "source": "/d/key?f.id={{params.id|url}}", "labelField": "stepLabel", "stateField": "step" }</c>; the state is done, current, upcoming or rejected (any other text is upcoming).
    /// At most 50 rows are read through the same resolve and authorize steps as the grid; the label is the same text in both languages (the operation already answers in the language of the request).
    /// </summary>
    private async Task<bool> ApplyStepsAsync(JsonObject steps, JsonObject options, PipelineRequest request, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        if (data is null) { problems.Add($"Instance \"{id}\": the steps cannot be read here."); return false; }
        var source = RuntimeValues.Substitute(steps["source"]?.DeepClone(), request) is JsonValue sv0 && sv0.GetValueKind() == JsonValueKind.String ? (string?)sv0 : null;
        var sourceQuery = "";
        if (source is not null && source.IndexOf('?') is var qi and >= 0) { sourceQuery = source[(qi + 1)..]; source = source[..qi]; }
        var key = source is not null && System.Text.RegularExpressions.Regex.Match(source, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } m ? m.Groups[1].Value : null;
        var labelField = (string?)steps["labelField"];
        var stateField = (string?)steps["stateField"];
        var detailField = steps["detailField"] is JsonValue dfv && dfv.GetValueKind() == JsonValueKind.String ? (string?)dfv : null;
        if (key is null || string.IsNullOrWhiteSpace(labelField) || string.IsNullOrWhiteSpace(stateField)) { problems.Add($"Instance \"{id}\": the steps binding needs a /d/ source, a labelField and a stateField."); return false; }
        var query = new List<KeyValuePair<string, string?>> { new("page", "1"), new("pageSize", "50") };
        var extra = System.Web.HttpUtility.ParseQueryString(sourceQuery);
        foreach (var name in extra.AllKeys.Where(n => n is not null && n.StartsWith("f.", StringComparison.Ordinal))) if (!string.IsNullOrEmpty(extra[name])) query.Add(new(name!, extra[name]));
        var result = await data.QueryAsync(key, query, request.Culture, request.Roles, request.UserName, appKey, ct);
        switch (result.Status)
        {
            case DataStatus.Forbidden: problems.Add($"Instance \"{id}\": the steps are not allowed for this user."); return false;
            case DataStatus.NotFound: problems.Add($"Instance \"{id}\": the steps source \"{key}\" does not exist."); return false;
            case DataStatus.Invalid: problems.Add($"Instance \"{id}\": the steps request is invalid: {result.Error}"); return false;
        }
        string Cell(JsonObject row, string field) => row[field] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? (string?)v ?? "" : v.ToJsonString().Trim('"')) : "";
        var list = new JsonArray();
        foreach (var row in (result.Items ?? []).Select(i => JsonSerializer.SerializeToNode(i) as JsonObject).Where(r => r is not null).Cast<JsonObject>())
        {
            var label = Cell(row, labelField);
            var state = Cell(row, stateField).ToLowerInvariant() is "done" or "current" or "rejected" ? Cell(row, stateField).ToLowerInvariant() : "upcoming";
            var step = new JsonObject { ["label"] = new JsonObject { ["en"] = label, ["fa"] = label }, ["state"] = state };
            if (detailField is not null && Cell(row, detailField) is { Length: > 0 } detail) step["detail"] = new JsonObject { ["en"] = detail, ["fa"] = detail };
            list.Add(step);
        }
        options["steps"] = list;
        return true;
    }

    /// <summary>
    /// SCRUM-845: the items of a nav rail from the rows of a grid data source: <c>{ "source": "/d/key", "labelField": "name", "href": "/p/letters?tagId={tagId}", "countField": "letterCount", "keyField": "tagId" }</c>;
    /// at most 100 rows are read through the same resolve and authorize steps as the grid. <c>{field}</c> in href is replaced by the url-encoded value of the row.
    /// </summary>
    private async Task<bool> ApplyNavItemsAsync(JsonObject nav, JsonObject options, PipelineRequest request, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        if (data is null) { problems.Add($"Instance \"{id}\": the nav items cannot be read here."); return false; }
        var source = RuntimeValues.Substitute(nav["source"]?.DeepClone(), request) is JsonValue sv0 && sv0.GetValueKind() == JsonValueKind.String ? (string?)sv0 : null;
        var sourceQuery = "";
        if (source is not null && source.IndexOf('?') is var qi and >= 0) { sourceQuery = source[(qi + 1)..]; source = source[..qi]; }
        var key = source is not null && System.Text.RegularExpressions.Regex.Match(source, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } m ? m.Groups[1].Value : null;
        var labelField = (string?)nav["labelField"];
        var href = (string?)nav["href"];
        if (key is null || string.IsNullOrWhiteSpace(labelField) || string.IsNullOrWhiteSpace(href)) { problems.Add($"Instance \"{id}\": the navItems binding needs a /d/ source, a labelField and an href."); return false; }
        var countField = (string?)nav["countField"];
        var keyField = (string?)nav["keyField"];
        var query = new List<KeyValuePair<string, string?>> { new("page", "1"), new("pageSize", "100") };
        var extra = System.Web.HttpUtility.ParseQueryString(sourceQuery);
        foreach (var name in extra.AllKeys.Where(n => n is not null && n.StartsWith("f.", StringComparison.Ordinal))) if (!string.IsNullOrEmpty(extra[name])) query.Add(new(name!, extra[name]));
        var result = await data.QueryAsync(key, query, request.Culture, request.Roles, request.UserName, appKey, ct);
        switch (result.Status)
        {
            case DataStatus.Forbidden: problems.Add($"Instance \"{id}\": the nav items are not allowed for this user."); return false;
            case DataStatus.NotFound: problems.Add($"Instance \"{id}\": the nav items source \"{key}\" does not exist."); return false;
            case DataStatus.Invalid: problems.Add($"Instance \"{id}\": the nav items request is invalid: {result.Error}"); return false;
        }
        string Cell(JsonObject row, string field) => row[field] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? (string?)v ?? "" : v.ToJsonString().Trim('"')) : "";
        var list = new JsonArray();
        foreach (var row in (result.Items ?? []).Select(i => JsonSerializer.SerializeToNode(i) as JsonObject).Where(r => r is not null).Cast<JsonObject>())
        {
            var label = Cell(row, labelField);
            var link = System.Text.RegularExpressions.Regex.Replace(href, @"\{([A-Za-z_][A-Za-z0-9_]*)\}", mm => Uri.EscapeDataString(Cell(row, mm.Groups[1].Value)));
            var item = new JsonObject { ["label"] = new JsonObject { ["en"] = label, ["fa"] = label }, ["href"] = link };
            if (!string.IsNullOrWhiteSpace(countField) && int.TryParse(Cell(row, countField), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)) item["count"] = count;
            if (!string.IsNullOrWhiteSpace(keyField)) item["key"] = Cell(row, keyField);
            list.Add(item);
        }
        options["items"] = list;
        return true;
    }

    /// <summary>
    /// SCRUM-845: the comments of a thread (comments-thread) from the rows of a grid data source:
    /// <c>{ "source": "/d/key?f.id={{params.id|url}}", "authorField": "sender", "textField": "text", "whenField": "date", "statusField": "kind", "toneField": "tone", "href": "/p/x?id={id}", "actionLabel": { "en": "Open", "fa": "باز کردن" } }</c>;
    /// at most 100 rows through the same resolve and authorize steps as the grid; the text is shown as plain text. <c>{field}</c> in href is replaced by the url-encoded value of the row.
    /// </summary>
    private async Task<bool> ApplyThreadItemsAsync(JsonObject thread, JsonObject options, PipelineRequest request, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        if (data is null) { problems.Add($"Instance \"{id}\": the thread cannot be read here."); return false; }
        var source = RuntimeValues.Substitute(thread["source"]?.DeepClone(), request) is JsonValue sv0 && sv0.GetValueKind() == JsonValueKind.String ? (string?)sv0 : null;
        var sourceQuery = "";
        if (source is not null && source.IndexOf('?') is var qi and >= 0) { sourceQuery = source[(qi + 1)..]; source = source[..qi]; }
        var key = source is not null && System.Text.RegularExpressions.Regex.Match(source, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } m ? m.Groups[1].Value : null;
        var authorField = (string?)thread["authorField"];
        var textField = (string?)thread["textField"];
        var whenField = (string?)thread["whenField"];
        if (key is null || string.IsNullOrWhiteSpace(authorField) || string.IsNullOrWhiteSpace(textField) || string.IsNullOrWhiteSpace(whenField)) { problems.Add($"Instance \"{id}\": the threadItems binding needs a /d/ source, an authorField, a textField and a whenField."); return false; }
        var statusField = (string?)thread["statusField"];
        var toneField = (string?)thread["toneField"];
        var href = (string?)thread["href"];
        var actionLabel = thread["actionLabel"] switch
        {
            JsonObject t => (string?)t[request.Culture] ?? (string?)t["en"],
            JsonValue t when t.GetValueKind() == JsonValueKind.String => (string?)t,
            _ => null
        };
        var query = new List<KeyValuePair<string, string?>> { new("page", "1"), new("pageSize", "100") };
        var extra = System.Web.HttpUtility.ParseQueryString(sourceQuery);
        foreach (var name in extra.AllKeys.Where(n => n is not null && n.StartsWith("f.", StringComparison.Ordinal))) if (!string.IsNullOrEmpty(extra[name])) query.Add(new(name!, extra[name]));
        var result = await data.QueryAsync(key, query, request.Culture, request.Roles, request.UserName, appKey, ct);
        switch (result.Status)
        {
            case DataStatus.Forbidden: problems.Add($"Instance \"{id}\": the thread is not allowed for this user."); return false;
            case DataStatus.NotFound: problems.Add($"Instance \"{id}\": the thread source \"{key}\" does not exist."); return false;
            case DataStatus.Invalid: problems.Add($"Instance \"{id}\": the thread request is invalid: {result.Error}"); return false;
        }
        string Cell(JsonObject row, string field) => row[field] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? (string?)v ?? "" : v.ToJsonString().Trim('"')) : "";
        var list = new JsonArray();
        foreach (var row in (result.Items ?? []).Select(i => JsonSerializer.SerializeToNode(i) as JsonObject).Where(r => r is not null).Cast<JsonObject>())
        {
            var comment = new JsonObject { ["author"] = Cell(row, authorField), ["text"] = Cell(row, textField) };
            if (DateTime.TryParse(Cell(row, whenField), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when)) comment["when"] = when.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + "Z";   // the manifest wants a date-time with a zone; the clock value is kept as it is (the thread shows it unchanged)
            if (!string.IsNullOrWhiteSpace(statusField) && Cell(row, statusField) is { Length: > 0 } status) comment["status"] = status;
            if (!string.IsNullOrWhiteSpace(toneField) && Cell(row, toneField) is "success" or "danger" or "warning" or "info" or "neutral") comment["statusTone"] = Cell(row, toneField);
            if (!string.IsNullOrWhiteSpace(href) && !string.IsNullOrWhiteSpace(actionLabel))
            {
                comment["actionUrl"] = System.Text.RegularExpressions.Regex.Replace(href, @"\{([A-Za-z_][A-Za-z0-9_]*)\}", mm => Uri.EscapeDataString(Cell(row, mm.Groups[1].Value)));
                comment["actionLabel"] = actionLabel;
            }
            list.Add(comment);
        }
        options["comments"] = list;
        return true;
    }

    /// <summary>
    /// The cells of a matrix from the rows of a grid data source (SCRUM-627): <c>{ "source": "/d/key", "rowField": "assetId", "columnField": "criterion", "valueField": "score", "rowLabelField": "assetName",
    /// "columnLabelField": "criterion", "idField": "scoreId", "sort": "assetName" }</c>; at most 500 rows are read through the same resolve and authorize steps as the grid. The matrix options get rows, columns and cells.
    /// </summary>
    private async Task<bool> ApplyMatrixAsync(JsonObject matrix, JsonObject options, PipelineRequest request, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        if (data is null) { problems.Add($"Instance \"{id}\": the matrix cannot be read here."); return false; }
        var source = RuntimeValues.Substitute(matrix["source"]?.DeepClone(), request) is JsonValue sv0 && sv0.GetValueKind() == JsonValueKind.String ? (string?)sv0 : null;
        var sourceQuery = "";   // SCRUM-835: the filters of the page travel with the source, as with a chart
        if (source is not null && source.IndexOf('?') is var qi and >= 0) { sourceQuery = source[(qi + 1)..]; source = source[..qi]; }
        var key = source is not null && System.Text.RegularExpressions.Regex.Match(source, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } m ? m.Groups[1].Value : null;
        string? F(string n) => matrix[n] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;
        var rowField = F("rowField"); var colField = F("columnField"); var valueField = F("valueField");
        if (key is null || string.IsNullOrWhiteSpace(rowField) || string.IsNullOrWhiteSpace(colField) || string.IsNullOrWhiteSpace(valueField))
        { problems.Add($"Instance \"{id}\": the matrix binding needs a /d/ source, rowField, columnField and valueField."); return false; }
        var query = new List<KeyValuePair<string, string?>> { new("page", "1"), new("pageSize", "500") };
        if (F("sort") is { } sort) query.Add(new("sort", sort));
        var extra = System.Web.HttpUtility.ParseQueryString(sourceQuery);
        foreach (var name in extra.AllKeys.Where(n => n is not null && n.StartsWith("f.", StringComparison.Ordinal))) if (!string.IsNullOrEmpty(extra[name])) query.Add(new(name!, extra[name]));
        var result = await data.QueryAsync(key, query, request.Culture, request.Roles, request.UserName, appKey, ct);
        switch (result.Status)
        {
            case DataStatus.Forbidden: problems.Add($"Instance \"{id}\": the matrix data is not allowed for this user."); return false;
            case DataStatus.NotFound: problems.Add($"Instance \"{id}\": the matrix source \"{key}\" does not exist."); return false;
            case DataStatus.Invalid: problems.Add($"Instance \"{id}\": the matrix request is invalid: {result.Error}"); return false;
        }
        string Cell(JsonObject row, string? field) => field is not null && row[field] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? (string?)v ?? "" : v.ToJsonString().Trim('"')) : "";
        var rows = new JsonArray(); var cols = new JsonArray(); var cells = new JsonObject();
        var seenRows = new HashSet<string>(StringComparer.Ordinal); var seenCols = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in (result.Items ?? []).Select(i => JsonSerializer.SerializeToNode(i) as JsonObject).Where(r => r is not null).Cast<JsonObject>())
        {
            var rk = Cell(item, rowField); var ck = Cell(item, colField);
            if (rk.Length == 0 || ck.Length == 0) continue;
            if (seenRows.Add(rk)) rows.Add(new JsonObject { ["key"] = rk, ["label"] = Cell(item, F("rowLabelField") ?? rowField) });
            if (seenCols.Add(ck)) cols.Add(new JsonObject { ["key"] = ck, ["label"] = Cell(item, F("columnLabelField") ?? colField) });
            var cell = new JsonObject { ["value"] = Cell(item, valueField) };
            if (F("idField") is { } idField) cell["id"] = Cell(item, idField);
            cells[rk + "|" + ck] = cell;
        }
        options["rows"] = rows; options["columns"] = cols; options["cells"] = cells;
        return true;
    }

    /// <summary>A text of a definition for the request's language: a plain string, or an object with fa and en.</summary>
    private static string? ChartText(JsonNode? node, CultureInfo culture)
    {
        if (node is JsonValue v && v.GetValueKind() == JsonValueKind.String) return (string)v!;
        if (node is not JsonObject o) return null;
        foreach (var k in new[] { culture.TwoLetterISOLanguageName, "fa", "en" })
            if (o[k] is JsonValue lv && lv.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string)lv!)) return (string)lv!;
        return null;
    }

    /// <summary>
    /// The record a details part shows (SCRUM-600): <c>{ "source": "/d/key", "idField": "workOrderId", "id": "{{params.id}}" }</c> reads one row of a grid data source through the same
    /// resolve and authorize steps as the grid endpoint (so the user's permission and the row-level rules apply); null values mean the record was not found.
    /// </summary>
    /// <summary>
    /// The choices of the select filters of a <c>page-filters</c> bar (batch 5): <c>bindings.filterOptions</c> is a list of <c>{ field, source, valueField, labelField }</c>; the rows of the /d/ source (at most 200, read with the rights of the user)
    /// become the <c>options</c> of the field with that name. A value that is not text is shown as it is.
    /// </summary>
    private async Task<bool> ApplyFilterOptionsAsync(JsonArray bindings, JsonObject options, PipelineRequest request, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        if (data is null) { problems.Add($"Instance \"{id}\": the filter choices cannot be read here."); return false; }
        if (options["fields"] is not JsonArray fields) return true;
        foreach (var binding in bindings.OfType<JsonObject>())
        {
            var field = (string?)binding["field"];
            var source = (string?)binding["source"];
            var valueField = (string?)binding["valueField"];
            var labelField = (string?)binding["labelField"];   // without one the label is the "label" of a row that has it (the rows of an options operation), else the value
            var key = source is not null && System.Text.RegularExpressions.Regex.Match(source, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } m ? m.Groups[1].Value : null;
            if (key is null || field is null || valueField is null) { problems.Add($"Instance \"{id}\": a filter choice binding needs a /d/ source, a field and a valueField."); return false; }
            var result = await data.QueryAsync(key, [new("page", "1"), new("pageSize", "200")], request.Culture, request.Roles, request.UserName, appKey, ct);
            if (result.Status != DataStatus.Ok) { problems.Add($"Instance \"{id}\": the filter choices of \"{field}\" are not available ({result.Status})."); return false; }
            var choices = new JsonArray();
            foreach (var item in result.Items ?? [])
            {
                if (JsonSerializer.SerializeToNode(item) is not JsonObject row) continue;
                string Text(string name) => row[name] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? (string?)v : v.ToJsonString().Trim('"')) ?? "" : "";
                var label = Text(labelField ?? (row.ContainsKey("label") ? "label" : valueField));
                choices.Add(new JsonObject { ["value"] = Text(valueField), ["label"] = new JsonObject { ["en"] = label, ["fa"] = label } });
            }
            if (fields.OfType<JsonObject>().FirstOrDefault(f => (string?)f["name"] == field) is { } target) target["options"] = choices;
        }
        return true;
    }

    /// <summary>
    /// SCRUM-845: a `map` key of a record binding names the option it feeds. A plain name sets that option (as before); a dot path sets a nested
    /// option, an array index included, so one row can feed several parts of one option ("items.0.count" is the count of the first folder of a
    /// rail). A path that does not exist in the options is left alone: the binding never creates items the definition did not declare.
    /// </summary>
    public static void SetOption(JsonObject options, string path, JsonNode value)
    {
        if (!path.Contains('.')) { options[path] = value; return; }
        var parts = path.Split('.');
        JsonNode? node = options;
        for (var i = 0; i < parts.Length - 1 && node is not null; i++)
            node = node is JsonArray array ? (int.TryParse(parts[i], out var index) && index >= 0 && index < array.Count ? array[index] : null)
                 : node is JsonObject obj ? obj[parts[i]] : null;
        var last = parts[^1];
        if (node is JsonObject target) target[last] = value;
        else if (node is JsonArray list && int.TryParse(last, out var at) && at >= 0 && at < list.Count) list[at] = value;
    }

    private async Task<JsonObject?> ReadRecordAsync(JsonObject record, PipelineRequest request, string appKey, string id, List<string> problems, CancellationToken ct)
    {
        if (data is null) { problems.Add($"Instance \"{id}\": the record cannot be read here."); return null; }
        // batch 5: the source may carry the filters of the page (/d/key?f.x={{params.x|url}}), as the chart source does
        var source = RuntimeValues.Substitute(record["source"]?.DeepClone(), request) is JsonValue srcValue && srcValue.GetValueKind() == JsonValueKind.String ? (string?)srcValue : null;
        var sourceQuery = "";
        if (source is not null && source.IndexOf('?') is var qIndex and >= 0) { sourceQuery = source[(qIndex + 1)..]; source = source[..qIndex]; }
        var idField = (string?)record["idField"];
        var first = record["first"] is JsonValue fv && fv.GetValueKind() is JsonValueKind.True;   // batch 5: the first row of the source (a one-object read operation has no id)
        var recordId = RuntimeValues.Substitute(record["id"]?.DeepClone(), request) is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;
        var key = source is not null && System.Text.RegularExpressions.Regex.Match(source, "^/d/([a-z0-9][a-z0-9._-]*)$") is { Success: true } m ? m.Groups[1].Value : null;
        if (key is null || (!first && string.IsNullOrWhiteSpace(idField))) { problems.Add($"Instance \"{id}\": the record binding needs a /d/ source and an idField."); return null; }
        if (!first && string.IsNullOrWhiteSpace(recordId)) return null;   // no id on the request: the part shows "not found"
        var recordQuery = new List<KeyValuePair<string, string?>> { new("page", "1"), new("pageSize", "1") };
        if (!first) recordQuery.Add(new("f." + idField, "eq:" + recordId));
        var recordExtra = System.Web.HttpUtility.ParseQueryString(sourceQuery);
        foreach (var name in recordExtra.AllKeys.Where(n => n is not null && n.StartsWith("f.", StringComparison.Ordinal))) if (!string.IsNullOrEmpty(recordExtra[name])) recordQuery.Add(new(name!, recordExtra[name]));
        var result = await data.QueryAsync(key, recordQuery, request.Culture, request.Roles, request.UserName, appKey, ct);
        switch (result.Status)
        {
            case DataStatus.Forbidden: problems.Add($"Instance \"{id}\": the record is not allowed for this user."); return null;
            case DataStatus.NotFound: problems.Add($"Instance \"{id}\": the record source \"{key}\" does not exist."); return null;
            case DataStatus.Invalid: problems.Add($"Instance \"{id}\": the record request is invalid: {result.Error}"); return null;
        }
        if (result.Items is not { Count: > 0 }) return null;
        var row = JsonSerializer.SerializeToNode(result.Items[0]) as JsonObject;
        if (row is null) return null;
        var values = new JsonObject();
        foreach (var (name, node) in row)
            values[name] = node is null ? "" : node is JsonValue jv && jv.GetValueKind() == JsonValueKind.String ? (string?)jv : node.ToJsonString().Trim('"');
        return values;
    }

    private static ExpressionContext BuildContext(ResolvedDefinition page, PipelineRequest request)
    {
        var roots = new Dictionary<string, object?>
        {
            ["user"] = new Dictionary<string, object?> { ["name"] = request.UserName, ["roles"] = request.Roles.ToList() },
            ["request"] = new Dictionary<string, object?> { ["culture"] = request.Culture, ["key"] = request.Key },
            ["params"] = request.Parameters is null ? new Dictionary<string, object?>() : request.Parameters.ToDictionary(p => p.Key, p => (object?)p.Value),
            ["values"] = new Dictionary<string, object?>(page.Hydrated),
            ["item"] = null
        };
        return new ExpressionContext(roots, DateTime.Today);
    }

    /// <summary>The title of the definition in the request's language (the two-letter code), else Persian, else English.</summary>
    public static string? TitleOf(string? titleJson, CultureInfo culture)
    {
        if (string.IsNullOrWhiteSpace(titleJson) || JsonNode.Parse(titleJson) is not JsonObject t) return null;
        var lang = culture.TwoLetterISOLanguageName;
        foreach (var k in new[] { lang, "fa", "en" })
            if (t[k] is JsonValue v && v.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string)v!)) return (string)v!;
        return null;
    }
}
