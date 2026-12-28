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

/// <summary>The texts of one part of a page: its piece of markup over the record, its options and its title.</summary>
public sealed partial class PageRenderer
{
    /// <summary>The parts of the component definition an instance names, written in its place.</summary>
    private async Task WriteDefinitionAsync(JsonObject instance, string component, PageRender render, StringBuilder html, int depth)
    {
        if (depth >= MaxDepth) { render.Problem("component definitions are nested too deep."); return; }
        var key = ComponentTemplate.KeyOf(component);
        Observe(render.Id, instance, null, null);   // the container of a component definition; its parts follow
        var definition = await store.GetPublishedAsync("component", key, render.AppKey, render.Ct);
        if (definition is null) { render.Problem($"the component definition \"{key}\" does not exist."); return; }
        var children = ComponentTemplate.ExpandInstances((JsonObject)JsonNode.Parse(definition.PayloadJson)!, ComponentSettings.Options(instance), render.Id,
            RegisteredOf(definition));
        foreach (var child in children.OfType<JsonObject>()) await WriteInstanceAsync(child, render, html, depth + 1);
    }

    /// <summary>The markup of a registered component with what the user may read: once, or once per row of an <c>each</c> binding; nothing when the part is
    /// hidden.</summary>
    private async IAsyncEnumerable<string> PiecesAsync(JsonObject instance, string component, PageRender render, int depth)
    {
        var options = RuntimeValues.Substitute(ComponentSettings.Options(instance), render.Request) as JsonObject ?? [];   // settings, then inputs
        await KeepPermittedActionsAsync(options, render);
        await KeepRunnableActionAddressesAsync(options, render);   // no post the run would refuse
        Observe(render.Id, instance, options, null);
        var manifest = catalog.Get(component);
        // a legacy type is the variant
        if (options.ContainsKey(ComponentLook.LegacyVariant))
            ComponentLook.ReadLegacy(options, ComponentManifestCatalog.Declares(manifest, ComponentLook.LegacyVariant));
        if (options["antiforgery"] is null && ComponentManifestCatalog.Declares(manifest, "antiforgery") && AntiforgeryField() is { } token)
            options["antiforgery"] = token;
        var bindings = instance["bindings"] as JsonObject ?? [];
        var seen = WithRecord(render.Expressions, []);   // what a condition of a block reads
        if (bindings["record"] is JsonObject record)
        {
            var (allowed, row) = await _bindings.RecordAsync(render, record);
            if (!allowed) yield break;
            if (row is not null) seen = WithRecord(render.Expressions, row);
            // "showWhen" decides over the record whether the part shows at all (the baseline hid a card without failures, a block for an empty list)
            if (row is not null && Str(record["showWhen"]) is { } showWhen
                && !ExpressionCompiler.Compile(showWhen, RecordExpressionRoots).EvaluateCondition(seen)) yield break;
            ApplyRecord(options, record, row, manifest, render.Culture);
        }
        if (!await PageBlocks.KeepShownAsync(options, seen, (permission, address) => GrantedAsync(permission, address, render))) yield break;
        if (!await _bindings.ApplyAsync(render, bindings, options, searches: depth == 0)) yield break;
        if (bindings["each"] is not JsonObject each)
        {
            yield return await MarkupAsync(component, manifest, options, render.Culture);
            yield break;
        }
        if (await _bindings.EachAsync(render, each) is not { } rows) yield break;
        if (each["map"] is not JsonObject map) { render.Problem("the each binding needs a map."); yield break; }
        foreach (var row in rows)
        {
            var own = (JsonObject)options.DeepClone();
            PageBindings.ApplyMap(own, map, PageBindings.AsText(row));   // as a record: every value is text, so it fits a text option
            yield return await MarkupAsync(component, manifest, own, render.Culture);
        }
    }

    /// <summary>
    /// The options a bound record gives: <c>map</c> feeds named options from row properties (a badge label, a number, a link); without it the whole row goes to
    /// <c>values</c> of a component that has it (the record view). No row: the inputs of <c>empty</c> (a fa/en text in the request's language), for example "no
    /// employee is linked".
    /// </summary>
    private static void ApplyRecord(JsonObject options, JsonObject record, JsonObject? row, ComponentManifest manifest, CultureInfo culture)
    {
        if (row is null)
            foreach (var (name, value) in record["empty"] as JsonObject ?? [])
                options[name] = value is JsonObject text ? TextOf(text, culture) : value?.DeepClone();
        else if (record["map"] is JsonObject map) PageBindings.ApplyMap(options, map, row);
        else if (ComponentManifestCatalog.Declares(manifest, "values")) options["values"] = row;
    }

    /// <summary>The component with its options. Typed Baseline: the variant, size and css a component does not map itself go on its root.</summary>
    private async Task<string> MarkupAsync(string component, ComponentManifest manifest, JsonObject options, CultureInfo culture)
    {
        string? Look(string option) => ComponentManifestCatalog.Declares(manifest, option) ? null : ComponentLook.Of(options, option);
        var html = await renderer.RenderAsync(component, catalog.ToParameters(component, options.ToJsonString()), culture);
        return ComponentLook.Stamp(html, Look(ComponentLook.Variant), Look(ComponentLook.Size), Look(ComponentLook.Css));
    }

    /// <summary>A colour of the chart palette by its token (primary, secondary, tertiary, positive, negative, warning, neutral, accent); another value is used
    /// as given only when it is a CSS variable.</summary>
    internal static string? ChartColor(string token) => token switch
    {
        "primary" => PEMS.Web.Models.BkChartSpec.Primary,
        "secondary" => PEMS.Web.Models.BkChartSpec.Secondary,
        "tertiary" => PEMS.Web.Models.BkChartSpec.Tertiary,
        "positive" => PEMS.Web.Models.BkChartSpec.Positive,
        "negative" => PEMS.Web.Models.BkChartSpec.Negative,
        "warning" => PEMS.Web.Models.BkChartSpec.Warning,
        "neutral" => PEMS.Web.Models.BkChartSpec.Neutral,
        "accent" => PEMS.Web.Models.BkChartSpec.Accent,
        _ when token.StartsWith("var(--", StringComparison.Ordinal) && token.EndsWith(')') && !token.Contains(';') => token,
        _ => null
    };

    /// <summary>The page context with the record as <c>record</c>: numbers and true/false become values, an empty text is null.</summary>
    private static ExpressionContext WithRecord(ExpressionContext ctx, JsonObject values)
    {
        var record = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, node) in values)
        {
            var text = node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : node?.ToJsonString();
            record[name] = string.IsNullOrEmpty(text) ? null
                : text is "true" or "True" ? true : text is "false" or "False" ? false
                : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : text;
        }
        return new ExpressionContext(new Dictionary<string, object?>(ctx.Roots) { ["record"] = record }, ctx.Now);
    }

    /// <summary>A text of a definition for the request's language: a plain string, or an object with fa and en (else Persian, then English); null when there is
    /// none.</summary>
    internal static string? TextOf(JsonNode? node, CultureInfo culture)
    {
        if (node is not JsonObject texts) return Str(node);
        return new[] { culture.TwoLetterISOLanguageName, "fa", "en" }.Select(k => Str(texts[k])).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
    }

    /// <summary>
    /// a `map` key of a record binding names the option it feeds. A plain name sets that option (as before); a dot path sets a nested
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
        return new ExpressionContext(roots, Clock.Today);
    }

    /// <summary>The title of the definition in the request's language (the two-letter code), else Persian, else English.</summary>
    public static string? TitleOf(string? titleJson, CultureInfo culture) => string.IsNullOrWhiteSpace(titleJson) ? null
        : TextOf(JsonNode.Parse(titleJson), culture);
}
