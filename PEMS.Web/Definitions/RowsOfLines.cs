using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1119: the lines of a step value as rows, in place of a data source, for the steps rows.read and record.create-rows:
//   "lines": { "of": "people", "limit": 100 }                                                 row.text (trimmed) and row.index (from 1); blank lines are left out
//   "lines": { "of": "people", "separator": "|", "cells": ["name", "kind", "answer"] }        a row of cells, each trimmed, and row.index; a line with only empty cells is left out
public static class RowsOfLines
{
    public const string Parameter = "lines", Index = "index";
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:record.create-rows.lines");

    public static void Check(JsonNode? node, int most, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject lines || Properties.Unknown(lines).Any() || EntityJson.Str(lines["of"]) is not { Length: > 0 }
            || lines["limit"] is { } limit && !(limit is JsonValue v && v.TryGetValue<int>(out var number) && number >= 1 && number <= most)
            || (lines["cells"] is null) != (lines["separator"] is null))
            errors.Add(new("/lines", "wrong-type", "Def_Err_Type", "lines is { of, limit, separator, cells }: the step value whose lines are the rows, the most lines taken, and the cells of a line (both or none)."));
        else if (lines["cells"] is { } cells && !IsCells(cells, EntityJson.Str(lines["separator"])))
            errors.Add(new("/lines/cells", "wrong-type", "Def_Err_Type", $"cells names the 1 to {RecordLines.MaxCells} cells of a line, each once and not index; separator is 1 to {RecordLines.MaxSeparator} characters."));
    }

    private static bool IsCells(JsonNode node, string? separator)
        => separator is { Length: >= 1 and <= RecordLines.MaxSeparator } && separator.Trim().Length > 0 && node is JsonArray { Count: >= 1 and <= RecordLines.MaxCells } cells
            && cells.All(c => RecordSql.IsName(EntityJson.Str(c)) && EntityJson.Str(c) != Index) && cells.Select(EntityJson.Str).Distinct().Count() == cells.Count;

    /// <summary>The rows of the lines of the step value <c>of</c>, at most <c>limit</c> of them; without a limit every line (the text is in memory already). Pure.</summary>
    public static List<Dictionary<string, object?>> Read(JsonObject lines, IReadOnlyDictionary<string, string?> values)
    {
        var text = values.GetValueOrDefault(EntityJson.Str(lines["of"]) ?? "");
        var rows = lines["cells"] is JsonArray cells
            ? RecordLines.Parse(text, [.. cells.Select(c => EntityJson.Str(c)!)], EntityJson.Str(lines["separator"])!)
            : (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(line => new Dictionary<string, object?>(StringComparer.Ordinal) { ["text"] = line }).ToList();
        if (lines["limit"] is JsonValue v && v.TryGetValue<int>(out var limit)) rows = rows.Take(limit).ToList();
        for (var i = 0; i < rows.Count; i++) rows[i][Index] = i + 1;
        return rows;
    }
}
