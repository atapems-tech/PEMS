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
    private async Task WriteDefinitionAsync(JsonObject instance, string component, PageRender render, StringBuilder html, int depth)
    {
        if (depth >= MaxDepth) { render.Problem("component definitions are nested too deep."); return; }
        var key = ComponentTemplate.KeyOf(component);
        Observe(render.Id, instance, null, null);   // the container of a component definition; its parts follow
        var definition = await store.GetPublishedAsync("component", key, render.AppKey, render.Ct);
        if (definition is null) { render.Problem($"the component definition \"{key}\" does not exist."); return; }
        var children = ComponentTemplate.ExpandInstances(await PieceAsync(definition, render.Request.Roles, render.Ct), ComponentSettings.Options(instance), render.Id);
        foreach (var child in await LiveAsync(children, render.Ct)) await WriteInstanceAsync(child, render, html, depth + 1);
    }

    /// <summary>A template or a shared list a page draws, with the choices it names by a field read (<see cref="ChoicesHydrator"/> reads those of the page
    /// itself).</summary>
    private async Task<JsonObject> PieceAsync(PublishedDefinition piece, IReadOnlyCollection<string>? roles, CancellationToken ct)
    {
        var payload = (JsonObject)JsonNode.Parse(piece.PayloadJson)!;
        return choices is null ? payload : (JsonObject)(await choices.WithTextsAsync(payload, ct, roles))!;
    }

    private async IAsyncEnumerable<string> PiecesAsync(JsonObject instance, string component, PageRender render, int depth)
    {
        var options = RuntimeValues.Substitute(ComponentSettings.Options(instance), render.Request) as JsonObject ?? [];   // settings, then inputs
        var filled = await KeepPermittedAsync(options, render);
        await KeepUsableAddressesAsync(options, render);   // no post the run would refuse
        Observe(render.Id, instance, options, null);
        if (!filled) yield break;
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
            // "showWhen" decides over the record whether the part shows at all
            if (row is not null && Str(record["showWhen"]) is { } showWhen
                && !ExpressionCompiler.Compile(showWhen, RecordExpressionRoots).EvaluateCondition(seen)) yield break;
            ApplyRecord(options, record, row, manifest, render.Culture);
        }
        var openSteps = bindings["openSteps"] is JsonObject flow ? await _bindings.OpenStepsAsync(render, flow) : null;
        await TellUnknownStepsAsync(bindings, options, render);
        if (!await PageBlocks.KeepShownAsync(options, seen, (permission, address) => GrantedAsync(permission, address, render), openSteps)) yield break;
        if (!await _bindings.ApplyAsync(render, bindings, options, searches: depth == 0)) yield break;
        if (bindings["each"] is not JsonObject each)
        {
            if (KeepLive(options)) yield return await MarkupAsync(component, manifest, options, render);
            yield break;
        }
        if (await _bindings.EachAsync(render, each) is not { } rows) yield break;
        if (each["map"] is not JsonObject map) { render.Problem("the each binding needs a map."); yield break; }
        foreach (var row in rows)
        {
            var own = (JsonObject)options.DeepClone();
            PageBindings.ApplyMap(own, map, PageBindings.AsText(row));   // as a record: every value is text, so it fits a text option
            if (KeepLive(own)) yield return await MarkupAsync(component, manifest, own, render);
        }
    }

    /// <summary>A step the workflow does not have is told in the log: the check of a definition knows only the workflows that stand beside the
    /// page.</summary>
    private async Task TellUnknownStepsAsync(JsonObject bindings, JsonObject options, PageRender render)
    {
        if (StepNames.FlowOf(bindings) is not { } key || await store.GetPublishedAsync(SlugKinds.Flow, key, render.AppKey, render.Ct) is not { } flow) return;
        foreach (var (_, step) in StepNames.Unknown(options["blocks"], flow.PayloadJson)) render.Problem($"the workflow of \"{key}\" has no step \"{step}\".");
    }

    /// <summary>Gives a part the values of its record: what <c>map</c> says, else the whole row to a part that shows <c>values</c>, the row's <c>value</c> to
    /// one that shows a <c>value</c>.</summary>
    public static void ApplyRecord(JsonObject options, JsonObject record, JsonObject? row, ComponentManifest manifest, CultureInfo culture)
    {
        if (row is null)
            foreach (var (name, value) in record["empty"] as JsonObject ?? [])
                options[name] = value is JsonObject text ? TextOf(text, culture) : value?.DeepClone();
        else if (record["map"] is JsonObject map) PageBindings.ApplyMap(options, map, row);
        else if (ComponentManifestCatalog.Declares(manifest, "values")) options["values"] = row;
        else if (row["value"] is { } value && ComponentManifestCatalog.Declares(manifest, "value")) options["value"] = value.DeepClone();
    }

    private Task<string> MarkupAsync(string component, ComponentManifest manifest, JsonObject options, PageRender render)
    {
        string? Look(string option) => ComponentManifestCatalog.Declares(manifest, option) ? null : ComponentLook.Of(options, option);
        return render.Parts.WriteAsync(component, catalog.ToParameters(component, options.ToJsonString()),
            new PartLook(Look(ComponentLook.Variant), Look(ComponentLook.Size), Look(ComponentLook.Css)), render.At);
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

    private static ExpressionContext WithRecord(ExpressionContext ctx, JsonObject values)
    {
        var record = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, node) in values)
        {
            var text = Str(node) ?? node?.ToJsonString();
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

    /// <summary>A `map` key of a record binding names the option it feeds. A path that does not exist in the options is left alone: the binding never creates
    /// items the definition did not declare.</summary>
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
