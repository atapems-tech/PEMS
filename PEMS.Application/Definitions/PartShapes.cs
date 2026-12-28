using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>
/// the short way to write a table, a grid, a record or the filters among the <c>parts</c> of a page, written out before the page is read, so the engine gets
/// the same part as before:
/// <list type="bullet">
/// <item>The part names in <c>table</c>, <c>grid</c> or <c>record</c> the address it shows, in place of its component; the settings, inputs and bindings such a
/// part always has are the default;</item>
/// <item>What else the component is given (columns, fields, title) stands on the part itself, and its id is <c>inputId</c>, or the id of the part;</item>
/// <item>The fields of the filters stand in <c>filters</c>; a field shows the value of the page of its own name, and names in <c>source</c> the address its
/// choices are read from;</item>
/// <item>The buttons of the rows stand in <c>buttons</c>, as in a list; one that names no method posts to an action (<c>/a/</c>) and opens anything
/// else.</item>
/// </list>
/// The same holds for the parts of a component and of the page of a screen. A part that names its component stays as it is.
/// tools/unify/part_shapes.py holds the same rules.
/// </summary>
public static class PartShapes
{
    private const string Component = "component", Components = "components", Settings = "settings", Inputs = "inputs", Bindings = "bindings",
        Id = "id", Columns = "columns",
        Method = "method";
    private const string Buttons = "buttons", ButtonsWidth = "buttonsWidth", InputId = "inputId";
    private const string Filters = "filters", Name = "name", Source = "source", ValueField = "valueField";
    private const int Wide = 260;   // the column of the buttons, as in a list

    private static readonly string[] Held = [Settings, Inputs, Bindings];
    private static readonly string[] Choice = [Source, ValueField, "labelField", "searched"];   // what a field of the filters says of its choices

    // what a part says itself; everything else is what its component is given
    private static readonly CatalogInputs PartOwn = CatalogInputs.Of("page.instance");
    private static readonly HashSet<string> Own = [.. PartOwn, "table", "grid", "record", "list", "blocks", "tiles", FilteredParts.Filtered, Source, Filters,
        Buttons, ButtonsWidth, InputId];

    /// <summary>The regions of a page with every part written out; <paramref name="regions"/> itself is not changed.</summary>
    public static JsonNode WholeRegions(JsonNode regions)
        => FilteredParts.Whole(regions) is not JsonObject named ? regions.DeepClone()
            : new JsonObject(named.Select(r => KeyValuePair.Create(r.Key, r.Value is JsonArray parts ? new JsonArray(parts.Select(Whole).ToArray())
                : r.Value?.DeepClone())));

    /// <summary>The sections of a container with the parts of its components and of the page of its screen written out; the given sections are not
    /// changed.</summary>
    public static JsonObject WholeSections(JsonObject payload)
    {
        if (payload[DefinitionSections.Screen]?["page"]?["regions"] is null && payload[Components] is null) return payload;
        var whole = payload.DeepClone().AsObject();
        if (whole[DefinitionSections.Screen]?["page"] is JsonObject page) WriteOut(page);
        foreach (var (_, component) in whole[Components] as JsonObject ?? [])
            if (component?["payload"] is JsonObject made) WriteOut(made);
        return whole;
    }

    private static void WriteOut(JsonObject holder)
    {
        if (holder["regions"] is JsonObject regions) holder["regions"] = WholeRegions(regions);
        if (holder["instances"] is JsonArray parts) holder["instances"] = new JsonArray(parts.Select(Whole).ToArray());
    }

    /// <summary>The component the part at this place has when it is written out; null for a place that holds no part.</summary>
    public static string? ComponentAt(JsonNode regions, string region, int index)
        => WholeRegions(regions)[region] is JsonArray parts && index >= 0 && index < parts.Count ? Word((parts[index] as JsonObject)?[Component]) : null;

    /// <summary>Whether a property that stands on a short part is given to its component.</summary>
    public static bool IsInput(string name) => !Own.Contains(name);

    /// <summary>A copy of the part with everything written out.</summary>
    public static JsonNode? Whole(JsonNode? written)
    {
        if (written is not JsonObject part || part.ContainsKey(Component) || Held.Any(h => part[h] is not (null or JsonObject))
            || DefaultOf(part) is not { } whole) return written?.DeepClone();
        var beside = part.Where(p => !Own.Contains(p.Key));
        foreach (var held in Held)
        {
            IEnumerable<KeyValuePair<string, JsonNode?>> said = part[held] as JsonObject ?? [];
            if (held == Inputs) said = said.Prepend(KeyValuePair.Create(Id, part[part.ContainsKey(InputId) ? InputId : Id])).Concat(beside);
            var full = Lines.Over(whole[held] as JsonObject ?? [], said);
            if (held == Inputs) AddButtons(part, full);
            whole.Remove(held);
            if (full.Count > 0) whole[held] = full;
        }
        foreach (var (name, value) in part)
            if (PartOwn.Contains(name) && !Held.Contains(name)) whole[name] = value?.DeepClone();
        return whole;
    }

    // the component of the part, with the settings, inputs and bindings it has when it says nothing else; null for a part that shows no address
    private static JsonObject? DefaultOf(JsonObject part)
    {
        if (Word(part["table"]) is { } table)
            return new() { [Component] = "def:related-table", [Inputs] = new JsonObject { ["url"] = table, ["idField"] = "id", ["density"] = "compact" } };
        if (Word(part["grid"]) is { } grid)
            return new() { [Component] = "data-grid", [Settings] = new JsonObject { ["variant"] = "embedded", ["density"] = "compact" },
                [Inputs] = new JsonObject { ["url"] = grid } };
        if (Word(part["record"]) is { } record)
            return new() { [Component] = "record-view",
                [Bindings] = new JsonObject { ["record"] = new JsonObject { ["source"] = record, ["idField"] = "id", ["id"] = "{{params.id}}" } } };
        if (part[Filters] is JsonArray fields)
        {
            var whole = new JsonObject { [Component] = "page-filters",
                [Inputs] = new JsonObject { ["fields"] = new JsonArray(fields.Select(Filter).ToArray()) } };
            var choices = fields.OfType<JsonObject>().Where(f => f.ContainsKey(Source)).Select(ChoicesOf).ToArray();
            if (choices.Length > 0) whole[Bindings] = new JsonObject { ["filterOptions"] = new JsonArray(choices) };
            return whole;
        }
        return null;
    }

    // a field of the filters without its choices, with the value of the page of its name
    private static JsonNode? Filter(JsonNode? written)
        => written is JsonObject field
            ? Lines.Over(new JsonObject { ["value"] = $"{{{{params.{Word(field[Name])}}}}}" }, field.Where(p => !Choice.Contains(p.Key)))
            : written?.DeepClone();

    private static JsonNode? ChoicesOf(JsonObject field)
        => Lines.Over(new JsonObject { ["field"] = field[Name]?.DeepClone(), [ValueField] = "value" }, field.Where(p => Choice.Contains(p.Key)));

    private static void AddButtons(JsonObject part, JsonObject inputs)
    {
        if (part[Buttons] is not JsonArray buttons || inputs[Columns] is not JsonArray columns) return;
        columns.Add((JsonNode)new JsonObject
        {
            ["key"] = "_actions", ["type"] = "actions", ["width"] = part[ButtonsWidth]?.DeepClone() ?? Wide, ["sortable"] = false, ["filterable"] = false,
            ["actions"] = new JsonArray(buttons.Select(Button).ToArray()),
        });
    }

    private static JsonNode? Button(JsonNode? written)
    {
        var button = written?.DeepClone();
        if (button is JsonObject named && !named.ContainsKey(Method) && Word(named["url"]) is { } url)
            named[Method] = url.StartsWith("/a/", StringComparison.Ordinal) ? "post" : "get";
        return button;
    }
}
