using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Web.Definitions;

// the derived list screen of a model
public static partial class ModelDefaults
{
    /// <summary>The list screen <c>/m/x</c>: the grid of the fields (or the arranged ones) with open, edit and delete in every row, the new button and the
    /// export. Each button carries the permission of the action it calls (open <c>m.x.read</c>, new and edit <c>m.x.write</c>, delete <c>m.x.delete</c>), so
    /// the page engine shows it only to who may use it.</summary>
    public static JsonObject ListPage(ModelInfo model, ScreenArrangement? arrangement = null, FormOffer? form = null, ScreenArrangement? detail = null)
    {
        arrangement ??= ScreenArrangement.None;
        form ??= FormOffer.All;
        var read = model.ReadPermission;
        var open = Str(detail?.Page?["permission"]) is { Length: > 0 } detailPermission ? detailPermission : read;
        var columns = ListColumns(model, arrangement);
        var rowActions = RowButtons(model, arrangement, form, open);
        if (rowActions.Count > 0) columns.Add(Lines.Over(Lines.ButtonsColumn(null, rowActions), []));
        var adds = arrangement.Offers("new") && form.Create;
        // the screen's label of the new button, else the standard one
        var args = model.Places.ListOf(columns, !adds ? null : arrangement.NewLabel ?? DefaultTexts.Json(DefaultTexts.Text("new")));
        (args["id"], args["idField"], args["variant"], args["density"]) = (model.Key, "id", "default", "comfortable");
        if (adds) args["newPermission"] = model.CreatePermission;   // shown only to who may add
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
                ["key"] = ShownName(f), ["header"] = (f.ShortLabel ?? f.Label).DeepClone(), ["type"] = ColumnType(f.Type),
            };
            if (HasLabel(f)) { column["sortable"] = false; column["filterable"] = false; }
            columns.Add(column);
        }
        return columns;
    }

    private static JsonArray RowButtons(ModelInfo model, ScreenArrangement arrangement, FormOffer form, string? open)
    {
        var rowActions = new JsonArray();
        // the button of every list, with what the derived one asks and says
        void Offer(string name, bool given, string? permission, string? said = null, JsonObject? text = null)
        {
            if (!given || !arrangement.Offers(name)) return;
            var button = model.Places.Button(name);
            if (said is not null && text is not null) button[said] = text.DeepClone();
            button["permission"] = permission;
            rowActions.Add((JsonNode)button);
        }
        Offer("open", true, open, "label", arrangement.OpenLabel);
        Offer("edit", form.Edit, model.EditPermission);
        Offer(ToggleSuffix, !model.System, model.EditPermission);   // the active switch of a row, when the list screen names it
        Offer("delete", !model.System, model.DeletePermission,   // a system model is read-only
            "confirm", EngineJson("model.deleteRow", Msg(Lang(model.Title, "en"), Lang(model.Title, "fa"))));
        return rowActions;
    }
}
