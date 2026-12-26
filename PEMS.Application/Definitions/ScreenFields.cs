using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// A check of one definition that needs its key and other definitions, which <see cref="IDefinitionKind.Validate"/> does not get (SCRUM-1259: the fields a screen names against its model).
/// The designers, the definition editor's problems and the workbench's validate and publish run the checks of the definition's kind after the kind's own validation.
/// </summary>
public interface IDefinitionKeyedCheck
{
    string Kind { get; }

    Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default);
}

/// <summary>
/// SCRUM-1259 (W2-B of SCRUM-1250, design §3.1a): no overlap between a screen and its model. The model owns every fact about the data (type, size, label, help, required, default, rules,
/// choices, lookups, formulas, roles); the screen owns only the arrangement (which fields, their order, sections, tabs, columns, width, sort, filters, component). A screen names a field by
/// its slug and may follow lookups (<c>project.code</c>). <see cref="Validate"/> is the rule without the model (paths are slugs, no model property); <see cref="UnknownAsync"/> checks every
/// path against the model of the screen. A screen that holds a whole <c>page</c> or <c>form</c> replaces the derived screen; what is inside them is not read here.
/// </summary>
public static class ScreenFields
{
    /// <summary>The properties that belong to the model; a screen that sets one on itself, a section, a tab or a field is refused.</summary>
    public static readonly IReadOnlyList<string> ModelOwned =
    [
        "type", "label", "shortTitle", "help", "helpText", "required", "requiredWhen", "rule", "rules", "validation", "pattern", "default", "choices", "options", "optionsFrom", "optionsSource", "lookup", "target",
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
            if (!IsPath(path)) errors.Add(new(pointer, "field-path", "Def_Err_Type", $"'{path}' is not a field: a screen names a field of its model by slug, or follows lookups with dots (project.code)."));
        if (screen["columns"] is { } columns && !(columns is JsonValue c && c.TryGetValue<int>(out var n) && n is >= 1 and <= 4))
            errors.Add(new("/columns", "wrong-type", "Def_Err_Type", "columns is a whole number from 1 to 4."));
        if (screen["view"] is { } view) ViewShape(view, errors);   // SCRUM-1294 (E2 IB2)
        return errors;
    }

    /// <summary>
    /// The paths that are not fields of the model <paramref name="modelKey"/> (<c>m.x</c>): each step a field of the model reached so far (a system column ends a path), every step but the last a
    /// lookup whose <c>target</c> is followed. <paramref name="modelOf"/> gives a model's payload by key (null: it does not exist).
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
            errors.Add(new("", "unknown-model", "Def_Err_UnknownField", $"The model {modelKey} of the screen does not exist, so its fields cannot be checked."));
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
                if (field is null) { errors.Add(new(pointer, "unknown-field", "Def_Err_UnknownField", $"'{steps[i]}' is not a field of the model {at}" + (i > 0 ? $" (in '{path}')." : "."))); break; }
                if (field["retired"] is JsonValue r && r.TryGetValue<bool>(out var retired) && retired)
                {
                    errors.Add(new(pointer, "retired-field", "Def_Err_UnknownField", $"The field '{steps[i]}' of the model {at} is retired; a screen no longer shows it."));
                    break;
                }
                if (last) break;
                if (Str(field["type"]) != "lookup" || Str(field["target"]) is not { } target)
                {
                    errors.Add(new(pointer, "not-a-lookup", "Def_Err_UnknownField", $"'{steps[i]}' of the model {at} is not a lookup, so '{path}' cannot go on from it."));
                    break;
                }
                at = target;
            }
        }
        return errors;
    }

    /// <summary>
    /// SCRUM-1270 (design §3.1a: the model owns the choices): a field of a screen's whole form that names a choice field of the model (<paramref name="model"/>, its payload) lists no options of
    /// its own, in the form or in a mode: the engine gives it the model's choices, so a choice added to the model is offered at once and the screen never repeats them.
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> RepeatedChoices(JsonObject screen, JsonObject model)
    {
        var errors = new List<DefinitionFieldError>();
        if (screen["form"] is not JsonObject form) return errors;
        var choices = (model["fields"] as JsonArray ?? []).OfType<JsonObject>().Where(f => Str(f["type"]) == "choice").Select(f => Str(f["slug"])).OfType<string>().ToHashSet(StringComparer.Ordinal);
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
            foreach (var (name, fieldPatch) in (patch as JsonObject)?["fields"] as JsonObject ?? [])   // SCRUM-1270: a mode set to false has no fields
                if (choices.Contains(name) && fieldPatch is JsonObject p) Check(p, name, $"/form/modes/{mode}/fields/{name}");
        return errors;
    }

    /// <summary>The properties of a screen that arrange the fields of its model; a module screen, which has no model, has none of them.</summary>
    public static readonly IReadOnlyList<string> ArrangementKeys = ["fields", "filters", "sort", "sections", "tabs", "columns"];

    /// <summary>
    /// SCRUM-1262 (decision): a module screen (<c>m.s</c>, a dashboard or a custom page at <c>/m/s</c>) has no model, so it does not name fields, not even as <c>model.field</c>: the runtime shows only
    /// its whole <c>page</c> or <c>form</c> (whose parts name their own data sources, such as the grid <c>m.x</c>), and an arrangement would be ignored without a word. So it holds a page or a
    /// form and no arrangement. Pure; the slug against the models of the module is checked with the key.
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> ModuleScreen(JsonObject screen)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var name in ArrangementKeys)
            if (screen.ContainsKey(name))
                errors.Add(new($"/{name}", "module-screen-arrangement", "Def_Err_Type",
                    $"A module screen has no model, so it arranges no fields ({name}): it holds a whole page or form, whose parts name their data sources (for example the grid module.model)."));
        if (screen.ContainsKey("view"))   // SCRUM-1294: a view shows the rows of a model
            errors.Add(new("/view", "module-screen-arrangement", "Def_Err_Type",
                "A module screen has no model, so it has no view: a view shows the rows of a model; give the view to a screen of the model (module.model.screen)."));
        if (screen["page"] is not JsonObject && screen["form"] is not JsonObject)
            errors.Add(new("", "module-screen-empty", "Def_Err_Type", "A module screen holds a whole page or form (a dashboard); without one there is nothing to show at its address."));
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
    /// Every field a screen names, with its pointer: the entries of <c>fields</c> and <c>filters</c> (a slug path, or an object whose <c>field</c> is one), the <c>sort</c> (a leading <c>-</c> sorts
    /// down), and the same inside <c>sections</c> and <c>tabs</c> (a tab may hold sections). Shape problems go to <paramref name="errors"/> when it is given.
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
        if (screen["view"] is JsonObject view) ViewReferences(view, found);   // SCRUM-1294: in the view's own order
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
                    $"{name} belongs to the model: a screen names its fields by slug and only arranges them; change the {name} in the model and every screen follows."));
    }

    private static string? Str(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    // ---- SCRUM-1294 (E2 IB2 of SCRUM-1250): the view of a screen ----

    /// <summary>SCRUM-1294: the fields a kind of view needs, and the properties it takes (besides <c>kind</c>).</summary>
    public sealed record ViewKind(IReadOnlyList<string> Required, IReadOnlyList<string> Allowed);

    private static readonly string[] Shown = ["title", "subtitle", "badge", "image"];

    /// <summary>
    /// SCRUM-1294: the kinds of a screen's <c>view</c> (<c>"view": { "kind": "calendar", "date": "planned-start", ... }</c>), each expanded to an existing component (ScreenViews):
    /// board (kanban; <c>group</c>, a status field means the board of its workflow), calendar and timeline (<c>date</c>, with <c>end</c> and a calendar's <c>lane</c>), gantt (<c>date</c>),
    /// cards, tree and org-chart (<c>parent</c>, a lookup to the same model, and <c>title</c>), and preview (<c>file</c>, with <c>pins</c> and <c>save</c>: IB6b).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, ViewKind> ViewKinds = new Dictionary<string, ViewKind>(StringComparer.Ordinal)
    {
        ["board"] = new(["group"], [.. Shown, "group", "flags", "filters", "move", "height"]),
        ["calendar"] = new(["date"], [.. Shown, "date", "end", "lane", "flags", "calendar", "span", "filters", "move", "height"]),
        ["timeline"] = new(["date"], [.. Shown, "date", "end", "flags", "filters", "move", "height"]),
        ["gantt"] = new(["date"], [.. Shown, "date", "end", "flags", "filters", "move", "height"]),
        ["cards"] = new([], [.. Shown, "flags", "filters", "height", "pageSize"]),
        ["tree"] = new(["parent", "title"], [.. Shown, "parent", "filters", "height"]),
        ["org-chart"] = new(["parent", "title"], ["title", "subtitle", "badge", "parent", "filters", "filter", "summary"]),   // SCRUM-1294 IB8b: filter and summary (rows mode)
        ["preview"] = new(["file"], ["file", "pins", "save"]),   // SCRUM-1294 IB6b: the file of a record, its comment pins and their save
        ["attachments"] = new(["model", "owner"], ["model", "owner", "name", "file"]),   // SCRUM-1294 IB5: the files of a record (a file model with a reference owner), newest first
    };

    /// <summary>SCRUM-1294: the view properties that name a field of the model itself (a move writes them, a board groups by them), never a path through a lookup.</summary>
    public static readonly IReadOnlyList<string> ViewOwnFields = ["date", "end", "lane", "group", "parent"];

    /// <summary>SCRUM-1294: the flags a view shows: <c>overdue</c> (a field of the row that says so) and <c>conflict</c> (rows of one <c>overlap</c> value whose windows overlap).</summary>
    public static readonly IReadOnlyList<string> ViewFlags = ["overdue", "conflict"];

    /// <summary>SCRUM-1294: the calendars a view starts in.</summary>
    public static readonly IReadOnlyList<string> ViewCalendars = ["gregorian", "jalali"];

    /// <summary>
    /// SCRUM-1294: the slugs a screen with a view may not have. Its rows are the data source of the screen's key (<c>m.x.s</c>) and its mover the action of that key, next to the model's
    /// derived <c>m.x.options</c>, <c>m.x.workflow</c>, <c>m.x.save</c>, <c>m.x.delete</c>, <c>m.x.export</c>, <c>m.x.transition</c> and <c>m.x.move</c> (the board of a workflow).
    /// </summary>
    public static readonly IReadOnlyList<string> ViewReservedSlugs = ["options", "workflow", "save", "delete", "export", "transition", "move"];

    private static void ViewShape(JsonNode view, List<DefinitionFieldError> errors)
    {
        if (view is not JsonObject v) { errors.Add(new("/view", "wrong-type", "Def_Err_Type", "view is an object: { \"kind\": \"calendar\", \"date\": \"planned-start\", ... }.")); return; }
        if (Str(v["kind"]) is not { } kindName || !ViewKinds.TryGetValue(kindName, out var kind))
        {
            errors.Add(new("/view/kind", "unknown-view", "Def_Err_Type", "kind is one of " + string.Join(", ", ViewKinds.Keys) + "."));
            return;
        }
        foreach (var (name, _) in v)
            if (name != "kind" && !kind.Allowed.Contains(name))
                errors.Add(new("/view/" + name, "unknown-property", "Def_Err_UnknownProperty", $"A {kindName} view has no {name}; it takes " + string.Join(", ", kind.Allowed) + "."));
        foreach (var name in kind.Required)
            if (v[name] is null) errors.Add(new("/view/" + name, "required", "Def_Err_Required", $"A {kindName} view needs {name}."));
        foreach (var name in Shown.Concat(ViewOwnFields))
            if (v[name] is { } node && kind.Allowed.Contains(name))
            {
                if (Str(node) is null) errors.Add(new("/view/" + name, "wrong-type", "Def_Err_Type", name + " is a field slug."));
                else if (ViewOwnFields.Contains(name) && IsPath(Str(node)) && Str(node)!.Contains('.'))
                    errors.Add(new("/view/" + name, "not-own-field", "Def_Err_Type", $"{name} is a field of the model itself, not a path through a lookup."));
            }
        if (v["filters"] is { } filters && kind.Allowed.Contains("filters") && filters is not JsonArray)
            errors.Add(new("/view/filters", "wrong-type", "Def_Err_Type", "filters is a list of field slugs."));
        if (v["calendar"] is { } calendar && kind.Allowed.Contains("calendar") && (Str(calendar) is not { } c || !ViewCalendars.Contains(c)))
            errors.Add(new("/view/calendar", "wrong-type", "Def_Err_Type", "calendar is " + string.Join(" or ", ViewCalendars) + "."));
        if (v["span"] is { } span && kind.Allowed.Contains("span") && Str(span) is null)
            errors.Add(new("/view/span", "wrong-type", "Def_Err_Type", "span is day, week or month, or a value of the page ({{params.span}})."));
        foreach (var name in new[] { "height", "pageSize" })
            if (v[name] is { } n && kind.Allowed.Contains(name) && !(n is JsonValue nv && nv.TryGetValue<int>(out var number) && number is >= 1 and <= 2000))
                errors.Add(new("/view/" + name, "wrong-type", "Def_Err_Type", name + " is a whole number from 1 to 2000."));
        if (v["move"] is { } move && kind.Allowed.Contains("move"))
        {
            if (move is JsonValue mv && mv.TryGetValue<bool>(out var on) && !on) { }   // read only
            else if (move is not JsonObject mo) errors.Add(new("/view/move", "wrong-type", "Def_Err_Type", "move is false (read only) or { \"action\": \"<the key of an action>\" }."));
            else
            {
                if (Str(mo["action"]) is not { Length: > 0 }) errors.Add(new("/view/move/action", "required", "Def_Err_Required", "action is the key of the action a move posts to."));
                foreach (var (name, _) in mo)
                    if (name != "action") errors.Add(new("/view/move/" + name, "unknown-property", "Def_Err_UnknownProperty", "move has action only."));
            }
        }
        if (v["filter"] is { } filter && kind.Allowed.Contains("filter") && Str(filter) is null)   // SCRUM-1294 IB8b
            errors.Add(new("/view/filter", "wrong-type", "Def_Err_Type", "filter is the slug of the field the chart is narrowed by (for example discipline)."));
        if (v["summary"] is { } summary && kind.Allowed.Contains("summary")) SummaryShape(summary, errors);
        if (kindName == "preview") PreviewShape(v, errors);   // SCRUM-1294 IB6b
        if (kindName == "attachments")   // SCRUM-1294 IB5
        {
            if (v["model"] is { } fileModel && !(Str(fileModel) is { } address && address.Split('.') is [var fileModule, var fileSlug] && Slug.IsValid(fileModule) && Slug.IsValid(fileSlug)))
                errors.Add(new("/view/model", "wrong-type", "Def_Err_Type", "model is the address of the file model (module.model)."));
            foreach (var name in new[] { "owner", "name", "file" })
                if (v[name] is { } node && !Slug.IsValid(Str(node))) errors.Add(new("/view/" + name, "wrong-type", "Def_Err_Type", name + " is a field slug of the file model."));
        }
        if (v["flags"] is { } flags && kind.Allowed.Contains("flags")) FlagsShape(flags, errors);
    }

    private static void SummaryShape(JsonNode summary, List<DefinitionFieldError> errors)
    {
        if (summary is not JsonObject so) { errors.Add(new("/view/summary", "wrong-type", "Def_Err_Type", "summary is { vacant, active, where }: the staffing summary of the chart.")); return; }
        if (Str(so["vacant"]) is null) errors.Add(new("/view/summary/vacant", "required", "Def_Err_Required", "summary needs vacant: the field that is empty on a vacant row (the holder)."));
        foreach (var (part, node) in so)
        {
            if (part is "vacant") continue;
            if (part is "active") { if (Str(node) is null) errors.Add(new("/view/summary/active", "wrong-type", "Def_Err_Type", "active is the slug of the field that is false on an inactive row.")); }
            else if (part is "where")
            {
                if (node is not JsonObject where || where.Any(w => Str(w.Value) is null))
                    errors.Add(new("/view/summary/where", "wrong-type", "Def_Err_Type", "where is { field: value }: the values a counted row has."));
            }
            else errors.Add(new("/view/summary/" + part, "unknown-property", "Def_Err_UnknownProperty", "summary has vacant, active and where."));
        }
    }

    private static void FlagsShape(JsonNode flags, List<DefinitionFieldError> errors)
    {
        if (flags is not JsonObject flagList) { errors.Add(new("/view/flags", "wrong-type", "Def_Err_Type", "flags is { overdue, conflict }.")); return; }
        foreach (var (name, flag) in flagList)
        {
            var at = "/view/flags/" + name;
            if (!ViewFlags.Contains(name)) { errors.Add(new(at, "unknown-property", "Def_Err_UnknownProperty", "flags has " + string.Join(" and ", ViewFlags) + ".")); continue; }
            if (name == "overdue") { if (Str(flag) is null) errors.Add(new(at, "wrong-type", "Def_Err_Type", "overdue is the slug of the field that says a row is overdue.")); continue; }
            if (flag is not JsonObject conflict) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "conflict is { overlap, start, end, except }.")); continue; }
            if (Str(conflict["overlap"]) is null) errors.Add(new(at + "/overlap", "required", "Def_Err_Required", "conflict needs overlap: the field whose rows may not overlap in time (the assignee)."));
            foreach (var (part, node) in conflict)
            {
                if (part is "overlap" or "start" or "end") { if (Str(node) is null) errors.Add(new($"{at}/{part}", "wrong-type", "Def_Err_Type", part + " is a field slug.")); }
                else if (part == "except")
                {
                    if (node is not JsonObject except || except.Any(e => e.Value is not JsonArray))
                        errors.Add(new(at + "/except", "wrong-type", "Def_Err_Type", "except is { field: [ values ] }: rows with those values neither get nor cause a conflict."));
                }
                else errors.Add(new($"{at}/{part}", "unknown-property", "Def_Err_UnknownProperty", "conflict has overlap, start, end and except."));
            }
        }
    }

    /// <summary>SCRUM-1294 IB6b: the properties of a preview's <c>file</c> and <c>pins</c> that name a field of their own model (checked against that model by ScreenFieldsCheck).</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> PreviewFields = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["file"] = ["owner", "src", "order"],
        ["pins"] = ["owner", "file", "page", "x", "y", "note"],
    };

    /// <summary>SCRUM-1294 IB6b: the permissions a preview's save takes: <c>owner-edit</c>, the write right of the record the file belongs to.</summary>
    public static readonly IReadOnlyList<string> PreviewSavePermissions = ["owner-edit"];

    private static void PreviewShape(JsonObject v, List<DefinitionFieldError> errors)
    {
        foreach (var (part, names) in PreviewFields)
        {
            var at = "/view/" + part;
            if (v[part] is null) continue;   // file is required (Required), pins optional
            if (v[part] is not JsonObject o) { errors.Add(new(at, "wrong-type", "Def_Err_Type", part + " is { model, owner, ... }.")); continue; }
            if (Str(o["model"]) is not { } model || !(model.Split('.') is [var module, var slug] && Slug.IsValid(module) && Slug.IsValid(slug)))
                errors.Add(new(at + "/model", "required", "Def_Err_Required", part + ".model is the address of a model (module.model)."));
            foreach (var required in part == "file" ? new[] { "owner" } : new[] { "owner", "page", "x", "y" })
                if (o[required] is null) errors.Add(new($"{at}/{required}", "required", "Def_Err_Required", $"{part} needs {required}."));
            foreach (var (name, node) in o)
            {
                if (name == "model") continue;
                if (names.Contains(name))
                {
                    var fieldSlug = Str(node) is { } text && name == "order" ? text.TrimStart('-') : Str(node);
                    if (!Slug.IsValid(fieldSlug)) errors.Add(new($"{at}/{name}", "wrong-type", "Def_Err_Type", name + " is a field slug" + (name == "order" ? " (a leading - sorts down)." : ".")));
                }
                else if (part == "file" && name == "where")
                {
                    if (node is not JsonObject where || where.Any(w => !Slug.IsValid(w.Key) || w.Value is not JsonObject cond || cond.Count != 1 || cond.Single().Key is not ("eq" or "eq-ci" or "not")))
                        errors.Add(new(at + "/where", "wrong-type", "Def_Err_Type", "where is { field: { \"eq\" | \"eq-ci\" | \"not\": value } }."));
                }
                else if (part == "pins" && name == "label") { if (Str(node) is null) errors.Add(new(at + "/label", "wrong-type", "Def_Err_Type", "label is a text with {field} places ({comment-no}: {comment-text}).")); }
                else errors.Add(new($"{at}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"{part} has model, " + string.Join(", ", names) + (part == "file" ? " and where." : " and label.")));
            }
        }
        if (v["save"] is { } save)
        {
            if (save is not JsonObject so) { errors.Add(new("/view/save", "wrong-type", "Def_Err_Type", "save is { permission, action }.")); return; }
            foreach (var (name, node) in so)
                if (name == "permission") { if (Str(node) is not { } p || !PreviewSavePermissions.Contains(p)) errors.Add(new("/view/save/permission", "wrong-type", "Def_Err_Type", "permission is owner-edit: the write right of the record the file belongs to.")); }
                else if (name == "action") { if (Str(node) is not { Length: > 0 }) errors.Add(new("/view/save/action", "wrong-type", "Def_Err_Type", "action is the key of the action a pin is saved by.")); }
                else errors.Add(new("/view/save/" + name, "unknown-property", "Def_Err_UnknownProperty", "save has permission and action."));
        }
    }

    /// <summary>SCRUM-1294 IB6b: the fields a preview names on its file and pin models: the model's address, the pointer and the field (a leading - of the order dropped).</summary>
    public static IEnumerable<(string ModelKey, string Pointer, string Path)> PreviewReferences(JsonObject screen)
    {
        if (screen["view"] is not JsonObject view) yield break;
        if (Str(view["kind"]) == "attachments" && Str(view["model"]) is { } filesModel)   // SCRUM-1294 IB5: the owner, name and file fields of the file model
        {
            foreach (var name in new[] { "owner", "name", "file" })
                if (Str(view[name]) is { } path) yield return (filesModel, "/view/" + name, path);
            yield break;
        }
        if (Str(view["kind"]) != "preview") yield break;
        foreach (var (part, names) in PreviewFields)
        {
            if (view[part] is not JsonObject o || Str(o["model"]) is not { } model) continue;
            foreach (var name in names)
                if (Str(o[name]) is { } path) yield return (model, $"/view/{part}/{name}", name == "order" ? path.TrimStart('-') : path);
            if (part == "file" && o["where"] is JsonObject where)
                foreach (var (field, _) in where) yield return (model, "/view/file/where/" + field, field);
        }
    }

    /// <summary>SCRUM-1294: the fields a view names, in the view's own order (the shown fields, the date, end, lane, group and parent, the filters, the flags and their except fields).</summary>
    private static void ViewReferences(JsonObject view, List<(string, string)> found)
    {
        foreach (var (name, node) in view)
        {
            if (Shown.Contains(name) || ViewOwnFields.Contains(name)) { if (Str(node) is { } path) found.Add(("/view/" + name, path)); }
            else if (name == "filters" && node is JsonArray filters)
            {
                for (var i = 0; i < filters.Count; i++)
                    if (Str(filters[i]) is { } path) found.Add(($"/view/filters/{i}", path));
            }
            else if (name == "filter" && Str(node) is { } filter) found.Add(("/view/filter", filter));   // SCRUM-1294 IB8b
            else if (name == "summary" && node is JsonObject summary)
            {
                foreach (var (part, value) in summary)
                    if (part is "vacant" or "active" && Str(value) is { } path) found.Add(("/view/summary/" + part, path));
                    else if (part == "where" && value is JsonObject where)
                        foreach (var (field, _) in where) found.Add(("/view/summary/where/" + field, field));
            }
            else if (name == "flags" && node is JsonObject flags)
                foreach (var (flagName, flag) in flags)
                {
                    if (flagName == "overdue" && Str(flag) is { } overdue) found.Add(("/view/flags/overdue", overdue));
                    if (flagName != "conflict" || flag is not JsonObject conflict) continue;
                    foreach (var (part, value) in conflict)
                        if (part is "overlap" or "start" or "end" && Str(value) is { } path) found.Add(($"/view/flags/conflict/{part}", path));
                        else if (part == "except" && value is JsonObject except)
                            foreach (var (field, _) in except) found.Add(("/view/flags/conflict/except/" + field, field));
                }
        }
    }

    /// <summary>
    /// SCRUM-1294: the rules of a view that need the screen's model (<paramref name="model"/>, the payload of <paramref name="modelKey"/>) beyond its fields existing (<see cref="UnknownAsync"/>
    /// reports a missing one): <c>date</c> and <c>end</c> are a date or a time, a tree's or a chart's <c>parent</c> is a lookup to the same model, and the screen's slug is not one of
    /// <see cref="ViewReservedSlugs"/>.
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> ViewOnModel(JsonObject screen, string screenSlug, string modelKey, JsonObject model)
    {
        var errors = new List<DefinitionFieldError>();
        if (screen["view"] is not JsonObject view) return errors;
        if (ViewReservedSlugs.Contains(screenSlug))
            errors.Add(new("", "view-slug-taken", "Def_Err_UnknownField",
                $"A screen with a view reads its rows at its own key, and {modelKey}.{screenSlug} is already a source or an action of the model; give the screen another slug."));
        JsonObject? Field(string? slug) => slug is null ? null : (model["fields"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(f => Str(f["slug"]) == slug);
        foreach (var name in new[] { "date", "end" })
            if (Field(Str(view[name])) is { } field && Str(field["type"]) is not ("date" or "datetime"))
                errors.Add(new("/view/" + name, "wrong-field-type", "Def_Err_Type", $"{name} is a date or date-and-time field; '{Str(field["slug"])}' is a {Str(field["type"])}."));
        if (Field(Str(view["parent"])) is { } parent && (Str(parent["type"]) != "lookup" || Str(parent["target"]) != modelKey))
            errors.Add(new("/view/parent", "not-a-self-lookup", "Def_Err_Type", $"parent is a lookup to the same model ({modelKey}): the row above a row is a row of the model."));
        return errors;
    }
}
