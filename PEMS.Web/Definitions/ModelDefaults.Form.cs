using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Web.Definitions;

/// <summary>The form of a model and the actions that save, switch, delete and export its rows.</summary>
public static partial class ModelDefaults
{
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
            case "decimal":
                field["kind"] = "number";
                field["step"] = f.Scale <= 0 ? "1" : "0." + new string('0', Math.Min(f.Scale, 10) - 1) + "1";
                break;
            case "number" or "date" or "datetime":
                field["kind"] = Lines.InputType(f.Type);
                break;
            case "bool": field["kind"] = "switch"; break;
            case "lookup":
                field["kind"] = "select";
                // a lookup with a label of its own has its own options, m.x.<field>.options (TargetOptions)
                field["optionsFrom"] = f.TargetLabel is not null ? model + "." + f.Slug + "." + OptionsSuffix : f.Target + "." + OptionsSuffix;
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
            if (model.Field(Str(field["name"])) is { Type: "choice" } f && field["options"] is null && field["optionsFrom"] is null)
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
        var shown = fields.OfType<JsonObject>().Select(f => Str(f["name"])).ToHashSet(StringComparer.Ordinal);
        // SCRUM-1302: a cascading lookup whose own field the arrangement leaves out keeps its full list (the save rule still checks it)
        foreach (var cascading in fields.OfType<JsonObject>().Where(c => c["dependsOn"] is not null && !shown.Contains(Str(c["dependsOn"]))))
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
            var names = (s["fields"] as JsonArray ?? []).Select(Str).Where(n => n is not null && shown.Contains(n)).Select(n => (JsonNode?)n).ToArray();
            if (names.Length == 0 || Str(s["slug"]) is not { } key) continue;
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
