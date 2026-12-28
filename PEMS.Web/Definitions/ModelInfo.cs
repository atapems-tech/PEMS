using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Localization;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The text keys of a model: <c>m</c> the module, <c>m.x</c> the model, <c>m.x.f</c> a field, <c>m.x.f.c</c> a choice of a field. A key found in the
/// text resources (fa and en) wins; otherwise the model's own title is used, then the other language, then the slug.</summary>
public static class ModelTexts
{
    /// <summary>The text of <paramref name="key"/> in both languages: the resource text of each language when <paramref name="lookup"/> has one, else
    /// <paramref name="title"/> (a text in fa and en, or one plain text), else the slug.</summary>
    public static JsonObject Text(string key, JsonNode? title, string slug, Func<string, string, string?>? lookup)
    {
        string? Own(string language) => title switch
        {
            JsonObject o => Str(o[language]),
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
public sealed record ModelFieldInfo(string Slug, string Type, JsonObject Label, JsonObject? Help, bool Required, int? MaxLength, bool Multiline, int Scale,
    string? Target,
    IReadOnlyList<(string Value, JsonObject Label)> Choices, decimal? Min, decimal? Max, string? Default)
{
    /// <summary>The formula the engine works the field out with (the form shows it read-only and the save does not write it).</summary>
    public string? Formula { get; init; }

    /// <summary>The choices of a text field are offered beside its box, and a new word is typed (<c>newValues</c>, or <see cref="Used"/>).</summary>
    public bool NewValues { get; init; }

    /// <summary>The choices are the words the rows hold today (<c>"choices": "used"</c>).</summary>
    public bool Used { get; init; }

    /// <summary>A total of child rows the engine keeps (the form shows it read-only and the save does not write it).</summary>
    public bool Rollup { get; init; }

    /// <summary>The engine writes the field (a formula or a rollup), never a form.</summary>
    public bool ByEngine => Formula is not null || Rollup;

    /// <summary>The number pattern of a numbered text field (<see cref="RecordNumbering"/>): the engine gives the number on save when the field is empty, so
    /// the derived form shows it read-only and not required.</summary>
    public string? Numbering { get; init; }

    /// <summary>The roles that may read the field (null = all who read the model); the form hides it from the others.</summary>
    public IReadOnlyList<string>? ReadRoles { get; init; }

    /// <summary>The roles that may write the field (null = all who write the model); the form shows it read-only to the others.</summary>
    public IReadOnlyList<string>? WriteRoles { get; init; }

    /// <summary>The field's short title (<c>shortTitle</c> of the model, text key <c>m.x.f.short</c>), the header of its list column; null = its
    /// title.</summary>
    public JsonObject? ShortLabel { get; init; }

    /// <summary>A cascading lookup, target field to own field (<see cref="RecordField.Filter"/>); null = not filtered.</summary>
    public IReadOnlyDictionary<string, string>? Filter { get; init; }

    /// <summary>The field or template that labels the row a lookup points to (<see cref="RecordField.TargetLabel"/>); null: the title of its model.</summary>
    public string? TargetLabel { get; init; }

    /// <summary>The value list of a choice field without choices of its own (<see cref="RecordField.List"/>).</summary>
    public string? List { get; init; }

    /// <summary>The label and choices of the target are read with the model's read right (<c>"labelWith": "model"</c>).</summary>
    public bool LabelByModel { get; init; }

    /// <summary>The format of a text field (<c>html</c>: rich text, <see cref="RecordField.Format"/>) and whether its editor embeds pictures.</summary>
    public string? Format { get; init; }

    /// <summary>A lookup marked <c>tree</c> (<see cref="RecordField.TreeDepth"/>): the parent field of the model's tree.</summary>
    public bool Tree { get; init; }
}

/// <summary>A published model as the derived screens use it: its slugs, title, fields and the hash that versions everything derived from it.</summary>
public sealed record ModelInfo(string Module, string Slug, JsonObject Title, string? TitleField, IReadOnlyList<ModelFieldInfo> Fields, int Version, string Hash)
{
    public string Key => PEMS.Application.Definitions.Slug.Address(Module, Slug);
    public string Address => "/" + Module + "/" + Slug;

    /// <summary>Where the list, form and record of the model stand.</summary>
    public ModelPlaces Places => ModelPlaces.AtModel(Key);

    /// <summary>The module that holds the model's definition (<see cref="PublishedDefinition.Module"/>); the module of the address is the start of its
    /// key.</summary>
    public string? HeldBy { get; init; }

    /// <summary>What <c>m.x.options</c> says besides the model: <c>value</c>, <c>label</c> and <c>order</c>.</summary>
    public JsonObject? Options { get; init; }

    /// <summary>A system column a list or a detail page may show (is-active, created-at, updated-at) as a field of the page; null for any other name.</summary>
    public static ModelFieldInfo? SystemField(string name)
        => PEMS.Application.Definitions.Slug.IsValid(name) && ModelFieldLines.SystemColumns.TryGetValue(name, out var c)
            ? new(name, c.Type, ModelFieldLines.Text(c.Fa, c.En), null, false, null, false, 0, null, [], null, null, null) : null;

    /// <summary>The verbs (create, edit) the model gives their own permission (<see cref="ModelRights"/>); empty = both are <c>m.x.write</c>.</summary>
    public IReadOnlyList<string> Rights { get; init; } = [];

    /// <summary>The permission the model names for each verb (<see cref="ModelRights.NamedOf"/>); empty = its own.</summary>
    public IReadOnlyDictionary<string, string> NamedPermissions { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The engine keeps the model (<see cref="ModelSystemTables"/>): no save, delete or form is derived, the screens are read-only.</summary>
    public bool System { get; init; }

    /// <summary>The verbs any signed-in user may use without a permission (<see cref="ModelOpenAccess"/>): read, create, edit, steps; empty = none.</summary>
    public IReadOnlySet<string> Everyone { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The derived verbs the model turns off (<see cref="ModelDerivedOff"/>): create, edit, delete, export, toggle; empty = none.</summary>
    public IReadOnlySet<string> DerivedOff { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The permission of reading the rows, <c>m.x.read</c>; null when everyone reads (the derived parts then name none).</summary>
    public string? ReadPermission => Everyone.Contains(ModelOpenAccess.Read) ? null : Permission(ModelOpenAccess.Read);

    /// <summary>The permission of adding a row; Null when everyone adds.</summary>
    public string? CreatePermission => Everyone.Contains(ModelOpenAccess.Create) ? null : Permission(ModelRights.Create);

    /// <summary>The permission of changing a row; Null when everyone changes.</summary>
    public string? EditPermission => Everyone.Contains(ModelOpenAccess.Edit) ? null : Permission(ModelRights.Edit);

    public string DeletePermission => Permission("delete");

    private string Permission(string verb) => ModelRights.Permission(Module, Slug, verb, Rights, NamedPermissions);

    /// <summary>The permission of the form and save action that serve both verbs (<see cref="ModelRights.Shared"/>).</summary>
    public string? SavePermission
    {
        get
        {
            var shared = ModelRights.Shared(Module, Slug, Rights, NamedPermissions);
            var opens = shared == Permission(ModelOpenAccess.Read) ? Everyone.Contains(ModelOpenAccess.Read) : Everyone.Contains(ModelOpenAccess.Create)
                || Everyone.Contains(ModelOpenAccess.Edit);
            return opens ? null : shared;
        }
    }

    /// <summary>The model of a published <c>model</c> definition (key <c>m.x</c>); null for a key that is not a slug address.</summary>
    public static ModelInfo? From(PublishedDefinition model, Func<string, string, string?>? lookup = null)
    {
        if (!RecordSql.IsModelKey(model.Key, out var module, out var slug)) return null;
        JsonObject root;
        try { root = JsonNode.Parse(model.PayloadJson) as JsonObject ?? []; }
        catch (JsonException) { return null; }
        var key = model.Key;
        var fields = new List<ModelFieldInfo>();
        var nodes = Objects(root["fields"]).ToLookup(f => Str(f["slug"]));
        foreach (var field in ModelRecords.Parse(module, slug, root).Fields)
        {
            var node = nodes[field.Name].First();
            // "derived": false - only the definitions that name the field read it
            if (Off(node["derived"])) continue;
            var fieldKey = key + "." + field.Name;
            var choices = (field.Choices ?? [])
                .Select(c => (c.Value, ModelTexts.Text(fieldKey + "." + c.Slug, new JsonObject { ["en"] = c.En, ["fa"] = c.Fa }, c.Slug, lookup))).ToList();
            var help = node["help"] is { } h ? ModelTexts.Text(fieldKey + ".help", h, "", lookup) : null;
            var shortLabel = node["shortTitle"] is { } st ? ModelTexts.Text(fieldKey + ".short", st, field.Name, lookup) : null;
            fields.Add(new ModelFieldInfo(field.Name, field.Type, ModelTexts.Text(fieldKey, node["title"], field.Name, lookup), help, field.Required,
                field.MaxLength, field.Multiline, field.Scale,
                field.Target, choices, field.Min, field.Max, DefaultText(field.Default))
            {
                Formula = field.Compute, Rollup = field.Rollup is not null, Numbering = field.Numbering, ReadRoles = field.ReadRoles?.ToList(),
                    WriteRoles = field.WriteRoles?.ToList(),
                ShortLabel = shortLabel, Filter = field.Filter, TargetLabel = field.TargetLabel, List = field.List, LabelByModel = field.LabelByModel,
                Format = field.Format, NewValues = On(node["newValues"]), Used = Str(node["choices"]) == BorrowedModelParts.Used,
                Tree = field.TreeDepth is not null,
            });
        }
        var title = ModelTexts.Text(key, ModelTexts.Parse(model.TitleJson), slug, lookup);
        var titleField = Str(root["titleField"]);
        var labels = fields.Select(f => f.Label.ToJsonString() + f.ShortLabel?.ToJsonString() + string.Concat(f.Choices.Select(c => c.Label.ToJsonString())));
        var hash = HashOf(model.ContentHash + "|" + title.ToJsonString() + "|" + string.Join("|", labels));
        return new ModelInfo(module, slug, title, titleField, fields, model.VersionNumber, hash)
        {
            HeldBy = model.Module, Options = root["options"] as JsonObject, Rights = ModelRights.Of(root), NamedPermissions = ModelRights.NamedOf(root),
            System = ModelSystemTables.IsSystem(root),
            Everyone = ModelOpenAccess.Of(root), DerivedOff = ModelDerivedOff.Of(root),
        };
    }

    private static string? DefaultText(JsonNode? value)
        => value is not JsonValue given || given.GetValueKind() is JsonValueKind.Null
            || Str(given) is "$now" or "$utcnow" or "$user" or RecordValues.EmployeeDefault or RecordValues.GuidDefault
            ? null : AsText(given)!;

    internal static string HashOf(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    public ModelFieldInfo? Field(string? slug) => Fields.FirstOrDefault(f => f.Slug == slug);
}
