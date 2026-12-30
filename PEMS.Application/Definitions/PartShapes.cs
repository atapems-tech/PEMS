using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>The short way to write a table, a grid, a record or the filters among the <c>parts</c> of a page, written out before the page is
/// read: the engine knows the long form alone.</summary>
public static class PartShapes
{
    private const string Component = "component", Components = "components", Settings = "settings", Inputs = "inputs", Bindings = "bindings",
        Id = "id", Columns = "columns",
        Method = "method";
    private const string Buttons = "buttons", ButtonsWidth = "buttonsWidth", InputId = "inputId";
    private const string Blocks = "blocks", Tiles = "tiles", Value = "value";
    private const string Filters = "filters", Name = "name", Source = "source", ValueField = "valueField";
    private const int Wide = 260;   // the column of the buttons, as in a list

    private static readonly string[] Held = [Settings, Inputs, Bindings];
    private static readonly string[] Choice = [Source, ValueField, "labelField", "searched"];   // what a field of the filters says of its choices

    // what a part says itself; everything else is what its component is given
    private static readonly CatalogInputs PartOwn = CatalogInputs.Of("page.instance");
    private static readonly HashSet<string> Own = [.. PartOwn, "table", "grid", "record", "list", Blocks, Tiles, FilteredParts.Filtered, Source, Filters,
        Buttons, ButtonsWidth, InputId];

    /// <summary>The regions of a page with every part written out; <paramref name="regions"/> itself is not changed.</summary>
    public static JsonNode WholeRegions(JsonNode regions)
        => FilteredParts.Whole(regions) is not JsonObject named ? regions.DeepClone()
            : new JsonObject(named.Select(r => KeyValuePair.Create(r.Key, r.Value is JsonArray parts ? new JsonArray(parts.SelectMany(Written).ToArray())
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
        if (holder["instances"] is JsonArray parts) holder["instances"] = new JsonArray(parts.SelectMany(Written).ToArray());
    }

    // what a part gives when it is written out: itself, its texts, or one component for each of its figures
    private static IEnumerable<JsonNode?> Written(JsonNode? written)
    {
        if (written is not JsonObject part || part.ContainsKey(Component)) return [Whole(written)];
        if (part[Blocks] is JsonArray blocks)
            return [Lines.Over(new() { [Component] = "content-blocks", [Inputs] = new JsonObject { [Id] = part[Id]?.DeepClone(), [Blocks] = blocks.DeepClone() } },
                part.Where(p => p.Key != Blocks))];
        return part[Tiles] is not JsonArray tiles ? [Whole(written)] : tiles.OfType<JsonObject>().Select(tile => (JsonNode?)Lines.Over(new()
        {
            [Component] = "kpi-tile",
            [Inputs] = new JsonObject(tile.Where(p => !PartOwn.Contains(p.Key) && p.Key != Value).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))),
            [Bindings] = new JsonObject
            {
                ["record"] = new JsonObject { [Source] = part[Source]?.DeepClone(), ["first"] = true, ["map"] = new JsonObject { [Value] = tile[Value]?.DeepClone() } },
            },
        }, part.Where(p => p.Key is not (Tiles or Source)).Concat(tile.Where(p => PartOwn.Contains(p.Key)))));
    }

    /// <summary>The component the part at this place has when it is written out; null for a place that holds no part.</summary>
    public static string? ComponentAt(JsonNode regions, string region, int index)
        => regions[region] is JsonArray parts && index >= 0 && index < parts.Count ? Word((Whole(parts[index]) as JsonObject)?[Component]) : null;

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
            return new() { [Component] = "def:related-table", [Inputs] = new JsonObject { ["url"] = table, ["idField"] = "id" } };
        if (Word(part["grid"]) is { } grid)
            return new() { [Component] = "data-grid", [Inputs] = new JsonObject { ["url"] = grid } };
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
