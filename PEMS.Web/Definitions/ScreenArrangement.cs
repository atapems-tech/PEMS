using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The arrangement a Screen definition gives a derived screen. Also <c>modes</c> of a form screen (the modes the derived form and save offer, of
/// <c>create</c> and <c>edit</c>; <c>[]</c>: the model has no derived form and no derived save; a mode left out is set to <c>false</c> in the form, so its
/// address is not found, and a screen's own whole form keeps only the modes named too).</summary>
public sealed record ScreenArrangement(IReadOnlyList<string>? Fields, string? Sort, JsonArray? Sections, int? Columns, JsonObject? Page, JsonObject? Form)
{
    public static readonly ScreenArrangement None = new(null, null, null, null, null, null);

    public JsonObject? NewLabel { get; init; }

    /// <summary>The open button's label in each row of a list; null for the generic one.</summary>
    public JsonObject? OpenLabel { get; init; }

    /// <summary>A form's titles in create and edit mode (<c>create</c>, <c>edit</c>); null for the generic ones.</summary>
    public JsonObject? Titles { get; init; }

    /// <summary>Where a form opens (<c>dialog</c> or <c>page</c>); null for the form's default.</summary>
    public string? OpenIn { get; init; }

    public static readonly IReadOnlyList<string> OpenIns = ["dialog", "page"];

    /// <summary>The view of the screen (<c>view</c>: cards, board, calendar, tree, org chart,...; <see cref="ScreenViews"/>); null for none.</summary>
    public JsonObject? View { get; init; }

    /// <summary>What the screen changes on the derived columns or fields (<c>lines</c>: the slug of a field and the properties that differ, a header or a
    /// width); null for nothing.</summary>
    public JsonObject? Lines { get; init; }

    /// <summary>The derived list, detail page or form <paramref name="made"/> with what <see cref="Lines"/> changes; a column of the text of a field takes the
    /// line of the field.</summary>
    public JsonObject Dress(JsonObject made)
    {
        if (Lines is null) return made;
        var args = made["args"] as JsonObject ?? made;
        foreach (var shown in new[] { args["columns"], args["fields"] }.OfType<JsonArray>().SelectMany(a => a).OfType<JsonObject>())
        {
            var key = Str(shown["key"] ?? shown["name"]);
            if (Lines.FirstOrDefault(l => l.Key == key || ModelDefaults.LabelColumn(l.Key) == key).Value is JsonObject line) ModelFieldLines.Over(shown, line);
        }
        return made;
    }

    /// <summary>Where a save of the model's form goes (<c>afterSave</c> of its form screen): <c>list</c> (the list <c>/m/x</c>) or <c>detail</c> (the record
    /// <c>/m/x/{id}</c>); null for detail.</summary>
    public string? AfterSave { get; init; }

    public static readonly IReadOnlyList<string> AfterSaves = ["list", "detail"];

    /// <summary>The buttons a derived list offers (<c>buttons</c> of its list screen): <c>new</c> and <c>export</c> above the grid, <c>open</c>, <c>edit</c>
    /// and <c>delete</c> in each row; null for all.</summary>
    public IReadOnlyList<string>? Buttons { get; init; }

    // toggle, the active switch, only when named
    public static readonly IReadOnlyList<string> ButtonNames = ["new", "export", "open", "edit", "delete", ModelDefaults.ToggleSuffix];

    public bool Offers(string button) => Buttons is null ? button != ModelDefaults.ToggleSuffix : Buttons.Contains(button, StringComparer.Ordinal);

    /// <summary>The modes the derived form offers (<c>modes</c> of the model's form screen): <c>create</c>, <c>edit</c>; null for both, empty for none (no
    /// derived form, no derived save).</summary>
    public IReadOnlyList<string>? Modes { get; init; }

    public static readonly IReadOnlyList<string> ModeNames = [FormModes.Create, FormModes.Edit];

    /// <summary>The modes of <c>create</c> and <c>edit</c> that <c>modes</c> leaves out (none without <c>modes</c>).</summary>
    public IReadOnlyList<string> ModesLeftOut => Modes is null ? [] : ModeNames.Where(m => !Modes.Contains(m, StringComparer.Ordinal)).ToList();

    /// <summary>Sets each mode <c>modes</c> leaves out to <c>false</c> in <paramref name="form"/> (the form does not offer it,
    /// <see cref="FormModes.Offers"/>).</summary>
    public void TurnOffModes(JsonObject form)
    {
        if (ModesLeftOut.Count == 0) return;
        if (form[FormModes.Property] is not JsonObject modes) form[FormModes.Property] = modes = new JsonObject();
        foreach (var mode in ModesLeftOut) modes[mode] = false;
    }

    public static ScreenArrangement From(JsonObject? screen)
    {
        if (screen is null) return None;
        var fields = screen["fields"] is JsonArray list ? list.Select(Str).OfType<string>().ToList() : null;
        var columns = WholeNumber(screen["columns"]) is { } n and >= 1 and <= 4 ? n : (int?)null;
        return new ScreenArrangement(fields, Str(screen["sort"]), screen["sections"] as JsonArray, columns, screen["page"] as JsonObject,
            screen["form"] as JsonObject)
        {
            NewLabel = screen["newLabel"] as JsonObject, OpenLabel = screen["openLabel"] as JsonObject, Titles = screen["titles"] as JsonObject,
            OpenIn = Str(screen["openIn"]) is { } openIn && OpenIns.Contains(openIn) ? openIn : null,
            AfterSave = Str(screen["afterSave"]) is { } afterSave && AfterSaves.Contains(afterSave) ? afterSave : null,
            Buttons = screen["buttons"] is JsonArray buttons ? buttons.Select(Str).OfType<string>().Where(ButtonNames.Contains).ToList() : null,
            Modes = screen["modes"] is JsonArray modes ? modes.Select(Str).OfType<string>().Where(ModeNames.Contains).ToList() : null,
            View = screen["view"] as JsonObject, Lines = screen["lines"] as JsonObject,
        };
    }

    /// <summary>The fields of <paramref name="model"/> in the order of the arrangement (unknown names left out), else all of them.</summary>
    public IReadOnlyList<ModelFieldInfo> Pick(ModelInfo model, Func<ModelFieldInfo, bool>? keep = null, bool system = false)
    {
        var chosen = Fields is null ? model.Fields
            : Fields.Select(n => model.Field(n) ?? (system ? ModelInfo.SystemField(n) : null)).OfType<ModelFieldInfo>().ToList();
        return keep is null ? chosen : chosen.Where(keep).ToList();
    }
}

/// <summary>What the forms of a model offer its derived save <c>m.x.save</c>.</summary>
public sealed record SaveExposure(IReadOnlyList<string>? Create, IReadOnlyList<string>? Edit, string? AfterSave = null);

/// <summary>The modes the form of a model really offers at its new and edit addresses (<c>/m/x/new</c> and <c>/m/x/{id}/edit</c> open the form <c>m.x</c> as it
/// is served: a stored form, a screen's whole form or the derived one), so the new and edit buttons of the derived list and detail lead only where a form
/// answers.</summary>
public sealed record FormOffer(bool Create, bool Edit)
{
    public static readonly FormOffer All = new(true, true), None = new(false, false);

    public static FormOffer Of(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson)) return None;
        JsonNode? form;
        try { form = JsonNode.Parse(payloadJson); } catch (JsonException) { return None; }
        return form is JsonObject ? new FormOffer(FormModes.Offers(form, FormModes.Create), FormModes.Offers(form, FormModes.Edit)) : None;
    }
}
