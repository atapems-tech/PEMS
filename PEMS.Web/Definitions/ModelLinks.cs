using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 3, model basis, E6): where the page of a record of a document type is, is a part of the model that holds the record. The model's section link
//   "link": { "EngineeringDocument": { "address": "/EngineeringDocuments/Details/{id}" }, "kind:Vendor": [ { "model": "vdr.item", "id": "DocumentId", "when": "VendorId" } ] }
// maps the name of a document type (an entity name, or kind:<DocumentKind> for a document no entity of the product stands for) to one entry or a list of entries { address | model, id, when },
// tried in order (DocumentLinks.Target reads them). The types no model holds yet stay in the documentTargets of the module settings; both are merged, a model's entry first.

/// <summary>The <c>link</c> section of a model and the merge with the module settings' <c>documentTargets</c>.</summary>
public static class ModelLinks
{
    public const string Property = "link";

    /// <summary>The model property of the command palette: a list of at most 20 actions <c>{ url, icon, title, permission }</c> (the shape of the module settings' paletteActions).</summary>
    public const string PaletteProperty = "palette";

    /// <summary>The palette actions of every model (by key) and then of the module settings, in that order.</summary>
    public static async Task<IReadOnlyList<JsonObject>> PaletteAsync(IDefinitionStore store, CancellationToken ct = default)
    {
        var items = new List<JsonObject>();
        foreach (var model in (await store.ListPublishedAsync(SlugKinds.Model, "core", ct)).OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            try { if (JsonNode.Parse(model.PayloadJson) is JsonObject payload && payload[PaletteProperty] is JsonArray list) items.AddRange(list.OfType<JsonObject>()); }
            catch (System.Text.Json.JsonException) { }
        }
        items.AddRange(await ModuleSettings.ListAsync(store, ModuleSettings.PaletteActions, ct));
        return items;
    }

    private static bool Icon(JsonNode? n) => System.Text.RegularExpressions.Regex.IsMatch(KindChecks.Str(n) ?? "", "^bi-[a-z0-9-]{1,40}$");
    private static bool Label(JsonNode? n) => n is JsonObject o && !string.IsNullOrWhiteSpace(KindChecks.Str(o["fa"])) && !string.IsNullOrWhiteSpace(KindChecks.Str(o["en"])) && o.Count == 2;

    /// <summary>Checks a list of palette actions at <paramref name="at"/> (a model's palette and a module's paletteActions are the same shape).</summary>
    public static void ValidatePalette(JsonNode? actions, string at, List<DefinitionFieldError> errors)
    {
        if (actions is null) return;
        if (actions is not JsonArray list || list.Count > 20) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A palette is a list of at most 20 actions: { url, icon, title, permission }.")); return; }
        for (var i = 0; i < list.Count; i++)
        {
            var here = $"{at}/{i}";
            if (list[i] is not JsonObject action) { errors.Add(new(here, "wrong-type", "Def_Err_Type", "An action is { url, icon, title, permission }.")); continue; }
            KindChecks.UnknownProperties(action, here, new HashSet<string>(StringComparer.Ordinal) { "url", "icon", "title", "permission" }, errors);
            if (!Address(action["url"])) errors.Add(new($"{here}/url", "required", "Def_Err_Required", "url is a local address starting with a slash."));
            if (!Icon(action["icon"])) errors.Add(new($"{here}/icon", "required", "Def_Err_Required", "icon is a bootstrap icon name, bi-...."));
            if (!Label(action["title"])) errors.Add(new($"{here}/title", "required", "Def_Err_Required", "title is { fa, en }, both filled."));
            if (action["permission"] is { } permission && !System.Text.RegularExpressions.Regex.IsMatch(KindChecks.Str(permission) ?? "", "^[A-Za-z][A-Za-z0-9]*\\.[A-Za-z][A-Za-z0-9]*$")) errors.Add(new($"{here}/permission", "wrong-type", "Def_Err_Type", "permission is Module.Action, the right the page needs; without it every user sees the action."));
        }
    }

    /// <summary>The entries of every model's <c>link</c> and of the module settings' <c>documentTargets</c>, by document type: models first (by key), then the modules; the first entry of a type wins.</summary>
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
    private static bool Address(JsonNode? n) => KindChecks.Str(n) is { Length: > 0 and <= 300 } url && url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal);

    /// <summary>Checks a map of document types to entries at <paramref name="at"/> (the module settings' documentTargets and a model's link are the same shape).</summary>
    public static void Validate(JsonNode? targets, string at, List<DefinitionFieldError> errors)
    {
        if (targets is null) return;
        if (targets is not JsonObject map || map.Count > 50) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A map of document types: each maps to one entry or a list of entries { address | model, id, when }.")); return; }
        foreach (var (type, value) in map)
        {
            var here = $"{at}/{type}";
            if (!PlainName(type.StartsWith("kind:", StringComparison.Ordinal) ? type[5..] : type)) errors.Add(new(here, "invalid-name", "Def_Err_Key", "A document type is a plain name, or kind:<DocumentKind> for a document no entity of the product stands for."));
            var entries = value is JsonArray array ? array.ToList() : [value];
            if (entries.Count is 0 or > 5) errors.Add(new(here, "wrong-type", "Def_Err_Type", "A document type has 1 to 5 entries."));
            foreach (var entry in entries)
            {
                if (entry is not JsonObject e) { errors.Add(new(here, "wrong-type", "Def_Err_Type", "An entry is { address | model, id, when }.")); continue; }
                KindChecks.UnknownProperties(e, here, new HashSet<string>(StringComparer.Ordinal) { "address", "model", "id", "when" }, errors);
                var hasAddress = e["address"] is not null;
                if (hasAddress == (e["model"] is not null)) errors.Add(new(here, "required", "Def_Err_Required", "An entry names an address or a model, not both."));
                else if (hasAddress && (!Address(e["address"]) || (KindChecks.Str(e["address"]) ?? "").Split("{id}").Length != 2)) errors.Add(new($"{here}/address", "wrong-type", "Def_Err_Type", "An address is local, starts with a slash and holds {id} once."));
                else if (!hasAddress && !System.Text.RegularExpressions.Regex.IsMatch(KindChecks.Str(e["model"]) ?? "", "^[a-z][a-z0-9-]*\\.[a-z][a-z0-9-]*$")) errors.Add(new($"{here}/model", "wrong-type", "Def_Err_Type", "model is module.slug."));
                foreach (var property in new[] { "id", "when" }) if (e[property] is { } named && !PlainName(KindChecks.Str(named))) errors.Add(new($"{here}/{property}", "wrong-type", "Def_Err_Type", $"{property} is a property name of the document."));
            }
        }
    }
}
