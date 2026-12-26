using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>One render of a page as its parts see it: the request, the app the page belongs to, the language, the roots of its expressions, the problems found, and the part being written.</summary>
internal sealed record PageRender(PipelineRequest Request, string AppKey, CultureInfo Culture, ExpressionContext Expressions, List<string> Problems, CancellationToken Ct)
{
    public string Id { get; init; } = "?";

    /// <summary>Records what is wrong with the part; a problem hides the part, it never breaks the page.</summary>
    public void Problem(string text) => Problems.Add($"Instance \"{Id}\": {text}");
}

/// <summary>
/// The <c>bindings</c> of a page part: options that come from the rows of a grid data source, read through the same resolve and authorize steps as the grid (the user's permission and the row rules apply).
/// Every binding has a <c>source</c> (<c>/d/key</c>, with the filters of the page: <c>/d/key?f.id={{params.id|url}}</c>) and shows all its rows, or the first ones when it names <c>top</c>. An answer of false or null means not allowed or invalid: the part is hidden.
/// </summary>
internal sealed partial class PageBindings(DataSourceExecutor? data, FormOptionsHydrator? lists)
{
    [GeneratedRegex(@"\{([A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex Field();

    /// <summary>Feeds the options of a part from its bindings, but for <c>record</c> and <c>each</c>, which decide how often the part is written.</summary>
    public async Task<bool> ApplyAsync(PageRender part, JsonObject bindings, JsonObject options, bool searches)
    {
        if (bindings["filterOptions"] is JsonArray choices
            && await PageFilterChoices.ApplyAsync(data, lists, choices, options, part.Request with { AppKey = part.AppKey }, searches, part.Ct) is { } refused)
        {
            part.Problem(refused);
            return false;
        }
        (string Name, Func<PageRender, JsonObject, JsonObject, Task<bool>> Apply)[] kinds =
        [
            ("chart", ChartAsync), ("steps", StepsAsync), ("navItems", NavItemsAsync), ("threadItems", ThreadItemsAsync), ("matrix", MatrixAsync), ("diagram", DiagramAsync),
            ("workflowActions", WorkflowActionsAsync), ("workflowHistory", WorkflowHistoryAsync), ("fill", FillAsync),
        ];
        foreach (var (name, apply) in kinds)
            if (bindings[name] is JsonObject binding && !await apply(part, binding, options)) return false;
        return true;
    }

    /// <summary>
    /// SCRUM-1419: options a source works out in the words of the component: <c>{ "source": "/d/key", "into": "items" }</c> puts every row into that list option, without <c>into</c> the properties of
    /// the first row are the options (of a state bar: its marks and its notice). What the page writes itself stays.
    /// </summary>
    private async Task<bool> FillAsync(PageRender part, JsonObject fill, JsonObject options)
    {
        var into = Text(fill, "into");
        if (await RowsAsync(part, fill, "fill", into is null ? 1 : Top(fill)) is not { } rows) return false;
        if (into is not null)
        {
            foreach (var row in rows)   // what a row leaves empty is an option that is not given
                foreach (var name in row.Where(p => p.Value is null).Select(p => p.Key).ToList()) row.Remove(name);
            options[into] = new JsonArray(rows.Select(r => (JsonNode?)r).ToArray());
        }
        else
            foreach (var (name, value) in rows.FirstOrDefault() ?? [])
                if (value is not null && !options.ContainsKey(name)) options[name] = value.DeepClone();
        return true;
    }

    /// <summary>
    /// The record a details part shows (SCRUM-600): <c>{ "source": "/d/key", "idField": "workOrderId", "id": "{{params.id}}" }</c> reads one row, <c>"first": true</c> the first row of the source (a one-object
    /// read operation has no id). Every value is text. No row means the record was not found or the request names none.
    /// </summary>
    public async Task<(bool Allowed, JsonObject? Row)> RecordAsync(PageRender part, JsonObject record)
    {
        if (data is null) { part.Problem("the record cannot be read here."); return (false, null); }
        var (key, query) = SourceOf(part, record);
        var idField = Text(record, "idField");
        var first = On(record["first"]);
        if (key is null || !first && idField is null) { part.Problem("the record binding needs a /d/ source and an idField."); return (false, null); }
        if (!first)
        {
            if (KindChecks.Str(RuntimeValues.Substitute(record["id"]?.DeepClone(), part.Request)) is not { } id || string.IsNullOrWhiteSpace(id)) return (true, null);
            query.Insert(0, new("f." + idField, "eq:" + id));
        }
        if (await PageAsync(part, key, query, 1, 1, "record", "record is") is not { } result) return (false, null);
        return (true, Objects(result.Items).FirstOrDefault() is { } row ? RecordNumberText.Apply(AsText(row), record) : null);   // SCRUM-1087: "numbers"
    }

    /// <summary>SCRUM-944: the rows of an <c>each</c> binding, which writes the part once per row (a KPI tile per discipline).</summary>
    public Task<List<JsonObject>?> EachAsync(PageRender part, JsonObject each) => RowsAsync(part, each, "rows", Top(each));

    /// <summary>
    /// The first <paramref name="top"/> rows of a binding (its <c>source</c> and <c>sort</c>), or every row, a page of the source at a time (SCRUM-1384). <paramref name="denied"/> is the subject of the refusal, "<paramref name="what"/> data is" when not given.
    /// </summary>
    private async Task<List<JsonObject>?> RowsAsync(PageRender part, JsonObject binding, string what, int? top, string? denied = null)
    {
        if (data is null) { part.Problem($"the {what} cannot be read here."); return null; }
        var (key, query) = SourceOf(part, binding);
        if (key is null) { part.Problem($"the {what} binding needs a /d/ source."); return null; }
        if (KindChecks.Str(binding["sort"]) is { } sort) query.Insert(0, new("sort", sort));
        var rows = new List<object>();
        for (var page = 1; ; page++)
        {
            if (await PageAsync(part, key, query, page, top ?? GridRequest.MaxPageSize, what, denied ?? what + " data is") is not { } result) return null;
            rows.AddRange(result.Items ?? []);
            if (top is not null || result.Items is not { Count: > 0 } || rows.Count >= result.Total) return Objects(rows).ToList();
        }
    }

    /// <summary>The first rows a binding asks for (<c>top</c>, 1 to 200); null: every row.</summary>
    private static int? Top(JsonObject binding) => WholeNumber(binding["top"]) is { } asked ? Math.Clamp(asked, 1, 200) : null;

    private async Task<DataResult?> PageAsync(PageRender part, string key, IEnumerable<KeyValuePair<string, string?>> query, int page, int size, string what, string denied)
    {
        var request = part.Request;
        var asked = query.Prepend(new("pageSize", size.ToString(CultureInfo.InvariantCulture))).Prepend(new("page", page.ToString(CultureInfo.InvariantCulture)));
        var result = await data!.QueryAsync(key, asked, request.Culture, request.Roles, request.UserName, part.AppKey, part.Ct);
        var problem = result.Status switch
        {
            DataStatus.Forbidden => $"the {denied} not allowed for this user.",
            DataStatus.NotFound => $"the {what} source \"{key}\" does not exist.",
            DataStatus.Invalid => $"the {what} request is invalid: {result.Error}",
            _ => null,
        };
        if (problem is null) return result;
        part.Problem(problem);
        return null;
    }

    /// <summary>The key of the grid data source a binding reads and the page's filters its address carries (<c>/d/key?f.fromDate={{params.fromDate|url}}</c>).</summary>
    private static (string? Key, List<KeyValuePair<string, string?>> Query) SourceOf(PageRender part, JsonObject binding)
    {
        var address = (KindChecks.Str(RuntimeValues.Substitute(binding["source"]?.DeepClone(), part.Request)) ?? "").Split('?', 2);
        var asked = System.Web.HttpUtility.ParseQueryString(address.Length == 2 ? address[1] : "");
        return (PageFilterChoices.KeyOf(address[0]), asked.AllKeys.OfType<string>().Where(n => n.StartsWith("f.", StringComparison.Ordinal) && !string.IsNullOrEmpty(asked[n]))
            .Select(n => new KeyValuePair<string, string?>(n, asked[n])).ToList());
    }

    /// <summary>Whether a binding names a source and all of <paramref name="fields"/>; else the problem says what it <paramref name="needs"/>.</summary>
    private static bool Names(PageRender part, JsonObject binding, string needs, params string[] fields)
    {
        if (SourceOf(part, binding).Key is not null && fields.All(f => Text(binding, f) is not null)) return true;
        part.Problem($"the {needs}.");
        return false;
    }

    private static IEnumerable<JsonObject> Objects(IReadOnlyList<object>? items) => (items ?? []).Select(i => JsonSerializer.SerializeToNode(i)).OfType<JsonObject>();

    /// <summary>A text of the binding; null when it is missing, blank or no text.</summary>
    private static string? Text(JsonObject binding, string name) => KindChecks.Str(binding[name]) is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    private static string Shown(JsonNode? node) => node is null ? "" : KindChecks.Str(node) ?? node.ToJsonString().Trim('"');

    /// <summary>The value of a row as text; "" for no field and for an object or a list.</summary>
    private static string Cell(JsonObject row, string? field) => field is not null && row[field] is JsonValue v ? Shown(v) : "";

    private static double Number(JsonObject row, string field) => double.TryParse(Cell(row, field), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0d;

    /// <summary>The same text in both languages: the source already answers in the language of the request.</summary>
    private static JsonObject Both(string text) => new() { ["en"] = text, ["fa"] = text };

    /// <summary>A template with each <c>{field}</c> replaced by the value of the row, url-encoded in an address.</summary>
    private static string Filled(string template, JsonObject row, bool address = true)
        => Field().Replace(template, m => address ? Uri.EscapeDataString(Cell(row, m.Groups[1].Value)) : Cell(row, m.Groups[1].Value));

    private static void Set(JsonObject into, string name, string value) { if (value.Length > 0) into[name] = value; }

    /// <summary>A row with every value as text (null is empty), as the record of a details part sees it.</summary>
    public static JsonObject AsText(JsonObject row) => new(row.Select(p => new KeyValuePair<string, JsonNode?>(p.Key, Shown(p.Value))));

    /// <summary>
    /// Options from a row (SCRUM-600, SCRUM-944): <c>"option": "field"</c> takes the field's value; a value with <c>{field}</c> in it is a template, its fields replaced
    /// (URL-encoded when the template is a path, <c>/p/x?id={id}</c>); the option may be a path into the options (<see cref="PageRenderer.SetOption"/>).
    /// </summary>
    public static void ApplyMap(JsonObject options, JsonObject map, JsonObject row)
    {
        foreach (var (option, property) in map)
        {
            if (KindChecks.Str(property) is not { } text) continue;
            if (text.Contains('{')) PageRenderer.SetOption(options, option, JsonValue.Create(Filled(text, row, text.StartsWith('/')))!);
            else if (row[text] is { } cell) PageRenderer.SetOption(options, option, cell.DeepClone());
        }
    }

    /// <summary>
    /// A chart from the rows of a grid data source (SCRUM-619): <c>{ "source": "/d/key", "labelField": "month", "series": [{ "field": "count", "name": {en,fa}, "color": "..." }], "kind": "bar", "stacked": false,
    /// "top": 10, "othersLabel": {en,fa}, "sort": "-count", "ariaLabel": {en,fa}, "emptyText": {en,fa} }</c>. SCRUM-944: a <c>gauge</c> shows one number of the first row (<c>valueField</c>), with its unit, decimals and caption
    /// (<c>centerLabel</c>).
    /// </summary>
    private async Task<bool> ChartAsync(PageRender part, JsonObject chart, JsonObject options)
    {
        var kind = KindChecks.Str(chart["kind"]) ?? "bar";
        string? Say(string name) => PageRenderer.TextOf(chart[name], part.Culture);
        var spec = new JsonObject { ["kind"] = kind, ["ariaLabel"] = Say("ariaLabel") ?? "", ["emptyText"] = Say("emptyText") ?? "-", ["stacked"] = kind != "gauge" && On(chart["stacked"]) };
        options["spec"] = spec;
        if (kind == "gauge")
        {
            if (Text(chart, "valueField") is not { } valueField) { part.Problem("a gauge needs a valueField."); return false; }
            if (await RowsAsync(part, chart, "chart", 1) is not { } gauge) return false;
            spec["labels"] = new JsonArray();
            spec["series"] = new JsonArray();
            spec["centerLabel"] = Say("centerLabel") ?? "";
            spec["unit"] = KindChecks.Str(chart["unit"]) ?? "%";
            if (WholeNumber(chart["decimals"]) is { } decimals) spec["decimals"] = Math.Clamp(decimals, 0, 4);
            if (gauge.Count > 0 && double.TryParse(Cell(gauge[0], valueField), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) spec["value"] = value;
            return true;
        }
        if (Text(chart, "labelField") is not { } labelField || chart["series"] is not JsonArray { Count: > 0 } series) { part.Problem("the chart binding needs a /d/ source, a labelField and series."); return false; }
        var others = Say("othersLabel");
        if (await RowsAsync(part, chart, "chart", others is null ? Top(chart) : null) is not { } rows) return false;
        // SCRUM-944: othersLabel folds the rows past `top` into one "Other"
        if (others is not null && Top(chart) is { } top && rows.Count > top && series is [var only] && KindChecks.Str(only?["field"]) is { Length: > 0 } folded)
        {
            var ordered = rows.OrderByDescending(r => Number(r, folded)).ToList();
            var rest = ordered.Skip(top).Sum(r => Number(r, folded));
            rows = ordered.Take(top).ToList();
            if (rest > 0) rows.Add(new JsonObject { [labelField] = others, [folded] = rest });
        }
        var labels = rows.Select(r => Cell(r, labelField)).ToList();
        spec["labels"] = List(labels.Select(l => (JsonNode?)l));
        spec["series"] = List(series.OfType<JsonObject>().Where(s => Text(s, "field") is not null).Select(s => Series(s, rows, part.Culture)));
        if (kind == "donut" && spec["series"]![0] is { } ring) spec["centerLabel"] = Say("centerLabel") ?? (string?)ring["name"];
        // SCRUM-944: labels "yyyy-MM" shown as month names (Jalali in Persian); a colour per label from the chart palette (Low neutral, Critical negative)
        if (On(chart["monthly"])) spec["monthly"] = true;
        if (chart["colors"] is JsonObject colors) spec["colors"] = List(labels.Select(l => (JsonNode?)(KindChecks.Str(colors[l]) is { } token ? PageRenderer.ChartColor(token) : null)));
        return true;
    }

    private static JsonArray List(IEnumerable<JsonNode?> nodes) => new(nodes.ToArray());

    private static JsonObject Series(JsonObject series, List<JsonObject> rows, CultureInfo culture)
    {
        var field = Text(series, "field")!;
        var entry = new JsonObject { ["name"] = PageRenderer.TextOf(series["name"], culture) ?? field, ["values"] = List(rows.Select(r => (JsonNode?)Number(r, field))) };
        if (KindChecks.Str(series["color"]) is { } color) entry["color"] = color;
        return entry;
    }

    /// <summary>
    /// SCRUM-835: the steps of a stepper: <c>{ "source": "/d/key?f.id={{params.id|url}}", "labelField": "stepLabel", "stateField": "step", "detailField": "by" }</c>; the state is done, current, upcoming or
    /// rejected (any other text is upcoming).
    /// </summary>
    private async Task<bool> StepsAsync(PageRender part, JsonObject steps, JsonObject options)
    {
        if (!Names(part, steps, "steps binding needs a /d/ source, a labelField and a stateField", "labelField", "stateField")) return false;
        if (await RowsAsync(part, steps, "steps", null, "steps are") is not { } rows) return false;
        options["steps"] = List(rows.Select(row =>
        {
            var state = Cell(row, Text(steps, "stateField")).ToLowerInvariant();
            var step = new JsonObject { ["label"] = Both(Cell(row, Text(steps, "labelField"))), ["state"] = state is "done" or "current" or "rejected" ? state : "upcoming" };
            if (Cell(row, Text(steps, "detailField")) is { Length: > 0 } detail) step["detail"] = Both(detail);
            return step;
        }));
        return true;
    }

    /// <summary>
    /// SCRUM-845: the items of a nav rail: <c>{ "source": "/d/key", "labelField": "name", "href": "/p/letters?tagId={tagId}", "countField": "letterCount", "keyField": "tagId", "dotField": "color",
    /// "depthField": "level", "flagField": "isLocked", "flagIcon": "lock" }</c>.
    /// </summary>
    private async Task<bool> NavItemsAsync(PageRender part, JsonObject nav, JsonObject options)
    {
        if (!Names(part, nav, "navItems binding needs a /d/ source, a labelField and an href", "labelField", "href")) return false;
        if (await RowsAsync(part, nav, "nav items", null, "nav items are") is not { } rows) return false;
        options["items"] = List(rows.Select(row =>
        {
            int? Whole(string field) => int.TryParse(Cell(row, Text(nav, field)), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
            var item = new JsonObject { ["label"] = Both(Cell(row, Text(nav, "labelField"))), ["href"] = Filled(Text(nav, "href")!, row) };
            if (Whole("countField") is { } count) item["count"] = count;
            if (Text(nav, "keyField") is { } keyField) item["key"] = Cell(row, keyField);
            Set(item, "dotColor", Cell(row, Text(nav, "dotField")));
            if (Whole("depthField") is { } depth and > 0) item["depth"] = depth;
            if (Text(nav, "flagIcon") is { } icon && Cell(row, Text(nav, "flagField")).Equals("true", StringComparison.OrdinalIgnoreCase)) item["flagIcon"] = icon;
            return item;
        }));
        return true;
    }

    /// <summary>
    /// SCRUM-845: the comments of a thread (comments-thread): <c>{ "source": "/d/key?f.id={{params.id|url}}", "authorField": "sender", "textField": "text", "whenField": "date", "statusField": "kind",
    /// "toneField": "tone", "href": "/p/x?id={id}", "actionLabel": { "en": "Open", "fa": "باز کردن" } }</c>; the text is shown as plain text.
    /// </summary>
    private async Task<bool> ThreadItemsAsync(PageRender part, JsonObject thread, JsonObject options)
    {
        if (!Names(part, thread, "threadItems binding needs a /d/ source, an authorField, a textField and a whenField", "authorField", "textField", "whenField")) return false;
        if (await RowsAsync(part, thread, "thread", null, "thread is") is not { } rows) return false;
        var label = thread["actionLabel"] is JsonObject texts ? (string?)texts[part.Request.Culture] ?? (string?)texts["en"] : Text(thread, "actionLabel");
        options["comments"] = List(rows.Select(row =>
        {
            var comment = new JsonObject { ["author"] = Cell(row, Text(thread, "authorField")), ["text"] = Cell(row, Text(thread, "textField")) };
            // the manifest wants a date-time with a zone; the clock value of the row is kept
            if (DateTime.TryParse(Cell(row, Text(thread, "whenField")), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when))
                comment["when"] = when.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + "Z";
            Set(comment, "status", Cell(row, Text(thread, "statusField")));
            if (Cell(row, Text(thread, "toneField")) is "success" or "danger" or "warning" or "info" or "neutral") comment["statusTone"] = Cell(row, Text(thread, "toneField"));
            if (Text(thread, "href") is { } href && !string.IsNullOrWhiteSpace(label))
            {
                comment["actionUrl"] = Filled(href, row);
                comment["actionLabel"] = label;
            }
            return comment;
        }));
        return true;
    }

    /// <summary>
    /// The cells of a matrix (SCRUM-627): <c>{ "source": "/d/key", "rowField": "assetId", "columnField": "criterion", "valueField": "score", "rowLabelField": "assetName", "columnLabelField": "criterion",
    /// "idField": "scoreId", "sort": "assetName" }</c>. SCRUM-1008: rows or columns the definition fixes (a 1 to 5 scale) are kept, so an empty cell still shows.
    /// </summary>
    private async Task<bool> MatrixAsync(PageRender part, JsonObject matrix, JsonObject options)
    {
        if (!Names(part, matrix, "matrix binding needs a /d/ source, rowField, columnField and valueField", "rowField", "columnField", "valueField")) return false;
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
        JsonArray Heads(string field, string? label) => List(items.DistinctBy(i => Cell(i, field)).Select(i => new JsonObject { ["key"] = Cell(i, field), ["label"] = Cell(i, label ?? field) }));
        if (options["rows"] is not JsonArray { Count: > 0 }) options["rows"] = Heads(rowField, Text(matrix, "rowLabelField"));
        if (options["columns"] is not JsonArray { Count: > 0 }) options["columns"] = Heads(columnField, Text(matrix, "columnLabelField"));
        options["cells"] = cells;
        return true;
    }

    /// <summary>
    /// SCRUM-1010: the boxes and arrows of a layered diagram: <c>{ "nodes": { "source": "/d/objectives", "idField": "id", "layerField": "perspective", "labelField": "title", "toneField": "status",
    /// "tones": { "onTrack": "success", "atRisk": "warning" }, "url": "/p/objective?id={id}" }, "links": { "source": "/d/objective-links", "fromField": "causeId", "toField": "effectId", "labelField": "note" } }</c>.
    /// The arrows are optional; the layers stay as the definition gives them.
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
            var node = new JsonObject { ["id"] = Cell(row, idField), ["layer"] = Cell(row, Text(nodes, "layerField")), ["label"] = Cell(row, Text(nodes, "labelField")) };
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
    /// SCRUM-1012: the buttons of a <c>workflow-action-bar</c> from the <c>action</c> rows of a <c>model-workflow</c> data source: <c>{ "source": "/d/km-article-workflow?f.id={{params.id|url}}&amp;f.part=actions" }</c>.
    /// The bar posts <c>instanceId</c>, <c>actionType</c> and <c>comment</c> to its <c>action</c> (a <c>workflow.transition</c> action definition, <c>/a/{key}</c>) and comes back to this page. Without rows
    /// (no workflow, or no action for this user) the bar shows its <c>none</c> text.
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
    /// SCRUM-1012: the entries of a <c>workflow-history</c> from the <c>history</c> rows of a <c>model-workflow</c> data source (title, detail, actor, comment, when, tone):
    /// <c>{ "source": "/d/km-article-workflow?f.id={{params.id|url}}&amp;f.part=history" }</c>; newest first as the source gives them.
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
            if (title.Length == 0 || !DateTimeOffset.TryParse(Cell(row, "when"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var at)) continue;
            var entry = new JsonObject { ["title"] = title, ["when"] = at.ToString("o", CultureInfo.InvariantCulture), ["tone"] = Cell(row, "tone") is { Length: > 0 } tone ? tone : ToneOf(title + " " + Cell(row, "decision")) };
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
        return Says("reject", "return") ? "danger" : Says("approve", "issue", "complete") ? "success" : Says("comment", "hold", "revise") ? "warning" : Says("submit", "start", "check") ? "info" : "neutral";
    }

    /// <summary>The local address of the page being rendered, with its parameters (where a posted form comes back to).</summary>
    private static string PagePath(PipelineRequest request)
        => "/p/" + Uri.EscapeDataString(request.Key) + QueryString.Create((request.Parameters ?? new Dictionary<string, string>()).Where(p => !string.IsNullOrEmpty(p.Value)).Select(p => new KeyValuePair<string, string?>(p.Key, p.Value)));
}
