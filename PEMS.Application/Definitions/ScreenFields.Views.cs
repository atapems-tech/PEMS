using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>The checks of the views of a screen: their kinds, their shape and the preview beside a list.</summary>
public static partial class ScreenFields
{
    // ---- the view of a screen ----

    /// <summary>The fields a kind of view needs, and the properties it takes (besides <c>kind</c>).</summary>
    public sealed record ViewKind(IReadOnlyList<string> Required, IReadOnlyList<string> Allowed);

    private static readonly string[] Shown = ["title", "subtitle", "badge", "image"];

    /// <summary>
    /// the kinds of a screen's <c>view</c> (<c>"view": { "kind": "calendar", "date": "planned-start", ... }</c>), each expanded to an existing component
    /// (ScreenViews): board (kanban; <c>group</c>, a status field means the board of its workflow), calendar and timeline (<c>date</c>, with <c>end</c> and a
    /// calendar's <c>lane</c>), gantt (<c>date</c>), cards, tree and org-chart (<c>parent</c>, a lookup to the same model, and <c>title</c>), and preview
    /// (<c>file</c>, with <c>pins</c> and <c>save</c>: IB6b).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, ViewKind> ViewKinds = new Dictionary<string, ViewKind>(StringComparer.Ordinal)
    {
        ["board"] = new(["group"], [.. Shown, "group", "flags", "filters", "move", "height"]),
        ["calendar"] = new(["date"], [.. Shown, "date", "end", "lane", "flags", "calendar", "span", "filters", "move", "height"]),
        ["timeline"] = new(["date"], [.. Shown, "date", "end", "flags", "filters", "move", "height"]),
        ["gantt"] = new(["date"], [.. Shown, "date", "end", "flags", "filters", "move", "height"]),
        ["cards"] = new([], [.. Shown, "flags", "filters", "height", "pageSize"]),
        ["tree"] = new(["parent", "title"], [.. Shown, "parent", "filters", "height"]),
        ["org-chart"] = new(["parent", "title"], ["title", "subtitle", "badge", "parent", "filters", "filter", "summary"]),   // filter and summary (rows mode)
        ["preview"] = new(["file"], ["file", "pins", "save"]),   // the file of a record, its comment pins and their save
        // the files of a record (a file model with a reference owner), newest first
        ["attachments"] = new(["model", "owner"], ["model", "owner", "name", "file"]),
    };

    /// <summary>The view properties that name a field of the model itself (a move writes them, a board groups by them), never a path through a
    /// lookup.</summary>
    public static readonly IReadOnlyList<string> ViewOwnFields = ["date", "end", "lane", "group", "parent"];

    /// <summary>The flags a view shows: <c>overdue</c> (a field of the row that says so) and <c>conflict</c> (rows of one <c>overlap</c> value whose windows
    /// overlap).</summary>
    public static readonly IReadOnlyList<string> ViewFlags = ["overdue", "conflict"];

    /// <summary>The calendars a view starts in.</summary>
    public static readonly IReadOnlyList<string> ViewCalendars = ["gregorian", "jalali"];

    /// <summary>
    /// the slugs a screen with a view may not have. Its rows are the data source of the screen's key (<c>m.x.s</c>) and its mover the action of that key, next
    /// to the model's derived <c>m.x.options</c>, <c>m.x.workflow</c>, <c>m.x.save</c>, <c>m.x.delete</c>, <c>m.x.export</c>, <c>m.x.transition</c> and
    /// <c>m.x.move</c> (the board of a workflow).
    /// </summary>
    public static readonly IReadOnlyList<string> ViewReservedSlugs = ["options", "workflow", "save", "delete", "export", "transition", "move"];

    private static void ViewShape(JsonNode view, List<DefinitionFieldError> errors)
    {
        if (view is not JsonObject v)
            { errors.Add(new("/view", "wrong-type", "Def_Err_Type", "view is an object: { \"kind\": \"calendar\", \"date\": \"planned-start\", ... }."));
                return; }
        if (Str(v["kind"]) is not { } kindName || !ViewKinds.TryGetValue(kindName, out var kind))
        {
            errors.Add(new("/view/kind", "unknown-view", "Def_Err_Type", "kind is one of " + string.Join(", ", ViewKinds.Keys) + "."));
            return;
        }
        foreach (var (name, _) in v)
            if (name != "kind" && !kind.Allowed.Contains(name))
                errors.Add(DefinitionFieldError.Unknown("/view/" + name,
                    $"A {kindName} view has no {name}; it takes " + string.Join(", ", kind.Allowed) + "."));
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
        if (v["move"] is { } move && kind.Allowed.Contains("move")) MoveShape(move, errors);
        if (v["filter"] is { } filter && kind.Allowed.Contains("filter") && Str(filter) is null)
            errors.Add(new("/view/filter", "wrong-type", "Def_Err_Type", "filter is the slug of the field the chart is narrowed by (for example discipline)."));
        if (v["summary"] is { } summary && kind.Allowed.Contains("summary")) SummaryShape(summary, errors);
        if (kindName == "preview") PreviewShape(v, errors);
        if (kindName == "attachments")
        {
            if (v["model"] is { } fileModel
                && !(Str(fileModel) is { } address && address.Split('.') is [var fileModule, var fileSlug] && Slug.IsValid(fileModule)
                && Slug.IsValid(fileSlug)))
                errors.Add(new("/view/model", "wrong-type", "Def_Err_Type", "model is the address of the file model (module.model)."));
            foreach (var name in new[] { "owner", "name", "file" })
                if (v[name] is { } node && !Slug.IsValid(Str(node)))
                    errors.Add(new("/view/" + name, "wrong-type", "Def_Err_Type", name + " is a field slug of the file model."));
        }
        if (v["flags"] is { } flags && kind.Allowed.Contains("flags")) FlagsShape(flags, errors);
    }

    /// <summary>What a drag in a view does: nothing, or the action a move posts to.</summary>
    private static void MoveShape(JsonNode move, List<DefinitionFieldError> errors)
    {
        if (move is JsonValue mv && mv.TryGetValue<bool>(out var on) && !on) return;   // read only
        if (move is not JsonObject mo)
        {
            errors.Add(new("/view/move", "wrong-type", "Def_Err_Type", "move is false (read only) or { \"action\": \"<the key of an action>\" }."));
            return;
        }
        if (Str(mo["action"]) is not { Length: > 0 })
            errors.Add(new("/view/move/action", "required", "Def_Err_Required", "action is the key of the action a move posts to."));
        foreach (var (name, _) in mo)
            if (name != "action") errors.Add(DefinitionFieldError.Unknown("/view/move/" + name, "move has action only."));
    }

    private static void SummaryShape(JsonNode summary, List<DefinitionFieldError> errors)
    {
        if (summary is not JsonObject so)
            { errors.Add(new("/view/summary", "wrong-type", "Def_Err_Type", "summary is { vacant, active, where }: the staffing summary of the chart."));
                return; }
        if (Str(so["vacant"]) is null)
            errors.Add(new("/view/summary/vacant", "required", "Def_Err_Required",
                "summary needs vacant: the field that is empty on a vacant row (the holder)."));
        foreach (var (part, node) in so)
        {
            if (part is "vacant") continue;
            if (part is "active")
                { if (Str(node) is null) errors.Add(new("/view/summary/active", "wrong-type", "Def_Err_Type", "active is the slug of the field that is false "
                    + "on an inactive row.")); }
            else if (part is "where")
            {
                if (node is not JsonObject where || where.Any(w => Str(w.Value) is null))
                    errors.Add(new("/view/summary/where", "wrong-type", "Def_Err_Type", "where is { field: value }: the values a counted row has."));
            }
            else errors.Add(DefinitionFieldError.Unknown("/view/summary/" + part, "summary has vacant, active and where."));
        }
    }

    private static void FlagsShape(JsonNode flags, List<DefinitionFieldError> errors)
    {
        if (flags is not JsonObject flagList) { errors.Add(new("/view/flags", "wrong-type", "Def_Err_Type", "flags is { overdue, conflict }.")); return; }
        foreach (var (name, flag) in flagList)
        {
            var at = "/view/flags/" + name;
            if (!ViewFlags.Contains(name)) { errors.Add(DefinitionFieldError.Unknown(at, "flags has " + string.Join(" and ", ViewFlags) + ".")); continue; }
            if (name == "overdue")
                { if (Str(flag) is null) errors.Add(new(at, "wrong-type", "Def_Err_Type", "overdue is the slug of the field that says a row is overdue."));
                    continue; }
            if (flag is not JsonObject conflict)
                { errors.Add(new(at, "wrong-type", "Def_Err_Type", "conflict is { overlap, start, end, except }.")); continue; }
            if (Str(conflict["overlap"]) is null)
                errors.Add(new(at + "/overlap", "required", "Def_Err_Required",
                    "conflict needs overlap: the field whose rows may not overlap in time (the assignee)."));
            foreach (var (part, node) in conflict)
            {
                if (part is "overlap" or "start" or "end")
                    { if (Str(node) is null) errors.Add(new($"{at}/{part}", "wrong-type", "Def_Err_Type", part + " is a field slug.")); }
                else if (part == "except")
                {
                    if (node is not JsonObject except || except.Any(e => e.Value is not JsonArray))
                        errors.Add(new(at + "/except", "wrong-type", "Def_Err_Type",
                            "except is { field: [ values ] }: rows with those values neither get nor cause a conflict."));
                }
                else errors.Add(DefinitionFieldError.Unknown($"{at}/{part}", "conflict has overlap, start, end and except."));
            }
        }
    }

    /// <summary>The properties of a preview's <c>file</c> and <c>pins</c> that name a field of their own model (checked against that model by
    /// ScreenFieldsCheck).</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> PreviewFields =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["file"] = ["owner", "src", "order"],
        ["pins"] = ["owner", "file", "page", "x", "y", "note"],
    };

    /// <summary>The permissions a preview's save takes: <c>owner-edit</c>, the write right of the record the file belongs to.</summary>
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
                    if (!Slug.IsValid(fieldSlug))
                        errors.Add(new($"{at}/{name}", "wrong-type", "Def_Err_Type",
                            name + " is a field slug" + (name == "order" ? " (a leading - sorts down)." : ".")));
                }
                else if (part == "file" && name == "where")
                {
                    if (node is not JsonObject where
                        || where.Any(w => !Slug.IsValid(w.Key) || w.Value is not JsonObject cond || cond.Count != 1
                        || cond.Single().Key is not ("eq" or "eq-ci" or "not")))
                        errors.Add(new(at + "/where", "wrong-type", "Def_Err_Type", "where is { field: { \"eq\" | \"eq-ci\" | \"not\": value } }."));
                }
                else if (part == "pins" && name == "label")
                    { if (Str(node) is null) errors.Add(new(at + "/label", "wrong-type", "Def_Err_Type", "label is a text with {field} places ({comment-no}: "
                        + "{comment-text}).")); }
                else errors.Add(DefinitionFieldError.Unknown($"{at}/{name}",
                    $"{part} has model, " + string.Join(", ", names) + (part == "file" ? " and where." : " and label.")));
            }
        }
        if (v["save"] is { } save)
        {
            if (save is not JsonObject so) { errors.Add(new("/view/save", "wrong-type", "Def_Err_Type", "save is { permission, action }.")); return; }
            foreach (var (name, node) in so)
                if (name == "permission")
                    { if (Str(node) is not { } p || !PreviewSavePermissions.Contains(p)) errors.Add(new("/view/save/permission", "wrong-type", "Def_Err_Type",
                        "permission is owner-edit: the write right of the record the file belongs to.")); }
                else if (name == "action")
                    { if (Str(node) is not { Length: > 0 }) errors.Add(new("/view/save/action", "wrong-type", "Def_Err_Type", "action is the key of the action "
                        + "a pin is saved by.")); }
                else errors.Add(DefinitionFieldError.Unknown("/view/save/" + name, "save has permission and action."));
        }
    }

    /// <summary>The fields a preview names on its file and pin models: the model's address, the pointer and the field (a leading - of the order
    /// dropped).</summary>
    public static IEnumerable<(string ModelKey, string Pointer, string Path)> PreviewReferences(JsonObject screen)
    {
        if (screen["view"] is not JsonObject view) yield break;
        if (Str(view["kind"]) == "attachments" && Str(view["model"]) is { } filesModel)   // the owner, name and file fields of the file model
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

    /// <summary>The fields a view names, in the view's own order (the shown fields, the date, end, lane, group and parent, the filters, the flags and their
    /// except fields).</summary>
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
            else if (name == "filter" && Str(node) is { } filter) found.Add(("/view/filter", filter));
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
    /// the rules of a view that need the screen's model (<paramref name="model"/>, the payload of <paramref name="modelKey"/>) beyond its fields existing
    /// (<see cref="UnknownAsync"/> reports a missing one): <c>date</c> and <c>end</c> are a date or a time, a tree's or a chart's <c>parent</c> is a lookup to
    /// the same model, and the screen's slug is not one of <see cref="ViewReservedSlugs"/>.
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> ViewOnModel(JsonObject screen, string screenSlug, string modelKey, JsonObject model)
    {
        var errors = new List<DefinitionFieldError>();
        if (screen["view"] is not JsonObject view) return errors;
        if (ViewReservedSlugs.Contains(screenSlug))
            errors.Add(new("", "view-slug-taken", "Def_Err_UnknownField",
                $"A screen with a view reads its rows at its own key, and {modelKey}.{screenSlug} is already a source or an action of the model; give the "
                    + "screen another slug."));
        JsonObject? Field(string? slug) => slug is null ? null
            : (model["fields"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(f => Str(f["slug"]) == slug);
        foreach (var name in new[] { "date", "end" })
            if (Field(Str(view[name])) is { } field && Str(field["type"]) is not ("date" or "datetime"))
                errors.Add(new("/view/" + name, "wrong-field-type", "Def_Err_Type",
                    $"{name} is a date or date-and-time field; '{Str(field["slug"])}' is a {Str(field["type"])}."));
        if (Field(Str(view["parent"])) is { } parent && (Str(parent["type"]) != "lookup" || Str(parent["target"]) != modelKey))
            errors.Add(new("/view/parent", "not-a-self-lookup", "Def_Err_Type",
                $"parent is a lookup to the same model ({modelKey}): the row above a row is a row of the model."));
        return errors;
    }
}
