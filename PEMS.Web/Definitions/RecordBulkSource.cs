using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1350: the second shape of record.bulk: "for each row of this source run this action", every row in a transaction of its own.
//   { "handler": "record.bulk", "values": { "before": "literal:today" }, "parameters": {
//       "source": "late-orders", "args": { "before": "param:before" }, "maxRows": 5000,      the rows: a grid data source, with the args of rows-pipeline over the values of the step
//       "action": "order-remind",                                                            the action that runs for each row; the column id of the row is its posted id
//       "pass": { "note": "note" }, "label": { "column": "title" },                          values handed on as in the first shape; what a failed row is called: a column of the source
//       "result": { fa, en }, "partial": { fa, en } } }                                      the answer; partial takes its place when a row failed ({done}, {failed}, {failedLabels})
// The source is read once, as the signed-in user with the source's own permission, before the first row runs ("all": true in place of maxRows: every row, in batches, RowsInBatches.cs). No row is a success (0 done). Without partial the answer is result as in the first shape.
// Each row's action opens its own transaction, so an action.steps that holds this step says "transaction": false: a row that fails is rolled back alone and the rows before it stay.

/// <summary>The source shape of <c>record.bulk</c>: its check, and the ids and names of the rows.</summary>
public static class RecordBulkSource
{
    public const int DefaultRows = 500, MaxRows = 20000;
    private static readonly string[] Selection = ["ids", "max", "choose", "actions", "unknown"], Own = ["source", "args", "maxRows", RowsInBatches.Parameter, "action", "partial"];

    /// <summary>Whether the parameters are of the source shape.</summary>
    public static bool Is(JsonObject? parameters) => parameters?["source"] is not null;

    /// <summary>The check of what only one of the two shapes has; for the source shape also of its own inputs.</summary>
    public static void Check(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        foreach (var name in Is(parameters) ? Selection : Own)
            if (parameters[name] is not null) errors.Add(new("/" + name, "overlap", "Def_Err_Type", Is(parameters) ? $"{name} belongs to selected ids; the rows come from source." : $"{name} needs source."));
        if (!Is(parameters)) return;
        RowsReadStep.CheckSource(parameters, MaxRows, errors);
        RowsInBatches.Check(parameters, errors);
        if (EntityJson.Str(parameters["action"]) is not { Length: > 0 and <= 200 }) errors.Add(new("/action", "required", "Def_Err_Required", "action is the key of the action that runs for each row."));
        if (parameters["label"] is { } label && !(label is JsonObject { Count: 1 } l && EntityJson.Str(l["column"]) is { Length: > 0 })) errors.Add(new("/label", "wrong-type", "Def_Err_Type", "label is { column }: the column of the source a failed row is called by."));
        if (parameters["partial"] is { } partial) DataSourceDefinitionKind.CheckLabel(partial, "/partial", errors);
    }

    /// <summary>The id of each row with what the row is called (the label column, else the id), each id once in the order of the rows; a row without an id is left out. Pure.</summary>
    public static IReadOnlyList<(int Id, string Name)> Rows(JsonObject parameters, IEnumerable<IReadOnlyDictionary<string, object?>> rows)
    {
        var column = EntityJson.Str(parameters["label"]?["column"]);
        var found = new List<(int, string)>();
        var seen = new HashSet<int>();
        foreach (var row in rows)
            if (RecordLookups.Id(row.GetValueOrDefault("id")) is { } id && seen.Add(id))
                found.Add((id, column is not null && RowsReadStep.Show(row.GetValueOrDefault(column)) is { Length: > 0 } name ? name : id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return found;
    }

    /// <summary>The parameters the answer is filled from: <c>partial</c> stands in for <c>result</c> when a row failed.</summary>
    public static JsonObject Answer(JsonObject parameters, int failed)
        => failed > 0 && parameters["partial"] is { } partial ? new JsonObject { ["result"] = partial.DeepClone() } : parameters;
}
