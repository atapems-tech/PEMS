using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1294 (E2 IB2 of SCRUM-1250): the view of a screen. A screen of a model names a short "view" (board, calendar, timeline, gantt, cards, tree, org-chart; ScreenFields checks it) and the
// engine expands it to the existing components: the data-view (with the default fa/en texts of the shipped calendar and board pages) or the org chart in rows mode. Its rows come from the
// data source of the screen's key (provider model-view), a move posts to the screen's own view.move action, a board on a status to the model's workflow.move (m.x.move), or to a named action.
// Pure, so it is tested without a database; the binding into the derived pages (ScreenArrangement.View, the custom case, ListPage and DetailPage) is A13.

/// <summary>SCRUM-1294: the expansion of a screen's <c>view</c> into component instances, pages, its data source and its move actions.</summary>
public static class ScreenViews
{
    /// <summary>The provider of the rows of a view (the data source at the screen's key).</summary>
    public const string Provider = "model-view";

    /// <summary>The handler of a view's own move (the action at the screen's key) and of the move of a board on a status (<c>m.x.move</c>).</summary>
    public const string MoveHandler = "view.move", WorkflowMoveHandler = "workflow.move";

    /// <summary>The slug of the model's workflow move action, <c>m.x.move</c>.</summary>
    public const string MoveSuffix = "move";

    /// <summary>The instance ids of the view and its filter bar on a page.</summary>
    public const string InstanceId = "screen-view", FiltersId = "screen-view-filters";

    private static readonly string[] Movable = ["board", "calendar", "timeline", "gantt"];

    private static readonly string[] ShownNames = ["title", "subtitle", "badge", "image"];

    private static string? Str(JsonNode? node) => EntityJson.Str(node);

    private static bool HasLabel(ModelFieldInfo? f) => f?.Type is "lookup" or "choice" or "status";

    private static string Kind(JsonObject view) => Str(view["kind"]) ?? "cards";

    /// <summary>The row column a view shows for a field: a path through lookups as it is, the label column of a lookup, choice or status, else the slug.</summary>
    private static string? Shown(ModelInfo model, string? path)
        => path is null ? null : path.Contains('.') ? path : HasLabel(model.Field(path)) ? ModelDefaults.LabelColumn(path) : path;

    /// <summary>A board whose group is the model's status field: the board of its workflow.</summary>
    private static bool IsFlowBoard(ModelInfo model, JsonObject view) => Kind(view) == "board" && model.Field(Str(view["group"]))?.Type == "status";

    /// <summary>The query parameter name of a filter: the slug path in camel case (<c>assigned-team</c> is <c>assignedTeam</c>).</summary>
    public static string ParamName(string path)
    {
        var parts = path.Split(['-', '.'], StringSplitOptions.RemoveEmptyEntries);
        return string.Concat(parts.Select((p, i) => i == 0 ? p : char.ToUpperInvariant(p[0]) + p[1..]));
    }

    private static IReadOnlyList<string> Filters(JsonObject view) => view["filters"] is JsonArray list ? list.Select(Str).OfType<string>().ToList() : [];

    /// <summary>The address of the rows: the source at the screen's key, each filter an optional equality read from the page's query.</summary>
    public static string Url(string screenKey, JsonObject view)
    {
        var filters = Filters(view);
        return "/d/" + screenKey + (filters.Count == 0 ? "" : "?" + string.Join("&", filters.Select(f => "f." + f + "=opt:{{params." + ParamName(f) + "|url}}")));
    }

    /// <summary>Where a move posts: false none; <c>{ action }</c> that action; a board on a status the model's workflow move; another board, calendar, timeline or gantt the screen's view.move.</summary>
    public static string? MoveUrl(ModelInfo model, string screenKey, JsonObject view)
    {
        if (!Movable.Contains(Kind(view))) return null;
        if (view["move"] is JsonObject move) return Str(move["action"]) is { Length: > 0 } action ? "/a/" + action : null;
        if (view["move"] is not null) return null;   // false: read only
        return IsFlowBoard(model, view) ? "/a/" + model.Key + "." + MoveSuffix : "/a/" + screenKey;
    }

    /// <summary>
    /// The derived <c>view.move</c> action at the screen's key: day mode for a calendar (start, end, lane), span mode for a timeline and a gantt (start, end), lane mode for a board on a field
    /// that is not a status (the group). Null when the view names its own mover, is read only, is a board on a status (workflow.move) or cannot move.
    /// </summary>
    public static JsonObject? MoveAction(ModelInfo model, JsonObject view)
    {
        var kind = Kind(view);
        if (kind == "preview")   // SCRUM-1294 IB6b: the action at a preview's key is its pin save, unless the view names one
            return view["pins"] is JsonObject pins && view["save"] is JsonObject save && Str(save["action"]) is null && view["file"] is JsonObject file
                ? new JsonObject
                {
                    ["kind"] = "handler",
                    ["handler"] = PreviewPinAction.HandlerKey,
                    ["permission"] = model.EditPermission,   // owner-edit: the edit right of the record the file belongs to (m.x.edit when the model splits its rights, SCRUM-1302 G-CE)
                    ["parameters"] = new JsonObject { ["recordType"] = model.Key, ["file"] = file.DeepClone(), ["pins"] = pins.DeepClone() },
                }
                : null;
        if (!Movable.Contains(kind) || view["move"] is not null || IsFlowBoard(model, view)) return null;
        var parameters = new JsonObject { ["recordType"] = model.Key };
        if (kind == "board") { parameters["lane"] = Str(view["group"]); parameters["mode"] = "lane"; }
        else
        {
            parameters["start"] = Str(view["date"]);
            if (Str(view["end"]) is { } end) parameters["end"] = end;
            if (kind == "calendar" && Str(view["lane"]) is { } lane) parameters["lane"] = lane;
            parameters["mode"] = kind == "calendar" ? "day" : "span";   // the modes of ModelViews.MoveSteps
        }
        return new JsonObject
        {
            ["kind"] = "handler",
            ["handler"] = MoveHandler,
            ["permission"] = model.EditPermission,   // a move changes a record: m.x.edit when the model splits its rights (SCRUM-1302 G-CE), else m.x.write
            ["parameters"] = parameters,
        };
    }

    /// <summary>The model's <c>m.x.move</c> (<c>workflow.move</c>): a card dropped on a status takes the transition there; each transition needs its own right, so the action needs the read right.</summary>
    public static JsonObject WorkflowMoveAction(ModelInfo model) => new()
    {
        ["kind"] = "handler",
        ["handler"] = WorkflowMoveHandler,
        ["permission"] = ModelRecords.Permission(model.Module, model.Slug, "read"),
        ["parameters"] = new JsonObject { ["recordType"] = model.Key },
    };

    /// <summary>
    /// The data source at the screen's key (provider <c>model-view</c>): the kind of view, the fields it places rows by, the paths through lookups it shows, and its flags (a conflict's window is
    /// the view's date and end unless the flag names its own).
    /// </summary>
    public static JsonObject Source(ModelInfo model, JsonObject view)
    {
        var parameters = new JsonObject { ["recordType"] = model.Key, ["view"] = Kind(view) };
        if (Kind(view) == "attachments")   // SCRUM-1294 IB5: the file model, its owner, name and file fields
            foreach (var name in new[] { "model", "owner", "name", "file" })
                if (Str(view[name]) is { } value) parameters[name] = value;
        foreach (var part in new[] { "file", "pins" })   // SCRUM-1294 IB6b: what a preview reads
            if (view[part] is JsonObject previewPart) parameters[part] = previewPart.DeepClone();
        foreach (var name in ScreenFields.ViewOwnFields.Concat(ShownNames))
            if (Str(view[name]) is { } field) parameters[name] = field;
        var paths = ShownNames.Select(n => Str(view[n])).OfType<string>().Where(p => p.Contains('.')).Distinct().ToList();
        if (paths.Count > 0) parameters["paths"] = new JsonArray(paths.Select(p => (JsonNode?)p).ToArray());
        if (view["flags"] is JsonObject flags)
        {
            var copy = new JsonObject();
            if (Str(flags["overdue"]) is { } overdue) copy["overdue"] = overdue;
            if (flags["conflict"] is JsonObject conflict)
            {
                var c = (JsonObject)conflict.DeepClone();
                if (c["start"] is null && Str(view["date"]) is { } start) c["start"] = start;
                if (c["end"] is null && Str(view["end"]) is { } end) c["end"] = end;
                copy["conflict"] = c;
            }
            parameters["flags"] = copy;
        }
        return new JsonObject
        {
            ["kind"] = "grid",
            ["provider"] = Provider,
            ["permission"] = ModelRecords.Permission(model.Module, model.Slug, "read"),
            ["parameters"] = parameters,
        };
    }

    /// <summary>The default texts of a view, those of the shipped calendar and board pages.</summary>
    private static JsonObject Texts(bool flowBoard)
    {
        var texts = new JsonObject
        {
            ["loading"] = new JsonObject { ["en"] = "Loading", ["fa"] = "در حال بارگذاری" },
            ["empty"] = new JsonObject { ["en"] = "Nothing here", ["fa"] = "موردی نیست" },
            ["error"] = new JsonObject { ["en"] = "Could not load", ["fa"] = "بارگذاری نشد" },
            ["more"] = new JsonObject { ["en"] = "More", ["fa"] = "بیشتر" },
            ["today"] = new JsonObject { ["en"] = "Today", ["fa"] = "امروز" },
            ["previous"] = new JsonObject { ["en"] = "Previous", ["fa"] = "قبلی" },
            ["next"] = new JsonObject { ["en"] = "Next", ["fa"] = "بعدی" },
            ["jalali"] = new JsonObject { ["en"] = "Jalali", ["fa"] = "شمسی" },
            ["gregorian"] = new JsonObject { ["en"] = "Gregorian", ["fa"] = "میلادی" },
            ["uncategorized"] = new JsonObject { ["en"] = "Other", ["fa"] = "سایر" },
            ["moreItems"] = new JsonObject { ["en"] = "+{0} more", ["fa"] = "{0}+ مورد دیگر" },
        };
        if (flowBoard) texts["invalidMove"] = new JsonObject { ["en"] = "Only allowed transitions are accepted.", ["fa"] = "فقط گذارهای مجاز پذیرفته می‌شود." };
        return texts;
    }

    /// <summary>The marks of the flags a view names, in its order (the shipped maintenance calendar's).</summary>
    private static JsonArray Flags(JsonObject view)
    {
        var list = new JsonArray();
        if (view["flags"] is not JsonObject flags) return list;
        foreach (var (name, _) in flags)
            if (name == "overdue")
                list.Add(new JsonObject
                {
                    ["value"] = "overdue", ["label"] = new JsonObject { ["en"] = "Overdue", ["fa"] = "عقب‌افتاده" }, ["tone"] = "danger",
                    ["dayCount"] = new JsonObject { ["en"] = "{0} Overdue", ["fa"] = "{0} عقب‌افتاده" },
                });
            else if (name == "conflict")
                list.Add(new JsonObject
                {
                    ["value"] = "conflict", ["label"] = new JsonObject { ["en"] = "Conflict", ["fa"] = "تداخل" }, ["tone"] = "warning",
                    ["dayCount"] = new JsonObject { ["en"] = "{0} Conflict", ["fa"] = "{0} تداخل" },
                });
        return list;
    }

    private static JsonObject Text(string? en, string? fa, string slug) => new() { ["en"] = en ?? fa ?? slug, ["fa"] = fa ?? en ?? slug };

    /// <summary>The columns of a board or the lanes of a calendar: the choices of a choice field, the live statuses of the flow of a status field, else none (as the rows bring them).</summary>
    private static JsonArray Groups(ModelFieldInfo? field, ModelFlow? flow)
    {
        var groups = new JsonArray();
        if (field?.Type == "choice")
            foreach (var (slug, label) in field.Choices) groups.Add(new JsonObject { ["value"] = slug, ["label"] = label.DeepClone() });
        else if (field?.Type == "status" && flow is not null)
            foreach (var status in flow.Statuses.Where(s => !s.Retired)) groups.Add(new JsonObject { ["value"] = status.Slug, ["label"] = Text(status.En, status.Fa, status.Slug) });
        return groups;
    }

    /// <summary>
    /// The component instance of a view: the data-view (cards, kanban, calendar, timeline, gantt, tree) or the org chart in rows mode, at the source of <paramref name="screenKey"/>, its settings and
    /// inputs where the shipped pages put them. <paramref name="flow"/> is the model's workflow (the columns of a board on its status).
    /// </summary>
    public static JsonObject Instance(ModelInfo model, string screenKey, JsonObject view, ModelFlow? flow = null)
    {
        var kind = Kind(view);
        if (kind == "preview") return PreviewInstance(screenKey, view);   // SCRUM-1294 IB6b
        if (kind == "attachments") return AttachmentsInstance(screenKey, view);   // SCRUM-1294 IB5
        var id = screenKey.Replace('.', '-') + "-view";
        var itemUrl = model.Address + "/{id}";
        var title = Shown(model, Str(view["title"]) ?? model.TitleField ?? "id")!;
        JsonObject options;
        string component;
        if (kind == "org-chart")
        {
            component = "pems-org-chart";
            var rows = new JsonObject { ["url"] = Url(screenKey, view), ["id"] = "id", ["parent"] = Str(view["parent"]), ["title"] = title };
            if (Shown(model, Str(view["subtitle"])) is { } subtitle) rows["subtitle"] = subtitle;
            if (Shown(model, Str(view["badge"])) is { } badge) rows["badge"] = badge;
            rows["itemUrl"] = itemUrl;
            rows["kind"] = model.Title.DeepClone();
            // SCRUM-1294 IB8b: the filter (by the shown value of its field) and the staffing summary (raw values: empty is vacant, false inactive, the where values as stored)
            if (Shown(model, Str(view["filter"])) is { } filter) rows["filter"] = filter;
            if (view["summary"] is JsonObject summary && Str(summary["vacant"]) is { } vacant)
            {
                var counted = new JsonObject { ["vacant"] = vacant };
                if (Str(summary["active"]) is { } active) counted["active"] = active;
                if (summary["where"] is JsonObject where) counted["where"] = where.DeepClone();
                rows["summary"] = counted;
            }
            options = new JsonObject
            {
                ["id"] = id,
                ["rows"] = rows,
                ["backUrl"] = model.Address,
                ["texts"] = new JsonObject
                {
                    ["chartLabel"] = model.Title.DeepClone(),
                    ["back"] = new JsonObject { ["en"] = "Back to the list", ["fa"] = "بازگشت به فهرست" },
                    ["empty"] = new JsonObject { ["en"] = "Nothing here", ["fa"] = "موردی نیست" },
                    ["error"] = new JsonObject { ["en"] = "Could not load", ["fa"] = "بارگذاری نشد" },
                    ["loading"] = new JsonObject { ["en"] = "Loading", ["fa"] = "در حال بارگذاری" },
                },
            };
        }
        else
        {
            component = "data-view";
            var flowBoard = IsFlowBoard(model, view);
            var fields = new JsonObject { ["id"] = "id", ["title"] = title };
            foreach (var name in new[] { "subtitle", "badge", "image" })
                if (Shown(model, Str(view[name])) is { } shown) fields[name] = shown;
            foreach (var name in new[] { "date", "end", "parent" })
                if (Str(view[name]) is { } own) fields[name] = own;
            var groupField = kind == "board" ? Str(view["group"]) : kind == "calendar" ? Str(view["lane"]) : null;
            if (groupField is not null) fields["group"] = groupField;   // the raw value: the columns and lanes are matched by it
            if (view["flags"] is JsonObject) fields["flags"] = "flags";

            var height = view["height"]?.DeepClone() ?? JsonValue.Create(kind is "calendar" or "timeline" or "gantt" ? 720 : kind == "board" ? 640 : 560);
            options = new JsonObject { ["view"] = kind == "board" ? "kanban" : kind, ["height"] = height };
            if (Str(view["calendar"]) is { } calendar) options["calendar"] = calendar;
            if (Str(view["span"]) is { } span) options["span"] = span;
            if (kind == "calendar" && groupField is not null) options["lanes"] = true;
            if (kind == "tree") options["pageSize"] = 500;   // the whole tree on one page
            else if (view["pageSize"] is { } pageSize) options["pageSize"] = pageSize.DeepClone();

            options["id"] = id;
            options["url"] = Url(screenKey, view);
            options["fields"] = fields;
            options["texts"] = Texts(flowBoard);
            options["groups"] = Groups(model.Field(groupField), flow);
            if (MoveUrl(model, screenKey, view) is { } moveUrl)
            {
                options["moveUrl"] = moveUrl;
                if (view["move"] is null) options["moveFields"] = new JsonArray("version");   // a stale card is refused by the derived movers
                if (flowBoard) options["allowedField"] = "allowed";
            }
            options["itemUrl"] = itemUrl;
            var flags = Flags(view);
            if (flags.Count > 0) options["flags"] = flags;
        }
        var instance = new JsonObject { ["id"] = InstanceId, ["component"] = component, ["options"] = options };
        ComponentSettings.Split(instance);
        return instance;
    }

    /// <summary>
    /// The filter bar of a view (null without filters): a choice is a select of its choices, a status of the flow's live statuses, a lookup a select fed by the rows of its model
    /// (<c>bindings.filterOptions</c>, labelled by <paramref name="targetTitles"/>), yes or no for a flag, a date picker for a date, else text. The view reads the values from the page's query.
    /// </summary>
    public static JsonObject? FilterBar(ModelInfo model, string screenKey, JsonObject view, ModelFlow? flow = null, IReadOnlyDictionary<string, string?>? targetTitles = null)
    {
        var filters = Filters(view);
        if (filters.Count == 0) return null;
        var fields = new JsonArray();
        var bindings = new JsonArray();
        foreach (var path in filters)
        {
            var name = ParamName(path);
            var field = model.Field(path.Split('.')[0]);
            var item = new JsonObject { ["name"] = name, ["label"] = field?.Label.DeepClone() ?? new JsonObject { ["en"] = path, ["fa"] = path } };
            var type = path.Contains('.') ? "text" : field?.Type;
            if (type is "date" or "datetime") item["kind"] = "date";
            else if (type is "choice" or "status" or "bool" or "lookup")
            {
                item["kind"] = "select";
                var choices = type switch
                {
                    "choice" => Groups(field, null),
                    "status" => Groups(field, flow),
                    "bool" => new JsonArray(
                        new JsonObject { ["value"] = "true", ["label"] = new JsonObject { ["en"] = "Yes", ["fa"] = "بله" } },
                        new JsonObject { ["value"] = "false", ["label"] = new JsonObject { ["en"] = "No", ["fa"] = "خیر" } }),
                    _ => new JsonArray(),
                };
                if (choices.Count > 0) item["options"] = choices;
                if (type == "lookup" && field?.Target is { } target)
                {
                    var binding = new JsonObject { ["field"] = name, ["source"] = "/d/" + target, ["valueField"] = "id" };
                    if (targetTitles?.GetValueOrDefault(target) is { } label) binding["labelField"] = label;
                    bindings.Add(binding);
                }
            }
            else item["kind"] = "text";
            item["value"] = "{{params." + name + "}}";
            fields.Add(item);
        }
        var bar = new JsonObject
        {
            ["id"] = FiltersId,
            ["component"] = "page-filters",
            ["inputs"] = new JsonObject { ["id"] = screenKey.Replace('.', '-') + "-filters", ["resetUrl"] = "/" + screenKey.Replace('.', '/'), ["fields"] = fields },
        };
        if (bindings.Count > 0) bar["bindings"] = new JsonObject { ["filterOptions"] = bindings };
        return bar;
    }

    /// <summary>The parts of a view on a page: its filter bar (when it has filters), then the view.</summary>
    private static JsonArray Parts(ModelInfo model, string screenKey, JsonObject view, ModelFlow? flow, IReadOnlyDictionary<string, string?>? targetTitles)
    {
        var parts = new JsonArray();
        if (FilterBar(model, screenKey, view, flow, targetTitles) is { } bar) parts.Add(bar);
        parts.Add(Instance(model, screenKey, view, flow));
        if (UploadButton(model, view) is { } upload) parts.Add(upload);   // SCRUM-1294 IB5
        return parts;
    }

    /// <summary>The page of a <c>custom</c> screen with a view: the view alone (and its filter bar), under the screen's title, for who may read the model.</summary>
    public static JsonObject Page(ModelInfo model, string screenKey, JsonObject view, ModelFlow? flow = null, IReadOnlyDictionary<string, string?>? targetTitles = null) => new()
    {
        ["layout"] = "detail-page",
        ["permission"] = ModelRecords.Permission(model.Module, model.Slug, "read"),
        ["regions"] = new JsonObject { ["content"] = Parts(model, screenKey, view, flow, targetTitles) },
    };

    /// <summary>
    /// A derived page with the view of its screen. A list (template <c>entity-list</c>): the view (and its filter bar) replaces the grid, and the list's new and export buttons stay, with their
    /// permissions. A detail or any other page: the view is added after its parts, as a section.
    /// </summary>
    public static JsonObject Expand(ModelInfo model, string screenKey, JsonObject view, JsonObject page, ModelFlow? flow = null, IReadOnlyDictionary<string, string?>? targetTitles = null)
    {
        if (Str(page["template"]) == "entity-list")
        {
            var args = page["args"] as JsonObject ?? new JsonObject();
            var regions = new JsonObject { ["content"] = Parts(model, screenKey, view, flow, targetTitles) };
            var toolbar = new JsonArray();
            if (Str(args["newUrl"]) is { } newUrl)
            {
                var add = new JsonObject
                {
                    ["id"] = "new", ["component"] = "button", ["settings"] = new JsonObject { ["tone"] = "primary" },
                    ["inputs"] = new JsonObject { ["label"] = args["newLabel"]?.DeepClone() ?? DefaultTexts.Json(DefaultTexts.Text("new")), ["href"] = newUrl },
                };
                if (Str(args["newPermission"]) is { } permission) add["permission"] = permission;
                toolbar.Add(add);
            }
            if (Str(args["exportUrl"]) is { } exportUrl)
                toolbar.Add(new JsonObject
                {
                    ["id"] = "export", ["component"] = "button", ["settings"] = new JsonObject { ["tone"] = "neutral" },
                    ["inputs"] = new JsonObject { ["label"] = new JsonObject { ["en"] = "Export", ["fa"] = "خروجی" }, ["href"] = exportUrl },
                });
            if (toolbar.Count > 0) regions["toolbar"] = toolbar;
            var list = new JsonObject { ["layout"] = page["layout"]?.DeepClone() ?? JsonValue.Create("list-page") };
            if (page["permission"] is { } read) list["permission"] = read.DeepClone();
            list["regions"] = regions;
            return list;
        }
        var result = (JsonObject)page.DeepClone();
        if (result["regions"] is not JsonObject pageRegions) result["regions"] = pageRegions = new JsonObject();
        if (pageRegions["content"] is not JsonArray content) pageRegions["content"] = content = new JsonArray();
        content.Add(Instance(model, screenKey, view, flow));
        if (UploadButton(model, view) is { } upload) content.Add(upload);   // SCRUM-1294 IB5
        return result;
    }

    // ---- SCRUM-1294 (IB6b): the preview of a record's file with its comment pins

    private static TranslatableText T(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    /// <summary>A pin posted for a file that is not the previewed file of its record (VDR's AddPin refuses a file that is not a submission's main file).</summary>
    public static readonly TranslatableText PinOffPreview = T("A pin is placed only on the previewed file of the record.", "نشانه فقط روی فایلِ در حال پیش‌نمایشِ رکورد گذاشته می‌شود.");

    /// <summary>A pin save by a user without the write right of the record the file belongs to (<c>save.permission: owner-edit</c>).</summary>
    public static readonly TranslatableText PinNotAllowed = T("You may not change this record.", "اجازه‌ی تغییر این رکورد را ندارید.");

    /// <summary>The component template a preview expands to (reused as it is: no new template).</summary>
    public const string PreviewTemplate = "def:entity-file-preview";

    /// <summary>
    /// The preview instance: <c>def:entity-file-preview</c> with the previewed file at the screen's source (<c>f.part=file</c>, a row <c>{ id, src, title }</c>), its pins (<c>f.part=pins</c>) when
    /// the view has pins, and the save of a pin when the view has <c>save</c>: <c>save.action</c> when it names one (until the pages convert, the existing pin actions keep numbering the comments), else the derived
    /// <c>preview.pin</c> at the screen's key (<see cref="MoveAction"/>). No save, read-only pins.
    /// </summary>
    private static JsonObject PreviewInstance(string screenKey, JsonObject view)
    {
        var source = "/d/" + screenKey + "?f.id={{params.id|url}}&f.part=";
        var inputs = new JsonObject { ["id"] = screenKey.Replace('.', '-') + "-preview", ["url"] = source + "file", ["idField"] = "id", ["srcField"] = "src", ["titleField"] = "title" };
        if (view["pins"] is JsonObject)
        {
            inputs["annotationsUrl"] = source + "pins";
            if (view["save"] is JsonObject save) inputs["saveUrl"] = "/a/" + (Str(save["action"]) is { Length: > 0 } action ? action : screenKey);   // the named action, else the derived pin save at the screen's key
        }
        return new JsonObject { ["id"] = InstanceId, ["component"] = PreviewTemplate, ["inputs"] = inputs };
    }

    private static string? Cell(object? value) => value switch
    {
        null or DBNull => null,
        string s => s,
        DateTime d => d.ToString("s", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };

    /// <summary>Whether a row holds the <c>where</c> of a preview's file: each field <c>{ "eq": v }</c>, <c>{ "eq-ci": v }</c> (case ignored) or <c>{ "not": v }</c> (<c>{ "not": null }</c>: not empty).</summary>
    public static bool Holds(JsonObject? where, IReadOnlyDictionary<string, object?> row)
    {
        if (where is null) return true;
        foreach (var (field, node) in where)
        {
            if (node is not JsonObject condition || condition.Count != 1) return false;
            var (op, operand) = condition.Single();
            var value = Cell(row.GetValueOrDefault(field));
            var wanted = operand is null ? null : Str(operand) ?? operand.ToJsonString();
            var ok = op switch
            {
                "eq" => string.Equals(value, wanted, StringComparison.Ordinal),
                "eq-ci" => string.Equals(value, wanted, StringComparison.OrdinalIgnoreCase),
                "not" => wanted is null ? !string.IsNullOrEmpty(value) : !string.Equals(value, wanted, StringComparison.Ordinal),
                _ => false,
            };
            if (!ok) return false;
        }
        return true;
    }

    private static int Compare(object? a, object? b)
    {
        if (a is null or DBNull) return b is null or DBNull ? 0 : -1;
        if (b is null or DBNull) return 1;
        if (a is IConvertible && b is IConvertible && a is not string && b is not string && a is not DateTime && b is not DateTime)
            return Convert.ToDecimal(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDecimal(b, CultureInfo.InvariantCulture));
        return string.CompareOrdinal(Cell(a), Cell(b));   // dates as ISO text, so they sort as dates
    }

    /// <summary>
    /// The previewed file among the file rows of one record: those that hold <c>where</c> (and, with <c>src</c>, have that field set), the first by <c>order</c> (<c>-uploaded-at</c> newest first),
    /// a tie (or no order) going to the newest row (the highest id). Null when none is left. Eng-doc: the newest <c>.pdf</c> (case ignored); VDR: the highest revision with a file, whatever its
    /// extension or upload date.
    /// </summary>
    public static IReadOnlyDictionary<string, object?>? PreviewedFile(JsonObject file, IEnumerable<IReadOnlyDictionary<string, object?>> rows)
    {
        var kept = rows.Where(r => Holds(file["where"] as JsonObject, r));
        if (Str(file["src"]) is { } src) kept = kept.Where(r => !string.IsNullOrEmpty(Cell(r.GetValueOrDefault(src))));
        var order = Str(file["order"]);
        var field = order?.TrimStart('-');
        var down = order?.StartsWith('-') == true;
        var sorted = kept.ToList();
        sorted.Sort((a, b) =>
        {
            var c = field is null ? 0 : Compare(a.GetValueOrDefault(field), b.GetValueOrDefault(field)) * (down ? -1 : 1);
            return c != 0 ? c : -Compare(a.GetValueOrDefault("id"), b.GetValueOrDefault("id"));
        });
        return sorted.FirstOrDefault();
    }

    private static readonly Regex Place = new(@"\{([a-z0-9][a-z0-9-]*)\}", RegexOptions.Compiled);

    /// <summary>The label of a pin: the <c>label</c> text with each <c>{field}</c> filled from the row (<c>{comment-no}: {comment-text}</c>), else the row's <c>note</c>.</summary>
    public static string Label(JsonObject pins, IReadOnlyDictionary<string, object?> row)
        => Str(pins["label"]) is { } template
            ? Place.Replace(template, m => Cell(row.GetValueOrDefault(m.Groups[1].Value)) ?? "")
            : Str(pins["note"]) is { } note ? Cell(row.GetValueOrDefault(note)) ?? "" : "";

    /// <summary>
    /// The pins of the previewed file, as the annotator reads them (<c>{ id, page, x, y, note }</c>, the note being the label): the pin rows of the record that have a page; with <c>pins.file</c> only
    /// those placed on the previewed file (VDR: that submission), without it those of every file of the record (eng-doc).
    /// </summary>
    public static List<Dictionary<string, object?>> Pins(JsonObject pins, IEnumerable<IReadOnlyDictionary<string, object?>> rows, object? previewedId)
    {
        var page = Str(pins["page"]) ?? "page";
        var x = Str(pins["x"]) ?? "x";
        var y = Str(pins["y"]) ?? "y";
        var onFile = Str(pins["file"]);
        var result = new List<Dictionary<string, object?>>();
        foreach (var row in rows)
        {
            if (row.GetValueOrDefault(page) is null or DBNull) continue;
            if (onFile is not null && Cell(row.GetValueOrDefault(onFile)) != Cell(previewedId)) continue;
            result.Add(new Dictionary<string, object?>
            {
                ["id"] = row.GetValueOrDefault("id"), ["page"] = row.GetValueOrDefault(page), ["x"] = row.GetValueOrDefault(x), ["y"] = row.GetValueOrDefault(y), ["note"] = Label(pins, row),
            });
        }
        return result;
    }

    /// <summary>
    /// The values a pin save writes on the pin model, or why not, in the order of the old pin actions: the write right of the record (<paramref name="ownerEdit"/>, <c>save.permission:
    /// owner-edit</c>; the pin model's own create right does not stand in for it), then the posted file must be the previewed file of its record (<paramref name="previewedOfOwner"/>). The record
    /// (<c>pins.owner</c>) comes from the posted file row, the file (<c>pins.file</c>) is that row, and page, x, y and the note are the posted ones.
    /// </summary>
    public static (Dictionary<string, object?>? Values, TranslatableText? Refusal) PinSave(JsonObject view, IReadOnlyDictionary<string, object?>? postedFile,
        IReadOnlyDictionary<string, object?>? previewedOfOwner, bool ownerEdit, IReadOnlyDictionary<string, string?> posted)
    {
        if (!ownerEdit) return (null, PinNotAllowed);
        if (view["file"] is not JsonObject file || view["pins"] is not JsonObject pins || postedFile is null || previewedOfOwner is null
            || Cell(postedFile.GetValueOrDefault("id")) is not { } fileId || fileId != Cell(previewedOfOwner.GetValueOrDefault("id")))
            return (null, PinOffPreview);
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (Str(pins["owner"]) is { } owner && Str(file["owner"]) is { } fileOwner) values[owner] = postedFile.GetValueOrDefault(fileOwner);
        if (Str(pins["file"]) is { } onFile) values[onFile] = postedFile.GetValueOrDefault("id");
        foreach (var (name, field) in new[] { ("page", Str(pins["page"])), ("x", Str(pins["x"])), ("y", Str(pins["y"])), ("note", Str(pins["note"])) })
            if (field is not null) values[field] = posted.GetValueOrDefault(name);
        return (values, null);
    }

    // ---- SCRUM-1294 (IB5): the files of a record

    /// <summary>
    /// The attachments instance: <c>def:related-table</c> (reused) over the rows of the screen's source (<c>f.id</c>: the record), newest first, the name linking to the file's
    /// <c>/a/</c> address (shown in the page for PDF, images and text, else downloaded), and the upload date.
    /// </summary>
    /// <summary>
    /// SCRUM-1294 (IB5): the upload button of an attachments view: the file model's create form (<c>/m/x/new</c>, which carries the file and the reference fields, SCRUM-1302) with the
    /// <c>owner</c> preset to the record shown (<c>?owner=m.x%2F{id}</c>). Shown to who may change the record (owner-edit, the model's edit permission); the save checks the file model's
    /// create right and the owner's edit right again (RecordFormInputs.CheckOwnersAsync). Null for any other view.
    /// </summary>
    public static JsonObject? UploadButton(ModelInfo model, JsonObject view)
    {
        if (Kind(view) != "attachments" || Str(view["model"]) is not { } files || files.Split('.') is not [var module, var slug] || Str(view["owner"]) is not { } owner) return null;
        return new JsonObject
        {
            ["id"] = "upload",
            ["component"] = "button",
            ["settings"] = new JsonObject { ["tone"] = "primary" },
            ["permission"] = model.EditPermission,
            ["inputs"] = new JsonObject
            {
                ["label"] = new JsonObject { ["en"] = "Upload a file", ["fa"] = "بارگذاری فایل" },
                ["href"] = "/" + module + "/" + slug + "/new?" + Uri.EscapeDataString(owner) + "=" + Uri.EscapeDataString(model.Key + "/") + "{{params.id|url}}",
            },
        };
    }

    private static JsonObject AttachmentsInstance(string screenKey, JsonObject view) => new()
    {
        ["id"] = InstanceId,
        ["component"] = "def:related-table",
        ["inputs"] = new JsonObject
        {
            ["id"] = screenKey.Replace('.', '-') + "-files",
            ["title"] = new JsonObject { ["en"] = "Files", ["fa"] = "فایل‌ها" },
            ["url"] = "/d/" + screenKey + "?f.id={{params.id|url}}",
            ["idField"] = "id",
            ["columns"] = new JsonArray(
                new JsonObject { ["key"] = "name", ["header"] = new JsonObject { ["en"] = "File", ["fa"] = "فایل" }, ["width"] = 300, ["href"] = "{raw.preview}" },
                new JsonObject { ["key"] = "created-at", ["header"] = new JsonObject { ["en"] = "Uploaded", ["fa"] = "بارگذاری" }, ["type"] = "datetime", ["width"] = 160 },
                new JsonObject { ["key"] = "created-by", ["header"] = new JsonObject { ["en"] = "By", ["fa"] = "توسط" }, ["width"] = 160 }),
        },
    };

    /// <summary>The owner value of a record in a reference field (A8): <c>m.x/id</c>.</summary>
    public static string OwnerOf(string modelKey, int id) => new ReferenceValue(modelKey, id).ToString();

    /// <summary>
    /// The files of a record as the list shows them: newest first (upload time, then id), each with <c>name</c> (the <c>name</c> field, else the stored file's name) and <c>preview</c>, the
    /// <c>/a/</c> address of its file field (<see cref="RecordFiles.PreviewSrc"/>); a row without a stored file has no preview.
    /// </summary>
    public static List<Dictionary<string, object?>> Attachments(IEnumerable<Dictionary<string, object?>> rows, string fileModelKey, string? nameField, string? fileField)
    {
        var (module, model) = fileModelKey.Split('.') is [var m, var x] ? (m, x) : (fileModelKey, "");
        var list = rows.OrderByDescending(r => ModelViews.Time(r.GetValueOrDefault("created-at")) ?? DateTime.MinValue).ThenByDescending(r => RecordLookups.Id(r.GetValueOrDefault("id")) ?? 0).ToList();
        foreach (var row in list)
        {
            var key = fileField is null ? null : Cell(row.GetValueOrDefault(fileField));
            row["name"] = (nameField is null ? null : Cell(row.GetValueOrDefault(nameField))) ?? (key is null ? null : Path.GetFileName(key));
            row["preview"] = string.IsNullOrEmpty(key) ? null : RecordFiles.PreviewSrc(module, model, key, Cell(row.GetValueOrDefault("id")));
        }
        return list;
    }
}
