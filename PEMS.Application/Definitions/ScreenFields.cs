using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// A check of one definition that needs its key and other definitions, which <see cref="IDefinitionKind.Validate"/> does not get (the fields a screen names
/// against its model). The designers, the definition editor's problems and the workbench's validate and publish run the checks of the definition's kind after
/// the kind's own validation.
/// </summary>
public interface IDefinitionKeyedCheck
{
    string Kind { get; }

    Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default);
}

/// <summary>
/// no overlap between a screen and its model. The model owns every fact about the data (type, size, label, help, required, default, rules,
/// choices, lookups, formulas, roles); the screen owns only the arrangement (which fields, their order, sections, tabs, columns, width, sort, filters,
/// component). A screen names a field by its slug and may follow lookups (<c>project.code</c>). <see cref="Validate"/> is the rule without the model (paths are
/// slugs, no model property); <see cref="UnknownAsync"/> checks every path against the model of the screen. A screen that holds a whole <c>page</c> or
/// <c>form</c> replaces the derived screen; what is inside them is not read here.
/// </summary>
public static partial class ScreenFields
{
    /// <summary>The properties that belong to the model; a screen that sets one on itself, a section, a tab or a field is refused.</summary>
    public static readonly IReadOnlyList<string> ModelOwned =
    [
        "type", "label", "shortTitle", "help", "helpText", "required", "requiredWhen", "rule", "rules", "validation", "pattern", "default", "choices",
            "options", "optionsFrom", "optionsSource", "lookup", "target",
        "maxLength", "precision", "scale", "min", "max", "formula", "read", "write",
    ];

    /// <summary>A field object of a screen may not have a title of its own either: its label is the model's.</summary>
    private static readonly string[] FieldOwned = ["title"];

    /// <summary>At most this many lookups are followed in one path (<c>a.b.c.d</c>).</summary>
    public const int MaxHops = 3;

    public static IReadOnlyList<DefinitionFieldError> Validate(JsonObject screen)
    {
        var errors = new List<DefinitionFieldError>();
        Owned(screen, "", ModelOwned, errors);
        foreach (var (pointer, path) in References(screen, errors))
            if (!IsPath(path))
                errors.Add(new(pointer, "field-path", "Def_Err_Type",
                    $"'{path}' is not a field: a screen names a field of its model by slug, or follows lookups with dots (project.code)."));
        if (screen["columns"] is { } columns && !(columns is JsonValue c && c.TryGetValue<int>(out var n) && n is >= 1 and <= 4))
            errors.Add(new("/columns", "wrong-type", "Def_Err_Type", "columns is a whole number from 1 to 4."));
        if (screen["view"] is { } view) ViewShape(view, errors);
        return errors;
    }

    /// <summary>
    /// The paths that are not fields of the model <paramref name="modelKey"/> (<c>m.x</c>): each step a field of the model reached so far (a system column ends
    /// a path), every step but the last a lookup whose <c>target</c> is followed. <paramref name="modelOf"/> gives a model's payload by key (null: it does not
    /// exist).
    /// </summary>
    public static async Task<IReadOnlyList<DefinitionFieldError>> UnknownAsync(JsonObject screen, string modelKey, Func<string, Task<JsonObject?>> modelOf)
    {
        var errors = new List<DefinitionFieldError>();
        var models = new Dictionary<string, JsonObject?>(StringComparer.Ordinal);
        async Task<JsonObject?> Model(string key)
        {
            if (!models.TryGetValue(key, out var payload)) models[key] = payload = await modelOf(key);
            return payload;
        }

        if (await Model(modelKey) is null)
        {
            errors.Add(new("", "unknown-model", "Def_Err_UnknownField",
                $"The model {modelKey} of the screen does not exist, so its fields cannot be checked."));
            return errors;
        }
        foreach (var (pointer, path) in References(screen, null))
        {
            if (!IsPath(path)) continue;   // Validate reports it
            var steps = path.Split('.');
            var at = modelKey;
            for (var i = 0; i < steps.Length; i++)
            {
                var model = await Model(at);
                if (model is null) { errors.Add(new(pointer, "unknown-model", "Def_Err_UnknownField", $"'{path}': the model {at} does not exist.")); break; }
                var last = i == steps.Length - 1;
                if (last && Slug.SystemColumns.Contains(steps[i], StringComparer.Ordinal)) break;
                var field = (model["fields"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(f => Str(f["slug"]) == steps[i]);
                if (field is null)
                    { errors.Add(new(pointer, "unknown-field", "Def_Err_UnknownField",
                        $"'{steps[i]}' is not a field of the model {at}" + (i > 0 ? $" (in '{path}')." : "."))); break; }
                if (field["retired"] is JsonValue r && r.TryGetValue<bool>(out var retired) && retired)
                {
                    errors.Add(new(pointer, "retired-field", "Def_Err_UnknownField",
                        $"The field '{steps[i]}' of the model {at} is retired; a screen no longer shows it."));
                    break;
                }
                if (last) break;
                if (Str(field["type"]) != "lookup" || Str(field["target"]) is not { } target)
                {
                    errors.Add(new(pointer, "not-a-lookup", "Def_Err_UnknownField",
                        $"'{steps[i]}' of the model {at} is not a lookup, so '{path}' cannot go on from it."));
                    break;
                }
                at = target;
            }
        }
        return errors;
    }

    /// <summary>
    /// a field of a screen's whole form that names a choice field of the model (<paramref name="model"/>, its payload) lists no options of
    /// its own, in the form or in a mode: the engine gives it the model's choices, so a choice added to the model is offered at once and the screen never
    /// repeats them.
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> RepeatedChoices(JsonObject screen, JsonObject model)
    {
        var errors = new List<DefinitionFieldError>();
        if (screen["form"] is not JsonObject form) return errors;
        var choices = (model["fields"] as JsonArray ?? []).OfType<JsonObject>().Where(f => Str(f["type"]) == "choice").Select(f => Str(f["slug"]))
            .OfType<string>().ToHashSet(StringComparer.Ordinal);
        if (choices.Count == 0) return errors;
        void Check(JsonObject field, string name, string at)
        {
            foreach (var own in new[] { "options", "optionsFrom", "optionsSource" })
                if (field.ContainsKey(own))
                    errors.Add(new($"{at}/{own}", "model-owned", "Def_Err_Overlap",
                        $"The choices of '{name}' belong to the model: the form lists the model's choices; change them in the model and every form follows."));
        }
        var fields = form["fields"] as JsonArray ?? [];
        for (var i = 0; i < fields.Count; i++)
            if (fields[i] is JsonObject field && Str(field["name"]) is { } name && choices.Contains(name)) Check(field, name, $"/form/fields/{i}");
        foreach (var (mode, patch) in form["modes"] as JsonObject ?? [])
            foreach (var (name, fieldPatch) in (patch as JsonObject)?["fields"] as JsonObject ?? [])   // a mode set to false has no fields
                if (choices.Contains(name) && fieldPatch is JsonObject p) Check(p, name, $"/form/modes/{mode}/fields/{name}");
        return errors;
    }

    /// <summary>The properties of a screen that arrange the fields of its model; a module screen, which has no model, has none of them.</summary>
    public static readonly IReadOnlyList<string> ArrangementKeys = ["fields", "filters", "sort", "sections", "tabs", "columns"];

    /// <summary>
    /// a module screen (<c>m.s</c>, a dashboard or a custom page at <c>/m/s</c>) has no model, so it does not name fields, not even as <c>model.field</c>: the
    /// runtime shows only its whole <c>page</c> or <c>form</c> (whose parts name their own data sources, such as the grid <c>m.x</c>), and an arrangement would
    /// be ignored without a word. So it holds a page or a form and no arrangement. Pure; the slug against the models of the module is checked with the key.
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> ModuleScreen(JsonObject screen)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var name in ArrangementKeys)
            if (screen.ContainsKey(name))
                errors.Add(new($"/{name}", "module-screen-arrangement", "Def_Err_Type",
                    $"A module screen has no model, so it arranges no fields ({name}): it holds a whole page or form, whose parts name their data sources (for "
                        + "example the grid module.model)."));
        if (screen.ContainsKey("view"))   // a view shows the rows of a model
            errors.Add(new("/view", "module-screen-arrangement", "Def_Err_Type",
                "A module screen has no model, so it has no view: a view shows the rows of a model; give the view to a screen of the model "
                    + "(module.model.screen)."));
        if (screen["page"] is not JsonObject && screen["form"] is not JsonObject)
            errors.Add(new("", "module-screen-empty", "Def_Err_Type",
                "A module screen holds a whole page or form (a dashboard); without one there is nothing to show at its address."));
        return errors;
    }

    /// <summary>A slug, or slugs joined by dots with at most <see cref="MaxHops"/> lookups followed.</summary>
    public static bool IsPath(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        var steps = path.Split('.');
        return steps.Length <= MaxHops + 1 && steps.All(Slug.IsValid);
    }

    /// <summary>
    /// Every field a screen names, with its pointer: the entries of <c>fields</c> and <c>filters</c> (a slug path, or an object whose <c>field</c> is one), the
    /// <c>sort</c> (a leading <c>-</c> sorts down), and the same inside <c>sections</c> and <c>tabs</c> (a tab may hold sections). Shape problems go to
    /// <paramref name="errors"/> when it is given.
    /// </summary>
    public static IEnumerable<(string Pointer, string Path)> References(JsonObject screen, List<DefinitionFieldError>? errors)
    {
        var found = new List<(string, string)>();
        Arrangement(screen, "", found, errors);
        if (screen["sort"] is { } sort)
        {
            if (Str(sort) is { Length: > 0 } s) found.Add(("/sort", s.StartsWith('-') ? s[1..] : s));
            else errors?.Add(new("/sort", "wrong-type", "Def_Err_Type", "sort is a field slug (a leading - sorts down)."));
        }
        Groups(screen["sections"], "/sections", found, errors, reported: false);
        if (screen["tabs"] is { } tabs)
        {
            if (tabs is not JsonArray tabList) errors?.Add(new("/tabs", "wrong-type", "Def_Err_Type", "tabs is a list."));
            else
                for (var i = 0; i < tabList.Count; i++)
                    if (tabList[i] is JsonObject tab) Groups(tab["sections"], $"/tabs/{i}/sections", found, errors, reported: false);
            Groups(tabs, "/tabs", found, errors, reported: true);
        }
        if (screen["view"] is JsonObject view) ViewReferences(view, found);   // in the view's own order
        return found;
    }

    private static void Groups(JsonNode? node, string at, List<(string, string)> found, List<DefinitionFieldError>? errors, bool reported)
    {
        if (node is null) return;
        if (node is not JsonArray list) { if (!reported) errors?.Add(new(at, "wrong-type", "Def_Err_Type", at.TrimStart('/') + " is a list.")); return; }
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is not JsonObject group) { errors?.Add(new($"{at}/{i}", "wrong-type", "Def_Err_Type", "A section or a tab is an object.")); continue; }
            if (errors is not null) Owned(group, $"{at}/{i}", ModelOwned, errors);
            Arrangement(group, $"{at}/{i}", found, errors);
        }
    }

    private static void Arrangement(JsonObject owner, string at, List<(string, string)> found, List<DefinitionFieldError>? errors)
    {
        foreach (var name in new[] { "fields", "filters" })
        {
            if (owner[name] is not { } node) continue;
            if (node is not JsonArray list) { errors?.Add(new($"{at}/{name}", "wrong-type", "Def_Err_Type", name + " is a list of field slugs.")); continue; }
            for (var i = 0; i < list.Count; i++)
            {
                var pointer = $"{at}/{name}/{i}";
                switch (list[i])
                {
                    case JsonValue v when Str(v) is { } path:
                        found.Add((pointer, path));
                        break;
                    case JsonObject field when Str(field["field"]) is { } path:
                        found.Add((pointer + "/field", path));
                        if (errors is not null) { Owned(field, pointer, ModelOwned, errors); Owned(field, pointer, FieldOwned, errors); }
                        break;
                    default:
                        errors?.Add(new(pointer, "wrong-type", "Def_Err_Type", "A field of a screen is its slug, or an object whose field is its slug."));
                        break;
                }
            }
        }
    }

    private static void Owned(JsonObject owner, string at, IEnumerable<string> names, List<DefinitionFieldError> errors)
    {
        foreach (var name in names)
            if (owner.ContainsKey(name))
                errors.Add(new($"{at}/{name}", "model-owned", "Def_Err_Overlap",
                    $"{name} belongs to the model: a screen names its fields by slug and only arranges them; change the {name} in the model and every screen "
                        + "follows."));
    }
}
