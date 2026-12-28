using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>Where the usual list, form and record of a model stand, and what follows from it: at the addresses of a page and a form of the definition
/// (<c>/p/x</c>, <c>/f/x</c>), or at the slug address of the model (<c>/m/x</c>). tools/unify/section_sources.py holds the same rules.</summary>
public sealed record ModelPlaces(string Key, string Rows, string List, string New, string Open, string Edit, string Named)
{
    /// <summary>True at the slug address of the model.</summary>
    public bool OfModel { get; private init; }

    public static ModelPlaces OfPage(string key)
        => new(key, $"/d/{key}-grid", "/p/" + key, "/f/" + key, $"/p/{key}{Lines.DetailsSuffix}?id={{id}}", $"/f/{key}/{{id}}", key + "-");

    public static ModelPlaces AtModel(string model)
    {
        var address = "/" + model.Replace('.', '/');
        return new(model, "/d/" + model, address, address + "/new", address + "/{id}", address + "/{id}/edit", model + ".") { OfModel = true };
    }

    /// <summary>The width of the column of the buttons that says none.</summary>
    public int ButtonsWidth => OfModel ? 220 : 260;

    /// <summary>The address of the form of the record that <paramref name="id"/> names in a page.</summary>
    public string EditOf(string id) => Edit.Replace("{id}", id, StringComparison.Ordinal);

    /// <summary>A button of a row. A name of its own is a link unless it says post; at the address of the model it leads to the form of that name.</summary>
    public JsonObject Button(string? name) => name switch
    {
        "open" => Link(name, Open),
        "details" when OfModel => Link(name, Open),
        "edit" => Link(name, Edit),
        "toggle" => new() { ["key"] = name, ["url"] = $"/a/{Named}toggle", ["method"] = "post", ["confirm"] = Shipped("page.toggleQuestion") },
        "delete" => new() { ["key"] = name, ["url"] = $"/a/{Named}delete", ["method"] = "post", ["tone"] = "danger" },
        _ => Link(name, OfModel ? $"/f/{Named}{name}/{{id}}" : null),
    };

    /// <summary>A button a list writes by its name alone. At the address of the model "delete" stays a link: a button to the delete action would make the
    /// action exist, which only a screen that arranges the derived list asks for.</summary>
    public JsonObject Written(string? name) => OfModel && name == "delete" ? Link(name, $"/f/{Named}{name}/{{id}}") : Button(name);

    private static JsonObject Link(string? name, string? address) => new() { ["key"] = name, ["url"] = address, ["method"] = "get" };

    /// <summary>What the component of the list is given: the rows, the key of the saved views, the columns, and with a label the button of a new
    /// record.</summary>
    public JsonObject ListOf(JsonArray columns, JsonNode? newLabel)
    {
        var args = new JsonObject { ["url"] = Rows, ["viewsKey"] = Key, ["columns"] = columns };
        if (newLabel is not null) (args["newUrl"], args["newLabel"]) = (New, newLabel.DeepClone());
        return args;
    }
}
