using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1258 (W2-C of SCRUM-1250, design §3.1a, §3.2, §3.4d): what the engine derives from a model when no definition says otherwise. A model owns every fact about its data (type, size, label,
// required, choices, lookups); from it come the list, detail, create and edit screens, the save, delete and export actions, the option source used by lookups, and the menu entry under its
// module. Every key and address is built from the slugs only, so no engine knows any module. A written Screen definition wins: a screen of the model with purpose list, detail or form arranges
// the derived screen (fields, order, sort, sections, columns), and a screen with its own "page" or "form" replaces it whole. Nothing derived has a row in the store: it is not shipped, exported or
// edited, and a stored definition of the same kind and key always wins.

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

    /// <summary>A data source over the rows of the model, read with its read right.</summary>
    private static JsonObject Source(ModelInfo model, JsonObject parameters, string provider = "record")
        => new() { ["kind"] = "grid", ["provider"] = provider, ["permission"] = model.ReadPermission, ["parameters"] = parameters };

    /// <summary>An action of a handler; over the rows of the model unless <paramref name="parameters"/> says otherwise.</summary>
    private static JsonObject Handler(ModelInfo model, string handler, string? permission, JsonObject? parameters = null)
        => new() { ["kind"] = "handler", ["handler"] = handler, ["permission"] = permission, ["parameters"] = parameters ?? new JsonObject { ["recordType"] = model.Key } };

    /// <summary>The field that labels a row of the model: its title field, else the id.</summary>
    private static string LabelField(ModelInfo model)
        => model.TitleField is { } t && (model.Field(t) is not null || RecordSql.ModelSystemColumns.Contains(t, StringComparer.Ordinal)) ? t : "id";

    /// <summary>The active rows of the model with these fields.</summary>
    private static JsonObject ActiveRows(ModelInfo model, IEnumerable<string> fields) => new()
    {
        ["recordType"] = model.Key,
        ["fields"] = new JsonArray(fields.Where(n => n != "id").Distinct(StringComparer.Ordinal).Select(n => (JsonNode?)n).ToArray()),
        ["where"] = new JsonObject { ["is-active"] = true },
    };

    /// <summary>
    /// The grid data source <c>m.x</c>: every field, <c>is-active</c> and <c>created-at</c>, the text fields searched, newest first (or the list screen's sort), and the label of each lookup, choice and
    /// status field. <paramref name="targetTitles"/> gives the title field of each lookup's target model (its id when it has none).
    /// </summary>
    public static JsonObject Grid(ModelInfo model, ScreenArrangement? list = null, IReadOnlyDictionary<string, string?>? targetTitles = null, ScreenArrangement? detail = null)
    {
        var shown = new[] { list, detail }.SelectMany(a => a?.Fields ?? []).Where(n => ModelInfo.SystemField(n) is not null);   // SCRUM-1274: a system column the list or the detail page shows
        var fields = model.Fields.Select(f => f.Slug).Concat(["is-active", "created-at", .. shown]).Distinct(StringComparer.Ordinal).Select(n => (JsonNode?)n).ToArray();
        var lookups = new JsonArray();
        foreach (var f in model.Fields.Where(HasLabel))
        {
            var lookup = new JsonObject { ["name"] = LabelColumn(f.Slug), ["field"] = f.Slug };
            // SCRUM-1302 (E1-A9 part a): a lookup to a platform entity is labelled by its targetLabel, read through the catalog with the entity's own read rights (RecordLookups)
            if (f.Type == ModelReferences.Type && f.TargetLabel is { } entityLabel) lookup["label"] = entityLabel;   // SCRUM-1302 (A8): a model target is labelled by its own title field
            if (f.Type == "lookup") lookup["label"] = f.TargetLabel ?? (f.Target is not null && targetTitles?.GetValueOrDefault(f.Target) is { } title ? title : null) ?? "id";
            lookups.Add(lookup);
        }
        var sort = list?.Sort is { } s && (model.Field(s.TrimStart('-')) ?? ModelInfo.SystemField(s.TrimStart('-'))) is not null ? s : "-created-at";
        return Source(model, new JsonObject
        {
            ["recordType"] = model.Key,
            ["fields"] = new JsonArray(fields),
            ["search"] = new JsonArray(model.Fields.Where(f => f.Type == "text").Select(f => (JsonNode?)f.Slug).ToArray()),
            ["sort"] = new JsonArray((JsonNode?)sort),
            ["lookups"] = lookups,
        });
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
        var label = LabelField(model);
        var parameters = ActiveRows(model, filterFields.Append(label));
        parameters["value"] = "id";
        parameters["label"] = label;
        if (label != "id") parameters["sort"] = new JsonArray((JsonNode?)label);
        return Source(model, parameters);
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
        var label = LabelField(model);
        var parameters = ActiveRows(model, [label, parent.Slug]);
        parameters["nodes"] = new JsonObject { ["parent"] = parent.Slug, ["label"] = label };
        if (label != "id") parameters["sort"] = new JsonArray((JsonNode?)label);
        if (model.Field(label) is { Type: "text" }) parameters["search"] = new JsonArray((JsonNode?)label);
        return Source(model, parameters);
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
        foreach (var f in arrangement.Pick(model, f => !f.Multiline, system: true))
        {
            var column = new JsonObject { ["key"] = HasLabel(f) ? LabelColumn(f.Slug) : f.Slug, ["header"] = (f.ShortLabel ?? f.Label).DeepClone(), ["type"] = ColumnType(f.Type) };   // SCRUM-1270: the short title
            if (HasLabel(f)) { column["sortable"] = false; column["filterable"] = false; }
            columns.Add(column);
        }
        // SCRUM-1270: the row buttons the list screen offers (buttons), all three by default
        var rowActions = new JsonArray();
        void Link(string key, string address, string? permission, JsonObject? label = null)
        {
            var link = new JsonObject { ["key"] = key, ["url"] = model.Address + address, ["method"] = "get" };
            if (label is not null) link["label"] = label.DeepClone();
            link["permission"] = permission;
            rowActions.Add(link);
        }
        if (arrangement.Offers("open")) Link("open", "/{id}", open, arrangement.OpenLabel);   // SCRUM-1270: the screen's label of the open button
        if (arrangement.Offers("edit") && form.Edit) Link("edit", "/{id}/edit", model.EditPermission);   // SCRUM-1302 (G-CE)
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
                ["permission"] = model.DeletePermission,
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
            args["newLabel"] = arrangement.NewLabel?.DeepClone() ?? DefaultTexts.Json(DefaultTexts.Text("new"));   // SCRUM-1270: the screen's label of the new button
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
        foreach (var f in arrangement.Pick(model, system: true))
        {
            var field = new JsonObject { ["key"] = HasLabel(f) ? LabelColumn(f.Slug) : f.Slug, ["label"] = f.Label.DeepClone(), ["type"] = ColumnType(f.Type) };
            if (f.Multiline) field["wide"] = true;
            fields.Add(field);
        }
        var args = new JsonObject
        {
            ["id"] = model.Key + "-record",
            ["url"] = "/d/" + model.Key,
            ["idField"] = "id",
            ["fields"] = fields,
            ["backUrl"] = model.Address,
            ["backLabel"] = T("Back to the list", "بازگشت به فهرست"),
        };
        if (editable)
        {
            args["editHref"] = model.Address + "/{{params.id|url}}/edit";   // SCRUM-1260: the slug address of the edit screen, /m/x/{id}/edit
            args["editLabel"] = DefaultTexts.Json(DefaultTexts.RowActionLabel("edit")!);   // SCRUM-1279: the standard texts are in default-texts.json
            args["editPermission"] = model.EditPermission;   // SCRUM-1270: shown only to who may save; SCRUM-1302 (G-CE): who may change
        }
        if (workflow)
        {
            args["workflowUrl"] = "/d/" + model.Key + "." + WorkflowSuffix + "?f.id={{params.id|url}}";
            if (!model.DerivedOff.Contains(ModelDerivedOff.Transition)) args["workflowAction"] = "/a/" + model.Key + "." + TransitionSuffix;   // SCRUM-1250: turned off, no step buttons
        }
        return new JsonObject { ["layout"] = "detail-page", ["permission"] = model.ReadPermission, ["template"] = "entity-details", ["args"] = args };
    }

    /// <summary>SCRUM-1264: the data source <c>m.x.workflow</c> of the detail screen: the record's statuses, the transitions the user may take, and its history (<see cref="ModelWorkflowProvider"/>).</summary>
    public static JsonObject WorkflowSource(ModelInfo model) => Source(model, new JsonObject { ["recordType"] = model.Key }, "model-workflow");

    /// <summary>
    /// SCRUM-1264: the action <c>m.x.transition</c> the transition buttons post to (<c>workflow.transition</c>); it needs the read right, and each transition its own <c>m.x.{transition}</c>.
    /// Back to the page it came from.
    /// </summary>
    public static JsonObject TransitionAction(ModelInfo model)
    {
        var action = Handler(model, "workflow.transition", model.ReadPermission);
        action["success"] = T("Step done.", "گام انجام شد.");
        return action;
    }

    /// <summary>
    /// The input of a field in the derived form of the model <paramref name="model"/> (<c>m.x</c>; it names the derived options of a lookup to a platform entity); null for a field the form does not
    /// write (a status belongs to its workflow, a file to an upload action).
    /// </summary>
    public static JsonObject? FormField(ModelFieldInfo f, string? model = null)
    {
        if (f.Type is "status") return null;
        var field = new JsonObject { ["name"] = f.Slug, ["label"] = f.Label.DeepClone() };
        FieldKind(field, f, model);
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

    /// <summary>The kind of the input of a field, with what that kind needs: its choices, its size, its step or where its options come from.</summary>
    private static void FieldKind(JsonObject field, ModelFieldInfo f, string? model)
    {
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
            case "text" when f.Choices.Count > 0:   // SCRUM-1420: the choices are offered, another text a row holds stays
            case "choice":
                field["kind"] = "select";
                field["options"] = ChoiceOptions(f);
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
    }

    /// <summary>SCRUM-1258: the options of a field with choices, in the model's order (value what the field holds, label the choice's title in fa and en).</summary>
    public static JsonArray ChoiceOptions(ModelFieldInfo f)
        => new(f.Choices.Select(c => (JsonNode?)new JsonObject { ["value"] = c.Value, ["label"] = c.Label.DeepClone() }).ToArray());

    /// <summary>
    /// SCRUM-1420: the option source <c>m.x.f.options</c> of a field with choices, or of the status (<see cref="Listed"/>): a form field names it (<c>optionsFrom</c>), a page filter reads it
    /// (<c>/d/m.x.f.options</c>), so a choice changed in the model changes there too. It holds titles only, no row of the model, so it has no permission of its own; null without choices.
    /// </summary>
    public static JsonObject? ListedOptions(ModelFieldInfo f, ModelFlow? flow)
        => Listed(f, flow) is { Count: > 0 } items ? new JsonObject { ["kind"] = "static", ["items"] = items } : null;

    /// <summary>What a field may hold, as options: the live statuses of the <paramref name="flow"/> of a status field, else its choices.</summary>
    public static JsonArray Listed(ModelFieldInfo f, ModelFlow? flow)
        => f.Type != "status" ? ChoiceOptions(f)
            : new((flow?.Statuses ?? []).Where(s => !s.Retired).Select(s => (JsonNode?)new JsonObject { ["value"] = s.Slug, ["label"] = T(s.Title("en"), s.Title("fa")) }).ToArray());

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
        // SCRUM-1270: the screen's titles of the two modes
        var newTitle = arrangement.Titles?["create"] as JsonObject ?? T($"New {Lang(model.Title, "en")}", $"ثبت {Lang(model.Title, "fa")}");
        var editTitle = arrangement.Titles?["edit"] as JsonObject ?? T($"Edit {Lang(model.Title, "en")}", $"ویرایش {Lang(model.Title, "fa")}");
        var form = new JsonObject
        {
            ["id"] = id ?? model.Key,
            ["title"] = newTitle.DeepClone(),
            ["permission"] = model.SavePermission,   // SCRUM-1302 (G-CE)
            ["actionKey"] = model.Key + ".save",
            ["columns"] = arrangement.Columns ?? 2,
            ["warnOnLeave"] = true,
            ["cancelUrl"] = model.Address,
            ["fields"] = fields,
            ["modes"] = new JsonObject
            {
                [FormModes.Create] = new JsonObject { ["title"] = newTitle.DeepClone() },
                [FormModes.Edit] = new JsonObject { ["title"] = editTitle.DeepClone() },
            },
        };
        if (arrangement.OpenIn is { } openIn) form["openIn"] = openIn;   // SCRUM-1270: where the form opens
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
        var action = Handler(model, "record.save", model.SavePermission, parameters);   // SCRUM-1302 (G-CE): the handler checks create or edit per row
        action["success"] = T($"{Lang(model.Title, "en")} saved.", $"{Lang(model.Title, "fa")} ذخیره شد.");
        action["redirect"] = exposure?.AfterSave == "list" ? model.Address : model.Address + "/{id}";
        return action;
    }

    /// <summary>
    /// SCRUM-1302: the active switch <c>m.x.toggle</c> of one row: <c>record.toggle</c> flips the system column is-active, under the model's edit right (m.x.edit with split rights, else
    /// m.x.write) and the row access, with the same stamps and rollups as any change of the row (RecordWrites writes no history for a change; the flow history is the status moves').
    /// </summary>
    public static JsonObject ToggleAction(ModelInfo model)
    {
        var action = Handler(model, "record.toggle", model.EditPermission);
        action["success"] = T("Status changed.", "وضعیت تغییر کرد.");
        action["redirect"] = model.Address;
        return action;
    }

    /// <summary>The delete action <c>m.x.delete</c> of one row (refused while another row points to it).</summary>
    public static JsonObject DeleteAction(ModelInfo model)
    {
        var action = Handler(model, "record.delete", model.DeletePermission);   // SCRUM-1270: its own permission
        action["success"] = T("Row deleted.", "ردیف حذف شد.");
        return action;
    }

    /// <summary>The export action <c>m.x.export</c>: the rows of the grid <c>m.x</c> (with the search, sort and filters posted) as an Excel file with the field labels as headers.</summary>
    public static JsonObject ExportAction(ModelInfo model)
    {
        var columns = new JsonArray();
        foreach (var f in model.Fields.Where(f => !f.Multiline))
            columns.Add(new JsonObject { ["field"] = HasLabel(f) ? LabelColumn(f.Slug) : f.Slug, ["header"] = f.Label.DeepClone() });
        return Handler(model, "file.export", model.ReadPermission, new JsonObject
        {
            ["dataSource"] = model.Key,
            ["format"] = "xlsx",
            ["fileName"] = model.Module + "-" + model.Slug,
            ["title"] = model.Title.DeepClone(),
            ["columns"] = columns,
        });
    }
}
