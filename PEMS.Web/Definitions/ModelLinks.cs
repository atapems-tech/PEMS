using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// where the page of a record of a document type is, is a part of the model that holds the record. The model's section link
//   "link": { "EngineeringDocument": { "address": "/EngineeringDocuments/Details/{id}" }, "kind:Vendor": [ { "model": "vdr.item", "id": "DocumentId", "when":
//   "VendorId" } ] }
// maps the name of a document type (an entity name, or kind:<DocumentKind> for a document no entity of the product stands for) to one entry or a list of
// entries { address | model, id, when }, tried in order (DocumentLinks.Target reads them). The types no model holds yet stay in the documentTargets of the
// module settings; both are merged, a model's entry first.

/// <summary>The <c>link</c> section of a model and the merge with the module settings' <c>documentTargets</c>.</summary>
public static class ModelLinks
{
    public const string Property = "link";

    /// <summary>The model property of the command palette: a list of at most 20 actions <c>{ url, icon, title, permission }</c> (the shape of the module
    /// settings' paletteActions).</summary>
    public const string PaletteProperty = "palette";

    /// <summary>The palette actions of every model (by key) and then of the module settings, in that order.</summary>
    public static async Task<IReadOnlyList<JsonObject>> PaletteAsync(IDefinitionStore store, CancellationToken ct = default)
    {
        var items = new List<JsonObject>();
        foreach (var model in (await store.ListPublishedAsync(SlugKinds.Model, "core", ct)).OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            try { if (JsonNode.Parse(model.PayloadJson) is JsonObject payload
                && payload[PaletteProperty] is JsonArray list) items.AddRange(list.OfType<JsonObject>()); }
            catch (System.Text.Json.JsonException) { }
        }
        items.AddRange(await ModuleSettings.ListAsync(store, ModuleSettings.PaletteActions, ct));
        return items;
    }

    /// <summary>Checks a list of palette actions at <paramref name="at"/> (a model's palette and a module's paletteActions are the same shape).</summary>
    public static void ValidatePalette(JsonNode? actions, string at, List<DefinitionFieldError> errors)
    {
        if (actions is null) return;
        if (actions is not JsonArray list || list.Count > 20)
            { errors.WrongType(at, "A palette is a list of at most 20 actions: { url, icon, title, permission }."); return; }
        foreach (var (action, here) in errors.EachObject(list, at, "An action is { url, icon, title, permission }."))
        {
            KindChecks.UnknownProperties(action, here, CatalogInputs.Of("model.palette.action"), errors);
            errors.ExpectLink(action, here);
            if (action["permission"] is { } permission
                && !System.Text.RegularExpressions.Regex.IsMatch(Str(permission)
                ?? "", "^[A-Za-z][A-Za-z0-9]*\\.[A-Za-z][A-Za-z0-9]*$")) errors.WrongType($"{here}/permission",
                "permission is Module.Action, the right the page needs; without it every user sees the action.");
        }
    }

    /// <summary>The entries of every model's <c>link</c> and of the module settings' <c>documentTargets</c>, by document type: models first (by key), then the
    /// modules; the first entry of a type wins.</summary>
    public static async Task<IReadOnlyDictionary<string, JsonNode>> TargetsAsync(IDefinitionStore store, CancellationToken ct = default)
    {
        var map = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        foreach (var model in (await store.ListPublishedAsync(SlugKinds.Model, "core", ct)).OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            JsonObject? payload;
            try { payload = JsonNode.Parse(model.PayloadJson) as JsonObject; }
            catch (System.Text.Json.JsonException) { continue; }
            if (payload?[Property] is JsonObject link)
                foreach (var (type, value) in link) if (value is not null) map.TryAdd(type, value.DeepClone());
        }
        foreach (var (type, value) in await ModuleSettings.NodesAsync(store, ModuleSettings.DocumentTargets, ct)) map.TryAdd(type, value);
        return map;
    }

    private static bool PlainName(string? name) => System.Text.RegularExpressions.Regex.IsMatch(name ?? "", "^[A-Za-z][A-Za-z0-9]{0,63}$");

    /// <summary>Checks a map of document types to entries at <paramref name="at"/> (the module settings' documentTargets and a model's link are the same
    /// shape).</summary>
    public static void Validate(JsonNode? targets, string at, List<DefinitionFieldError> errors)
    {
        if (targets is null) return;
        if (targets is not JsonObject map || map.Count > 50)
            { errors.WrongType(at, "A map of document types: each maps to one entry or a list of entries { address | model, id, when }."); return; }
        foreach (var (type, value) in map)
        {
            var here = $"{at}/{type}";
            if (!PlainName(type.StartsWith("kind:", StringComparison.Ordinal) ? type[5..] : type))
                errors.InvalidName(here, "A document type is a plain name, or kind:<DocumentKind> for a document no entity of the product stands for.");
            var entries = value is JsonArray array ? array.ToList() : [value];
            if (entries.Count is 0 or > 5) errors.WrongType(here, "A document type has 1 to 5 entries.");
            foreach (var entry in entries)
            {
                if (entry is not JsonObject e) { errors.WrongType(here, "An entry is { address | model, id, when }."); continue; }
                KindChecks.UnknownProperties(e, here, CatalogInputs.Of("module.documentTarget"), errors);
                var hasAddress = e["address"] is not null;
                if (hasAddress == (e["model"] is not null)) errors.Required(here, "An entry names an address or a model, not both.");
                else if (hasAddress && (!IsAddress(e["address"]) || (Str(e["address"]) ?? "").Split("{id}").Length != 2))
                    errors.WrongType($"{here}/address", "An address is local, starts with a slash and holds {id} once.");
                else if (!hasAddress && !System.Text.RegularExpressions.Regex.IsMatch(Str(e["model"]) ?? "", "^[a-z][a-z0-9-]*\\.[a-z][a-z0-9-]*$"))
                    errors.WrongType($"{here}/model", "model is module.slug.");
                foreach (var property in new[] { "id", "when" })
                    if (e[property] is { } named && !PlainName(Str(named)))
                        errors.WrongType($"{here}/{property}", $"{property} is a property name of the document.");
            }
        }
    }
}
