using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Web.Definitions;

// the derived list screen of a model
public static partial class ModelDefaults
{
    /// <summary>
    /// The list screen <c>/m/x</c>: the grid of the fields (or the arranged ones) with open, edit and delete in every row, the new button and the export.
    /// Each button carries the permission of the action it calls (open <c>m.x.read</c>, new and edit <c>m.x.write</c>, delete <c>m.x.delete</c>), so the
    /// page engine shows it only to who may use it; new and edit only while the model's form (<paramref name="form"/>, the modes the form <c>m.x</c> really
    /// offers) offers create and edit. Open carries the permission of the detail screen it leads to (<paramref name="detail"/>: a whole page names its own,
    /// else <c>m.x.read</c>).
    /// </summary>
    public static JsonObject ListPage(ModelInfo model, ScreenArrangement? arrangement = null, FormOffer? form = null, ScreenArrangement? detail = null)
    {
        arrangement ??= ScreenArrangement.None;
        form ??= FormOffer.All;
        var read = model.ReadPermission;
        var open = Str(detail?.Page?["permission"]) is { Length: > 0 } detailPermission ? detailPermission : read;
        var columns = ListColumns(model, arrangement);
        var rowActions = RowButtons(model, arrangement, form, open);
        if (rowActions.Count > 0) columns.Add(Lines.Over(Lines.ButtonsColumn(null, rowActions), []));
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
            args["newLabel"] = arrangement.NewLabel?.DeepClone() ?? DefaultTexts.Json(DefaultTexts.Text("new"));   // the screen's label of the new button
            args["newPermission"] = model.CreatePermission;   // shown only to who may add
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

    private static JsonArray ListColumns(ModelInfo model, ScreenArrangement arrangement)
    {
        var columns = new JsonArray();
        foreach (var f in arrangement.Pick(model, f => !f.Multiline, system: true))
        {
            var column = new JsonObject
            {
                ["key"] = HasLabel(f) ? LabelColumn(f.Slug) : f.Slug, ["header"] = (f.ShortLabel ?? f.Label).DeepClone(), ["type"] = ColumnType(f.Type),
            };
            if (HasLabel(f)) { column["sortable"] = false; column["filterable"] = false; }
            columns.Add(column);
        }
        return columns;
    }

    /// <summary>The row buttons the list screen offers, all three by default; <paramref name="open"/> is the permission of the detail screen.</summary>
    private static JsonArray RowButtons(ModelInfo model, ScreenArrangement arrangement, FormOffer form, string? open)
    {
        var rowActions = new JsonArray();
        void Link(string key, string address, string? permission, JsonObject? label = null)
        {
            var link = new JsonObject { ["key"] = key, ["url"] = model.Address + address, ["method"] = "get" };
            if (label is not null) link["label"] = label.DeepClone();
            link["permission"] = permission;
            rowActions.Add(link);
        }
        if (arrangement.Offers("open")) Link("open", "/{id}", open, arrangement.OpenLabel);
        if (arrangement.Offers("edit") && form.Edit) Link("edit", "/{id}/edit", model.EditPermission);
        if (arrangement.Offers(ToggleSuffix) && !model.System)   // the active switch of a row, when the list screen names it
            rowActions.Add(new JsonObject
            {
                ["key"] = ToggleSuffix, ["url"] = "/a/" + model.Key + "." + ToggleSuffix, ["method"] = "post",
                ["confirm"] = Lines.ToggleQuestion(), ["permission"] = model.EditPermission,
            });
        if (arrangement.Offers("delete") && !model.System)   // a system model is read-only
            rowActions.Add(new JsonObject
            {
                ["key"] = "delete", ["url"] = "/a/" + model.Key + ".delete", ["method"] = "post", ["tone"] = "danger",
                ["confirm"] = T($"Delete this {Lang(model.Title, "en")} row?", $"این ردیف «{Lang(model.Title, "fa")}» حذف شود؟"),
                ["permission"] = model.DeletePermission,
            });
        return rowActions;
    }
}
