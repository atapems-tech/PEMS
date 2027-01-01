using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>The short way to write the <c>parts</c> of a page, written out before the page is read: a part names its component, or what it shows
/// (a table, a grid, a record, a chart, filters), and what it says beside its own words is what its component is given.</summary>
public static class PartShapes
{
    private const string Component = "component", Components = "components", Settings = "settings", Inputs = "inputs", Bindings = "bindings",
        Id = "id", Columns = "columns",
        Method = "method";
    private const string Buttons = "buttons", ButtonsWidth = "buttonsWidth", InputId = "inputId";
    private const string Blocks = "blocks", Tiles = "tiles", Value = "value", Chart = "chart";
    private const string RelatedTable = "def:related-table", DataGrid = "data-grid", RecordView = "record-view", EntityChart = "def:entity-chart";
    private const string Filters = "filters", Name = "name", Source = "source", ValueField = "valueField";
    private const string Regions = "regions", Instances = "instances";
    private const int Wide = 260;   // the column of the buttons, as in a list

    private static readonly IReadOnlyDictionary<string, string> NoNames = new Dictionary<string, string>();
    private static readonly string[] Held = [Settings, Inputs, Bindings];
    private static readonly string[] Choice = [Source, ValueField, "labelField", "searched"];   // what a field of the filters says of its choices

    // what a part says itself; everything else is what its component is given
    private static readonly HashSet<string> PartOwn = [.. CatalogInputs.Of("page.instance"), "if", "each", "as"];   // the last three in a template
    private static readonly HashSet<string> Own = [.. PartOwn, "table", "grid", "record", "list", Chart, Blocks, Tiles, FilteredParts.Filtered, Source, Filters,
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
        if (payload[DefinitionSections.Screen]?["page"]?[Regions] is null && payload[Components] is null) return payload;
        var (whole, fields) = (payload.DeepClone().AsObject(), new Lines(payload));
        if (whole[DefinitionSections.Screen]?["page"] is JsonObject page) WriteOut(page, fields);
        foreach (var (_, component) in whole[Components] as JsonObject ?? [])
            if (component?["payload"] is JsonObject made) WriteOut(made, fields);
        return whole;
    }

    private static void WriteOut(JsonObject holder, Lines fields)
    {
        if (holder[Regions] is JsonObject regions) holder[Regions] = WholeRegions(regions);
        if (holder[Instances] is JsonArray parts) holder[Instances] = new JsonArray(parts.SelectMany(Written).ToArray());
        foreach (var part in (holder[Regions] as JsonObject ?? []).Select(r => r.Value).Append(holder[Instances]).OfType<JsonArray>().SelectMany(p => p)
            .OfType<JsonObject>())
        {
            var component = Word(part[Component]);
            if (component is RelatedTable or DataGrid) WriteNames(part, Columns, name => fields.PartColumn(name, null));
            if (component == RecordView) WriteNames(part, "fields", name => Lines.Over(fields.DetailField(name, NoNames), []));
        }
    }

    // a column or a field written as its name alone; a page of a model does this itself, as it knows the rows
    private static void WriteNames(JsonObject part, string input, Func<string, JsonNode?> whole)
    {
        if (part[Inputs] is JsonObject inputs && inputs[input] is JsonArray lines)
            inputs[input] = new JsonArray(lines.Select(line => Word(line) is { } name ? whole(name) : line?.DeepClone()).ToArray());
    }

    // what a part gives when it is written out: itself, its texts, or one component for each of its figures
    private static IEnumerable<JsonNode?> Written(JsonNode? written)
    {
        if (written is not JsonObject part || part.ContainsKey(Component)) return [Whole(written)];
        if (part[Blocks] is JsonArray blocks)
            return [Lines.Over(new() { [Component] = "content-blocks", [Inputs] = new JsonObject { [Id] = part[Id]?.DeepClone(), [Blocks] = blocks.DeepClone() } },
                part.Where(p => p.Key != Blocks))];
        // a figure without a name of its own has the name of the part, the next ones with their number
        return part[Tiles] is not JsonArray tiles ? [Whole(written)] : tiles.OfType<JsonObject>().Select((tile, i) => (JsonNode?)Lines.Over(new()
        {
            [Component] = "kpi-tile",
            [Inputs] = new JsonObject(tile.Where(p => !PartOwn.Contains(p.Key) && p.Key is not (Value or Source)).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))),
            [Bindings] = new JsonObject
            {
                ["record"] = new JsonObject { [Source] = (tile[Source] ?? part[Source])?.DeepClone(), ["first"] = true, ["map"] = new JsonObject { [Value] = tile[Value]?.DeepClone() } },
            },
        }, part.Where(p => p.Key is not (Tiles or Source)).Concat(i > 0 && Word(part[Id]) is { } id ? [KeyValuePair.Create(Id, (JsonNode?)$"{id}-{i + 1}")] : [])
            .Concat(tile.Where(p => PartOwn.Contains(p.Key)))));
    }

    /// <summary>The place in the stored definition of a place in the written out one, where each figure of a part is a component of its own.</summary>
    public static string StoredPlace(JsonNode stored, string pointer)
    {
        var names = JsonPointer.Segments(pointer);
        var at = Enumerable.Range(0, names.Count).FirstOrDefault(i => i > 1 && (names[i - 1] == Instances || names[i - 2] == Regions));
        if (at == 0 || !int.TryParse(names[at], out var left) || JsonPointer.Resolve(stored, JsonPointer.Of(names.Take(at))) is not JsonArray parts) return pointer;
        for (var i = 0; i < parts.Count; i++)
        {
            var tiles = parts[i] is JsonObject part && !part.ContainsKey(Component) && !part.ContainsKey(Blocks) ? part[Tiles] as JsonArray : null;
            if (left < (tiles?.Count ?? 1))
                return JsonPointer.Of([.. names.Take(at), $"{i}", .. tiles is null ? names.Skip(at + 1) : [Tiles, $"{left}"]]);
            left -= tiles?.Count ?? 1;
        }
        return pointer;
    }

    /// <summary>The component the part at this place has when it is written out; null for a place that holds no part.</summary>
    public static string? ComponentAt(JsonNode regions, string region, int index)
        => regions[region] is JsonArray parts && index >= 0 && index < parts.Count ? Word((Whole(parts[index]) as JsonObject)?[Component]) : null;

    /// <summary>Whether a property that stands on a short part is given to its component.</summary>
    public static bool IsInput(string name) => !Own.Contains(name);

    /// <summary>A copy of the part with everything written out.</summary>
    public static JsonNode? Whole(JsonNode? written)
    {
        if (written is not JsonObject part || Held.Any(h => part[h] is not (null or JsonObject))) return written?.DeepClone();
        if (part.ContainsKey(Component) || part.ContainsKey(Chart)) return WithInputs(part);
        if (DefaultOf(part) is not { } whole) return part.DeepClone();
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

    // a part that names its component, or the address of its chart
    private static JsonObject WithInputs(JsonObject part)
    {
        var given = part.Where(p => !PartOwn.Contains(p.Key) && p.Key != FilteredParts.Filtered).ToList();
        var whole = Lines.Over(new(), part.Where(p => !given.Contains(p)));
        if (given.Count == 0) return whole;
        if (part.ContainsKey(Chart)) whole[Component] = EntityChart;
        whole[Inputs] = Lines.Over(new(), (part[Inputs] as JsonObject ?? []).Concat(given.Select(p => KeyValuePair.Create(p.Key == Chart ? "url" : p.Key,
            p.Value))));
        return whole;
    }

    // the component of the part, with the settings, inputs and bindings it has when it says nothing else; null for a part that shows no address
    private static JsonObject? DefaultOf(JsonObject part)
    {
        if (Word(part["table"]) is { } table)
            return new() { [Component] = RelatedTable, [Inputs] = new JsonObject { ["url"] = table, ["idField"] = "id" } };
        if (Word(part["grid"]) is { } grid)
            return new() { [Component] = DataGrid, [Inputs] = new JsonObject { ["url"] = grid } };
        if (Word(part["record"]) is { } record)
            return new() { [Component] = RecordView,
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
