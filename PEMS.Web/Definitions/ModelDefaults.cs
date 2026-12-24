using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Localization;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1258 (W2-C of SCRUM-1250, design §3.1a, §3.2, §3.4d): what the engine derives from a model when no definition says otherwise. A model owns every fact about its data (type, size, label,
// required, choices, lookups); from it come the list, detail, create and edit screens, the save, delete and export actions, the option source used by lookups, and the menu entry under its
// module. Every key and address is built from the slugs only, so no engine knows any module. A written Screen definition wins: a screen of the model with purpose list, detail or form arranges
// the derived screen (fields, order, sort, sections, columns), and a screen with its own "page" or "form" replaces it whole. Nothing derived has a row in the store: it is not shipped, exported or
// edited, and a stored definition of the same kind and key always wins.

/// <summary>
/// SCRUM-1258: the text keys of a model (design §3.4d): <c>m</c> the module, <c>m.x</c> the model, <c>m.x.f</c> a field, <c>m.x.f.c</c> a choice of a field. A key found in the text resources
/// (fa and en) wins; otherwise the model's own title is used, then the other language, then the slug.
/// </summary>
public static class ModelTexts
{
    /// <summary>The text of <paramref name="key"/> in both languages: the resource text of each language when <paramref name="lookup"/> has one, else <paramref name="title"/> (a text in fa and en, or one plain text), else the slug.</summary>
    public static JsonObject Text(string key, JsonNode? title, string slug, Func<string, string, string?>? lookup)
    {
        string? Own(string language) => title switch
        {
            JsonObject o => EntityJson.Str(o[language]),
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            _ => null,
        };
        var en = lookup?.Invoke(key, "en") ?? Own("en");
        var fa = lookup?.Invoke(key, "fa") ?? Own("fa");
        return new JsonObject { ["en"] = en ?? fa ?? slug, ["fa"] = fa ?? en ?? slug };
    }

    /// <summary>A text from its JSON form (<c>{ "fa", "en" }</c> or a plain text); null for none or for text that is not JSON.</summary>
    public static JsonNode? Parse(string? titleJson)
    {
        if (string.IsNullOrWhiteSpace(titleJson)) return null;
        try { return JsonNode.Parse(titleJson); }
        catch (JsonException) { return JsonValue.Create(titleJson); }
    }

    /// <summary>The lookup of the text resources: the text of a key in a language, or null when the resources do not hold it.</summary>
    public static Func<string, string, string?> FromLocalizer(IStringLocalizer localizer) => (key, language) =>
    {
        var current = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var text = localizer[key];
            return text.ResourceNotFound || string.IsNullOrWhiteSpace(text.Value) ? null : text.Value;
        }
        catch (CultureNotFoundException) { return null; }
        finally { CultureInfo.CurrentUICulture = current; }
    };
}

/// <summary>One field of a model as the derived screens use it.</summary>
public sealed record ModelFieldInfo(string Slug, string Type, JsonObject Label, JsonObject? Help, bool Required, int? MaxLength, bool Multiline, int Scale, string? Target,
    IReadOnlyList<(string Slug, JsonObject Label)> Choices, decimal? Min, decimal? Max, string? Default)
{
    /// <summary>SCRUM-1263: the formula the engine works the field out with (the form shows it read-only and the save does not write it).</summary>
    public string? Formula { get; init; }

    /// <summary>SCRUM-1260: a total of child rows the engine keeps (the form shows it read-only and the save does not write it).</summary>
    public bool Rollup { get; init; }

    /// <summary>SCRUM-1260: the engine writes the field (a formula or a rollup), never a form.</summary>
    public bool ByEngine => Formula is not null || Rollup;

    /// <summary>
    /// SCRUM-1284: the number pattern of a numbered text field (<see cref="RecordNumbering"/>): the engine gives the number on save when the field is empty, so the derived form shows it read-only and
    /// not required; the save still carries it, so a number a form of its own posts is kept.
    /// </summary>
    public string? Numbering { get; init; }

    /// <summary>SCRUM-1263: the roles that may read the field (null = all who read the model); the form hides it from the others.</summary>
    public IReadOnlyList<string>? ReadRoles { get; init; }

    /// <summary>SCRUM-1263: the roles that may write the field (null = all who write the model); the form shows it read-only to the others.</summary>
    public IReadOnlyList<string>? WriteRoles { get; init; }

    /// <summary>SCRUM-1270: the field's short title (<c>shortTitle</c> of the model, text key <c>m.x.f.short</c>), the header of its list column; null = its title.</summary>
    public JsonObject? ShortLabel { get; init; }

    /// <summary>SCRUM-1302 (E1-A8): a cascading lookup, target field to own field (<see cref="RecordField.Filter"/>); null = not filtered.</summary>
    public IReadOnlyDictionary<string, string>? Filter { get; init; }

    /// <summary>SCRUM-1302 (E1-A9 part a): the property that labels a lookup to a platform entity (<c>entity:Name</c>, <see cref="RecordField.TargetLabel"/>); null otherwise.</summary>
    public string? TargetLabel { get; init; }

    /// <summary>SCRUM-1250 (E6b): the label and choices of the entity are read with the model's read right (<c>"labelWith": "model"</c>).</summary>
    public bool LabelByModel { get; init; }

    /// <summary>SCRUM-1302: the platform entity a lookup points to (<c>entity:Name</c>); null for a lookup to a model.</summary>
    public string? TargetEntity => RecordEntityLookups.EntityName(Target);

    /// <summary>SCRUM-1302 (A13): the format of a text field (<c>html</c>: rich text, <see cref="RecordField.Format"/>) and whether its editor embeds pictures.</summary>
    public string? Format { get; init; }

    /// <inheritdoc cref="Format"/>
    public bool Images { get; init; }

    /// <summary>SCRUM-1302 (A11, A13): a lookup marked <c>tree</c> (<see cref="RecordField.TreeDepth"/>): the parent field of the model's tree.</summary>
    public bool Tree { get; init; }
}

/// <summary>
/// SCRUM-1270: what the forms of a model offer its derived save <c>m.x.save</c>: the field slugs each mode writes (<see cref="Create"/> a new row, <see cref="Edit"/> a saved one; null = no form
/// offers that mode to the save), and where the save goes (<see cref="AfterSave"/>, <c>list</c> or <c>detail</c>; null = detail).
/// </summary>
public sealed record SaveExposure(IReadOnlyList<string>? Create, IReadOnlyList<string>? Edit, string? AfterSave = null);

/// <summary>
/// SCRUM-1270: the modes the form of a model really offers at its new and edit addresses (<c>/m/x/new</c> and <c>/m/x/{id}/edit</c> open the form <c>m.x</c> as it is served: a stored form, a
/// screen's whole form or the derived one), so the new and edit buttons of the derived list and detail lead only where a form answers.
/// </summary>
public sealed record FormOffer(bool Create, bool Edit)
{
    public static readonly FormOffer All = new(true, true), None = new(false, false);

    /// <summary>The modes of a form payload (<see cref="FormModes.Offers"/>); none for no form.</summary>
    public static FormOffer Of(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson)) return None;
        JsonNode? form;
        try { form = JsonNode.Parse(payloadJson); } catch (JsonException) { return None; }
        return form is JsonObject ? new FormOffer(FormModes.Offers(form, FormModes.Create), FormModes.Offers(form, FormModes.Edit)) : None;
    }
}

/// <summary>A published model as the derived screens use it: its slugs, title, fields and the hash that versions everything derived from it.</summary>
public sealed record ModelInfo(string Module, string Slug, JsonObject Title, string? TitleField, IReadOnlyList<ModelFieldInfo> Fields, int Version, string Hash)
{
    public string Key => PEMS.Application.Definitions.Slug.Address(Module, Slug);
    public string Address => "/" + Module + "/" + Slug;

    /// <summary>SCRUM-1302 (G-CE): the verbs (create, edit) the model gives their own permission (<see cref="ModelRights"/>); empty = both are <c>m.x.write</c>.</summary>
    public IReadOnlyList<string> Rights { get; init; } = [];

    /// <summary>SCRUM-1302 (SCRUM-1292): the engine keeps the model (<see cref="ModelSystemTables"/>): no save, delete or form is derived, the screens are read-only.</summary>
    public bool System { get; init; }

    /// <summary>SCRUM-1250 (E6): the verbs any signed-in user may use without a permission (<see cref="ModelOpenAccess"/>): read, create, edit, steps; empty = none.</summary>
    public IReadOnlySet<string> Everyone { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (E6c): the derived verbs the model turns off (<see cref="ModelDerivedOff"/>): create, edit, delete, export, toggle; empty = none.</summary>
    public IReadOnlySet<string> DerivedOff { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (E6): the permission of reading the rows, <c>m.x.read</c>; null when everyone reads (the derived parts then name none).</summary>
    public string? ReadPermission => Everyone.Contains(ModelOpenAccess.Read) ? null : ModelRecords.Permission(Module, Slug, "read");

    /// <summary>SCRUM-1302 (G-CE): the permission of adding a row; SCRUM-1250 (E6): null when everyone adds.</summary>
    public string? CreatePermission => Everyone.Contains(ModelOpenAccess.Create) ? null : ModelRights.Permission(Module, Slug, ModelRights.Create, Rights);

    /// <summary>SCRUM-1302 (G-CE): the permission of changing a row; SCRUM-1250 (E6): null when everyone changes.</summary>
    public string? EditPermission => Everyone.Contains(ModelOpenAccess.Edit) ? null : ModelRights.Permission(Module, Slug, ModelRights.Edit, Rights);

    /// <summary>
    /// SCRUM-1302 (G-CE): the permission of the form and save action that serve both verbs (<see cref="ModelRights.Shared"/>). SCRUM-1250 (E6): null when it opens for everyone (<c>m.x.write</c>
    /// while everyone adds or changes, <c>m.x.read</c> while everyone reads); the save still checks the verb's own permission per row (RecordCreateAction, RecordUpdateAction).
    /// </summary>
    public string? SavePermission
    {
        get
        {
            var shared = ModelRights.Shared(Module, Slug, Rights);
            var opens = Rights.Count == 0 ? Everyone.Contains(ModelOpenAccess.Create) || Everyone.Contains(ModelOpenAccess.Edit) : Everyone.Contains(ModelOpenAccess.Read);
            return opens ? null : shared;
        }
    }

    /// <summary>The model of a published <c>model</c> definition (key <c>m.x</c>); null for a key that is not a slug address. <paramref name="lookup"/> gives the text resources (<see cref="ModelTexts"/>).</summary>
    public static ModelInfo? From(PublishedDefinition model, Func<string, string, string?>? lookup = null)
    {
        if (!RecordSql.IsModelKey(model.Key, out var module, out var slug)) return null;
        JsonObject root;
        try { root = JsonNode.Parse(model.PayloadJson) as JsonObject ?? []; }
        catch (JsonException) { return null; }
        var key = model.Key;
        var fields = new List<ModelFieldInfo>();
        foreach (var field in ModelRecords.Parse(module, slug, root).Fields)
        {
            var node = (root["fields"] as JsonArray ?? []).OfType<JsonObject>().First(f => EntityJson.Str(f["slug"]) == field.Name);
            if (node["derived"] is JsonValue shown && shown.TryGetValue<bool>(out var onPages) && !onPages) continue;   // SCRUM-1080: "derived": false - only the definitions that name the field read it
            var fieldKey = key + "." + field.Name;
            var choices = (field.Choices ?? []).Select(c => (c.Slug, ModelTexts.Text(fieldKey + "." + c.Slug, new JsonObject { ["en"] = c.En, ["fa"] = c.Fa }, c.Slug, lookup))).ToList();
            var help = node["help"] is { } h ? ModelTexts.Text(fieldKey + ".help", h, "", lookup) : null;
            var shortLabel = node["shortTitle"] is { } st ? ModelTexts.Text(fieldKey + ".short", st, field.Name, lookup) : null;   // SCRUM-1270
            var defaultText = field.Default is JsonValue dv && dv.GetValueKind() is not JsonValueKind.Null && EntityJson.Str(dv) is not ("$now" or "$utcnow" or "$user" or RecordValues.EmployeeDefault or RecordValues.GuidDefault)   // SCRUM-1250 (E5): a token, not a value a form shows
                ? (EntityJson.Str(dv) ?? dv.ToJsonString()) : null;
            fields.Add(new ModelFieldInfo(field.Name, field.Type, ModelTexts.Text(fieldKey, node["title"], field.Name, lookup), help, field.Required, field.MaxLength, field.Multiline, field.Scale,
                field.Target, choices, field.Min, field.Max, defaultText) { Formula = field.Compute, Rollup = field.Rollup is not null, Numbering = field.Numbering, ReadRoles = field.ReadRoles?.ToList(), WriteRoles = field.WriteRoles?.ToList(), ShortLabel = shortLabel,
                    Filter = field.Filter, TargetLabel = field.TargetLabel, LabelByModel = field.LabelByModel, Format = field.Format, Images = field.Images, Tree = field.TreeDepth is not null });
        }
        var title = ModelTexts.Text(key, ModelTexts.Parse(model.TitleJson), slug, lookup);
        var titleField = EntityJson.Str(root["titleField"]);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(model.ContentHash + "|" + title.ToJsonString() + "|" + string.Join("|", fields.Select(f => f.Label.ToJsonString() + f.ShortLabel?.ToJsonString() + string.Concat(f.Choices.Select(c => c.Label.ToJsonString())))))))
            .ToLowerInvariant();
        return new ModelInfo(module, slug, title, titleField, fields, model.VersionNumber, hash)
        {
            Rights = ModelRights.Of(root), System = ModelSystemTables.IsSystem(root),   // SCRUM-1302 (G-CE, SCRUM-1292)
            Everyone = ModelOpenAccess.Of(root), DerivedOff = ModelDerivedOff.Of(root),   // SCRUM-1250 (E6, E6c)
        };
    }

    public ModelFieldInfo? Field(string? slug) => Fields.FirstOrDefault(f => f.Slug == slug);
}

/// <summary>
/// The arrangement a Screen definition gives a derived screen (design §3.1a: the screen owns only the arrangement): <c>fields</c> (the field slugs shown, in order; a lookup may be followed,
/// <c>project.code</c> is left to the screen designer), <c>sort</c> (a list's default sort, <c>-slug</c> descending), <c>sections</c> (<c>[ { "slug", "title": { fa, en }, "fields": [...] } ]</c>, form and
/// detail), <c>columns</c> (the form grid). Unknown names are left out. A screen with <c>page</c> or <c>form</c> replaces the derived screen whole. SCRUM-1270: the screen's own texts, in fa and en:
/// <c>newLabel</c> (a list's new button), <c>openLabel</c> (a list's open button in each row), <c>titles</c> (<c>{ "create": { fa, en }, "edit": { fa, en } }</c>, a form's titles), and
/// <c>openIn</c> (<c>dialog</c> or <c>page</c>, where a form opens); the screen's title is the heading of the derived page. Also SCRUM-1270: <c>afterSave</c> (<c>list</c> or <c>detail</c>, where the
/// derived save goes, read from the model's form screen) and <c>buttons</c> (the buttons a derived list offers, of <c>new</c>, <c>export</c>, <c>open</c>, <c>edit</c>, <c>delete</c>). Also SCRUM-1270:
/// <c>modes</c> of a form screen (the modes the derived form and save offer, of <c>create</c> and <c>edit</c>; <c>[]</c>: the model has no derived form and no derived save; a mode left out
/// is set to <c>false</c> in the form, so its address is not found, and a screen's own whole form keeps only the modes named too).
/// </summary>
public sealed record ScreenArrangement(IReadOnlyList<string>? Fields, string? Sort, JsonArray? Sections, int? Columns, JsonObject? Page, JsonObject? Form)
{
    public static readonly ScreenArrangement None = new(null, null, null, null, null, null);

    /// <summary>SCRUM-1270: the new button's label of a list; null for the generic one.</summary>
    public JsonObject? NewLabel { get; init; }

    /// <summary>SCRUM-1270: the open button's label in each row of a list; null for the generic one.</summary>
    public JsonObject? OpenLabel { get; init; }

    /// <summary>SCRUM-1270: a form's titles in create and edit mode (<c>create</c>, <c>edit</c>); null for the generic ones.</summary>
    public JsonObject? Titles { get; init; }

    /// <summary>SCRUM-1270: where a form opens (<c>dialog</c> or <c>page</c>); null for the form's default.</summary>
    public string? OpenIn { get; init; }

    /// <summary>SCRUM-1270: the values <c>openIn</c> takes.</summary>
    public static readonly IReadOnlyList<string> OpenIns = ["dialog", "page"];

    /// <summary>SCRUM-1302 (A13, E2 IB2): the view of the screen (<c>view</c>: cards, board, calendar, tree, org chart, ...; <see cref="ScreenViews"/>); null for none.</summary>
    public JsonObject? View { get; init; }

    /// <summary>SCRUM-1270: where a save of the model's form goes (<c>afterSave</c> of its form screen): <c>list</c> (the list <c>/m/x</c>) or <c>detail</c> (the record <c>/m/x/{id}</c>); null for detail.</summary>
    public string? AfterSave { get; init; }

    /// <summary>SCRUM-1270: the values <c>afterSave</c> takes.</summary>
    public static readonly IReadOnlyList<string> AfterSaves = ["list", "detail"];

    /// <summary>SCRUM-1270: the buttons a derived list offers (<c>buttons</c> of its list screen): <c>new</c> and <c>export</c> above the grid, <c>open</c>, <c>edit</c> and <c>delete</c> in each row; null for all.</summary>
    public IReadOnlyList<string>? Buttons { get; init; }

    /// <summary>SCRUM-1270: the values <c>buttons</c> takes.</summary>
    public static readonly IReadOnlyList<string> ButtonNames = ["new", "export", "open", "edit", "delete", ModelDefaults.ToggleSuffix];   // SCRUM-1302: toggle, the active switch, only when named

    /// <summary>SCRUM-1270: true when the derived list offers <paramref name="button"/>. SCRUM-1302: the active switch (<c>toggle</c>) only when the screen names it.</summary>
    public bool Offers(string button) => Buttons is null ? button != ModelDefaults.ToggleSuffix : Buttons.Contains(button, StringComparer.Ordinal);

    /// <summary>SCRUM-1270: the modes the derived form offers (<c>modes</c> of the model's form screen): <c>create</c>, <c>edit</c>; null for both, empty for none (no derived form, no derived save).</summary>
    public IReadOnlyList<string>? Modes { get; init; }

    /// <summary>SCRUM-1270: the values <c>modes</c> takes.</summary>
    public static readonly IReadOnlyList<string> ModeNames = [FormModes.Create, FormModes.Edit];

    /// <summary>SCRUM-1270: the modes of <c>create</c> and <c>edit</c> that <c>modes</c> leaves out (none without <c>modes</c>).</summary>
    public IReadOnlyList<string> ModesLeftOut => Modes is null ? [] : ModeNames.Where(m => !Modes.Contains(m, StringComparer.Ordinal)).ToList();

    /// <summary>SCRUM-1270: sets each mode <c>modes</c> leaves out to <c>false</c> in <paramref name="form"/> (the form does not offer it, <see cref="FormModes.Offers"/>).</summary>
    public void TurnOffModes(JsonObject form)
    {
        if (ModesLeftOut.Count == 0) return;
        if (form[FormModes.Property] is not JsonObject modes) form[FormModes.Property] = modes = new JsonObject();
        foreach (var mode in ModesLeftOut) modes[mode] = false;
    }

    public static ScreenArrangement From(JsonObject? screen)
    {
        if (screen is null) return None;
        var fields = screen["fields"] is JsonArray list ? list.Select(EntityJson.Str).OfType<string>().ToList() : null;
        var columns = screen["columns"] is JsonValue c && c.TryGetValue<int>(out var n) && n is >= 1 and <= 4 ? n : (int?)null;
        return new ScreenArrangement(fields, EntityJson.Str(screen["sort"]), screen["sections"] as JsonArray, columns, screen["page"] as JsonObject, screen["form"] as JsonObject)
        {
            NewLabel = screen["newLabel"] as JsonObject, OpenLabel = screen["openLabel"] as JsonObject, Titles = screen["titles"] as JsonObject,
            OpenIn = EntityJson.Str(screen["openIn"]) is { } openIn && OpenIns.Contains(openIn) ? openIn : null,
            AfterSave = EntityJson.Str(screen["afterSave"]) is { } afterSave && AfterSaves.Contains(afterSave) ? afterSave : null,
            Buttons = screen["buttons"] is JsonArray buttons ? buttons.Select(EntityJson.Str).OfType<string>().Where(ButtonNames.Contains).ToList() : null,
            Modes = screen["modes"] is JsonArray modes ? modes.Select(EntityJson.Str).OfType<string>().Where(ModeNames.Contains).ToList() : null,
            View = screen["view"] as JsonObject,
        };
    }

    /// <summary>The fields of <paramref name="model"/> in the order of the arrangement (unknown names left out), else all of them.</summary>
    public IReadOnlyList<ModelFieldInfo> Pick(ModelInfo model, Func<ModelFieldInfo, bool>? keep = null)
    {
        var chosen = Fields is null ? model.Fields : Fields.Select(model.Field).OfType<ModelFieldInfo>().ToList();
        return keep is null ? chosen : chosen.Where(keep).ToList();
    }
}

/// <summary>The derived definitions of a model, as payloads. Pure, so it is tested without a database.</summary>
public static class ModelDefaults
{
    public const string DetailSuffix = "_detail";
    public const string OptionsSuffix = "options";
    /// <summary>SCRUM-1302 (E1-A8): the grid source <c>m.x.options-grid</c> a cascading lookup to the model reloads its choices from (<see cref="OptionsGrid"/>).</summary>
    public const string OptionsGridSuffix = "options-grid";
    /// <summary>SCRUM-1302 (A13, E2 IB7): the action <c>m.x.image</c> the editor of a rich-text field with <c>images</c> posts its pictures to (handler <c>editor.image</c>, IB7b).</summary>
    public const string ImageSuffix = "image";
    /// <summary>SCRUM-1302 (A13): the grid source <c>m.x.tree-nodes</c> the tree picker of the model's own tree lookup reads one level at a time (<see cref="TreeNodes"/>).</summary>
    public const string TreeNodesSuffix = "tree-nodes";

    /// <summary>SCRUM-1302: the last slug of a model's active switch <c>m.x.toggle</c> (<see cref="ToggleAction"/>).</summary>
    public const string ToggleSuffix = "toggle";
    /// <summary>SCRUM-1264: the data source <c>m.x.workflow</c> (the record's statuses, transitions and history) and the action <c>m.x.transition</c> of a model with a workflow.</summary>
    public const string WorkflowSuffix = "workflow", TransitionSuffix = "transition";
    public static readonly IReadOnlyList<string> Actions = ["save", "delete", "export"];

    private static JsonObject T(string en, string fa) => new() { ["en"] = en, ["fa"] = fa };
    private static string Lang(JsonObject text, string language) => EntityJson.Str(text[language]) ?? "";

    /// <summary>The label column of a lookup, choice or status field in the grid rows (an underscore never occurs in a slug, so it never meets a field).</summary>
    public static string LabelColumn(string slug) => slug + "_label";

    private static bool HasLabel(ModelFieldInfo f) => f.Type is "lookup" or "choice" or "status" or ModelReferences.Type;

    private static string ColumnType(string type) => type switch
    {
        "number" or "decimal" => "number",
        "date" => "date",
        "datetime" => "datetime",
        "bool" => "bool",
        _ => "text",
    };

    /// <summary>
    /// The grid data source <c>m.x</c>: every field, <c>is-active</c> and <c>created-at</c>, the text fields searched, newest first (or the list screen's sort), and the label of each lookup, choice and
    /// status field. <paramref name="targetTitles"/> gives the title field of each lookup's target model (its id when it has none).
    /// </summary>
    public static JsonObject Grid(ModelInfo model, ScreenArrangement? list = null, IReadOnlyDictionary<string, string?>? targetTitles = null)
    {
        var fields = model.Fields.Select(f => (JsonNode?)f.Slug).Append((JsonNode?)"is-active").Append((JsonNode?)"created-at").ToArray();
        var lookups = new JsonArray();
        foreach (var f in model.Fields.Where(HasLabel))
        {
            var lookup = new JsonObject { ["name"] = LabelColumn(f.Slug), ["field"] = f.Slug };
            // SCRUM-1302 (E1-A9 part a): a lookup to a platform entity is labelled by its targetLabel, read through the catalog with the entity's own read rights (RecordLookups)
            if (f.Type == ModelReferences.Type && f.TargetLabel is { } entityLabel) lookup["label"] = entityLabel;   // SCRUM-1302 (A8): a model target is labelled by its own title field
            if (f.Type == "lookup") lookup["label"] = f.TargetLabel ?? (f.Target is not null && targetTitles?.GetValueOrDefault(f.Target) is { } title ? title : null) ?? "id";
            lookups.Add(lookup);
        }
        var sort = list?.Sort is { } s && model.Field(s.TrimStart('-')) is not null ? s : "-created-at";
        return new JsonObject
        {
            ["kind"] = "grid",
            ["provider"] = "record",
            ["permission"] = model.ReadPermission,
            ["parameters"] = new JsonObject
            {
                ["recordType"] = model.Key,
                ["fields"] = new JsonArray(fields),
                ["search"] = new JsonArray(model.Fields.Where(f => f.Type == "text").Select(f => (JsonNode?)f.Slug).ToArray()),
                ["sort"] = new JsonArray((JsonNode?)sort),
                ["lookups"] = lookups,
            },
        };
    }

    /// <summary>The option source <c>m.x.options</c> used by the lookups to the model: active rows, value the id, label the model's title field.</summary>
    public static JsonObject Options(ModelInfo model)
    {
        var parameters = new JsonObject { ["recordType"] = model.Key };
        if (model.TitleField is { } title) parameters["label"] = title;
        return new JsonObject { ["kind"] = "provider", ["provider"] = "record-options", ["parameters"] = parameters };
    }

    /// <summary>
    /// SCRUM-1302 (E1-A9 part a): the option source <c>m.x.f.options</c> of the lookup <paramref name="field"/> to a platform entity (<c>entity:Name</c>): provider <c>entity-options</c>, value the
    /// entity's key in the catalog, label the field's <c>targetLabel</c>, active rows only when the entity has a readable <c>IsActive</c>. Null when the catalog has no such entity.
    /// </summary>
    /// <param name="owner">SCRUM-1250 (E6b): the model of the field; a field with <c>"labelWith": "model"</c> names it (<c>model</c>, <c>field</c>), so the choices are read with the model's read right.</param>
    public static JsonObject? EntityOptions(ModelFieldInfo field, EntityCatalog catalog, ModelInfo? owner = null)
    {
        if (field.TargetEntity is not { } name || catalog.Get(name) is not { } entity || field.TargetLabel is not { } label) return null;
        var parameters = new JsonObject { ["entity"] = entity.Name, ["value"] = entity.KeyProperty, ["label"] = RecordLookups.WithoutPaths(label) };
        if (entity.Readable.Contains("IsActive")) parameters["active"] = "IsActive";
        if (field.LabelByModel && owner is not null) { parameters[EntityOptionsProvider.ModelParameter] = owner.Key; parameters[EntityOptionsProvider.FieldParameter] = field.Slug; }
        return new JsonObject { ["kind"] = "provider", ["provider"] = "entity-options", ["parameters"] = parameters };
    }

    /// <summary>
    /// SCRUM-1302 (E1-A8): the grid source <c>m.x.options-grid</c> of a model that a cascading lookup points to: its active rows as choices (value the id, label the title field), with the
    /// target fields the lookups filter by (<paramref name="filterFields"/>), so <c>GET /d/m.x.options-grid?f.{field}={value}</c> answers the choices of the chosen value (FormEngine
    /// <c>dependsSource</c>). It reads with <c>m.x.read</c>, as the model's grid.
    /// </summary>
    public static JsonObject OptionsGrid(ModelInfo model, IEnumerable<string> filterFields)
    {
        var label = model.TitleField is { } t && (model.Field(t) is not null || RecordSql.ModelSystemColumns.Contains(t, StringComparer.Ordinal)) ? t : "id";
        var fields = filterFields.Append(label).Where(n => n != "id").Distinct(StringComparer.Ordinal).Select(n => (JsonNode?)n).ToArray();
        var parameters = new JsonObject
        {
            ["recordType"] = model.Key,
            ["fields"] = new JsonArray(fields),
            ["where"] = new JsonObject { ["is-active"] = true },
            ["value"] = "id",
            ["label"] = label,
        };
        if (label != "id") parameters["sort"] = new JsonArray((JsonNode?)label);
        return new JsonObject
        {
            ["kind"] = "grid",
            ["provider"] = "record",
            ["permission"] = model.ReadPermission,
            ["parameters"] = parameters,
        };
    }

    /// <summary>SCRUM-1302 (A13): the parent field of the model's tree, the first lookup of the model to itself marked <c>tree</c>; null when the model has none.</summary>
    public static ModelFieldInfo? TreeParent(ModelInfo model) => model.Fields.FirstOrDefault(f => f.Type == "lookup" && f.Tree && f.Target == model.Key);

    /// <summary>
    /// SCRUM-1302 (A13): the grid source <c>m.x.tree-nodes</c> of a model with a tree (<paramref name="parent"/>, its tree lookup): its active rows one level at a time, as the tree picker
    /// (pems-tree-select) asks them: <c>GET /d/m.x.tree-nodes?parentId=&amp;q=&amp;page=</c> answers <c>items[].value</c> (the id), <c>text</c> (the title field), <c>hasChildren</c> and
    /// <c>hasMore</c> (provider <c>record</c>, parameter <c>nodes</c>). It reads with <c>m.x.read</c> and the model's row access, as the model's grid.
    /// </summary>
    public static JsonObject TreeNodes(ModelInfo model, ModelFieldInfo parent)
    {
        var label = model.TitleField is { } t && (model.Field(t) is not null || RecordSql.ModelSystemColumns.Contains(t, StringComparer.Ordinal)) ? t : "id";
        var fields = new[] { label, parent.Slug }.Where(n => n != "id").Distinct(StringComparer.Ordinal).Select(n => (JsonNode?)n).ToArray();
        var parameters = new JsonObject
        {
            ["recordType"] = model.Key,
            ["fields"] = new JsonArray(fields),
            ["where"] = new JsonObject { ["is-active"] = true },
            ["nodes"] = new JsonObject { ["parent"] = parent.Slug, ["label"] = label },
        };
        if (label != "id") parameters["sort"] = new JsonArray((JsonNode?)label);
        if (model.Field(label) is { Type: "text" }) parameters["search"] = new JsonArray((JsonNode?)label);
        return new JsonObject
        {
            ["kind"] = "grid",
            ["provider"] = "record",
            ["permission"] = model.ReadPermission,
            ["parameters"] = parameters,
        };
    }

    /// <summary>
    /// The list screen <c>/m/x</c>: the grid of the fields (or the arranged ones) with open, edit and delete in every row, the new button and the export. SCRUM-1270: each button carries the
    /// permission of the action it calls (open <c>m.x.read</c>, new and edit <c>m.x.write</c>, delete <c>m.x.delete</c>), so the page engine shows it only to who may use it; new and edit only
    /// while the model's form (<paramref name="form"/>, the modes the form <c>m.x</c> really offers) offers create and edit. Open carries the permission of the detail screen it leads to
    /// (<paramref name="detail"/>: a whole page names its own, else <c>m.x.read</c>).
    /// </summary>
    public static JsonObject ListPage(ModelInfo model, ScreenArrangement? arrangement = null, FormOffer? form = null, ScreenArrangement? detail = null)
    {
        arrangement ??= ScreenArrangement.None;
        form ??= FormOffer.All;
        var read = model.ReadPermission;
        var open = EntityJson.Str(detail?.Page?["permission"]) is { Length: > 0 } detailPermission ? detailPermission : read;
        var columns = new JsonArray();
        foreach (var f in arrangement.Pick(model, f => !f.Multiline))
        {
            var column = new JsonObject { ["key"] = HasLabel(f) ? LabelColumn(f.Slug) : f.Slug, ["header"] = (f.ShortLabel ?? f.Label).DeepClone(), ["type"] = ColumnType(f.Type) };   // SCRUM-1270: the short title
            if (HasLabel(f)) { column["sortable"] = false; column["filterable"] = false; }
            columns.Add(column);
        }
        // SCRUM-1270: the row buttons the list screen offers (buttons), all three by default
        var rowActions = new JsonArray();
        if (arrangement.Offers("open"))
            rowActions.Add(arrangement.OpenLabel is { } openLabel   // SCRUM-1270: the screen's label of the open button
                ? new JsonObject { ["key"] = "open", ["url"] = model.Address + "/{id}", ["method"] = "get", ["label"] = openLabel.DeepClone(), ["permission"] = open }
                : new JsonObject { ["key"] = "open", ["url"] = model.Address + "/{id}", ["method"] = "get", ["permission"] = open });
        if (arrangement.Offers("edit") && form.Edit)
            rowActions.Add(new JsonObject { ["key"] = "edit", ["url"] = model.Address + "/{id}/edit", ["method"] = "get", ["permission"] = model.EditPermission });   // SCRUM-1302 (G-CE)
        if (arrangement.Offers(ToggleSuffix) && !model.System)   // SCRUM-1302: the active switch of a row, when the list screen names it
            rowActions.Add(new JsonObject
            {
                ["key"] = ToggleSuffix, ["url"] = "/a/" + model.Key + "." + ToggleSuffix, ["method"] = "post",
                ["confirm"] = T("Change the status?", "وضعیت تغییر کند؟"), ["permission"] = model.EditPermission,
            });
        if (arrangement.Offers("delete") && !model.System)   // SCRUM-1302 (SCRUM-1292): a system model is read-only
            rowActions.Add(new JsonObject
            {
                ["key"] = "delete", ["url"] = "/a/" + model.Key + ".delete", ["method"] = "post", ["tone"] = "danger",
                ["confirm"] = T($"Delete this {Lang(model.Title, "en")} row?", $"این ردیف «{Lang(model.Title, "fa")}» حذف شود؟"),
                ["permission"] = ModelRecords.Permission(model.Module, model.Slug, "delete"),
            });
        if (rowActions.Count > 0) columns.Add(new JsonObject { ["key"] = "_actions", ["type"] = "actions", ["sortable"] = false, ["filterable"] = false, ["actions"] = rowActions });
        var args = new JsonObject
        {
            ["id"] = model.Key,
            ["url"] = "/d/" + model.Key,
            ["idField"] = "id",
            ["viewsKey"] = model.Key,
            ["columns"] = columns,
        };
        if (arrangement.Offers("new") && form.Create)
        {
            args["newUrl"] = model.Address + "/new";
            args["newLabel"] = arrangement.NewLabel?.DeepClone() ?? PEMS.UI.Abstractions.DefaultTexts.Json(PEMS.UI.Abstractions.DefaultTexts.Text("new"));   // SCRUM-1270: the screen's label of the new button
            args["newPermission"] = model.CreatePermission;   // SCRUM-1270: shown only to who may save; SCRUM-1302 (G-CE): who may add
        }
        if (arrangement.Offers("export")) args["exportUrl"] = "/api" + model.Address + "/export";   // the export needs m.x.read, as the page itself
        return new JsonObject
        {
            ["layout"] = "list-page",
            ["permission"] = read,
            ["template"] = "entity-list",
            ["args"] = args,
        };
    }

    /// <summary>
    /// The detail screen <c>/m/x/{id}</c>: the read-only fields (or the arranged ones) of the row of <c>params.id</c>, with back to the list and edit. SCRUM-1264: with <paramref name="workflow"/> (the
    /// model has a workflow that drives its status) also the workflow of the record: its statuses, the buttons of the transitions the user may take, and the history.
    /// </summary>
    /// <param name="editable">SCRUM-1270: false when the model's form <c>m.x</c> offers no edit (<see cref="FormOffer"/>): then the page has no edit button.</param>
    public static JsonObject DetailPage(ModelInfo model, ScreenArrangement? arrangement = null, bool workflow = false, bool editable = true)
    {
        arrangement ??= ScreenArrangement.None;
        var fields = new JsonArray();
        foreach (var f in arrangement.Pick(model))
        {
            var field = new JsonObject { ["key"] = HasLabel(f) ? LabelColumn(f.Slug) : f.Slug, ["label"] = f.Label.DeepClone(), ["type"] = ColumnType(f.Type) };
            if (f.Multiline) field["wide"] = true;
            fields.Add(field);
        }
        var result = new JsonObject
        {
            ["layout"] = "detail-page",
            ["permission"] = model.ReadPermission,
            ["template"] = "entity-details",
            ["args"] = new JsonObject
            {
                ["id"] = model.Key + "-record",
                ["url"] = "/d/" + model.Key,
                ["idField"] = "id",
                ["fields"] = fields,
                ["backUrl"] = model.Address,
                ["backLabel"] = T("Back to the list", "بازگشت به فهرست"),
                ["editHref"] = model.Address + "/{{params.id|url}}/edit",   // SCRUM-1260: the slug address of the edit screen, /m/x/{id}/edit
                ["editLabel"] = PEMS.UI.Abstractions.DefaultTexts.Json(PEMS.UI.Abstractions.DefaultTexts.RowActionLabel("edit")!),   // SCRUM-1279: the standard texts are in default-texts.json
                ["editPermission"] = model.EditPermission,   // SCRUM-1270: shown only to who may save; SCRUM-1302 (G-CE): who may change
            },
        };
        if (!editable && result["args"] is JsonObject noEdit) { noEdit.Remove("editHref"); noEdit.Remove("editLabel"); noEdit.Remove("editPermission"); }
        if (workflow && result["args"] is JsonObject args)
        {
            args["workflowUrl"] = "/d/" + model.Key + "." + WorkflowSuffix + "?f.id={{params.id|url}}";
            if (!model.DerivedOff.Contains(ModelDerivedOff.Transition)) args["workflowAction"] = "/a/" + model.Key + "." + TransitionSuffix;   // SCRUM-1250: turned off, no step buttons
        }
        return result;
    }

    /// <summary>SCRUM-1264: the data source <c>m.x.workflow</c> of the detail screen: the record's statuses, the transitions the user may take, and its history (<see cref="ModelWorkflowProvider"/>).</summary>
    public static JsonObject WorkflowSource(ModelInfo model) => new()
    {
        ["kind"] = "grid",
        ["provider"] = "model-workflow",
        ["permission"] = model.ReadPermission,
        ["parameters"] = new JsonObject { ["recordType"] = model.Key },
    };

    /// <summary>
    /// SCRUM-1264: the action <c>m.x.transition</c> the transition buttons post to (<c>workflow.transition</c>); it needs the read right, and each transition its own <c>m.x.{transition}</c>.
    /// Back to the page it came from.
    /// </summary>
    public static JsonObject TransitionAction(ModelInfo model) => new()
    {
        ["kind"] = "handler",
        ["handler"] = "workflow.transition",
        ["permission"] = model.ReadPermission,
        ["parameters"] = new JsonObject { ["recordType"] = model.Key },
        ["success"] = T("Step done.", "گام انجام شد."),
    };

    /// <summary>The input of a field in the derived form; null for a field the form does not write (a status belongs to its workflow, a file to an upload action).</summary>
    public static JsonObject? FormField(ModelFieldInfo f) => FormField(f, null);

    /// <summary>The input of a field in the derived form of the model <paramref name="model"/> (<c>m.x</c>; it names the derived options of a lookup to a platform entity).</summary>
    public static JsonObject? FormField(ModelFieldInfo f, string? model)
    {
        if (f.Type is "status") return null;
        var field = new JsonObject { ["name"] = f.Slug, ["label"] = f.Label.DeepClone() };
        switch (f.Type)
        {
            case RecordFiles.FileType:
                // SCRUM-1302 (A13 rest, E2 IB5): the file is stored by the save (file.upload with the field's profile and limit) and the field takes its key; an edit without a file keeps it
                field["kind"] = "file";
                break;
            case ModelReferences.Type:
                // SCRUM-1302 (A8, IB5): the owner comes with the address (?owner=m.x/5 fills the field of the same name) or the loaded row; the save checks that the user may edit it
                field["kind"] = "text";
                field["hidden"] = true;
                field["maxLength"] = ModelReferences.MaxLength;
                break;
            case "text" when RecordHtml.IsHtml(f.Format):
                // SCRUM-1302 (A13, E2 IB7): rich text in the shared editor; pictures go to the model's editor.image action m.x.image (an address /a/{key}) only when images is true
                field["kind"] = "richText";
                if (f.Images && model is not null) field["uploadUrl"] = "/a/" + model + "." + ImageSuffix;
                break;
            case "text":
                field["kind"] = f.Multiline ? "textArea" : "text";   // SCRUM-1270: a multiline text with a size is a text area too (a note of 1000 characters)
                int? maxLength = f.MaxLength ?? (f.Multiline ? null : 200);   // the size of the column (nvarchar(200) when none is given)
                if (maxLength is { } n) field["maxLength"] = n;
                break;
            case "number":
                field["kind"] = "number";
                break;
            case "decimal":
                field["kind"] = "number";
                field["step"] = f.Scale <= 0 ? "1" : "0." + new string('0', Math.Min(f.Scale, 10) - 1) + "1";
                break;
            case "date": field["kind"] = "date"; break;
            case "datetime": field["kind"] = "dateTime"; break;
            case "bool": field["kind"] = "switch"; break;
            case "choice":
                field["kind"] = "select";
                field["options"] = ChoiceOptions(f);
                break;
            case "lookup":
                field["kind"] = "select";
                // SCRUM-1302 (E1-A9 part a): a lookup to a platform entity takes its options from the derived source m.x.<field>.options (entity-options, EntityOptions)
                field["optionsFrom"] = f.TargetEntity is not null ? model + "." + f.Slug + "." + OptionsSuffix : f.Target + "." + OptionsSuffix;
                // SCRUM-1302 (E1-A8): a cascading lookup reloads its choices when its first own field changes (FormEngine dependsOn); the save rule checks every entry
                if (f.Filter is { Count: > 0 } filter)
                {
                    var (targetField, own) = filter.First();
                    field["dependsOn"] = own;
                    field["dependsSource"] = f.Target + "." + OptionsGridSuffix;
                    field["dependsArg"] = targetField;
                }
                // SCRUM-1302 (A13): the model's own tree lookup picks its parent in the tree picker, one level at a time from m.x.tree-nodes (the options still label the chosen value)
                else if (f.Tree && model is not null && f.Target == model)
                    field["tree"] = new JsonObject { ["source"] = "/d/" + model + "." + TreeNodesSuffix };
                break;
            default:   // user
                field["kind"] = "text";
                field["maxLength"] = 256;
                break;
        }
        if (f.Required && !f.ByEngine && f.Numbering is null && f.Type != RecordFiles.FileType) field["required"] = true;   // SCRUM-1284: a numbered field is given on save; SCRUM-1302: a file is required by its upload on create only
        if (f.Min is { } min) field["min"] = min;
        if (f.Max is { } max) field["max"] = max;
        if (f.Help is { } help) field["helpText"] = help.DeepClone();
        else if (f.Numbering is not null) field["helpText"] = T("Given on save", "هنگام ذخیره داده می‌شود");   // SCRUM-1284
        if (f.Default is { } d) field["default"] = d;
        // SCRUM-1263: a formula is the engine's, shown read-only; the field roles hide the field from who may not read it and lock it for who may not write it (the record engine refuses either way)
        if (f.ByEngine || f.Numbering is not null) field["readOnly"] = true;   // SCRUM-1260: a rollup too; SCRUM-1284: a numbered field, given on save
        if (f.ReadRoles is { Count: > 0 } read) field["visible"] = AnyRole(read);
        if (!f.ByEngine && f.Numbering is null && (f.WriteRoles ?? f.ReadRoles) is { Count: > 0 } write) field["readOnlyWhen"] = "not (" + AnyRole(write) + ")";
        return field;
    }

    /// <summary>SCRUM-1258: the options of a choice field, its choices in the model's order (value the slug, label the choice's title in fa and en).</summary>
    public static JsonArray ChoiceOptions(ModelFieldInfo f)
        => new(f.Choices.Select(c => (JsonNode?)new JsonObject { ["value"] = c.Slug, ["label"] = c.Label.DeepClone() }).ToArray());

    /// <summary>
    /// SCRUM-1270 (design §3.1a: the model owns the choices): each field of a written form that names a choice field of <paramref name="model"/> and lists no options of its own lists the
    /// model's choices, so a choice added to the model is offered by every form at once (a value a row already holds stays chosen: the select keeps it).
    /// </summary>
    public static void FillChoices(ModelInfo model, JsonObject form)
    {
        foreach (var field in (form["fields"] as JsonArray ?? []).OfType<JsonObject>())
            if (model.Field(EntityJson.Str(field["name"])) is { Type: "choice" } f && field["options"] is null && field["optionsFrom"] is null)
                field["options"] = ChoiceOptions(f);
    }

    /// <summary>SCRUM-1263: the condition "the user has one of <paramref name="roles"/>" in the expression language (ADR-0015), each role a quoted text.</summary>
    public static string AnyRole(IEnumerable<string> roles)
        => string.Join(" or ", roles.Select(r => "'" + r.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal) + "' in user.roles"));

    /// <summary>
    /// The create and edit form <c>/m/x/new</c>, <c>/m/x/{id}/edit</c>: one form with the two modes, every field the model lets a form write (or the arranged ones), saved by <c>m.x.save</c>.
    /// SCRUM-1270: a mode the form screen's <c>modes</c> leaves out is <c>false</c> (not offered).
    /// </summary>
    public static JsonObject Form(ModelInfo model, ScreenArrangement? arrangement = null, string? id = null)
    {
        arrangement ??= ScreenArrangement.None;
        var fields = new JsonArray(arrangement.Pick(model).Select(f => FormField(f, model.Key)).OfType<JsonObject>().Select(f => (JsonNode?)f).ToArray());
        var shown = fields.OfType<JsonObject>().Select(f => EntityJson.Str(f["name"])).ToHashSet(StringComparer.Ordinal);
        // SCRUM-1302: a cascading lookup whose own field the arrangement leaves out keeps its full list (the save rule still checks it)
        foreach (var cascading in fields.OfType<JsonObject>().Where(c => c["dependsOn"] is not null && !shown.Contains(EntityJson.Str(c["dependsOn"]))))
        {
            cascading.Remove("dependsOn"); cascading.Remove("dependsSource"); cascading.Remove("dependsArg");
        }
        var form = new JsonObject
        {
            ["id"] = id ?? model.Key,
            ["title"] = T($"New {Lang(model.Title, "en")}", $"ثبت {Lang(model.Title, "fa")}"),
            ["permission"] = model.SavePermission,   // SCRUM-1302 (G-CE)
            ["actionKey"] = model.Key + ".save",
            ["columns"] = arrangement.Columns ?? 2,
            ["warnOnLeave"] = true,
            ["cancelUrl"] = model.Address,
            ["fields"] = fields,
            ["modes"] = new JsonObject
            {
                [FormModes.Create] = new JsonObject { ["title"] = T($"New {Lang(model.Title, "en")}", $"ثبت {Lang(model.Title, "fa")}") },
                [FormModes.Edit] = new JsonObject { ["title"] = T($"Edit {Lang(model.Title, "en")}", $"ویرایش {Lang(model.Title, "fa")}") },
            },
        };
        // SCRUM-1270: the screen's titles of the two modes, and where the form opens
        if (arrangement.Titles?["create"] is JsonObject createTitle)
        {
            form["title"] = createTitle.DeepClone();
            ((JsonObject)form["modes"]![FormModes.Create]!)["title"] = createTitle.DeepClone();
        }
        if (arrangement.Titles?["edit"] is JsonObject editTitle) ((JsonObject)form["modes"]![FormModes.Edit]!)["title"] = editTitle.DeepClone();
        if (arrangement.OpenIn is { } openIn) form["openIn"] = openIn;
        if (Sections(arrangement.Sections, shown) is { Count: > 0 } sections) form["sections"] = sections;
        arrangement.TurnOffModes(form);   // SCRUM-1270: a mode the form screen leaves out is not offered (its address is not found)
        return form;
    }

    /// <summary>The sections of an arrangement as form sections (<c>key</c>, <c>title</c>, <c>fields</c>), with the names the form shows only.</summary>
    private static JsonArray? Sections(JsonArray? sections, IReadOnlySet<string?> shown)
    {
        if (sections is null) return null;
        var result = new JsonArray();
        foreach (var s in sections.OfType<JsonObject>())
        {
            var names = (s["fields"] as JsonArray ?? []).Select(EntityJson.Str).Where(n => n is not null && shown.Contains(n)).Select(n => (JsonNode?)n).ToArray();
            if (names.Length == 0 || EntityJson.Str(s["slug"]) is not { } key) continue;
            result.Add(new JsonObject { ["key"] = key, ["title"] = s["title"] is JsonObject t ? t.DeepClone() : T(key, key), ["fields"] = new JsonArray(names) });
        }
        return result;
    }

    /// <summary>SCRUM-1270: a field the derived save may write: one a form can write (not a status or a file) and not the engine's (a formula or a rollup, SCRUM-1263, SCRUM-1260).</summary>
    public static bool Saved(ModelFieldInfo f) => FormField(f) is not null && !f.ByEngine;

    /// <summary>The save action <c>m.x.save</c> of a model with no form screen: every field a form can write, in both modes; then to the record.</summary>
    public static JsonObject SaveAction(ModelInfo model) => SaveAction(model, null)!;

    /// <summary>
    /// The save action <c>m.x.save</c> (<c>record.save</c>: update with an id, else create); then to the record. Without <paramref name="exposure"/> (a model with no form screen: its derived form shows
    /// every field) it writes every field a form can write, in both modes. SCRUM-1270: with it, only the fields the forms of the model offer to <c>m.x.save</c> in each mode: a mode no form
    /// offers is refused (<c>create</c> or <c>update</c> false), a mode's map is the fields its forms show, and <c>afterSave: list</c> goes to the list instead of the record. Null when no form
    /// offers the save in any mode: then the model has no derived save (the API's POST and PUT find none either).
    /// </summary>
    public static JsonObject? SaveAction(ModelInfo model, SaveExposure? exposure)
    {
        static JsonObject Map(IEnumerable<ModelFieldInfo> fields)
        {
            var map = new JsonObject();
            foreach (var f in fields.Where(Saved)) map[f.Slug] = f.Slug;
            return map;
        }
        var parameters = new JsonObject { ["recordType"] = model.Key };
        if (exposure is null) parameters["map"] = Map(model.Fields);
        else
        {
            if (exposure.Create is null && exposure.Edit is null) return null;
            var create = exposure.Create?.Select(model.Field).OfType<ModelFieldInfo>().ToList();
            var edit = exposure.Edit?.Select(model.Field).OfType<ModelFieldInfo>().ToList();
            parameters["map"] = Map(model.Fields.Where(f => create?.Contains(f) == true || edit?.Contains(f) == true));   // both modes' fields (an edit form loads them)
            parameters["create"] = create is null ? (JsonNode)false : new JsonObject { ["map"] = Map(create) };
            parameters["update"] = edit is null ? (JsonNode)false : new JsonObject { ["map"] = Map(edit) };
        }
        return new JsonObject
        {
            ["kind"] = "handler",
            ["handler"] = "record.save",
            ["permission"] = model.SavePermission,   // SCRUM-1302 (G-CE): the handler checks create or edit per row
            ["parameters"] = parameters,
            ["success"] = T($"{Lang(model.Title, "en")} saved.", $"{Lang(model.Title, "fa")} ذخیره شد."),
            ["redirect"] = exposure?.AfterSave == "list" ? model.Address : model.Address + "/{id}",
        };
    }

    /// <summary>The delete action <c>m.x.delete</c> of one row (refused while another row points to it).</summary>
    /// <summary>
    /// SCRUM-1302: the active switch <c>m.x.toggle</c> of one row: <c>record.toggle</c> flips the system column is-active, under the model's edit right (m.x.edit with split rights, else
    /// m.x.write) and the row access, with the same stamps and rollups as any change of the row (RecordWrites writes no history for a change; the flow history is the status moves').
    /// </summary>
    public static JsonObject ToggleAction(ModelInfo model) => new()
    {
        ["kind"] = "handler",
        ["handler"] = "record.toggle",
        ["permission"] = model.EditPermission,
        ["parameters"] = new JsonObject { ["recordType"] = model.Key },
        ["success"] = T("Status changed.", "وضعیت تغییر کرد."),
        ["redirect"] = model.Address,
    };

    public static JsonObject DeleteAction(ModelInfo model) => new()
    {
        ["kind"] = "handler",
        ["handler"] = "record.delete",
        ["permission"] = ModelRecords.Permission(model.Module, model.Slug, "delete"),   // SCRUM-1270: its own permission
        ["parameters"] = new JsonObject { ["recordType"] = model.Key },
        ["success"] = T("Row deleted.", "ردیف حذف شد."),
    };

    /// <summary>The export action <c>m.x.export</c>: the rows of the grid <c>m.x</c> (with the search, sort and filters posted) as an Excel file with the field labels as headers.</summary>
    public static JsonObject ExportAction(ModelInfo model)
    {
        var columns = new JsonArray();
        foreach (var f in model.Fields.Where(f => !f.Multiline))
            columns.Add(new JsonObject { ["field"] = HasLabel(f) ? LabelColumn(f.Slug) : f.Slug, ["header"] = f.Label.DeepClone() });
        return new JsonObject
        {
            ["kind"] = "handler",
            ["handler"] = "file.export",
            ["permission"] = model.ReadPermission,
            ["parameters"] = new JsonObject
            {
                ["dataSource"] = model.Key,
                ["format"] = "xlsx",
                ["fileName"] = model.Module + "-" + model.Slug,
                ["title"] = model.Title.DeepClone(),
                ["columns"] = columns,
            },
        };
    }

    /// <summary>
    /// The menu entries of the modules with models (design §3.2): one section per published module (key <c>m-module</c>, title the module's, order its <c>order</c>) and one link per model to <c>/m/x</c>,
    /// shown to who may read the model (<c>Perm:m.x.read</c>). The definition key is <c>m.menu</c>; a stored menu of that key wins.
    /// </summary>
    public static IReadOnlyList<PublishedDefinition> Menus(IReadOnlyList<PublishedDefinition> modules, IReadOnlyList<ModelInfo> models, ISet<string> stored)
    {
        var result = new List<PublishedDefinition>();
        foreach (var group in models.GroupBy(m => m.Module, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var key = group.Key + ".menu";
            if (stored.Contains(key) || group.Key == Slug.AdminModule) continue;   // the admin module has its own pages
            var module = modules.FirstOrDefault(m => m.Key == group.Key);
            if (module is null) continue;   // a model whose module is not published (or is switched off) has no menu
            JsonObject? payload = null;
            try { payload = JsonNode.Parse(module.PayloadJson) as JsonObject; } catch (JsonException) { }
            var order = payload?["order"] is JsonValue o && o.TryGetValue<int>(out var n) ? Math.Clamp(n, 0, 100000) : 500;
            var sectionKey = group.Key + "-module";   // a model key always has a dot, so the section never meets one
            var section = new JsonObject
            {
                ["key"] = sectionKey, ["kind"] = "section", ["order"] = order,
                ["title"] = ModelTexts.Text(group.Key, ModelTexts.Parse(module.TitleJson), group.Key, null),
                ["rule"] = "Always",
            };
            var items = new JsonArray { section };
            var i = 0;
            foreach (var model in group.OrderBy(m => m.Slug, StringComparer.Ordinal))
                items.Add(new JsonObject
                {
                    ["key"] = model.Key, ["parent"] = sectionKey, ["kind"] = "link", ["order"] = ++i * 10,
                    ["title"] = model.Title.DeepClone(), ["rule"] = "Perm:" + ModelRecords.Permission(model.Module, model.Slug, "read"), ["url"] = model.Address,
                });
            var json = new JsonObject { ["items"] = items }.ToJsonString();
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("derived-menu:" + key + ":" + json))).ToLowerInvariant();
            result.Add(new PublishedDefinition("menu", key, "core", 1, json, hash, module.TitleJson));
        }
        return result;
    }
}

/// <summary>
/// SCRUM-1258: the runtime read side with the definitions derived from the models (<see cref="ModelDefaults"/>); a stored definition of the same kind and key always wins, and everything else is
/// <paramref name="inner"/> as it is. The keys, all built from slugs:
/// <list type="bullet">
/// <item>page <c>m.x</c>: the list (a module screen <c>m.s</c> when <c>m.s</c> is no model); page <c>m.x._detail</c>: the detail; page <c>m.x.s</c>: the screen <c>s</c> of the model;</item>
/// <item>form <c>m.x</c>: create and edit; form <c>m.x.s</c> or <c>m.s</c>: a screen with purpose form;</item>
/// <item>data-source <c>m.x</c>: the grid; data-source <c>m.x.options</c>: the options for lookups;</item>
/// <item>action <c>m.x.save</c>, <c>m.x.delete</c>, <c>m.x.export</c>; SCRUM-1270: as the old engine's rule (<see cref="ActionConventions"/>: a key no screen uses is not derived), delete and
/// export only while a screen offers them (see <c>OfferedAsync</c>), save only for what the forms offer;</item>
/// <item>SCRUM-1264, for a model with a workflow: data-source <c>m.x.workflow</c> and action <c>m.x.transition</c>, and the detail screen shows the workflow.</item>
/// </list>
/// Lists hold the stored definitions only. <paramref name="lookup"/> gives the text resources of the text keys <c>m.x.f</c>. SCRUM-1277: <paramref name="offers"/> holds the index that
/// <c>OfferedAsync</c> reads (<see cref="OfferCache"/>); null for the one the process shares.
/// </summary>
public sealed class DerivedModelStore(IDefinitionStore inner, Func<string, string, string?>? lookup = null, DerivedModelStore.OfferCache? offers = null, EntityCatalog? catalog = null) : IDefinitionStore
{
    private readonly OfferCache _offers = offers ?? OfferCache.Shared;

    /// <summary>SCRUM-1302: the entity catalog the options of a lookup to a platform entity are read from (<paramref name="catalog"/>, else the platform's own, <see cref="EntityCatalog.Default"/>).</summary>
    private static readonly Lazy<EntityCatalog> PlatformCatalog = new(EntityCatalog.Default);
    private EntityCatalog Catalog => catalog ?? PlatformCatalog.Value;

    public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
    {
        var stored = await inner.GetPublishedAsync(kind, key, appKey, ct);
        if (stored is not null || appKey != "core" || kind is not ("page" or "form" or "data-source" or "action") || !key.Contains('.')) return stored;
        try { return await DeriveAsync(kind, key, appKey, ct); }
        catch (JsonException) { return null; }
    }

    public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default) => inner.ListPublishedAsync(kind, appKey, ct);

    /// <summary>
    /// SCRUM-1283: the definitions this store derives for the model <c>m.x</c> besides its screens (a screen <c>m.x.s</c> gives the page or form of the same key): the list the derivation itself
    /// is held to (<c>DeriveAsync</c> derives no other fixed key), so whoever lists a model's addresses reads them here. Whether each one exists depends on the model (a workflow) and its screens.
    /// </summary>
    public static IReadOnlyList<(string Kind, string Key)> DerivedKeys(string modelKey)
        =>
        [
            ("page", modelKey), ("page", modelKey + "." + ModelDefaults.DetailSuffix), ("form", modelKey),
            ("data-source", modelKey), ("data-source", modelKey + "." + ModelDefaults.OptionsSuffix), ("data-source", modelKey + "." + ModelDefaults.WorkflowSuffix),
            ("data-source", modelKey + "." + ModelDefaults.OptionsGridSuffix),   // SCRUM-1302: only while a cascading lookup points to the model
            ("data-source", modelKey + "." + ModelDefaults.TreeNodesSuffix),   // SCRUM-1302 (A13): only while the model has a tree lookup
            ("action", modelKey + "." + ModelDefaults.ImageSuffix),   // SCRUM-1302 (A13): only while a rich-text field takes pictures
            ("action", modelKey + "." + ModelDefaults.ToggleSuffix),   // SCRUM-1302: only while a screen names the active switch
            .. ModelDefaults.Actions.Append(ModelDefaults.TransitionSuffix).Select(verb => ("action", modelKey + "." + verb)),
        ];

    private async Task<PublishedDefinition?> DeriveAsync(string kind, string key, string appKey, CancellationToken ct)
    {
        var parts = key.Split('.');
        // SCRUM-1302 (E1-A9 part a): m.x.f.options, the options of the lookup f of m.x to a platform entity
        if (parts.Length == 4 && kind == "data-source" && parts[3] == ModelDefaults.OptionsSuffix && Slug.IsValid(parts[0]) && Slug.IsValid(parts[1]) && Slug.IsValid(parts[2]))
            return await ModelAsync(parts[0], parts[1], appKey, ct) is { } owner && owner.Field(parts[2]) is { Type: "lookup", TargetEntity: not null } entityLookup
                   && !owner.DerivedOff.Contains(ModelDerivedOff.Read)
                   && ModelDefaults.EntityOptions(entityLookup, Catalog, owner) is { } entityOptions
                ? Make(kind, key, entityOptions, owner, owner.Title)
                : null;
        if (parts.Length is < 2 or > 3 || !Slug.IsValid(parts[0]) || !Slug.IsValid(parts[1])) return null;
        var last = parts.Length == 3 ? parts[2] : null;
        if (last is not null && last != ModelDefaults.DetailSuffix && !Slug.IsValid(last)) return null;

        // a module screen m.s (when m.s is not a model): its own page or form
        var model = await ModelAsync(parts[0], parts[1], appKey, ct);
        if (model is null)
            return parts.Length == 2 && kind is "page" or "form" && await ScreenAsync(key, appKey, ct) is { } moduleScreen ? Whole(kind, key, moduleScreen, null) : null;
        // SCRUM-1302 (A13, E2 IB2): a screen m.x.s with a view gives its rows (data source, provider model-view) and its move (action view.move) at its own key
        if (kind is "data-source" or "action" && last is not null && !DerivedKeys(Slug.Address(parts[0], parts[1])).Contains((kind, key))
            && await ScreenAsync(key, appKey, ct) is { } viewScreen && ScreenArrangement.From(JsonNode.Parse(viewScreen.PayloadJson) as JsonObject).View is { } screenView)
            return (kind == "data-source" ? ScreenViews.Source(model, screenView) : ScreenViews.MoveAction(model, screenView)) is { } viewPart
                ? Make(kind, key, viewPart, model, ModelTexts.Parse(viewScreen.TitleJson) ?? model.Title, viewScreen.ContentHash)
                : null;
        // SCRUM-1283: a fixed key of the model is derived only when DerivedKeys lists it (a screen key m.x.s is a page or form of its own)
        var screenKey = kind is "page" or "form" && last is not null && last != ModelDefaults.DetailSuffix;
        if (!screenKey && !DerivedKeys(Slug.Address(parts[0], parts[1])).Contains((kind, key))) return null;
        if (!screenKey && kind is "page" or "data-source" && model.DerivedOff.Contains(ModelDerivedOff.Read)) return null;   // SCRUM-1086: the model gives its rows only through its own sources

        switch (kind)
        {
            case "data-source" when last is null:
                return Make(kind, key, ModelDefaults.Grid(model, await ArrangementAsync(model, "list", appKey, ct), await TitlesAsync(model, appKey, ct)), model, model.Title);
            case "data-source" when last == ModelDefaults.OptionsSuffix:
                return Make(kind, key, ModelDefaults.Options(model), model, model.Title);
            case "data-source" when last == ModelDefaults.OptionsGridSuffix:   // SCRUM-1302 (E1-A8)
            {
                var filterFields = await FilteredByAsync(model, appKey, ct);
                return filterFields.Count == 0 ? null : Make(kind, key, ModelDefaults.OptionsGrid(model, filterFields), model, model.Title);
            }
            case "data-source" when last == ModelDefaults.TreeNodesSuffix:   // SCRUM-1302 (A13)
                return ModelDefaults.TreeParent(model) is { } treeParent ? Make(kind, key, ModelDefaults.TreeNodes(model, treeParent), model, model.Title) : null;
            case "data-source" when last == ModelDefaults.WorkflowSuffix:   // SCRUM-1264
                return await HasWorkflowAsync(model, appKey, ct) ? Make(kind, key, ModelDefaults.WorkflowSource(model), model, model.Title) : null;
            case "action" when last == ModelDefaults.ImageSuffix:   // SCRUM-1302 (A13, E2 IB7): the pictures of the rich-text editor, under the model's write permission
                return model.Fields.Any(f => RecordHtml.IsHtml(f.Format) && f.Images) ? Make(kind, key, EditorImageAction.Definition(model), model, model.Title) : null;
            case "action" when last == ModelDefaults.TransitionSuffix:   // SCRUM-1264; SCRUM-1250: not served when the model turns it off (derivedOff transition)
                return !model.DerivedOff.Contains(ModelDerivedOff.Transition) && await HasWorkflowAsync(model, appKey, ct) ? Make(kind, key, ModelDefaults.TransitionAction(model), model, model.Title) : null;
            case "action" when last is "save" && model.System:   // SCRUM-1302 (SCRUM-1292): users only read a system model
            case "action" when last is "delete" && model.System:
            case "form" when last is null && model.System:
                return null;
            case "action" when last is "save":   // SCRUM-1270: only the fields and modes the forms of the model offer
            {
                var (exposure, formsHash) = await ExposureAsync(model, appKey, ct);
                exposure = ModelDerivedOff.Apply(model, exposure);   // SCRUM-1250 (E6c): a mode the model turns off is not saved
                return ModelDefaults.SaveAction(model, exposure) is { } save ? Make(kind, key, save, model, model.Title, formsHash) : null;
            }
            case "action" when last == ModelDefaults.ToggleSuffix:   // SCRUM-1302: the active switch, of a model users write, while a list screen names it or a screen calls it
                return !model.System && !model.DerivedOff.Contains(ModelDerivedOff.Toggle) && await ToggleOfferedAsync(model, appKey, ct) ? Make(kind, key, ModelDefaults.ToggleAction(model), model, model.Title) : null;   // SCRUM-1250 (E6c)
            case "action" when last is "delete" or "export" && model.DerivedOff.Contains(last!):   // SCRUM-1250 (E6c): turned off by the model, whatever a screen names
                return null;
            case "action" when last is "delete" or "export":   // SCRUM-1270: only while a screen offers it
                return await OfferedAsync(model, last!, appKey, ct)
                    ? Make(kind, key, last == "delete" ? ModelDefaults.DeleteAction(model) : ModelDefaults.ExportAction(model), model, model.Title)
                    : null;
            case "page" when last is null:
            {
                var (screen, arrangement) = await ScreenOfAsync(model, "list", appKey, ct);
                if (arrangement.Page is not null) return Whole(kind, key, screen!, model);
                var (form, formHash) = await FormOfferAsync(model, appKey, ct);   // SCRUM-1270: new and edit only while the form offers them
                var (detailScreen, detail) = await ScreenOfAsync(model, "detail", appKey, ct);   // SCRUM-1270: open carries the permission of the detail screen
                return Make(kind, key, await WithViewAsync(model, screen?.Key, arrangement, ModelDefaults.ListPage(model, ModelDerivedOff.Apply(model, arrangement), ModelDerivedOff.Apply(model, form), detail), appKey, ct), model, TitleOf(screen) ?? model.Title,
                    screen?.ContentHash + ":" + formHash + ":" + detailScreen?.ContentHash);
            }
            case "page" when last == ModelDefaults.DetailSuffix:
            {
                var (screen, arrangement) = await ScreenOfAsync(model, "detail", appKey, ct);
                if (arrangement.Page is not null) return Whole(kind, key, screen!, model);
                var (form, formHash) = await FormOfferAsync(model, appKey, ct);   // SCRUM-1270: edit only while the form offers it
                form = ModelDerivedOff.Apply(model, form);   // SCRUM-1250 (E6c)
                return Make(kind, key, await WithViewAsync(model, screen?.Key, arrangement, ModelDefaults.DetailPage(model, arrangement, await HasWorkflowAsync(model, appKey, ct), form.Edit), appKey, ct), model, TitleOf(screen) ?? model.Title,
                    screen?.ContentHash + ":" + formHash);
            }
            case "form" when last is null:
            {
                var (screen, arrangement) = await ScreenOfAsync(model, "form", appKey, ct);
                if (arrangement.Form is not null) return Whole(kind, key, screen!, model);
                arrangement = ModelDerivedOff.Apply(model, arrangement);   // SCRUM-1250 (E6c): a mode the model turns off is left out (both: no derived form)
                if (arrangement.Modes is { Count: 0 }) return null;   // SCRUM-1270: the form screen offers no mode: no derived form
                return Make(kind, key, ModelDefaults.Form(model, arrangement), model, TitleOf(screen) ?? model.Title, screen?.ContentHash);
            }
            case "page" or "form" when last is not null && last != ModelDefaults.DetailSuffix:
            {
                // a screen of the model at /m/x/<screen>: its own page or form, else the derived screen of its purpose with its arrangement
                if (await ScreenAsync(key, appKey, ct) is not { } screen) return null;
                var payload = JsonNode.Parse(screen.PayloadJson) as JsonObject;
                var arrangement = ScreenArrangement.From(payload);
                var purpose = EntityJson.Str(payload?["purpose"]);
                if (kind == "page" && arrangement.Page is not null || kind == "form" && arrangement.Form is not null) return Whole(kind, key, screen, model);
                var workflow = kind == "page" && purpose == "detail" && await HasWorkflowAsync(model, appKey, ct);   // SCRUM-1264
                var (form, formHash) = kind == "page" && purpose is "list" or "detail" ? await FormOfferAsync(model, appKey, ct) : (FormOffer.None, (string?)null);   // SCRUM-1270
                var detail = kind == "page" && purpose == "list" ? (await ScreenOfAsync(model, "detail", appKey, ct)).Arrangement : ScreenArrangement.None;
                form = ModelDerivedOff.Apply(model, form);   // SCRUM-1250 (E6c): the verbs the model turns off are offered by no derived screen
                if (kind == "page" && purpose == "list" || kind == "form" && purpose == "form") arrangement = ModelDerivedOff.Apply(model, arrangement);
                var derived = (kind, purpose) switch
                {
                    ("page", "list") => await WithViewAsync(model, key, arrangement, ModelDefaults.ListPage(model, arrangement, form, detail), appKey, ct),
                    ("page", "detail") => await WithViewAsync(model, key, arrangement, ModelDefaults.DetailPage(model, arrangement, workflow, form.Edit), appKey, ct),
                    ("page", "custom") when arrangement.View is { } view => ScreenViews.Page(model, key, view, await FlowAsync(model, appKey, ct), await TitlesAsync(model, appKey, ct)),   // SCRUM-1302 (A13, IB2)
                    ("form", "form") when arrangement.Modes is not { Count: 0 } => ModelDefaults.Form(model, arrangement, key),   // SCRUM-1270: no mode, no form
                    _ => null,
                };
                return derived is null ? null : Make(kind, key, derived, model, ModelTexts.Parse(screen.TitleJson) ?? model.Title, screen.ContentHash + ":" + formHash);
            }
            default:
                return null;
        }
    }

    /// <summary>
    /// SCRUM-1302 (E1-A8): the fields of <paramref name="target"/> that the cascading lookups of the published models filter by (empty when no lookup to it is filtered), in model order.
    /// </summary>
    private async Task<IReadOnlyList<string>> FilteredByAsync(ModelInfo target, string appKey, CancellationToken ct)
    {
        var names = new List<string>();
        foreach (var d in await inner.ListPublishedAsync(SlugKinds.Model, appKey, ct))
        {
            if (!RecordSql.IsModelKey(d.Key, out var m, out var x)) continue;
            foreach (var cascade in ModelRecords.Parse(m, x, d.PayloadJson).Fields.Where(l => l.Type == "lookup" && l.Target == target.Key && l.Filter is not null))
                foreach (var name in cascade.Filter!.Keys)
                    if (target.Field(name) is not null && !names.Contains(name)) names.Add(name);
        }
        return names;
    }

    /// <summary>SCRUM-1270: the title of the written screen that arranges a derived one (its heading, as the menu shows it); null without one.</summary>
    private static JsonNode? TitleOf(PublishedDefinition? screen) => screen is null ? null : ModelTexts.Parse(screen.TitleJson);

    private async Task<ModelInfo?> ModelAsync(string module, string slug, string appKey, CancellationToken ct)
        => await inner.GetPublishedAsync(SlugKinds.Model, Slug.Address(module, slug), appKey, ct) is { } definition ? ModelInfo.From(definition, lookup) : null;

    private Task<PublishedDefinition?> ScreenAsync(string key, string appKey, CancellationToken ct) => inner.GetPublishedAsync(SlugKinds.Screen, key, appKey, ct);

    /// <summary>SCRUM-1264: true when the model has a published redesign workflow <c>m.x</c> that drives a status field of the model (<see cref="ModelFlow"/>).</summary>
    /// <summary>
    /// SCRUM-1302 (A13, E2 IB2): a derived list or detail page with the view of its screen <paramref name="screenKey"/> (<see cref="ScreenViews.Expand"/>: a list's view replaces the grid, a
    /// detail's is added after its parts); the page as it is when the screen has no view.
    /// </summary>
    private async Task<JsonObject> WithViewAsync(ModelInfo model, string? screenKey, ScreenArrangement arrangement, JsonObject page, string appKey, CancellationToken ct)
        => arrangement.View is { } view && screenKey is not null
            ? ScreenViews.Expand(model, screenKey, view, page, await FlowAsync(model, appKey, ct), await TitlesAsync(model, appKey, ct))
            : page;

    /// <summary>SCRUM-1302 (A13): the published workflow of the model (a board on its status shows its statuses); null when it has none.</summary>
    private async Task<ModelFlow?> FlowAsync(ModelInfo model, string appKey, CancellationToken ct)
        => model.Fields.Any(f => f.Type == "status") ? ModelFlow.Parse(model.Key, (await inner.GetPublishedAsync(SlugKinds.Workflow, model.Key, appKey, ct))?.PayloadJson) : null;

    /// <summary>The title field of each lookup's target model (null when it has none), the labels of the grid's lookups.</summary>
    private async Task<Dictionary<string, string?>> TitlesAsync(ModelInfo model, string appKey, CancellationToken ct)
    {
        var titles = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var target in model.Fields.Where(f => f.Type == "lookup" && f.Target is not null && f.TargetEntity is null).Select(f => f.Target!).Distinct(StringComparer.Ordinal))   // SCRUM-1302: an entity is labelled by targetLabel
            titles[target] = RecordSql.IsModelKey(target, out var tm, out var tx) && await ModelAsync(tm, tx, appKey, ct) is { } t ? t.TitleField : null;
        return titles;
    }

    private async Task<bool> HasWorkflowAsync(ModelInfo model, string appKey, CancellationToken ct)
        => model.Fields.Any(f => f.Type == "status")
           && ModelFlow.Parse(model.Key, (await inner.GetPublishedAsync(SlugKinds.Workflow, model.Key, appKey, ct))?.PayloadJson) is not null;

    /// <summary>
    /// SCRUM-1270: the modes the form <c>m.x</c> really offers at <c>/m/x/new</c> and <c>/m/x/{id}/edit</c>: the form as this store serves it (a stored form, a screen's whole form or the derived
    /// one; none when the model has no form), and its hash, which versions the pages whose buttons follow it.
    /// </summary>
    private async Task<(FormOffer Offer, string? Hash)> FormOfferAsync(ModelInfo model, string appKey, CancellationToken ct)
    {
        PublishedDefinition? form;
        try { form = await GetPublishedAsync("form", model.Key, appKey, ct); }
        catch (JsonException) { form = null; }
        return form is null ? (FormOffer.None, "no-form") : (FormOffer.Of(form.PayloadJson), form.ContentHash);
    }

    /// <summary>
    /// SCRUM-1270: whether a screen offers the derived action <c>m.x.{verb}</c> (<c>delete</c> or <c>export</c>), the rule the old engine kept (<see cref="ActionConventions"/>: a key no screen
    /// uses is not derived, so a record type never gains an action it did not offer). A model with no screen of its own offers both, as its derived list does (every button). Otherwise one of:
    /// <list type="bullet">
    /// <item>a derived list of the model that offers the button: <c>/m/x</c> while no list screen arranges it (every button), or a list screen of the model without its own page whose
    /// <c>buttons</c> name it (at <c>/m/x</c> and at its own address), unless a stored page of that key replaces it;</item>
    /// <item>any written screen, stored page or stored form that names the action: <c>/a/m.x.{verb}</c> or <c>"actionKey": "m.x.{verb}"</c>; for the export also its API address
    /// <c>/api/m/x/export</c>.</item>
    /// </list>
    /// The API routes (<c>DELETE /api/m/x/{id}</c>, <c>GET /api/m/x/export</c>) run these actions, so they follow.
    /// </summary>
    /// <summary>SCRUM-1302: whether a screen offers the active switch: a list screen whose <c>buttons</c> name <c>toggle</c>, or a screen, page or form that calls <c>/a/m.x.toggle</c>.</summary>
    private async Task<bool> ToggleOfferedAsync(ModelInfo model, string appKey, CancellationToken ct)
    {
        var index = await OfferIndexAsync(appKey, ct);
        if (index.Faults.TryGetValue(model.Key, out var fault)) throw Unreadable(model.Key, fault);
        return index.Named.Contains(model.Key + "." + ModelDefaults.ToggleSuffix)
            || index.Lists.TryGetValue(model.Key, out var lists) && lists.Any(l => l.Arrangement.Page is null && l.Arrangement.Offers(ModelDefaults.ToggleSuffix));
    }

    /// <summary>
    /// SCRUM-1282: a new exception for each lookup of a model whose screen could not be read, with the stored fault inside (rethrowing the one stored exception would write each request's stack into
    /// it). It is of the fault's base kind, so whoever catches a bad definition by kind catches it as before.
    /// </summary>
    private static Exception Unreadable(string modelKey, Exception fault)
    {
        var message = $"A screen of the model {modelKey} could not be read: {fault.Message}";
        return fault switch
        {
            JsonException => new JsonException(message, fault),
            ArgumentException => new ArgumentException(message, fault),
            FormatException => new FormatException(message, fault),
            _ => new InvalidOperationException(message, fault),
        };
    }

    private async Task<bool> OfferedAsync(ModelInfo model, string verb, string appKey, CancellationToken ct)
    {
        var index = await OfferIndexAsync(appKey, ct);
        if (index.Faults.TryGetValue(model.Key, out var fault)) throw Unreadable(model.Key, fault);   // a screen of the model that could not be read fails the lookup, as it did before the index
        if (!index.Own.Contains(model.Key)) return true;   // no screen of its own: the derived list offers every button (the admin models, a model just added)

        // a derived list that offers the button
        async Task<bool> Served(string pageKey) => await inner.GetPublishedAsync("page", pageKey, appKey, ct) is null;
        var prefix = model.Key + ".";
        if (!index.Lists.TryGetValue(model.Key, out var lists)) { if (await Served(model.Key)) return true; }
        else
        {
            var chosen = lists.OrderBy(l => l.Key == prefix + "list" ? 0 : 1).ThenBy(l => l.Key, StringComparer.Ordinal).First().Key;   // the list at /m/x, as ScreenOfAsync picks it
            foreach (var (listKey, arrangement) in lists)
                if (arrangement.Page is null && arrangement.Offers(verb) && (await Served(listKey) || listKey == chosen && await Served(model.Key))) return true;
        }

        // a screen, page or form that names it: /a/m.x.{verb}, "actionKey": "m.x.{verb}", for the export also /api/m/x/export
        return index.Named.Contains(model.Key + "." + verb) || verb == "export" && index.Exports.Contains(model.Address);
    }

    /// <summary>
    /// SCRUM-1277: what <c>OfferedAsync</c> reads from the written screens, pages and forms, built once per definitions signature (each one's kind, key, hash and size, as
    /// <see cref="ActionConventions"/> keys its index), so a publish rebuilds it:
    /// <list type="bullet">
    /// <item><c>Own</c>: the models <c>m.x</c> with a screen <c>m.x.s</c> of their own; <c>Lists</c>: their list screens (purpose <c>list</c>) with the arrangement, in screen order;
    /// <c>Faults</c>: a model whose screen could not be read (the lookup fails for that model only, as before);</item>
    /// <item><c>Named</c>: every key a screen, page or form names as <c>/a/{key}</c> or <c>"actionKey": "{key}"</c>; <c>Exports</c>: every address <c>/m/x</c> named as <c>/api/m/x/export</c>.</item>
    /// </list>
    /// The patterns are built once and match where the per-model patterns did (a key ends at the first character that is not <c>[a-z0-9._-]</c>; each occurrence is read, overlapping ones too).
    /// </summary>
    internal sealed record OfferIndex(
        string Signature,
        IReadOnlySet<string> Own,
        IReadOnlyDictionary<string, List<(string Key, ScreenArrangement Arrangement)>> Lists,
        IReadOnlyDictionary<string, Exception> Faults,
        IReadOnlySet<string> Named,
        IReadOnlySet<string> Exports)
    {
        private static readonly Regex ActionAddress = new(@"(?<=/a/)[a-z0-9._-]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex ActionKey = new("(?<=\"actionKey\"\\s*:\\s*\")[^\"]*(?=\")", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex ExportAddress = new(@"/api(?=(?<address>/[a-z0-9_-]+/[a-z0-9_-]+)/export(?![a-z0-9._-]))", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static OfferIndex Build(string signature, IReadOnlyList<PublishedDefinition> screens, IReadOnlyList<PublishedDefinition> pages, IReadOnlyList<PublishedDefinition> forms)
        {
            var own = new HashSet<string>(StringComparer.Ordinal);
            var lists = new Dictionary<string, List<(string Key, ScreenArrangement Arrangement)>>(StringComparer.Ordinal);
            var faults = new Dictionary<string, Exception>(StringComparer.Ordinal);
            foreach (var s in screens)
            {
                // the screen m.x.s belongs to the model m.x: its key up to the last dot
                var dot = s.Key.LastIndexOf('.');
                if (dot < 0) continue;
                var modelKey = s.Key[..dot];
                own.Add(modelKey);
                if (faults.ContainsKey(modelKey)) continue;
                try
                {
                    JsonObject? payload;
                    try { payload = JsonNode.Parse(s.PayloadJson) as JsonObject; } catch (JsonException) { continue; }
                    if (payload is null || EntityJson.Str(payload["purpose"]) != "list") continue;
                    if (!lists.TryGetValue(modelKey, out var of)) lists[modelKey] = of = [];
                    of.Add((s.Key, ScreenArrangement.From(payload)));
                }
                catch (Exception e) { faults[modelKey] = e; }
            }

            var named = new HashSet<string>(StringComparer.Ordinal);
            var exports = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in screens.Concat(pages).Concat(forms))
            {
                var json = d.PayloadJson;
                if (json.Contains("/a/", StringComparison.Ordinal))
                    foreach (Match m in ActionAddress.Matches(json)) named.Add(m.Value);
                if (json.Contains("\"actionKey\"", StringComparison.Ordinal))
                    foreach (Match m in ActionKey.Matches(json)) named.Add(m.Value);
                if (json.Contains("/api/", StringComparison.Ordinal))
                    foreach (Match m in ExportAddress.Matches(json)) exports.Add(m.Groups["address"].Value);
            }
            return new OfferIndex(signature, own, lists, faults, named, exports);
        }

        public static string SignatureOf(string appKey, IReadOnlyList<PublishedDefinition> screens, IReadOnlyList<PublishedDefinition> pages, IReadOnlyList<PublishedDefinition> forms)
        {
            var sb = new StringBuilder(appKey);
            foreach (var list in new[] { screens, pages, forms })
            {
                sb.Append('|');
                foreach (var d in list.OrderBy(d => d.Key, StringComparer.Ordinal))
                    sb.Append(d.Key).Append(':').Append(d.ContentHash).Append(':').Append(d.PayloadJson.Length.ToString(CultureInfo.InvariantCulture)).Append(';');
            }
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
        }
    }

    /// <summary>
    /// SCRUM-1277: the last <see cref="OfferIndex"/> and its signature. The process shares one (<see cref="Shared"/>); a test may give its own and read <see cref="Builds"/>.
    /// </summary>
    public sealed class OfferCache
    {
        internal static readonly OfferCache Shared = new();
        private volatile OfferIndex? _index;
        private int _builds;

        /// <summary>How many times the index was built: once per signature while the definitions stay as they are.</summary>
        public int Builds => Volatile.Read(ref _builds);

        internal OfferIndex Get(string signature, Func<OfferIndex> build)
        {
            var index = _index;
            if (index is not null && index.Signature == signature) return index;
            Interlocked.Increment(ref _builds);
            index = build();
            _index = index;
            return index;
        }
    }

    private async Task<OfferIndex> OfferIndexAsync(string appKey, CancellationToken ct)
    {
        var screens = await inner.ListPublishedAsync(SlugKinds.Screen, appKey, ct);
        var pages = await inner.ListPublishedAsync("page", appKey, ct);
        var forms = await inner.ListPublishedAsync("form", appKey, ct);
        var signature = OfferIndex.SignatureOf(appKey, screens, pages, forms);
        return _offers.Get(signature, () => OfferIndex.Build(signature, screens, pages, forms));
    }

    /// <summary>The written screen of the model with <paramref name="purpose"/> (list, detail or form) that wins over the derived one: the screen <c>m.x.{purpose}</c> when it has that purpose, else the first by key.</summary>
    private async Task<(PublishedDefinition? Screen, ScreenArrangement Arrangement)> ScreenOfAsync(ModelInfo model, string purpose, string appKey, CancellationToken ct)
    {
        var prefix = model.Key + ".";
        var candidates = new List<(PublishedDefinition Screen, JsonObject Payload)>();
        foreach (var s in await inner.ListPublishedAsync(SlugKinds.Screen, appKey, ct))
        {
            if (!s.Key.StartsWith(prefix, StringComparison.Ordinal) || s.Key.IndexOf('.', prefix.Length) >= 0) continue;
            JsonObject? payload;
            try { payload = JsonNode.Parse(s.PayloadJson) as JsonObject; } catch (JsonException) { continue; }
            if (payload is not null && EntityJson.Str(payload["purpose"]) == purpose) candidates.Add((s, payload));
        }
        var chosen = candidates.OrderBy(c => c.Screen.Key == prefix + purpose ? 0 : 1).ThenBy(c => c.Screen.Key, StringComparer.Ordinal).FirstOrDefault();
        return chosen.Screen is null ? (null, ScreenArrangement.None) : (chosen.Screen, ScreenArrangement.From(chosen.Payload));
    }

    private async Task<ScreenArrangement> ArrangementAsync(ModelInfo model, string purpose, string appKey, CancellationToken ct) => (await ScreenOfAsync(model, purpose, appKey, ct)).Arrangement;

    /// <summary>
    /// SCRUM-1270: what the forms of the model offer its derived save <c>m.x.save</c>, mode by mode (<see cref="SaveExposure"/>): each written screen of the model that holds a form (a whole
    /// <c>form</c> offers a mode when that mode's <c>actionKey</c> is <c>m.x.save</c>; a screen of purpose form arranges the derived form, which offers both) and each stored form whose
    /// <c>actionKey</c> is <c>m.x.save</c> add the fields they show; while no screen has purpose form the derived form <c>m.x</c> shows every field in both modes. <c>afterSave</c> is the
    /// model's form screen's. Null (every field, both modes, to the record) for a model with no written form; the hash versions the save with the forms it was read from.
    /// </summary>
    private async Task<(SaveExposure? Exposure, string? Hash)> ExposureAsync(ModelInfo model, string appKey, CancellationToken ct)
    {
        var saveKey = model.Key + ".save";
        var prefix = model.Key + ".";
        List<string>? create = null, edit = null;
        var hash = new StringBuilder();
        void Offer(JsonObject form, IReadOnlyList<string>? modes = null)
        {
            foreach (var mode in new[] { FormModes.Create, FormModes.Edit })
            {
                if (modes is not null && !modes.Contains(mode, StringComparer.Ordinal) || !FormModes.Offers(form, mode)) continue;   // SCRUM-1270: a form screen's modes or the form leave a mode out
                if (FormModes.Apply(form, mode) is not JsonObject effective || EntityJson.Str(effective["actionKey"]) != saveKey) continue;   // a form without modes is the same in both
                List<string> names;
                if (mode == FormModes.Create) names = create ??= [];
                else names = edit ??= [];
                foreach (var field in (effective["fields"] as JsonArray ?? []).OfType<JsonObject>())
                    if (EntityJson.Str(field["name"]) is { } name && !names.Contains(name)) names.Add(name);
            }
        }
        var written = false;
        var formScreen = false;
        foreach (var s in await inner.ListPublishedAsync(SlugKinds.Screen, appKey, ct))
        {
            if (!s.Key.StartsWith(prefix, StringComparison.Ordinal) || s.Key.IndexOf('.', prefix.Length) >= 0) continue;
            JsonObject? payload;
            try { payload = JsonNode.Parse(s.PayloadJson) as JsonObject; } catch (JsonException) { continue; }
            if (payload is null) continue;
            var purpose = EntityJson.Str(payload["purpose"]);
            if (payload["form"] is JsonObject whole) Offer(whole, ScreenArrangement.From(payload).Modes);   // SCRUM-1270: the screen's modes hold for its own form too
            else if (purpose == "form") { var arranged = ScreenArrangement.From(payload); Offer(ModelDefaults.Form(model, arranged, s.Key), arranged.Modes); }
            else continue;
            formScreen |= purpose == "form";
            written = true;
            hash.Append(s.Key).Append(':').Append(s.ContentHash).Append(';');
        }
        foreach (var d in await inner.ListPublishedAsync("form", appKey, ct))
        {
            if (!d.PayloadJson.Contains(saveKey, StringComparison.Ordinal)) continue;
            JsonObject? payload;
            try { payload = JsonNode.Parse(d.PayloadJson) as JsonObject; } catch (JsonException) { continue; }
            if (payload is null) continue;
            Offer(payload);
            written = true;
            hash.Append("form ").Append(d.Key).Append(':').Append(d.ContentHash).Append(';');
        }
        if (!written) return (null, null);
        if (!formScreen) Offer(ModelDefaults.Form(model));   // no screen of purpose form: the derived form m.x is at /m/x/new and /m/x/{id}/edit
        var afterSave = (await ScreenOfAsync(model, "form", appKey, ct)).Arrangement.AfterSave;
        return (new SaveExposure(create, edit, afterSave), hash.Append("after:").Append(afterSave).ToString());
    }

    /// <summary>A screen that holds its own page or form: that payload as it is (a model screen reads with <c>m.x.read</c> unless it names its own permission).</summary>
    private static PublishedDefinition? Whole(string kind, string key, PublishedDefinition screen, ModelInfo? model)
    {
        if (JsonNode.Parse(screen.PayloadJson) is not JsonObject root || root[kind == "page" ? "page" : "form"] is not JsonObject whole) return null;
        var payload = (JsonObject)whole.DeepClone();
        if (kind == "form")
        {
            // SCRUM-1270: the screen's modes hold for its own form too: none is no form, a mode left out is not offered
            var arrangement = ScreenArrangement.From(root);
            if (arrangement.Modes is { Count: 0 }) return null;
            if (payload[FormModes.Property] is null or JsonObject) arrangement.TurnOffModes(payload);
        }
        if (kind == "form") payload["id"] ??= key;
        if (kind == "form" && model is not null) ModelDefaults.FillChoices(model, payload);   // SCRUM-1270: a form lists the model's choices
        if (model is not null && payload["permission"] is null)
            payload["permission"] = kind == "page" ? model.ReadPermission : model.SavePermission;   // SCRUM-1302 (G-CE); SCRUM-1250 (E6): none when everyone may (Strip below)
        ModelOpenAccess.Strip(payload);
        var json = payload.ToJsonString();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("screen:" + kind + ":" + key + ":" + screen.ContentHash + ":" + json))).ToLowerInvariant();
        return new PublishedDefinition(kind, key, screen.AppKey, screen.VersionNumber, json, hash, screen.TitleJson);
    }

    private static PublishedDefinition Make(string kind, string key, JsonObject payload, ModelInfo model, JsonNode? title, string? screenHash = null)
    {
        ModelOpenAccess.Strip(payload);   // SCRUM-1250 (E6): a permission that everyone holds is left out, not written as null
        var json = payload.ToJsonString();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("derived-model:" + kind + ":" + key + ":" + model.Hash + ":" + screenHash + ":" + json))).ToLowerInvariant();
        return new PublishedDefinition(kind, key, "core", model.Version, json, hash, title?.ToJsonString());
    }
}
