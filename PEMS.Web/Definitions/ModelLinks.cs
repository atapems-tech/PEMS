using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The actions the models and the modules give to the command palette.</summary>
public static class ModelLinks
{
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
            errors.ExpectOnly(action, CatalogInputs.Of("model.palette.action"), here);
            errors.ExpectLink(action, here);
            if (action["permission"] is { } permission
                && !System.Text.RegularExpressions.Regex.IsMatch(Str(permission)
                ?? "", "^[A-Za-z][A-Za-z0-9]*\\.[A-Za-z][A-Za-z0-9]*$")) errors.WrongType($"{here}/permission",
                "permission is Module.Action, the right the page needs; without it every user sees the action.");
        }
    }
}
