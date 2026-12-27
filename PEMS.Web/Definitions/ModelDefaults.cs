using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Web.Definitions;

// SCRUM-1258 (W2-C of SCRUM-1250, design §3.1a, §3.2, §3.4d): what the engine derives from a model when no definition says otherwise. A model owns every fact about its data (type, size, label,
// required, choices, lookups); from it come the list, detail, create and edit screens, the save, delete and export actions, the option source used by lookups, and the menu entry under its
// module. Every key and address is built from the slugs only, so no engine knows any module. A written Screen definition wins: a screen of the model with purpose list, detail or form arranges
// the derived screen (fields, order, sort, sections, columns), and a screen with its own "page" or "form" replaces it whole. Nothing derived has a row in the store: it is not shipped, exported or
// edited, and a stored definition of the same kind and key always wins.

/// <summary>The derived definitions of a model, as payloads. Pure, so it is tested without a database.</summary>
public static partial class ModelDefaults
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
    private static string Lang(JsonObject text, string language) => Str(text[language]) ?? "";

    /// <summary>The label column of a lookup, choice or status field in the grid rows (an underscore never occurs in a slug, so it never meets a field).</summary>
    public static string LabelColumn(string slug) => slug + "_label";

    private static bool HasLabel(ModelFieldInfo f) => f.Type is "lookup" or "choice" or "status" or ModelReferences.Type;

    private static string ColumnType(string type) => Lines.ShownType(type) ?? "text";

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
    /// The option source <c>m.x.f.options</c> of a lookup with a <c>targetLabel</c>: the active rows of its target, labelled as the field is, and with <c>labelWith: "model"</c> read with the read
    /// right of <paramref name="owner"/> (<see cref="RecordChoicesOf"/>).
    /// </summary>
    public static JsonObject TargetOptions(ModelFieldInfo field, ModelInfo owner)
    {
        var parameters = new JsonObject { ["recordType"] = field.Target, ["label"] = RecordLookups.WithoutPaths(field.TargetLabel!) };
        if (field.LabelByModel) { parameters[RecordChoicesOf.Model] = owner.Key; parameters[RecordChoicesOf.Field] = field.Slug; }
        return new JsonObject { ["kind"] = "provider", ["provider"] = "record-options", ["parameters"] = parameters };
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
            ["backLabel"] = Lines.BackToList(),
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
}
