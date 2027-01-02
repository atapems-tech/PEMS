using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;

namespace PEMS.Web.Definitions;

/// <summary>What a controller gives a page of <see cref="ProgramPages"/> besides its definition. All of it is data: it is shown as it is, never read as a
/// definition.</summary>
public sealed record CodePageData
{
    public IReadOnlyDictionary<string, string?> Values { get; init; } = new Dictionary<string, string?>();
    /// <summary>What the fields of the form hold. A password or a secret field stays empty, whatever is given here.</summary>
    public IReadOnlyDictionary<string, string?> Fields { get; init; } = new Dictionary<string, string?>();
    public IReadOnlyDictionary<string, IReadOnlyList<FieldOption>> Options { get; init; } = new Dictionary<string, IReadOnlyList<FieldOption>>();
    /// <summary>Fields this request does not ask for.</summary>
    public IReadOnlyCollection<string> Without { get; init; } = [];
    /// <summary>Inputs of a part, by the id of the part (the rows of a table, the values shown once).</summary>
    public IReadOnlyDictionary<string, object> Parts { get; init; } = new Dictionary<string, object>();
}

/// <summary>Draws a page of <see cref="ProgramPages"/> for a controller that has its own logic, and reads the post of its form. Who may open the page, what
/// a post does and which headers the answer has stay with the controller, which names the page by a constant, never by a value of the request.</summary>
public sealed class CodePages(IPemsComponentRenderer renderer, ComponentManifestCatalog catalog, IAntiforgery antiforgery, IHttpContextAccessor http,
    ILogger<CodePages> log, TimeProvider? clock = null)
{
    private const string PageView = "~/Views/PageHost/Index.cshtml";

    /// <summary>The posted values of the fields the form declares, as they were typed (nothing else of the post is read); what the form refuses goes into
    /// <paramref name="state"/>. Of a file it is the name; its content is for the controller.</summary>
    /// <param name="without">Fields this request does not ask for.</param>
    public async Task<IReadOnlyDictionary<string, string?>> ReadAsync(string page, IFormCollection post, ModelStateDictionary state,
        IReadOnlyCollection<string>? without = null)
    {
        var payload = JsonNode.Parse((await PageAsync(page)).PayloadJson)!.AsObject();
        var form = Parts(payload).Select(FormOf).OfType<FormDefinition>().First();
        form = form with { Fields = form.Fields.Where(f => without?.Contains(f.Name) != true).ToList() };
        var posted = form.Fields.ToDictionary(f => f.Name, f => (f.Kind == FieldKind.File ? post.Files.GetFile(f.Name)?.FileName : post[f.Name].FirstOrDefault())
            is { Length: > 0 } value ? value : null, StringComparer.Ordinal);
        var checkedForm = FormEngine.Validate(form, posted, new FormRequestContext(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, page, [], null));
        foreach (var (field, error) in checkedForm.Errors) state.AddModelError(field, error.Resolve(CultureInfo.CurrentUICulture));
        foreach (var error in checkedForm.FormErrors) state.AddModelError("", error.Resolve(CultureInfo.CurrentUICulture));
        return posted;
    }

    /// <summary>The answer of <paramref name="controller"/>: the page with the data given and the errors of the model state.</summary>
    public async Task<ViewResult> ShowAsync(Controller controller, string page, CodePageData? data = null)
    {
        data ??= new CodePageData();
        var definition = await PageAsync(page);
        var payload = JsonNode.Parse(definition.PayloadJson)!.AsObject();
        var values = data.Values.ToDictionary(v => v.Key, v => v.Value ?? "", StringComparer.Ordinal);
        foreach (var part in Parts(payload))
        {
            var form = FormOf(part);
            if (part["inputs"] is not JsonObject inputs) part["inputs"] = inputs = new JsonObject();
            if ((string?)part["id"] is { } id && data.Parts.TryGetValue(id, out var given))
                foreach (var (name, value) in JsonSerializer.SerializeToNode(given, PemsJson.Options)!.AsObject()) inputs[name] = AsData(value, values);
            if (form is not null) Fill(inputs, form, data, controller, values);
        }
        var shown = await DrawAsync(definition, payload, values);
        controller.ViewData["Title"] = shown.Title;
        controller.ViewData["Frame"] = (string?)payload["frame"];
        return controller.View(PageView, shown);
    }

    /// <summary>The frame <paramref name="name"/> (card, showcase) around a page: the page <c>frame-{name}</c> with <paramref name="inner"/> in its region
    /// page.</summary>
    public async Task<IHtmlContent> FrameAsync(string name, IHtmlContent inner)
    {
        var definition = await PageAsync("frame-" + name);
        using var written = new StringWriter();
        inner.WriteTo(written, HtmlEncoder.Default);
        var values = new Dictionary<string, string> { ["year"] = (clock ?? TimeProvider.System).GetLocalNow().Year.ToString(CultureInfo.InvariantCulture) };
        var frame = await DrawAsync(definition, JsonNode.Parse(definition.PayloadJson)!.AsObject(), values,
            new Dictionary<string, string> { ["page"] = written.ToString() });
        return new HtmlString(frame.Html);
    }

    private async Task<RenderedPage> DrawAsync(PublishedDefinition definition, JsonObject payload, Dictionary<string, string> values,
        IReadOnlyDictionary<string, string>? drawn = null)
    {
        var culture = CultureInfo.CurrentUICulture;
        var request = new PipelineRequest("page", definition.Key, "core", culture.TwoLetterISOLanguageName, [], null, values);
        var shown = await new PageRenderer(renderer, catalog, new ProgramPages(), antiforgery: antiforgery, http: http)
            .RenderAsync(new ResolvedDefinition(definition, payload), request, culture, drawn: drawn);
        // the part only: the text of a problem may repeat a value
        foreach (var problem in shown.Problems)
            log.LogError("Page {Page} of the program: {Part} was not drawn.", definition.Key, problem.Split(':')[0]);
        return shown;
    }

    private static async Task<PublishedDefinition> PageAsync(string page)
        => await new ProgramPages().GetPublishedAsync("page", page) ?? throw new InvalidOperationException($"The page '{page}' is not one the program shows itself.");

    private static IEnumerable<JsonObject> Parts(JsonObject payload) => payload["regions"]!.AsObject().SelectMany(r => r.Value!.AsArray()).OfType<JsonObject>();

    private static FormDefinition? FormOf(JsonObject part) => (string?)part["component"] == UiKeys.Form
        ? part["inputs"]!["definition"].Deserialize<FormDefinition>(PemsJson.Options) : null;

    private void Fill(JsonObject inputs, FormDefinition form, CodePageData data, Controller controller, Dictionary<string, string> values)
    {
        var fields = form.Fields.Where(f => !data.Without.Contains(f.Name)).ToList();
        var open = fields.Where(f => f.Kind != FieldKind.Password && !f.Secret).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        var refused = controller.ModelState.Where(s => s.Value!.Errors.Count > 0)
            .ToLookup(s => fields.Any(f => f.Name == s.Key), s => (Field: s.Key, s.Value!.Errors));
        var shown = new FormState
        {
            Values = data.Fields.Where(f => f.Value is not null && open.Contains(f.Key)).ToDictionary(f => f.Key, f => f.Value),
            Errors = refused[true].ToDictionary(e => e.Field, e => TranslatableText.Literal(e.Errors[0].ErrorMessage)),
            FormErrors = refused[false].SelectMany(e => e.Errors).Select(e => TranslatableText.Literal(e.ErrorMessage)).ToList()
        };
        var tokens = antiforgery.GetAndStoreTokens(controller.HttpContext);
        var definition = JsonSerializer.SerializeToNode(form with { Fields = fields }, PemsJson.Options)!;
        foreach (var field in definition["fields"]!.AsArray())
            if (data.Options.TryGetValue((string)field!["name"]!, out var options))
                field["options"] = AsData(JsonSerializer.SerializeToNode(options, PemsJson.Options), values);
        inputs["definition"] = definition;
        inputs["state"] = AsData(JsonSerializer.SerializeToNode(shown, PemsJson.Options), values);
        inputs["requestToken"] = tokens.RequestToken;
        inputs["requestTokenName"] = tokens.FormFieldName;
    }

    /// <summary>A given text that looks like a placeholder is passed as a value of its own, so the engine shows it as it was typed.</summary>
    private static JsonNode? AsData(JsonNode? node, Dictionary<string, string> values)
    {
        if (node is JsonObject o) return new JsonObject(o.Select(p => KeyValuePair.Create(p.Key, AsData(p.Value, values))));
        if (node is JsonArray a) return new JsonArray(a.Select(x => AsData(x, values)).ToArray());
        if (Str(node) is not { } v || !v.Contains("{{", StringComparison.Ordinal))
            return node?.DeepClone();
        var name = "given_" + values.Count;
        values[name] = v;
        return "{{params." + name + "}}";
    }
}
