using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>The bindings that show a flow: its steps, its actions, its history, a matrix and a diagram.</summary>
internal sealed partial class PageBindings
{
    /// <summary>
    /// the steps of a stepper: <c>{ "source": "/d/key?f.id={{params.id|url}}", "labelField": "stepLabel", "stateField": "step", "detailField": "by" }</c>; the
    /// state is done, current, upcoming or rejected (any other text is upcoming).
    /// </summary>
    private async Task<bool> StepsAsync(PageRender part, JsonObject steps, JsonObject options)
    {
        if (!Names(part, steps, "steps binding needs a /d/ source, a labelField and a stateField", "labelField", "stateField")) return false;
        if (await RowsAsync(part, steps, "steps", null, "steps are") is not { } rows) return false;
        options["steps"] = List(rows.Select(row =>
        {
            var state = Cell(row, Text(steps, "stateField")).ToLowerInvariant();
            var step = new JsonObject { ["label"] = Both(Cell(row, Text(steps, "labelField"))), ["state"] = state is "done" or "current" or "rejected" ? state
                : "upcoming" };
            if (Cell(row, Text(steps, "detailField")) is { Length: > 0 } detail) step["detail"] = Both(detail);
            return step;
        }));
        return true;
    }

    /// <summary>
    /// The cells of a matrix: <c>{ "source": "/d/key", "rowField": "assetId", "columnField": "criterion", "valueField": "score", "rowLabelField": "assetName",
    /// "columnLabelField": "criterion",
    /// "idField": "scoreId", "sort": "assetName" }</c>. Rows or columns the definition fixes (a 1 to 5 scale) are kept, so an empty cell still shows.
    /// </summary>
    private async Task<bool> MatrixAsync(PageRender part, JsonObject matrix, JsonObject options)
    {
        if (!Names(part, matrix, "matrix binding needs a /d/ source, rowField, columnField and valueField", "rowField", "columnField", "valueField"))
            return false;
        if (await RowsAsync(part, matrix, "matrix", null) is not { } items) return false;
        var (rowField, columnField) = (Text(matrix, "rowField")!, Text(matrix, "columnField")!);
        items.RemoveAll(i => Cell(i, rowField).Length == 0 || Cell(i, columnField).Length == 0);
        var cells = new JsonObject();
        foreach (var item in items)
        {
            var cell = new JsonObject { ["value"] = Cell(item, Text(matrix, "valueField")) };
            if (Text(matrix, "idField") is { } idField) cell["id"] = Cell(item, idField);
            cells[Cell(item, rowField) + "|" + Cell(item, columnField)] = cell;
        }
        JsonArray Heads(string field, string? label)
            => List(items.DistinctBy(i => Cell(i, field)).Select(i => new JsonObject { ["key"] = Cell(i, field), ["label"] = Cell(i, label ?? field) }));
        if (options["rows"] is not JsonArray { Count: > 0 }) options["rows"] = Heads(rowField, Text(matrix, "rowLabelField"));
        if (options["columns"] is not JsonArray { Count: > 0 }) options["columns"] = Heads(columnField, Text(matrix, "columnLabelField"));
        options["cells"] = cells;
        return true;
    }

    /// <summary>
    /// the boxes and arrows of a layered diagram: <c>{ "nodes": { "source": "/d/objectives", "idField": "id", "layerField": "perspective", "labelField":
    /// "title", "toneField": "status",
    /// "tones": { "onTrack": "success", "atRisk": "warning" }, "url": "/p/objective?id={id}" }, "links": { "source": "/d/objective-links", "fromField":
    /// "causeId", "toField": "effectId", "labelField": "note" } }</c>. The arrows are optional; the layers stay as the definition gives them.
    /// </summary>
    private async Task<bool> DiagramAsync(PageRender part, JsonObject diagram, JsonObject options)
    {
        if (diagram["nodes"] is not JsonObject nodes || Text(nodes, "layerField") is null || Text(nodes, "labelField") is null)
        {
            part.Problem("the diagram binding needs nodes with a /d/ source, a layerField and a labelField.");
            return false;
        }
        if (await RowsAsync(part, nodes, "diagram", Top(nodes)) is not { } boxes) return false;
        var idField = Text(nodes, "idField") ?? "id";
        options["nodes"] = List(boxes.Where(row => Cell(row, idField).Length > 0).Select(row =>
        {
            var node = new JsonObject { ["id"] = Cell(row, idField), ["layer"] = Cell(row, Text(nodes, "layerField")),
                ["label"] = Cell(row, Text(nodes, "labelField")) };
            if (Cell(row, Text(nodes, "toneField")) is { Length: > 0 } tone) node["tone"] = nodes["tones"] is JsonObject tones ? Text(tones, tone) : tone;
            if (Text(nodes, "url") is { } url) node["url"] = Filled(url, row);
            return node;
        }));
        if (diagram["links"] is not JsonObject links || Text(links, "source") is null) return true;
        if (!Names(part, links, "diagram links need a /d/ source, a fromField and a toField", "fromField", "toField")) return false;
        if (await RowsAsync(part, links, "diagram links", Top(links)) is not { } arrows) return false;
        options["links"] = List(arrows.Select(row =>
        {
            var link = new JsonObject { ["from"] = Cell(row, Text(links, "fromField")), ["to"] = Cell(row, Text(links, "toField")) };
            Set(link, "label", Cell(row, Text(links, "labelField")));
            return link;
        }));
        return true;
    }

    /// <summary>
    /// the buttons of a <c>workflow-action-bar</c> from the <c>action</c> rows of a <c>model-workflow</c> data source: <c>{ "source":
    /// "/d/km-article-workflow?f.id={{params.id|url}}&amp;f.part=actions" }</c>. The bar posts <c>instanceId</c>, <c>actionType</c> and <c>comment</c> to its
    /// <c>action</c> (a <c>workflow.transition</c> action definition, <c>/a/{key}</c>) and comes back to this page. Without rows (no workflow, or no action for
    /// this user) the bar shows its <c>none</c> text.
    /// </summary>
    private async Task<bool> WorkflowActionsAsync(PageRender part, JsonObject binding, JsonObject options)
    {
        if (await RowsAsync(part, binding, "workflow actions", Top(binding)) is not { } read) return false;
        var rows = read.Where(r => Cell(r, "part") is "action" or "" && Cell(r, "actionType").Length > 0).ToList();
        options["actions"] = List(rows.Select(row =>
        {
            var item = new JsonObject
            {
                ["actionType"] = Cell(row, "actionType"), ["label"] = Cell(row, "label") is { Length: > 0 } label ? label : Cell(row, "actionType"),
                ["tone"] = Cell(row, "tone") is "primary" or "success" or "danger" or "warning" or "secondary" ? Cell(row, "tone") : "primary",
                ["allowed"] = Cell(row, "allowed") is not ("false" or "False"), ["requireComment"] = Cell(row, "requireComment") is "true" or "True",
            };
            foreach (var name in new[] { "deniedReason", "target", "confirm" }) Set(item, name, Cell(row, name));
            return item;
        }));
        var fields = options["fields"] as JsonObject ?? [];
        if (rows.Count > 0) Set(fields, "instanceId", Cell(rows[0], "instanceId"));
        fields["returnUrl"] ??= PagePath(part.Request);
        options["fields"] = fields;
        return true;
    }

    /// <summary>
    /// the entries of a <c>workflow-history</c> from the <c>history</c> rows of a <c>model-workflow</c> data source (title, detail, actor, comment, when,
    /// tone): <c>{ "source": "/d/km-article-workflow?f.id={{params.id|url}}&amp;f.part=history" }</c>; newest first as the source gives them.
    /// </summary>
    private async Task<bool> WorkflowHistoryAsync(PageRender part, JsonObject binding, JsonObject options)
    {
        if (await RowsAsync(part, binding, "workflow history", Top(binding)) is not { } rows) return false;
        var entries = new JsonArray();
        foreach (var row in rows.Where(r => Cell(r, "part") is "history" or ""))
        {
            string First(string name, string other) => Cell(row, name) is { Length: > 0 } value ? value : Cell(row, other);
            var title = First("title", "action");
            // the engine keeps local times without an offset; the component's date-time needs one
            if (title.Length == 0 || !DateTimeOffset.TryParse(Cell(row, "when"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var at))
                continue;
            var entry = new JsonObject { ["title"] = title, ["when"] = at.ToString("o", CultureInfo.InvariantCulture),
                ["tone"] = Cell(row, "tone") is { Length: > 0 } tone ? tone : ToneOf(title + " " + Cell(row, "decision")) };
            var (from, to) = (Cell(row, "from"), Cell(row, "to"));
            var move = from.Length + to.Length == 0 ? "" : $"{(from.Length == 0 ? "—" : from)} → {(to.Length == 0 ? "—" : to)}";
            Set(entry, "detail", Cell(row, "detail") is { Length: > 0 } detail ? detail : move);
            Set(entry, "actor", First("actor", "by"));
            Set(entry, "comment", Cell(row, "comment"));
            entries.Add(entry);
        }
        options["entries"] = entries;
        return true;
    }

    /// <summary>The tone of a step whose source gives none, by the words of its title and decision.</summary>
    private static string ToneOf(string step)
    {
        bool Says(params string[] words) => words.Any(w => step.Contains(w, StringComparison.OrdinalIgnoreCase));
        return Says("reject", "return") ? "danger" : Says("approve", "issue", "complete") ? "success" : Says("comment", "hold", "revise") ? "warning"
            : Says("submit", "start", "check") ? "info" : "neutral";
    }
}
