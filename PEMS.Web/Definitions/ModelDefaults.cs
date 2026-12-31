using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Web.Definitions;

// What the engine derives from a model when no definition says otherwise. Every key and address is built from the slugs only, so no engine knows any module.

/// <summary>The derived definitions of a model, as payloads. Pure, so it is tested without a database.</summary>
public static partial class ModelDefaults
{
    public const string DetailSuffix = "_detail";
    public const string OptionsSuffix = "options";
    /// <summary>The grid source <c>m.x.options-grid</c> a cascading lookup to the model reloads its choices from (<see cref="OptionsGrid"/>).</summary>
    public const string OptionsGridSuffix = "options-grid";
    /// <summary>The grid source <c>m.x.tree-nodes</c> the tree picker of the model's own tree lookup reads one level at a time
    /// (<see cref="TreeNodes"/>).</summary>
    public const string TreeNodesSuffix = "tree-nodes";

    /// <summary>The last slug of a model's active switch <c>m.x.toggle</c> (<see cref="ToggleAction"/>).</summary>
    public const string ToggleSuffix = "toggle";
    /// <summary>The data source <c>m.x.workflow</c> (the record's statuses, transitions and history) and the action <c>m.x.transition</c> of a model with a
    /// workflow.</summary>
    public const string WorkflowSuffix = "workflow", TransitionSuffix = "transition";
    public static readonly IReadOnlyList<string> Actions = ["save", "delete", "export"];

    private static JsonObject T(string en, string fa) => new() { ["en"] = en, ["fa"] = fa };
    private static string Lang(JsonObject text, string language) => Str(text[language]) ?? "";

    /// <summary>The label column of a lookup, choice or status field in the grid rows (an underscore never occurs in a slug, so it never meets a
    /// field).</summary>
    public static string LabelColumn(string slug) => Lines.LabelColumn(slug);

    private static bool HasLabel(ModelFieldInfo f) => f.Type is "lookup" or "choice" or "status";

    // the column of the grid rows that shows a field
    private static string ShownName(ModelFieldInfo f) => HasLabel(f) ? LabelColumn(f.Slug) : f.Slug;

    private static string ColumnType(string type) => Lines.ShownType(type) ?? "text";

    private static JsonObject Source(ModelInfo model, JsonObject parameters, string provider = "record")
        => new() { ["kind"] = "grid", ["provider"] = provider, ["permission"] = model.ReadPermission, ["parameters"] = parameters };

    /// <summary>An action of a handler; over the rows of the model unless <paramref name="parameters"/> says otherwise.</summary>
    private static JsonObject Handler(ModelInfo model, string handler, string? permission, JsonObject? parameters = null)
        => new() { ["kind"] = "handler", ["handler"] = handler, ["permission"] = permission, ["parameters"] = parameters
            ?? new JsonObject { ["model"] = model.Key } };

    /// <summary>The field that labels a row of the model: its title field, else the id.</summary>
    private static string LabelField(ModelInfo model)
        => model.TitleField is { } t && (model.Field(t) is not null || RecordSql.ModelSystemColumns.Contains(t, StringComparer.Ordinal)) ? t : "id";

    private static JsonObject ActiveRows(ModelInfo model, IEnumerable<string> fields) => new()
    {
        ["model"] = model.Key,
        ["fields"] = new JsonArray(fields.Where(n => n != "id").Distinct(StringComparer.Ordinal).Select(n => (JsonNode?)n).ToArray()),
        ["where"] = new JsonObject { ["is-active"] = true },
    };

    /// <summary>The grid data source <c>m.x</c>: every field, <c>is-active</c> and <c>created-at</c>, the text fields searched, newest first (or the list
    /// screen's sort), and the label of each lookup, choice and status field.</summary>
    public static JsonObject Grid(ModelInfo model, ScreenArrangement? list = null, IReadOnlyDictionary<string, string?>? targetTitles = null,
        ScreenArrangement? detail = null)
    {
        // a system column the list or the detail page shows
        var shown = new[] { list, detail }.SelectMany(a => a?.Fields ?? []).Where(n => ModelInfo.SystemField(n) is not null);
        var fields = model.Fields.Select(f => f.Slug).Concat(["is-active", "created-at", .. shown]).Distinct(StringComparer.Ordinal).Select(n => (JsonNode?)n)
            .ToArray();
        var lookups = new JsonArray();
        foreach (var f in model.Fields.Where(HasLabel))
        {
            var lookup = new JsonObject { ["name"] = LabelColumn(f.Slug), ["field"] = f.Slug };
            if (f.Type == "lookup")
                lookup["label"] = f.TargetLabel ?? (f.Target is not null && targetTitles?.GetValueOrDefault(f.Target) is { } title ? title : null) ?? "id";
            lookups.Add(lookup);
        }
        var sort = list?.Sort is { } s && (model.Field(s.TrimStart('-')) ?? ModelInfo.SystemField(s.TrimStart('-'))) is not null ? s : "-created-at";
        return Source(model, new JsonObject
        {
            ["model"] = model.Key,
            ["fields"] = new JsonArray(fields),
            ["search"] = new JsonArray(model.Fields.Where(f => f.Type == "text").Select(f => (JsonNode?)f.Slug).ToArray()),
            ["sort"] = new JsonArray((JsonNode?)sort),
            ["lookups"] = lookups,
        });
    }

    /// <summary>The option source <c>m.x.options</c> used by the lookups to the model and the choice fields whose list it is: active rows, value the id,
    /// label the model's title field, unless the model says others (<see cref="ModelInfo.Options"/>).</summary>
    public static JsonObject Options(ModelInfo model)
    {
        var parameters = new JsonObject { ["model"] = model.Key };
        if (model.TitleField is { } title) parameters["label"] = title;
        foreach (var (name, said) in model.Options ?? []) parameters[name] = said?.DeepClone();
        return new JsonObject { ["kind"] = "provider", ["provider"] = "record-options", ["parameters"] = parameters };
    }

    /// <summary>The words the rows of <paramref name="owner"/> hold in a field (<c>"choices": "used"</c>), under the read right and the row access of the
    /// model.</summary>
    public static JsonObject UsedOptions(ModelFieldInfo field, ModelInfo owner)
        => new()
        {
            ["kind"] = "provider", ["provider"] = "record-options",
            ["parameters"] = new JsonObject { ["model"] = owner.Key, ["value"] = field.Slug, ["label"] = field.Slug,
                [RecordOptionsProvider.Distinct] = true, ["activeOnly"] = false, [RecordOptionRows.Key] = 200 },
        };

    public static JsonObject TargetOptions(ModelFieldInfo field, ModelInfo owner)
    {
        var parameters = new JsonObject { ["model"] = field.Target, ["label"] = RecordLookups.WithoutPaths(field.TargetLabel!) };
        if (field.LabelByModel) { parameters[RecordChoicesOf.Of] = owner.Key; parameters[RecordChoicesOf.Field] = field.Slug; }
        return new JsonObject { ["kind"] = "provider", ["provider"] = "record-options", ["parameters"] = parameters };
    }

    /// <summary>The grid source <c>m.x.options-grid</c> of a model that a cascading lookup points to.</summary>
    public static JsonObject OptionsGrid(ModelInfo model, IEnumerable<string> filterFields)
    {
        var label = LabelField(model);
        var parameters = ActiveRows(model, filterFields.Append(label));
        parameters["value"] = "id";
        parameters["label"] = label;
        if (label != "id") parameters["sort"] = new JsonArray((JsonNode?)label);
        return Source(model, parameters);
    }

    /// <summary>The parent field of the model's tree, the first lookup of the model to itself marked <c>tree</c>; null when the model has none.</summary>
    public static ModelFieldInfo? TreeParent(ModelInfo model) => model.Fields.FirstOrDefault(f => f.Type == "lookup" && f.Tree && f.Target == model.Key);

    /// <summary>The grid source <c>m.x.tree-nodes</c> of a model with a tree (<paramref name="parent"/>, its tree lookup): its active rows one level at a time,
    /// as the tree picker (pems-tree-select) asks them.</summary>
    public static JsonObject TreeNodes(ModelInfo model, ModelFieldInfo parent)
    {
        var label = LabelField(model);
        var parameters = ActiveRows(model, [label, parent.Slug]);
        parameters["nodes"] = new JsonObject { ["parent"] = parent.Slug, ["label"] = label };
        if (label != "id") parameters["sort"] = new JsonArray((JsonNode?)label);
        if (model.Field(label) is { Type: "text" }) parameters["search"] = new JsonArray((JsonNode?)label);
        return Source(model, parameters);
    }

    /// <summary>The detail screen <c>/m/x/{id}</c>: the read-only fields (or the arranged ones) of the row of <c>params.id</c>, with back to the list and
    /// edit.</summary>
    public static JsonObject DetailPage(ModelInfo model, ScreenArrangement? arrangement = null, bool workflow = false, bool editable = true)
    {
        arrangement ??= ScreenArrangement.None;
        var fields = new JsonArray();
        foreach (var f in arrangement.Pick(model, system: true))
        {
            var field = new JsonObject { ["key"] = ShownName(f), ["label"] = f.Label.DeepClone(), ["type"] = ColumnType(f.Type) };
            if (f.Multiline) field["wide"] = true;
            if (f.Type == RecordFiles.FileType) Lines.WriteFile(field, model.Key, f.Slug);
            fields.Add(field);
        }
        var args = new JsonObject
        {
            ["id"] = model.Key + "-record",
            ["url"] = model.Places.Rows,
            ["idField"] = "id",
            ["fields"] = fields,
            ["backUrl"] = model.Places.List,
            ["backLabel"] = Shipped("page.backToList"),
        };
        if (editable)
        {
            args["editHref"] = model.Places.EditOf("{{params.id|url}}");
            args["editLabel"] = DefaultTexts.Json(DefaultTexts.RowActionLabel("edit")!);   // the standard texts are in default-texts.json
            args["editPermission"] = model.EditPermission;   // shown only to who may save; Who may change
        }
        if (workflow)
        {
            args["workflowUrl"] = "/d/" + model.Key + "." + WorkflowSuffix + "?f.id={{params.id|url}}";
            // turned off, no step buttons
            if (!model.DerivedOff.Contains(ModelDerivedOff.Transition)) args["workflowAction"] = "/a/" + model.Key + "." + TransitionSuffix;
        }
        return new JsonObject { ["layout"] = "detail-page", ["permission"] = model.ReadPermission, ["template"] = "entity-details", ["args"] = args };
    }

    /// <summary>The data source <c>m.x.workflow</c> of the detail screen: the record's statuses, the transitions the user may take, and its history
    /// (<see cref="ModelWorkflowProvider"/>).</summary>
    public static JsonObject WorkflowSource(ModelInfo model) => Source(model, new JsonObject { ["model"] = model.Key }, "model-workflow");

    /// <summary>The action <c>m.x.file</c>: the file a record holds, for who reads the record.</summary>
    public static JsonObject FileAction(ModelInfo model)
        => Handler(model, FileDownloadAction.HandlerKey, model.ReadPermission, new JsonObject { ["model"] = model.Key, ["inline"] = true });

    /// <summary>The action <c>m.x.transition</c> the transition buttons post to (<c>workflow.transition</c>); it needs the read right, and each transition its
    /// own <c>m.x.{transition}</c>.</summary>
    public static JsonObject TransitionAction(ModelInfo model)
    {
        var action = Handler(model, "workflow.transition", model.ReadPermission);
        action["success"] = EngineJson("model.stepDone");
        return action;
    }
}
