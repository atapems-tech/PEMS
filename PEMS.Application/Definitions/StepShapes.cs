using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>The short way to write a step of <c>steps</c> and the row sets it reads (<see cref="SetShapes"/>),
/// written out before a container is read, so the engine gets the same steps as before.</summary>
public static class StepShapes
{
    private const string Steps = "steps", Handler = "handler", Parameters = "parameters", Values = "values", Compute = "compute", First = "first";
    private const string RecordType = "recordType", Id = "id", Posted = "field:id", Read = "record.read";

    // what a step says itself, whatever its handler reads
    private static readonly string[] Own = ["as", Handler, "when", "writes", Parameters, Values, "afterRefusal"];

    // the handlers that work on rows of one model: without a recordType, the model the step stands in
    private static readonly string[] OnModel =
    [
        "record.create", "record.create-rows", "record.createFrom", "record.delete", "record.merge", "record.number", Read, "record.save",
        "record.toggle", "record.update", "record.update-where",
        "phase.check", "phase.record", "workflow.cancel", "workflow.start", "workflow.transition",
    ];

    // the handlers that work on the record the value id names
    private static readonly string[] OnOne = ["record.delete", Read, "record.toggle", "record.update", "workflow.transition"];

    /// <summary>The sections of a container with every step and row set written out; the given sections are not changed.</summary>
    public static JsonObject Whole(JsonObject payload)
    {
        if (!StepsOf(payload).Any() && !SetShapes.Any(payload)) return payload;
        var whole = (JsonObject)payload.DeepClone();
        SetShapes.WriteOut(whole);
        var fields = new ModelFieldLines(payload);
        var model = Word(fields.Named()[RecordType]);
        foreach (var step in StepsOf(whole).ToList())
        {
            WriteOut(step, model);
            fields.WriteMap(step[Parameters] as JsonObject);
        }
        return whole;
    }

    // every step with a handler, in any list of steps
    private static IEnumerable<JsonObject> StepsOf(JsonNode? node, string? place = null) => node switch
    {
        JsonObject step when place == Steps && Word(step[Handler]) is not null => [step],
        JsonObject parts => parts.SelectMany(p => StepsOf(p.Value, p.Key)),
        JsonArray list => list.SelectMany(item => StepsOf(item, place)),
        _ => [],
    };

    internal static void WriteOut(JsonObject step, string? model)
    {
        if (step[Parameters] is not (null or JsonObject) || step[Values] is not (null or JsonObject)) return;   // the check of the steps says what is wrong
        var handler = Word(step[Handler])!;
        var parameters = step[Parameters] as JsonObject ?? [];
        var values = WholeValues(step[Values] as JsonObject ?? []);
        var key = "action:" + handler;
        var inputs = DefinitionCatalog.InputKeys.Contains(key) ? CatalogInputs.Of(key) : null;
        foreach (var (name, value) in step.Where(p => !Own.Contains(p.Key)).ToList())
        {
            var parameter = name == Compute ? Values : name;
            var declared = inputs?.Contains(parameter) == true;
            if (!declared && name != Id) continue;
            step.Remove(name);
            Put(declared ? parameters : values, parameter, value);
        }
        if (parameters[First] is JsonArray names && ModelFieldLines.NameList(names, n => n) is { } columns) parameters[First] = columns;
        if (model is not null && OnModel.Contains(handler) && !parameters.ContainsKey(RecordType)) parameters[RecordType] = model;
        if (OnOne.Contains(handler) && !values.ContainsKey(Id) && !(handler == Read && parameters.ContainsKey("match"))) values[Id] = Posted;
        if (parameters.Count > 0 && parameters.Parent is null) step[Parameters] = parameters;
        if (values.Count > 0 && values.Parent is null) step[Values] = values;
    }

    /// <summary>The values a step is given: <c>"field": ["reason"]</c> is <c>"reason": "field:reason"</c>, and <c>"step:v": ["note"]</c> is
    /// <c>"note": "step:v.note"</c>.</summary>
    public static JsonObject WholeValues(JsonObject values)
    {
        if (!values.Any(v => v.Value is JsonArray)) return values;
        var whole = new JsonObject();
        foreach (var (name, value) in values)
            if (value is not JsonArray names) whole[name] = value?.DeepClone();
            else foreach (var one in names.Select(Word).OfType<string>()) whole[one] = name + (name.Contains(':') ? "." : ":") + one;
        return whole;
    }

    // what stands on the step wins; a part that is also written under parameters (the designer writes there) is joined name by name
    private static void Put(JsonObject into, string name, JsonNode? value)
    {
        if (into[name] is not JsonObject before || value is not JsonObject now) { into[name] = value; return; }
        foreach (var (part, node) in now) before[part] = node?.DeepClone();
    }
}
